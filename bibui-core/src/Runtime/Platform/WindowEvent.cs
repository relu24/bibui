using System.Text;


namespace Bibui.Core.Runtime.Platform;

/// <summary>What a <see cref="WindowEvent"/> reports.</summary>
public enum WindowEventKind
{
    MouseDown,
    MouseUp,
    MouseMove,
    Scroll,
    KeyDown,
    KeyUp,
    KeyChar,

    /// <summary>Focus left the window. Whatever was held is not held any more.</summary>
    FocusLost,

    /// <summary>
    /// A drag carrying files is over the window, at X/Y: sent as it enters and
    /// as it moves. Until <see cref="FileDragLeave"/> or <see cref="FilesDropped"/>,
    /// the drag is there.
    /// </summary>
    FileDragOver,

    /// <summary>The drag carrying files left the window, or was called off, without dropping.</summary>
    FileDragLeave,

    /// <summary>Files were dropped on the window at X/Y; <see cref="WindowEvent.Paths"/> holds them. The drag is over.</summary>
    FilesDropped,

    /// <summary>
    /// An input method's text being composed, not yet typed
    /// (<see cref="WindowEvent.Composition"/>): a word being spelled in kana, an
    /// accent waiting for its letter, dictation not yet settled. It replaces
    /// the composition before; one with no text ends it. What the input method
    /// commits arrives as <see cref="KeyChar"/>s, after a compose with no text.
    /// </summary>
    Compose,

    /// <summary>
    /// An input method takes back text beside the caret before it commits a
    /// correction: <see cref="WindowEvent.DeleteBefore"/> UTF-16 units before
    /// the caret (before the selection, when there is one) and
    /// <see cref="WindowEvent.DeleteAfter"/> after it.
    /// </summary>
    DeleteSurrounding,
}

