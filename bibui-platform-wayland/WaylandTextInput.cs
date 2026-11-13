using System.Runtime.InteropServices;
using Bibui.Core;
using Bibui.Core.Runtime;
using Bibui.Core.Runtime.Platform;
using Bibui.Platform.Wayland.Protocol;

namespace Bibui.Platform.Wayland;

/// <summary>
/// An input method through zwp_text_input_v3: fcitx5 or IBus composing CJK,
/// an on-screen keyboard, a compositor's dead keys. The runtime says after each
/// frame which field takes typing (<see cref="BibuiRuntime.TextInput"/>), and
/// <see cref="Apply"/> tells the input method: enabled for that field, with its
/// text around the caret and where the caret is; disabled when no field takes
/// typing. What the input method sends back at each <c>done</c> is queued as
/// window events by <see cref="ImeText"/>: a correction's deletion, the
/// committed text as typed characters, the composition showing.
///
/// <para>Version 1, bound when the compositor offers the manager and the seat
/// is there; without either, typing is the keyboard's alone, as before. Keys
/// the input method does not take still arrive on wl_keyboard.</para>
///
/// <para>A done whose serial is behind the commits sent is applied all the
/// same, as the protocol asks; the state sent after it goes out with the next
/// frame's <see cref="Apply"/>, which sends only what changed.</para>
/// </summary>
internal sealed unsafe class WaylandTextInput : IWaylandFeature
{
    private readonly Action<WindowEvent> _emit;
    private readonly Func<WlSeat> _seat;
    private readonly Func<WlSurface> _surface;
    private readonly Action _flush;
    private readonly ImeText _text = new();

    private GCHandle _self;
    private uint _managerName;
    private ZwpTextInputManagerV3 _manager;
    private ZwpTextInputV3 _input;
    private WlSeat _inputSeat;

    // The input method's focus is on this window's surface.
    private bool _entered;
    // Enabled, for the field named _field; what was last sent for it.
    private bool _enabled;
    private string? _field;
    private ImeText.Surrounding? _sent;
    private RectF _sentCaret;
    // The input method changed the text since the surrounding text was last sent.
    private bool _imeChanged;
    private uint _commits;
    // What the last frame asked for, applied again after a dispatch (an enter comes with no frame).
    private TextInput? _want;

    /// <param name="emit">Where events go: the host's queue.</param>
    /// <param name="seat">The seat input bound, or a null proxy while there is none.</param>
    /// <param name="surface">The window's surface: an enter on another is not this window's.</param>
    /// <param name="flush">Sends the requests made outside dispatch.</param>
    public WaylandTextInput(Action<WindowEvent> emit, Func<WlSeat> seat, Func<WlSurface> surface, Action flush)
    {
        (_emit, _seat, _surface, _flush) = (emit, seat, surface, flush);
    }

    /// <summary>Whether the compositor offers text input (and the seat is there to take it).</summary>
    public bool IsAvailable => !_manager.IsNull && !_seat().IsNull;

    // ── IWaylandFeature ──────────────────────────────────────────────────────

    public bool TryBind(WlRegistry registry, uint name, string iface, uint version)
    {
        if (iface != ZwpTextInputManagerV3.InterfaceName || !_manager.IsNull) return false;
        if (!_self.IsAllocated) _self = GCHandle.Alloc(this);
        _managerName = name;
        _manager = registry.Bind<ZwpTextInputManagerV3>(name, 1);
        return true;
    }

    public void OnGlobalRemove(uint name)
    {
        if (_manager.IsNull || name != _managerName) return;
        DropInput();
        _manager.Destroy();
        _manager = default;
    }

    public void Destroy()
    {
        DropInput();
        if (!_manager.IsNull) _manager.Destroy();
        _manager = default;
        if (_self.IsAllocated) _self.Free();
    }

    private void DropInput()
    {
        if (!_input.IsNull) _input.Destroy();
        _input = default;
        _inputSeat = default;
        (_entered, _enabled, _field, _sent) = (false, false, null, null);
        _text.Reset(_emit);
    }

    // ── What the runtime wants ───────────────────────────────────────────────

