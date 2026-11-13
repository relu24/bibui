# TextField

Text you can show, select and edit, drawn from your own buffer (`BibuiStr`) and
edit state (`TextEditState`). There are three kinds of field and one look:

- `SingleLine`: one line, clipped at the box's edge, that scrolls to keep the
  caret in view.
- `Ellipsis`: one line that ends in "…" when it does not fit.
- `Multiline`: text wrapped at the box's width. The wheel scrolls it.
- `InputStyle`: the padded, outlined input look, applied to a box you hold.

A field draws no frame of its own. It fills the parent in scope. For an input,
acquire a box, give it `InputStyle` and a size, begin it as the parent
(`BeginParent`), and build the field inside.

| Input | Error | Disabled |
|---|---|---|
| ![input-filled](images/input-filled.png) | ![input-error](images/input-error.png) | ![input-disabled](images/input-disabled.png) |

| Focused, with a selection | Placeholder | Textarea | Ellipsis |
|---|---|---|---|
| ![input-focused](images/input-focused.png) | ![input-placeholder](images/input-placeholder.png) | ![textarea-multiline](images/textarea-multiline.png) | ![text-ellipsis](images/text-ellipsis.png) |

![text-wrap-default: a multi-line field that takes no events, as a paragraph](images/text-wrap-default.png)

Fixtures: `input-filled`,
`input-no-error`, `input-error`, `input-disabled`, `input-focused`, `input-placeholder`,
`textarea-default`, `textarea-no-error`, `textarea-error`, `textarea-disabled`,
`textarea-multiline`, `text-ellipsis` and `text-ellipsis-fits`. The wrapped
paragraphs are `text-wrap-default`, `text-wrapped-autosize-mid` and
`text-wrapped-autosize-cap`. `input-focused` is focused, with
"example" selected and the caret at its end; `input-placeholder` is an
unfocused, empty field showing its placeholder.

## SingleLine, Ellipsis, Multiline

```cs
public static BibuiWidget TextField(
    this BibuiRuntime runtime, string id, BibuiStr text, TextEditState edit,
    uint events = SingleLineEvents,
    TextColor textColor = TextColor.Primary,
    ReadOnlySpan<char> placeholder = default)

public static BibuiWidget EllipsisTextField(
    this BibuiRuntime runtime, string id, BibuiStr text, TextEditState edit,
    uint events = 0,
    TextColor textColor = TextColor.Primary,
    ReadOnlySpan<char> placeholder = default)

public static BibuiWidget MultilineTextField(
    this BibuiRuntime runtime, string id, BibuiStr text, TextEditState edit,
    uint events = MultiLineEvents,
    TextColor textColor = TextColor.Primary,
    ReadOnlySpan<char> placeholder = default,
    TextWrap wrap = TextWrap.Words,
    SubmitKey submitKey = SubmitKey.None)

public static SemanticSize Rows(BibuiRuntime runtime, int rows);
public static SemanticSize FitRows(BibuiRuntime runtime, string id, BibuiStr text, int minRows, int maxRows,
    TextWrap wrap = TextWrap.Words, ReadOnlySpan<char> placeholder = default);
public static void InputStyle(BibuiRuntime runtime, Box box, bool focused, bool error = false, bool disabled = false);

public const uint SingleLineEvents, SingleLineReadOnlyEvents;
public const uint MultiLineEvents, MultiLineReadOnlyEvents;
```

| Parameter | Meaning |
|---|---|
| `id` | The field's retained view box, inside the parent in scope. |
| `text` | Your buffer. The field edits it in place while it has focus. |
| `edit` | Your caret (`Cursor`) and selection anchor (`Mark`), as char offsets (UTF-16 code units), always on a character's boundary. A press or drag moves them. |
| `events` | Which events the field takes while it has focus, as bits of `BibUiEventKind`. `SingleLineEvents` edits, `SingleLineReadOnlyEvents` selects and copies, and 0 only shows the text, takes no press and never has focus. `MultiLineEvents` also takes `Submit` (Enter) as a new line. |
| `textColor` | The text's colour. A placeholder is always `TextColor.Secondary`. |
| `placeholder` | Shown, quieter, while the buffer is empty. |
| `wrap` | `Multiline` breaks between words, or anywhere. `TextWrap` is in `Bibui.Text`. |
| `submitKey` | `Multiline` only: which Enter submits. `None` (the default): every Enter breaks the line. `Enter`: Enter submits and Shift+Enter breaks the line, as a chat box does. `CtrlEnter`: Ctrl+Enter submits and Enter breaks the line. |

Sizes: `SingleLine` is one line tall and as wide as its parent. `Ellipsis` needs
a parent that is not sized by its children, because it measures the width that
parent had last frame. Too wide for it, `Ellipsis` shows the words that fit
beside the "…" (the letters, when not even the first word does) and puts the
"…" right after them; focused, it shows the whole line and scrolls. `Multiline` is as tall as the size begun with
`runtime.BeginSizeY`: `SemanticSize.ChildrenSum()` to fit its lines,
`TextField.Rows(runtime, n)` for `n` lines, or a share.

