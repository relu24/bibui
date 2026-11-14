using System.Text;
using Bibui.Core;
using Bibui.Core.Runtime.Platform;

namespace Bibui.Platform.iOS;

/// <summary>
/// The keyboard as the runtime understands it, from what UIKit says two ways:
/// a hardware key's press (<c>pressesBegan</c>, by its USB HID usage) and the
/// text the view is given as the first responder (<c>insertText</c>,
/// <c>deleteBackward</c>), which is all an on-screen keyboard says. No UIKit in
/// it: <c>BibuiView</c> hands it numbers and strings, and it is tested on any OS.
///
/// <list type="bullet">
/// <item>A press reports its <see cref="Key"/> with the modifiers held, as a
/// desktop host does: shortcuts (Ctrl+Z, Cmd+C) and keys that type nothing
/// (arrows, Escape) work from it. A key that types is left to UIKit
/// (<see cref="Pressed"/> answers true), which composes it, with dead keys and
/// the system's input method, and says it with <c>insertText</c>.</item>
/// <item>Text is typed characters; a line break is Enter and a tab is Tab,
/// pressed and let go, as a field takes them. <c>deleteBackward</c> is
/// Backspace. A hardware Backspace, Enter or Tab is said both ways when no
/// modifier is held, so its press is left to the text; with one held (Shift+Tab)
/// the press says it and the text that follows is dropped.</item>
/// <item>A key UIKit does not repeat (an arrow, Delete) repeats here while it
/// is held, from <see cref="Tick"/>, at the desktop's rate.</item>
/// <item>While no field takes text (<see cref="TakesText"/> false) nothing is
/// the text responder, so no on-screen keyboard shows: then every press says
/// its key, and its characters are the text it types.</item>
/// </list>
/// </summary>
public sealed class KeyboardBridge
{
    /// <summary>A held key's first repeat, and the time between the next ones, in seconds.</summary>
    public const double RepeatDelay = 0.5, RepeatInterval = 1.0 / 30.0;

    private readonly Action<WindowEvent> _emit;
    private readonly Dictionary<int, Key> _down = [];   // HID usage → the key its press reported
    private Key? _swallow;                              // the text a press already said
    private int _repeatUsage = -1;
    private Key _repeatKey;
    private KeyModifiers _repeatMods;
    private double _repeatAt;

    /// <param name="emit">Where the events go: the window's queue.</param>
    public KeyboardBridge(Action<WindowEvent> emit) => _emit = emit;

    /// <summary>
    /// Whether a field takes text, so the view that takes UIKit's text is the
    /// first responder: a key that types is then left to <c>insertText</c>.
    /// </summary>
    public bool TakesText { get; set; }

    /// <summary>Whether a held key repeats: the window should keep ticking.</summary>
    public bool NeedsTicks => _repeatUsage >= 0;

    /// <summary>
    /// A hardware key went down: <paramref name="usage"/> is its
    /// UIKeyboardHIDUsage, <paramref name="modifierFlags"/> UIKeyModifierFlags,
    /// <paramref name="characters"/> UIKey.characters (what it types on the
    /// layout in use). Answers whether UIKit should have it too, to type its text.
    /// </summary>
    public bool Pressed(int usage, long modifierFlags, string? characters, double time)
    {
        var key = HidKeys.ToKey(usage);
        var mods = HidKeys.ToModifiers(modifierFlags);
        bool shortcut = (mods & (KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Super)) != 0;
        bool typed = key is Key.Backspace or Key.Enter or Key.KeypadEnter or Key.Tab;
        if (TakesText && typed && mods == KeyModifiers.None) return true;   // its text says it

        _down[usage] = key;
        _emit(WindowEvent.KeyPress(key, mods));
        if (HidKeys.Repeats(key))
            (_repeatUsage, _repeatKey, _repeatMods, _repeatAt) = (usage, key, mods, time + RepeatDelay);
        if (!TakesText)
        {
            // Nothing takes UIKit's text: the press types what it says, unless it is a shortcut.
            if (!shortcut && HidKeys.Types(key) && !string.IsNullOrEmpty(characters))
                foreach (var rune in characters.EnumerateRunes())
                    if (!Rune.IsControl(rune)) _emit(WindowEvent.Text(rune));
            return false;
        }
        if (typed) _swallow = key == Key.KeypadEnter ? Key.Enter : key;
        // A printable key with no shortcut modifier types: UIKit composes and inserts it.
        return !shortcut && HidKeys.Types(key);
    }

    /// <summary>A hardware key came up.</summary>
    public void Released(int usage, long modifierFlags)
    {
        if (usage == _repeatUsage) _repeatUsage = -1;
        if (!_down.Remove(usage, out var key)) return;
        _emit(WindowEvent.KeyRelease(key, HidKeys.ToModifiers(modifierFlags)));
        if (_swallow == key) _swallow = null;
    }

    /// <summary>The keys were taken away (the app went to the background, the view lost the keyboard): all are let go.</summary>
    public void ReleaseAll()
    {
        foreach (var key in _down.Values) _emit(WindowEvent.KeyRelease(key));
        _down.Clear();
        (_swallow, _repeatUsage) = (null, -1);
    }