    /// <summary>
    /// After a frame, on the loop thread: the field that takes typing, or null.
    /// Enables the input method for a new field, sends what changed of the
    /// text around the caret and the caret's place, and disables it when no
    /// field takes typing.
    /// </summary>
    public void Apply(TextInput? want)
    {
        _want = want;
        if (!EnsureInput() || !_entered) return;
        bool sent = false;
        if (want is null)
        {
            if (_enabled)
            {
                _input.Disable();
                (_enabled, _field, _sent) = (false, null, null);
                _text.Reset(_emit);
                sent = true;
            }
        }
        else
        {
            bool fresh = !_enabled || _field != want.Id;
            if (fresh)
            {
                // A field of its own: enable starts the input method over.
                _input.Enable();
                _input.SetContentType(want.Multiline ? ZwpTextInputV3.ContentHint.Multiline : ZwpTextInputV3.ContentHint.None,
                    ZwpTextInputV3.ContentPurpose.Normal);
                (_enabled, _field, _sent, _imeChanged) = (true, want.Id, null, false);
                _text.Reset(_emit);
            }
            // The text is the field's own buffer, edited in place: what was sent is compared, not the field.
            var s = ImeText.Excerpt(want);
            if (fresh || _sent != s)
            {
                _input.SetSurroundingText(s.Text, s.Cursor, s.Anchor);
                if (!fresh) _input.SetTextChangeCause(_imeChanged ? ZwpTextInputV3.ChangeCause.InputMethod : ZwpTextInputV3.ChangeCause.Other);
                _text.Sent(s);
                (_sent, _imeChanged) = (s, false);
                sent = true;
            }
            if (fresh || want.Caret != _sentCaret)
            {
                var c = want.Caret;
                _input.SetCursorRectangle((int)MathF.Floor(c.Left), (int)MathF.Floor(c.Top),
                    Math.Max(1, (int)MathF.Ceiling(c.Width)), Math.Max(1, (int)MathF.Ceiling(c.Height)));
                _sentCaret = c;
                sent = true;
            }
        }
        if (!sent) return;
        _input.Commit();
        _commits++;
        _flush();
    }

    /// <summary>What the last frame asked for, again: after a dispatch, outside it, for an enter that came meanwhile.</summary>
    public void Reapply()
    {
        if (!_manager.IsNull && (_entered || _input.IsNull)) Apply(_want);
    }

    // The text input on the seat input bound, made when both it and the manager are there.
    private bool EnsureInput()
    {
        var seat = _seat();
        if (_manager.IsNull || seat.IsNull) { if (!_input.IsNull) DropInput(); return false; }
        if (!_input.IsNull && _inputSeat == seat) return true;
        DropInput();
        if (!_self.IsAllocated) _self = GCHandle.Alloc(this);
        _input = _manager.GetTextInput(seat);
        _input.AddListener(Listener, (void*)GCHandle.ToIntPtr(_self));
        _inputSeat = seat;
        return true;
    }

    // ── Listeners ────────────────────────────────────────────────────────────
    // They queue what happened and record state; requests wait for Apply,
    // outside dispatch, except the disable a leave asks for.

    private static readonly ZwpTextInputV3.Listener* Listener = ZwpTextInputV3.Listener.Create(new()
    {
        Enter = &OnEnter, Leave = &OnLeave, PreeditString = &OnPreeditString, CommitString = &OnCommitString,
        DeleteSurroundingText = &OnDeleteSurroundingText, Done = &OnDone,
    });

    private static WaylandTextInput Self(void* data) => (WaylandTextInput)GCHandle.FromIntPtr((nint)data).Target!;

    [UnmanagedCallersOnly]
    private static void OnEnter(void* data, ZwpTextInputV3 input, WlSurface surface)
    {
        var s = Self(data);
        if (surface != s._surface()) return;
        // Enabled again by the next Apply, for whichever field takes typing then.
        (s._entered, s._enabled, s._field, s._sent) = (true, false, null, null);
    }

    [UnmanagedCallersOnly]
    private static void OnLeave(void* data, ZwpTextInputV3 input, WlSurface surface)
    {
        var s = Self(data);
        if (!s._entered) return;
        if (s._enabled)
        {
            input.Disable();
            input.Commit();
            s._commits++;
        }
        (s._entered, s._enabled, s._field, s._sent) = (false, false, null, null);
        s._text.Reset(s._emit);
    }

    [UnmanagedCallersOnly]
    private static void OnPreeditString(void* data, ZwpTextInputV3 input, byte* text, int cursorBegin, int cursorEnd) =>
        Self(data)._text.Preedit(WlUtf8.Read(text), cursorBegin, cursorEnd);

    [UnmanagedCallersOnly]
    private static void OnCommitString(void* data, ZwpTextInputV3 input, byte* text) =>
        Self(data)._text.Commit(WlUtf8.Read(text));

    [UnmanagedCallersOnly]
    private static void OnDeleteSurroundingText(void* data, ZwpTextInputV3 input, uint before, uint after) =>
        Self(data)._text.DeleteSurrounding(before, after);

    [UnmanagedCallersOnly]
    private static void OnDone(void* data, ZwpTextInputV3 input, uint serial)
    {
        var s = Self(data);
        if (!s._enabled) { s._text.Reset(s._emit); return; }
        s._text.Done(s._emit);
        s._imeChanged = true;   // the surrounding text sent next is the input method's doing
    }
}