A prompt box grows with what is typed: `TextField.FitRows(runtime, id, text,
minRows, maxRows)` is as many rows as the field named `id` has lines, from
`minRows` to `maxRows`, and past that the field scrolls. Its lines are the
field's own: `TextLayer.LinesFromText` at the width the field had last frame,
wrapped as `wrap` says (pass the field's), so it is a frame behind a change of
width, as the wrapping is. Call it in the font the field is built in. An empty
field counts its `placeholder`.

```csharp
runtime.BeginSizeY(TextField.FitRows(runtime, "prompt", _prompt, minRows: 1, maxRows: 8));
var prompt = runtime.MultilineTextField("prompt", _prompt, _edit, submitKey: SubmitKey.Enter);
runtime.EndSizeY();
```

`InputStyle(runtime, box, focused, error, disabled)` pads and outlines a box you
hold, built before the field, so pass `runtime.IsFocused(id)`. It uses the focus
ring while focused, the destructive colour on an error,
and the raised surface when disabled. It claims nothing, so a disabled input
should also acquire its frame with `InteractionKinds.Disabled`, as the
`input-disabled` fixture does.

## Claims and reports

- The view box claims `InteractionKinds.Clip` with `ClampX` (single line) or
  `ViewScrollY | ClampY` (multi-line), and adds `LeftPress` and `Keyboard` when
  `events` is not 0.
- It returns a `BibuiWidget` whose `Node` is the view. A press or drag places the
  caret and selects; a double press selects a word.
- Focus is the runtime's. A press on the field gives it focus from the next
  frame (`Interaction.Focused`, and `FocusGained` in the first of them). It keeps
  focus while it is built and no press lands elsewhere; a press on another field
  moves it there. `runtime.Focus(id)` gives it focus from code.
- While it has focus, it eats the frame's events of the kinds in `events`. Copy
  and cut go to the clipboard through `runtime.ClipboardSet`.
- Escape ends the edit: `Interaction.Cancelled`, and the field gives up focus.
  On a single line that edits, Enter does too, as `Interaction.Submitted`. A
  multi-line field takes Enter as a line break, unless its `submitKey` makes
  that Enter a submit: then it reports `Interaction.Submitted`, inserts no line
  break and **keeps focus**, because a prompt is typed into again. Read the
  text when it reports it; what was typed after the Enter in the same frame is
  not in it.

- Up and Down move a line; in a multi-line field, Page Up and Page Down move
  a page: the lines the field shows less one, with the view moving as far, so
  the caret keeps its place on screen. A page is the field's own height, so a
  field sized to fit its text (`ChildrenSum()`) pages to its start or end.
  Each keeps the caret's column as near as the line allows, and Shift
  selects. On the first line or the last they go to the start or the end of
  the text; in a single line, Up and Down always do. They are `Navigate`
  events, so a read-only field takes them too. A single-line field leaves
  Page Up and Page Down to the app, and every field does with Ctrl or Alt
  held.

## Undo and redo

A field that edits (its `events` take `Edit`) takes Ctrl+Z to undo, and
Ctrl+Shift+Z or Ctrl+Y to redo, in `SingleLine` and `Multiline` alike. A field
that does not edit leaves those keys to the app.

The history is on `TextEditState`, beside the caret. Every change the field
makes is a step, and a step puts back the caret and the selection it found.
Typing is one step until it pauses in kind: a space after a word starts the
next step, and so does a move of the caret (a key or a press, even one that
lands where it was) or a delete. A run of Backspaces, or of Deletes, with
nothing selected, is one step too; a line break typed in a multi-line field is
typing. A new edit forgets what was undone. At most
`TextEditState.HistoryLimit` (500) steps are kept.

```csharp
edit.Undo(text);       // what Ctrl+Z does, for a menu item: false when there is nothing to undo
edit.Redo(text);
bool canUndo = edit.CanUndo, canRedo = edit.CanRedo;
edit.ForgetHistory();
```

The buffer is yours, and you may change it between frames: clear it when a
message is sent, or load a draft. The state notices, by the text's length and
a hash of it, the next time it is used with the buffer, and **forgets the
history**: its offsets were into a text that is gone. It is not an undoable
step. Changes the field made are never mistaken for yours.

## Atoms

An atom is a run of the text that edits as one: a chip for an attached file or
a screenshot in a prompt box, say. The atoms are on `TextEditState`, beside the
caret, as `TextAtom(Start, Length, Color, Tag)`: char offsets like the caret's,
the colour of its pill, and a tag of yours.

```csharp
// Put "📎 screenshot.png" in at the caret, over the selection, as one atom.
_edit.InsertAtom(_prompt, "📎 screenshot.png", UiColor.SurfaceRaised, tag: path);

// Mark text that is already there: a draft read back with its chips.
_edit.AddAtom(_prompt, start, length, UiColor.SurfaceRaised, tag: path);

// When the prompt is sent: the text, and where its chips are.
string message = _prompt.ToString();
foreach (TextAtom atom in _edit.Atoms)
    Attach(atom.Tag, message.AsSpan(atom.Start, atom.Length));
```

How one behaves, in a field that edits:

- **The caret never stops inside one.** An arrow, a word move or Home/End that
  would land inside goes on over it (to its end going right, its start going
  left); a press inside one, or a move between lines, lands on the nearer edge.
- **A selection that reaches into one covers it**, from the keyboard or the
  pointer: the end that moved goes past it, so an atom is selected whole or not
  at all, and Ctrl+C copies its text with the rest.
- **Backspace or Delete beside one removes it whole**, and so does a word
  delete or a cut that reaches into it.
- **Typing and pasting cannot split one.** What is typed replaces the
  selection, which covers whole atoms, or goes in at a caret that is off them.
  A caret you put inside one goes to its nearer edge before anything is typed.
- **An edit before one moves it** with its text; an edit after it leaves it.
  `Atoms` always has the offsets as they are now, in order, never overlapping.
- **Undo and redo** put atoms back with the text. `InsertAtom` and `AddAtom`
  are steps of their own.
- **A change you make to the buffer forgets them**, with the history, the next
  time the field or the state sees the buffer: clearing the prompt after
  sending it clears its atoms. Use `InsertAtom` or `AddAtom` to put them back.

Each atom is drawn as a pill: a box exactly as wide as the atom's text, its
corners rounded 4 px, filled with the atom's `Color` (a theme token, such as
`UiColor.SurfaceRaised`), with the text over it in the field's `textColor`.
Selected, the pill is drawn in the selection highlight. The pill adds no width,
so the caret and a press measure the line as text; to give a chip room inside
its pill, put spaces in its label. An atom that wraps across lines is a pill on
each.

