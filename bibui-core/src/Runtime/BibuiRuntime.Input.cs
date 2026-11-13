using Bibui.Core.Runtime.Platform;
using Bibui.Core.TextEdit;

namespace Bibui.Core.Runtime;

/// <summary>
/// What input means. A platform says what happened (<see cref="WindowEvent"/>s),
/// the loop hands that to <see cref="BeginBuild"/>, and it becomes what the
/// boxes act on (<see cref="BibUiEvent"/>s), queued for the frame. Whatever speaks for a
/// keyboard and mouse — the window, a test port, a test — hands over the same
/// kind of list, so they all take one path.
/// </summary>
public sealed partial class BibuiRuntime
{
    /// <summary>
    /// How this reaches the system clipboard. By default, the clipboard of the
    /// window the runtime runs in (<see cref="WindowClipboard"/>, set by the
    /// platform when it opens), and none (null, nothing written) for a runtime
    /// with no window. A seam because a test asserting on the real clipboard
    /// would clobber whatever the developer had copied, and headless CI may have
    /// none at all.
    /// </summary>
    public Func<string?> ClipboardGet
    {
        get => _clipboardGet ??= () => WindowClipboard.Get?.Invoke();
        set => _clipboardGet = value;
    }

    /// <inheritdoc cref="ClipboardGet"/>
    public Action<string> ClipboardSet
    {
        get => _clipboardSet ??= text => WindowClipboard.Set?.Invoke(text);
        set => _clipboardSet = value;
    }

    // Created once, on first read, so passing ClipboardGet along per key press
    // allocates nothing.
    private Func<string?>? _clipboardGet;
    private Action<string>? _clipboardSet;

    /// <summary>
    /// The clipboard of the window the runtime runs in: set by a platform when it
    /// opens. What the default <see cref="ClipboardGet"/> and
    /// <see cref="ClipboardSet"/> reach; an app that set its own keeps it.
    /// </summary>
    // TODO(K): This should be something we get from a window handle
    public (Func<string?>? Get, Action<string>? Set) WindowClipboard { get; set; }

    /// <summary>
    /// The mime types the clipboard offers now, best first as its owner listed
    /// them: <c>image/png</c> when a screenshot tool or a browser copied a
    /// picture, the text types when text was copied. Empty when the clipboard
    /// is, or when there is none. By default the window's
    /// (<see cref="WindowClipboardData"/>); a seam, as <see cref="ClipboardGet"/> is.
    /// A paste of something other than text is the app's: on Ctrl+V it asks
    /// for the types, and reads the one it takes with <see cref="ClipboardRead"/>.
    /// </summary>
    public Func<IReadOnlyList<string>> ClipboardTypes
    {
        get => _clipboardTypes ??= () => WindowClipboardData.Types?.Invoke() ?? [];
        set => _clipboardTypes = value;
    }

    /// <summary>
    /// The clipboard's content as <paramref name="mimeType"/>, as bytes (the
    /// file a PNG would be, for <c>image/png</c>), or null when it does not offer
    /// that type, the owner did not answer in time, or there is no clipboard.
    /// It reads from another application, so it blocks for as long as the
    /// window allows (half a second on Wayland). By default the window's.
    /// </summary>
    public Func<string, byte[]?> ClipboardRead
    {
        get => _clipboardRead ??= mimeType => WindowClipboardData.Read?.Invoke(mimeType);
        set => _clipboardRead = value;
    }

    private Func<IReadOnlyList<string>>? _clipboardTypes;
    private Func<string, byte[]?>? _clipboardRead;

    /// <summary>
    /// The clipboard of the window the runtime runs in, by mime type: what the
    /// default <see cref="ClipboardTypes"/> and <see cref="ClipboardRead"/>
    /// reach. Set by a platform that can read more than text when it opens
    /// (Wayland's <c>window.GetClipboardTypes</c>, <c>window.GetClipboardData</c>);
    /// unset, the clipboard offers no types.
    /// </summary>
    public (Func<IReadOnlyList<string>>? Types, Func<string, byte[]?>? Read) WindowClipboardData { get; set; }

    /// <summary>
    /// Where a drag carrying files from another application is over the window,
    /// in logical pixels, or null when none is. Set as the drag enters and
    /// moves, cleared when it leaves or drops. For a whole-window look, a
    /// shade over everything; a box claiming <see cref="InteractionKinds.Drop"/>
    /// is told it is the target by <see cref="Interaction.FileDragOver"/>.
    /// </summary>
    public System.Numerics.Vector2? FileDragPosition => _fileDrag;

    private System.Numerics.Vector2? _fileDrag;

    // The box that has the file drag's point this frame: the first claiming
    // the drop to ask about it. Cleared as a frame begins.
    private string? _fileDragOwner;

