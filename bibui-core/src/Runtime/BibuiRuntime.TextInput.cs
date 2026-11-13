using System.Numerics;
using Bibui.Core.Runtime.Platform;

namespace Bibui.Core.Runtime;

/// <summary>
/// The field that wants typed text after a frame (<see cref="BibuiRuntime.TextInput"/>):
/// what a window needs to show an on-screen keyboard, place an input method's
/// candidates beside the caret, and offer corrections from the words around it.
/// </summary>
/// <param name="Id">The field's box. A new id is another field: the input method starts over.</param>
/// <param name="Caret">Where the caret is, in logical px in the window: where it is going, not where it glides through.</param>
/// <param name="Multiline">Whether Enter breaks the line, rather than ends the edit.</param>
/// <param name="Text">The field's text: read it on the loop thread, between frames.</param>
/// <param name="Cursor">The caret in <paramref name="Text"/>, in UTF-16 units.</param>
/// <param name="Mark">The other end of the selection; <paramref name="Cursor"/> when nothing is selected.</param>
public sealed record TextInput(string Id, RectF Caret, bool Multiline, BibuiStr Text, int Cursor, int Mark);

public sealed partial class BibuiRuntime
{
    /// <summary>
    /// The field that has focus and edits text, as the last frame left it, or
    /// null when none has: a window shows an on-screen keyboard while this is
    /// set, and hides it when it goes back to null. The same instance from
    /// frame to frame while nothing in it changed, so a window compares it by
    /// reference. Set by <c>TextField</c> and <c>MultilineTextField</c> when
    /// they edit; a text editor of an app's own asks with <see cref="RequestTextInput"/>.
    /// </summary>
    public TextInput? TextInput { get; private set; }

    /// <summary>
    /// What an input method is composing for the focused field, or null: it is
    /// shown at the caret, marked, until the input method commits it as typed
    /// text or takes it back (<see cref="WindowEventKind.Compose"/>). Dropped
    /// when the focus moves.
    /// </summary>
    public Composition? Composition { get; private set; }

    /// <summary><see cref="WindowFrame.SafeArea"/> of the frame's window: the edges the system draws over.</summary>
    public EdgeInsets SafeArea => Window.SafeArea;

    /// <summary><see cref="WindowFrame.KeyboardHeight"/> of the frame's window: how much an on-screen keyboard covers.</summary>
    public float KeyboardHeight => Window.KeyboardHeight;

    /// <summary><see cref="WindowFrame.Insets"/> of the frame's window: the safe area, and the keyboard while it shows.</summary>
    public EdgeInsets Insets => Window.Insets;

    // This build's ask: the field, the box its caret is drawn in, and how far
    // that box is from where the caret is going (it glides).
    private string? _inputId;
    private Box? _inputCaret;
    private Vector2 _inputLag;
    private BibuiStr? _inputText;
    private int _inputCursor, _inputMark;
    private bool _inputMultiline;

    /// <summary>
    /// Asks for typed text for the field named <paramref name="id"/>, its caret
    /// drawn as <paramref name="caret"/>, this frame: <see cref="TextInput"/>
    /// tells the window after the frame is laid out. Asked by a field that has
    /// focus; one that has not is not asked for. For a text editor an app draws
    /// itself; the text fields ask on their own.
    /// </summary>
    public void RequestTextInput(string id, Box caret, BibuiStr text, int cursor, int mark, bool multiline)
        => RequestTextInput(id, caret, Vector2.Zero, text, cursor, mark, multiline);

    internal void RequestTextInput(string id, Box caret, Vector2 lag, BibuiStr text, int cursor, int mark, bool multiline)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(caret);
        ArgumentNullException.ThrowIfNull(text);
        (_inputId, _inputCaret, _inputLag, _inputText) = (id, caret, lag, text);
        (_inputCursor, _inputMark, _inputMultiline) = (cursor, mark, multiline);
    }

    // After layout: the ask as the window reads it, a new one only when something in it changed.
    private void SettleTextInput()
    {
        TextInput? next = null;
        if (_inputId is { } id && id == _focused && _inputCaret is { } caret && _inputText is { } text)
        {
            var at = caret.Rect + _inputLag;
            var rect = new RectF(at.X, at.Y, at.X + caret.Extent.X, at.Y + caret.Extent.Y);
            next = TextInput is { } last && last.Id == id && last.Caret == rect && last.Multiline == _inputMultiline
                && ReferenceEquals(last.Text, text) && last.Cursor == _inputCursor && last.Mark == _inputMark
                ? last
                : new TextInput(id, rect, _inputMultiline, text, _inputCursor, _inputMark);
        }
        // A composition belongs to the field it was begun in.
        if (next?.Id != TextInput?.Id) Composition = null;
        TextInput = next;
        (_inputId, _inputCaret, _inputText) = (null, null, null);
    }
}