/// <summary>
/// One thing the OS told us, and only that. Produced by a platform's event
/// pump (or anything else that speaks for a keyboard and mouse, as a test
/// server does); <see cref="BibuiRuntime.BeginBuild"/> decides what it means.
///
/// It says what happened, and the modifiers held as it happened, stamped by the
/// platform from the OS's own state at that moment (<see cref="Modifiers"/>), so
/// nothing downstream keeps a fold of the key stream that a key released in
/// another window could leave stuck. No button mask: the runtime keeps that.
/// </summary>
public readonly struct WindowEvent
{
    public WindowEventKind Kind { get; private init; }

    /// <summary>Cursor position when the event happened, in logical pixels.</summary>
    public float X { get; private init; }
    public float Y { get; private init; }

    public MouseButton Button { get; private init; }
    public float ScrollX { get; private init; }
    public float ScrollY { get; private init; }

    public Key Key { get; private init; }
    /// <summary>
    /// What a <see cref="WindowEventKind.KeyChar"/> typed: one whole character,
    /// never half of a UTF-16 surrogate pair. A <see cref="Rune"/> cannot hold an
    /// invalid scalar, so a platform cannot hand the runtime one.
    /// </summary>
    public Rune CodePoint { get; private init; }

    /// <summary>The modifiers held when it happened, as the OS reported them then.</summary>
    public KeyModifiers Modifiers { get; private init; }

    /// <summary>
    /// A <see cref="WindowEventKind.KeyDown"/> the platform sent again because the
    /// key is held (<see cref="KeyRepeat"/>), at the rate the OS repeats keys:
    /// the key down a held Backspace or arrow is made of after the first. A held
    /// printable key also types its text again, as a <see cref="WindowEventKind.KeyChar"/>.
    /// </summary>
    public bool Repeat { get; private init; }

    /// <summary>
    /// What a <see cref="WindowEventKind.FilesDropped"/> carried: local paths,
    /// absolute, in the order the source listed them. Null for every other kind.
    /// </summary>
    public IReadOnlyList<string>? Paths { get; private init; }

    /// <summary>What a mouse or wheel event came from: a mouse, a finger, a pen.</summary>
    public PointerKind Pointer { get; private init; }

    /// <summary>What a <see cref="WindowEventKind.Compose"/> is composing, or null when it ends the composition.</summary>
    public Composition? Composition { get; private init; }

    /// <summary>For a <see cref="WindowEventKind.DeleteSurrounding"/>: UTF-16 units to take before the caret, and after it.</summary>
    public int DeleteBefore { get; private init; }

    /// <inheritdoc cref="DeleteBefore"/>
    public int DeleteAfter { get; private init; }

    public static WindowEvent Mouse(WindowEventKind kind, float x, float y, MouseButton button, KeyModifiers modifiers = KeyModifiers.None,
        PointerKind pointer = PointerKind.Mouse)
        => new() { Kind = kind, X = x, Y = y, Button = button, Modifiers = modifiers, Pointer = pointer };

    public static WindowEvent Wheel(float x, float y, float scrollX, float scrollY, KeyModifiers modifiers = KeyModifiers.None,
        PointerKind pointer = PointerKind.Mouse)
        => new() { Kind = WindowEventKind.Scroll, X = x, Y = y, ScrollX = scrollX, ScrollY = scrollY, Modifiers = modifiers, Pointer = pointer };

    /// <summary>
    /// An input method composing <paramref name="text"/>, its caret (or the
    /// part it is converting) from <paramref name="cursorStart"/> to
    /// <paramref name="cursorEnd"/> in it, in UTF-16 units. Empty text ends the composition.
    /// </summary>
    public static WindowEvent Compose(string text, int cursorStart, int cursorEnd)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new()
        {
            Kind = WindowEventKind.Compose,
            Composition = text.Length == 0 ? null : new Composition(text,
                Math.Clamp(cursorStart, 0, text.Length), Math.Clamp(cursorEnd, Math.Clamp(cursorStart, 0, text.Length), text.Length)),
        };
    }

    /// <summary>An input method taking back <paramref name="before"/> UTF-16 units before the caret and <paramref name="after"/> after it.</summary>
    public static WindowEvent DeleteSurrounding(int before, int after)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(before);
        ArgumentOutOfRangeException.ThrowIfNegative(after);
        return new() { Kind = WindowEventKind.DeleteSurrounding, DeleteBefore = before, DeleteAfter = after };
    }

    public static WindowEvent KeyPress(Key key, KeyModifiers modifiers = KeyModifiers.None) => new() { Kind = WindowEventKind.KeyDown, Key = key, Modifiers = modifiers };
    /// <summary>A key held down, reported again: a <see cref="WindowEventKind.KeyDown"/> with <see cref="Repeat"/> set.</summary>
    public static WindowEvent KeyRepeat(Key key, KeyModifiers modifiers = KeyModifiers.None) => new() { Kind = WindowEventKind.KeyDown, Key = key, Modifiers = modifiers, Repeat = true };
    public static WindowEvent KeyRelease(Key key, KeyModifiers modifiers = KeyModifiers.None) => new() { Kind = WindowEventKind.KeyUp, Key = key, Modifiers = modifiers };
    public static WindowEvent Text(Rune codePoint) => new() { Kind = WindowEventKind.KeyChar, CodePoint = codePoint };
    public static WindowEvent FocusLost() => new() { Kind = WindowEventKind.FocusLost };

    /// <summary>A drag carrying files entered the window, or moved over it, to <paramref name="x"/>, <paramref name="y"/>.</summary>
    public static WindowEvent FileDragOver(float x, float y) => new() { Kind = WindowEventKind.FileDragOver, X = x, Y = y };

    /// <summary>The drag carrying files left without dropping.</summary>
    public static WindowEvent FileDragLeave() => new() { Kind = WindowEventKind.FileDragLeave };

    /// <summary><paramref name="paths"/> were dropped at <paramref name="x"/>, <paramref name="y"/>.</summary>
    public static WindowEvent FilesDropped(float x, float y, IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        return new() { Kind = WindowEventKind.FilesDropped, X = x, Y = y, Paths = paths };
    }
}

/// <summary>
/// Text an input method is composing and has not yet typed: shown in the
/// focused field at its caret, marked as unsettled, and in none of the field's
/// text. <see cref="CursorStart"/> to <see cref="CursorEnd"/> is the input
/// method's caret in it, or the part it is converting, in UTF-16 units.
/// </summary>
public sealed record Composition(string Text, int CursorStart, int CursorEnd);