## State the caller owns

The text (`BibuiStr`), and the caret, selection, undo history and atoms (`TextEditState`). Focus is the
runtime's: read it from the result, or with `runtime.IsFocused(id)` before the
field is built. A field without focus keeps its selection in sight, dimmer,
and shows no caret.

## Theme tokens

- `InputStyle`: a `Surface` fill (`SurfaceRaised` when disabled), a `Border`
  edge, a `Destructive` edge on error, and `runtime.Theme.FocusRing` (colour and
  width) while focused. The edge is `runtime.Theme.Borders.Width` wide, and the
  vertical padding is scaled by `runtime.Theme.Density`.
- Field: the text is `textColor`, the placeholder is `TextColor.Secondary`, and
  the caret is `TextPrimary`, gliding at `runtime.Rates.Follow`. The
  selection highlight is a fixed translucent blue, not a token yet; without
  focus it is the same blue at half the alpha. An atom's pill is the `Color` it
  was given.

## Example

```csharp
using Bibui.Core;
using Bibui.Core.Runtime;
using Bibui.Core.TextEdit;

sealed class EmailInput
{
    const string Placeholder = "Email address";

    readonly BibuiStr _email = new(64);              // the caller's state
    readonly TextEditState _edit = new();
    public string? Sent;

    public UiNode Build(BibuiRuntime runtime)
    {
        // The frame: the input look around one line, 240 px wide.
        Box frame = runtime.Box();
        TextField.InputStyle(runtime, frame, runtime.IsFocused("email"));
        frame.SizeX = SemanticSize.Pixels(240f);
        frame.SizeY = SemanticSize.ChildrenSum();

        runtime.BeginParent(frame);
        BibuiWidget line = runtime.TextField("email", _email, _edit, placeholder: Placeholder);
        runtime.EndParent(frame);

        // A press focuses it; Enter submits it, Escape abandons it, each ending the edit.
        if (line.Interaction.Submitted) Sent = _email.ToString();
        return frame;
    }
}
```

A textarea is the same, with `Multiline` and a height begun for it:

```csharp
using Bibui.Core;
using Bibui.Core.Runtime;
using Bibui.Core.TextEdit;

sealed class MessageBox
{
    const string Placeholder = "Type your message here.";

    readonly BibuiStr _message = new(256);           // the caller's state
    readonly TextEditState _edit = new();

    public UiNode Build(BibuiRuntime runtime)
    {
        Box frame = runtime.Box();
        TextField.InputStyle(runtime, frame, runtime.IsFocused("message"));
        frame.SizeX = SemanticSize.Pixels(400f);
        frame.SizeY = SemanticSize.ChildrenSum();

        runtime.BeginParent(frame);
        runtime.BeginSizeY(TextField.Rows(runtime, 3));
        runtime.MultilineTextField("message", _message, _edit, placeholder: Placeholder);
        runtime.EndSizeY();
        runtime.EndParent(frame);
        return frame;
    }
}
```