    /// <summary>The view was given text to insert: typed, an on-screen key, a word an input method committed.</summary>
    public void InsertText(string text)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            Key? key = rune.Value switch { '\n' or '\r' => Key.Enter, '\t' => Key.Tab, _ => null };
            if (key is { } k)
            {
                if (_swallow == k) { _swallow = null; continue; }
                _emit(WindowEvent.KeyPress(k));
                _emit(WindowEvent.KeyRelease(k));
            }
            else _emit(WindowEvent.Text(rune));
        }
    }

    /// <summary>The view was asked to delete the character before the caret.</summary>
    public void DeleteBackward()
    {
        if (_swallow == Key.Backspace) { _swallow = null; return; }
        _emit(WindowEvent.KeyPress(Key.Backspace));
        _emit(WindowEvent.KeyRelease(Key.Backspace));
    }

    /// <summary>A display refresh at <paramref name="time"/>: a held key that UIKit does not repeat repeats.</summary>
    public void Tick(double time)
    {
        if (_repeatUsage < 0) return;
        while (time >= _repeatAt)
        {
            _emit(WindowEvent.KeyRepeat(_repeatKey, _repeatMods));
            _repeatAt += RepeatInterval;
        }
    }
}

/// <summary>USB HID keyboard usages (UIKeyboardHIDUsage) and UIKeyModifierFlags, as bibui's keys and modifiers.</summary>
public static class HidKeys
{
    // UIKeyModifierFlags.
    public const long AlphaShift = 1 << 16, Shift = 1 << 17, Control = 1 << 18, Alternate = 1 << 19, Command = 1 << 20;

    /// <summary>The modifiers UIKit says are held. Command is Super, which the runtime reads as Ctrl too.</summary>
    public static KeyModifiers ToModifiers(long flags)
    {
        var m = KeyModifiers.None;
        if ((flags & Shift) != 0) m |= KeyModifiers.Shift;
        if ((flags & Control) != 0) m |= KeyModifiers.Ctrl;
        if ((flags & Alternate) != 0) m |= KeyModifiers.Alt;
        if ((flags & Command) != 0) m |= KeyModifiers.Super;
        return m;
    }

    /// <summary>The key at a HID usage, named for its place on a US layout, as GLFW names it; Unknown for one bibui has no name for.</summary>
    public static Key ToKey(int usage) => usage switch
    {
        >= 0x04 and <= 0x1D => Key.A + (usage - 0x04),
        >= 0x1E and <= 0x26 => Key.Number1 + (usage - 0x1E),
        0x27 => Key.Number0,
        0x28 => Key.Enter, 0x29 => Key.Escape, 0x2A => Key.Backspace, 0x2B => Key.Tab, 0x2C => Key.Space,
        0x2D => Key.Minus, 0x2E => Key.Equal, 0x2F => Key.LeftBracket, 0x30 => Key.RightBracket,
        0x31 => Key.BackSlash, 0x32 => Key.World1, 0x33 => Key.Semicolon, 0x34 => Key.Apostrophe,
        0x35 => Key.GraveAccent, 0x36 => Key.Comma, 0x37 => Key.Period, 0x38 => Key.Slash,
        0x39 => Key.CapsLock,
        >= 0x3A and <= 0x45 => Key.F1 + (usage - 0x3A),
        0x46 => Key.PrintScreen, 0x47 => Key.ScrollLock, 0x48 => Key.Pause,
        0x49 => Key.Insert, 0x4A => Key.Home, 0x4B => Key.PageUp, 0x4C => Key.Delete, 0x4D => Key.End,
        0x4E => Key.PageDown, 0x4F => Key.Right, 0x50 => Key.Left, 0x51 => Key.Down, 0x52 => Key.Up,
        0x53 => Key.NumLock, 0x54 => Key.KeypadDivide, 0x55 => Key.KeypadMultiply, 0x56 => Key.KeypadSubtract,
        0x57 => Key.KeypadAdd, 0x58 => Key.KeypadEnter,
        >= 0x59 and <= 0x61 => Key.Keypad1 + (usage - 0x59),
        0x62 => Key.Keypad0, 0x63 => Key.KeypadDecimal, 0x64 => Key.World2, 0x65 => Key.Menu, 0x67 => Key.KeypadEqual,
        >= 0x68 and <= 0x73 => Key.F13 + (usage - 0x68),
        0xE0 => Key.ControlLeft, 0xE1 => Key.ShiftLeft, 0xE2 => Key.AltLeft, 0xE3 => Key.SuperLeft,
        0xE4 => Key.ControlRight, 0xE5 => Key.ShiftRight, 0xE6 => Key.AltRight, 0xE7 => Key.SuperRight,
        _ => Key.Unknown,
    };

    /// <summary>Whether the key types a character UIKit inserts (a letter, a digit, a sign, Space, the keypad's).</summary>
    public static bool Types(Key key) => key is >= Key.Space and <= Key.World2
        or >= Key.Keypad0 and <= Key.KeypadAdd or Key.KeypadEqual;

    /// <summary>Whether the platform repeats the key while it is held: the ones that move or delete, which UIKit does not repeat.</summary>
    public static bool Repeats(Key key) => key is Key.Left or Key.Right or Key.Up or Key.Down
        or Key.PageUp or Key.PageDown or Key.Home or Key.End or Key.Delete;
}