    /// <summary>
    /// The pointer's shape this frame's build asks for: <see cref="CursorShape.Default"/>
    /// as each build begins, set by a component under the pointer or held by it
    /// (a <see cref="SplitterExtensions.Splitter"/> asks for a resize shape). The
    /// window shows it: a <c>BibuiApp</c> passes it on after each frame when it
    /// changes, and a loop of its own calls <c>window.SetCursor(runtime.Cursor)</c>.
    /// </summary>
    public CursorShape Cursor { get; set; }

    /// <summary>
    /// Queues events already translated, in order, for the frame built next: for
    /// a test or a tool that says exactly what happened (a press with a click
    /// count of 2, a press addressed to one box). What a keyboard and mouse did
    /// goes to <see cref="BeginBuild"/> instead.
    /// </summary>
    public void ProcessEvents(IReadOnlyList<BibUiEvent> events)
    {
        foreach (var ev in events)
        {
            NotePointer(ev);
            NoteFileDrag(ev);

            // Nothing is taken: every event stays in the queue for the boxes
            // that ask. A pointer event asks for a frame, because hot state
            // follows the pointer.
            PushEvent().CopyFrom(ev);
            if (ev.Kind is BibUiEventKind.MouseDown or BibUiEventKind.MouseUp or BibUiEventKind.MouseMove
                or BibUiEventKind.FileDragOver or BibUiEventKind.FileDragLeave or BibUiEventKind.FilesDropped)
                RequestFrame();
        }
    }

    /// <summary>One event, for a caller that has exactly one.</summary>
    public void ProcessEvent(BibUiEvent ev) => ProcessEvents(new[] { ev });

    // ── WindowEvents to BibUiEvents ──────────────────────────────────────────
    // Loop thread. How many presses in a row the last one was: kept here, not
    // per frame, because a double-click's presses land in different frames.

    private long _lastClickMs;
    private float _lastClickX, _lastClickY;
    private int _clickStreak;
    private const long MultiClickWindowMs = 500;
    private const float MultiClickRadius = 5f;

    /// <summary>
    /// Turns what a keyboard and mouse did into what the frame's boxes act on,
    /// queues it for the frame <see cref="BeginBuild"/> opens, and empties
    /// <paramref name="events"/>.
    ///   Mouse press → MouseDown, with a click count (double, triple click)
    ///   Mouse moves → one MouseMove, where the pointer ended up
    ///   Wheel → Scroll, in logical px; Shift+wheel horizontal
    ///   Key → a text-edit intent (<see cref="BibUiEvent.FromKey"/>), reading the clipboard on paste
    ///   File drag → one FileDragOver, where it ended; a leave or a drop as it came
    ///   Compose → <see cref="Composition"/>, held until the next; DeleteSurrounding → an event the focused field applies
    /// A pointer event says what it came from (<see cref="PointerKind"/>); a finger lifted leaves nothing hot.
    /// Modifiers are what each event says was held; Super reads as Ctrl as well,
    /// so Cmd on macOS is Ctrl elsewhere.
    /// </summary>
    private void ApplyInput(List<WindowEvent> events)
    {
        if (_lifted) { _mouseX = _mouseY = float.NaN; _lifted = false; }
        // This frame's move, held so later moves update it in place: it keeps its
        // place in the sequence and ends up carrying where the pointer finished.
        BibUiEvent? move = null, fileDrag = null;
        foreach (var e in events)
        {
            var held = (e.Modifiers & KeyModifiers.Super) != 0 ? e.Modifiers | KeyModifiers.Ctrl : e.Modifiers;
            switch (e.Kind)
            {
                case WindowEventKind.MouseDown:
                case WindowEventKind.MouseUp:
                {
                    var ev = PushEvent();
                    ev.Kind = e.Kind == WindowEventKind.MouseDown ? BibUiEventKind.MouseDown : BibUiEventKind.MouseUp;
                    (ev.Button, ev.X, ev.Y, ev.Modifiers, ev.Pointer) = (e.Button, e.X, e.Y, held, e.Pointer);
                    // A finger lifted is not over anything any more: from the next frame nothing is hot.
                    if (e.Kind == WindowEventKind.MouseUp && e.Pointer == PointerKind.Touch) _lifted = true;
                    if (e.Kind == WindowEventKind.MouseDown && e.Button == MouseButton.Left) ev.ClickCount = CountClick(e.X, e.Y);
                    Noted(ev);
                    break;
                }
                case WindowEventKind.MouseMove:
                    if (move is null)
                    {
                        move = PushEvent();
                        move.Kind = BibUiEventKind.MouseMove;
                    }
                    (move.X, move.Y, move.Modifiers, move.Pointer) = (e.X, e.Y, held, e.Pointer);
                    Noted(move);
                    break;

                case WindowEventKind.Scroll:
                {
                    // A notch is 32px. Wheel up is content up: a negative offset.
                    // Without a horizontal wheel, Shift+wheel scrolls across.
                    float dx = e.ScrollX * 32f, dy = -e.ScrollY * 32f;
                    if ((held & KeyModifiers.Shift) != 0 && dx == 0f) (dx, dy) = (dy, 0f);
                    var ev = PushEvent();
                    ev.Kind = BibUiEventKind.Scroll;
                    (ev.X, ev.Y, ev.ScrollX, ev.ScrollY, ev.Modifiers, ev.Pointer) = (e.X, e.Y, dx, dy, held, e.Pointer);
                    Noted(ev);
                    break;
                }
                case WindowEventKind.KeyChar:
                    if (!System.Text.Rune.IsControl(e.CodePoint))
                    {
                        // Char is the character only where one char holds it; CodePoint always is.
                        var ev = PushEvent();
                        ev.Kind = BibUiEventKind.Text;
                        ev.Char = e.CodePoint.IsBmp ? (char)e.CodePoint.Value : null;
                        ev.CodePoint = (uint)e.CodePoint.Value;
                    }
                    break;

                case WindowEventKind.KeyDown:
                {
                    var ev = PushEvent();
                    BibUiEvent.FillFromKey(ev, e.Key, (held & KeyModifiers.Ctrl) != 0, (held & KeyModifiers.Shift) != 0, ClipboardGet);
                    // FromKey decided on Ctrl and Shift; the event reports all that
                    // was held, Alt and Super included.
                    ev.Modifiers = held;
                    // With Alt, Page Up and Down are the app's, as with Ctrl: a plain Press.
                    if ((held & KeyModifiers.Alt) != 0 && (ev.Flags & TextActionFlags.PageScan) != 0)
                        (ev.Kind, ev.DeltaY, ev.Flags) = (BibUiEventKind.Press, 0, default);
                    ev.Repeat = e.Repeat;
                    break;
                }
                case WindowEventKind.KeyUp:
                {
                    var ev = PushEvent();
                    (ev.Kind, ev.Key) = (BibUiEventKind.Release, e.Key);
                    break;
                }

                case WindowEventKind.Compose:
                    // State, not an event: the focused field shows it every frame until it changes.
                    Composition = e.Composition;
                    RequestFrame();
                    break;
                case WindowEventKind.DeleteSurrounding:
                {
                    var ev = PushEvent();
                    (ev.Kind, ev.Delta, ev.DeltaY) = (BibUiEventKind.DeleteSurrounding, e.DeleteBefore, e.DeleteAfter);
                    RequestFrame();
                    break;
                }

                case WindowEventKind.FileDragOver:
                    // As a move: one a frame, carrying where the drag got to.
                    if (fileDrag is null)
                    {
                        fileDrag = PushEvent();
                        fileDrag.Kind = BibUiEventKind.FileDragOver;
                    }
                    (fileDrag.X, fileDrag.Y) = (e.X, e.Y);
                    NoteFileDrag(fileDrag);
                    RequestFrame();
                    break;
                case WindowEventKind.FileDragLeave:
                case WindowEventKind.FilesDropped:
                {
                    var ev = PushEvent();
                    ev.Kind = e.Kind == WindowEventKind.FileDragLeave ? BibUiEventKind.FileDragLeave : BibUiEventKind.FilesDropped;
                    (ev.X, ev.Y, ev.Paths) = (e.X, e.Y, e.Paths);
                    // A drag that comes back after this is another drag, with a move of its own.
                    fileDrag = null;
                    NoteFileDrag(ev);
                    RequestFrame();
                    break;
                }
            }
        }
        events.Clear();
    }

    // A touch ended last frame: the pointer is forgotten as the next one starts.
    private bool _lifted;

    /// <summary>
    /// What the last pointer event came from: a mouse, a finger or a pen. For a
    /// component that gives a finger a larger target, or shows on a touch what a
    /// mouse would hover to see. <see cref="PointerKind.Mouse"/> until a pointer moves.
    /// </summary>
    public PointerKind PointerKind { get; private set; }

    // Whether a drag carrying files is over the window, and where.
    private void NoteFileDrag(BibUiEvent ev)
    {
        if (ev.Kind == BibUiEventKind.FileDragOver) _fileDrag = new(ev.X, ev.Y);
        else if (ev.Kind is BibUiEventKind.FileDragLeave or BibUiEventKind.FilesDropped) _fileDrag = null;
    }

    // The pointer's position, and a frame for pointer input: hot state follows it.
    private void Noted(BibUiEvent ev)
    {
        NotePointer(ev);
        RequestFrame();
    }

    // How many presses in a row this one is: 1, 2 or 3. A press restarts the
    // count unless it lands close to the last one, soon after it.
    private int CountClick(float x, float y)
    {
        long nowMs = Environment.TickCount64;
        bool inWindow = nowMs - _lastClickMs <= MultiClickWindowMs
                     && MathF.Abs(x - _lastClickX) <= MultiClickRadius
                     && MathF.Abs(y - _lastClickY) <= MultiClickRadius;
        _clickStreak = inWindow ? Math.Min(_clickStreak + 1, 3) : 1;
        (_lastClickMs, _lastClickX, _lastClickY) = (nowMs, x, y);
        return _clickStreak;
    }
}
