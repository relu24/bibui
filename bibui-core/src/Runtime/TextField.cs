using System.Numerics;
using Bibui.Core;
using Bibui.Core.Runtime.Platform;
using Bibui.Core.TextEdit;
using Bibui.Core.Theming;
using static Bibui.Core.Runtime.TextField;

namespace Bibui.Core.Runtime;

/// <summary>
/// Text fields drawn from the caller's buffer and edit state. Each is a box of
/// its own, retained under its id inside the box the caller pushed; it claims
/// and asks for what it takes, and returns what happened. It owns no state:
/// while it has focus it applies the frame's text events, as <see cref="TextOp"/>
/// says. A field that takes events claims the keyboard, so a press on it gives
/// it focus (<see cref="Interaction.Focused"/>); Escape ends the edit
/// (<see cref="Interaction.Cancelled"/>), and so does Enter on a single line
/// (<see cref="Interaction.Submitted"/>), each giving focus up.
/// </summary>
public static class TextField
{
    internal static readonly UiColor Highlight = UiColor.Rgba(59, 130, 246, 110);
    // The selection of a field without focus: the same blue, dimmer.
    internal static readonly UiColor UnfocusedHighlight = Highlight.WithAlpha(55 / 255f);

    // Under an input method's composition: lighter than a selection, which it is not.
    internal static readonly UiColor ComposingHighlight = Highlight.WithAlpha(40 / 255f);
    // A hundredth of a line of slack in counting the lines a view shows, so a
    // view sized to n lines shows n.
    private const float RowSlack = 0.01f;
    internal const float CaretWidth = 2f;
    internal const string Dots = "\u2026";
    internal const float DotsGap = 2f;   // between a cut line and its "…"
    internal const float AtomRadius = 4f;   // an atom's pill's corners

    // The events a field takes while focused, as bits of their kinds. Read-only
    // fields take what never changes the text.
    public const uint SingleLineReadOnlyEvents = 1u << (int)BibUiEventKind.Navigate
                                               | 1u << (int)BibUiEventKind.Copy;
    public const uint MultiLineReadOnlyEvents = SingleLineReadOnlyEvents;
    public const uint SingleLineEvents = SingleLineReadOnlyEvents
                                       | 1u << (int)BibUiEventKind.Text
                                       | 1u << (int)BibUiEventKind.Edit;
    public const uint MultiLineEvents = SingleLineEvents | 1u << (int)BibUiEventKind.Submit;




    /// <summary>The height of <paramref name="rows"/> lines in the font in scope: what to push for a multi-line field of a set height.</summary>
    public static SemanticSize Rows(BibuiRuntime runtime, int rows)
    {
        Font font = runtime.FontInScope();
        return SemanticSize.Pixels(runtime.Fonts.LineHeight(font) + (Math.Max(1, rows) - 1) * runtime.Fonts.LineAdvance(font));
    }

    /// <summary>
    /// The height of a multi-line field named <paramref name="id"/> that grows
    /// with <paramref name="text"/>: as many <see cref="Rows"/> as its lines, no
    /// fewer than <paramref name="minRows"/> and no more than
    /// <paramref name="maxRows"/>, past which it scrolls. Push it before the field
    /// (<c>BeginSizeY</c>), in the font the field is built in. The lines are the
    /// field's own: wrapped as <paramref name="wrap"/> says at the width the field
    /// had last frame, and unwrapped before it had one. An empty text counts
    /// <paramref name="placeholder"/>'s lines, as the field shows it.
    /// </summary>
    public static SemanticSize FitRows(BibuiRuntime runtime, string id, BibuiStr text, int minRows, int maxRows,
        TextWrap wrap = TextWrap.Words, ReadOnlySpan<char> placeholder = default)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(text);
        Font font = runtime.FontInScope();
        var style = TextLayer.StyleFromFont(runtime.Fonts, font, font.Scale);
        float width = runtime.PeekBox(id)?.Extent.X ?? 0f;
        float room = width > 0f ? width : float.PositiveInfinity;   // as the field wraps
        ReadOnlySpan<char> shown = text.Length == 0 ? placeholder : text.Str;
        int lines = TextLayer.LinesFromText(runtime.Fonts, shown, style, font.Scale, room, wrap).Length;
        minRows = Math.Max(1, minRows);
        return Rows(runtime, Math.Clamp(lines, minRows, Math.Max(minRows, maxRows)));
    }

    /// <summary>
    /// The look of an input on a field's box: padded and outlined, the outline
    /// the theme's focus ring while edited, the destructive colour on an
    /// <paramref name="error"/>. Widths, the ring and the padding above and
    /// below the text are <paramref name="runtime"/>'s theme's.
    /// </summary>
    public static void InputStyle(BibuiRuntime runtime, Box box, bool focused, bool error = false, bool disabled = false)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        InputStyle(runtime.Theme, box, focused, error, disabled);
    }

    /// <summary>
    /// <see cref="InputStyle(BibuiRuntime, Box, bool, bool, bool)"/> under the
    /// default theme's widths, focus ring and density, whatever theme is mounted.
    /// </summary>
    [Obsolete("Pass the runtime, so the theme's border width, focus ring and density reach the field: InputStyle(runtime, box, ...).")]
    public static void InputStyle(Box box, bool focused, bool error = false, bool disabled = false)
        => InputStyle(DefaultTheme, box, focused, error, disabled);

    internal static readonly ThemeTokens DefaultTheme = new();

    internal static void InputStyle(ThemeTokens theme, Box box, bool focused, bool error, bool disabled)
    {
        ArgumentNullException.ThrowIfNull(box);
        // The ring is drawn as the outline whatever its offset: one standing
        // clear of the edge is not drawn yet.
        bool ring = focused && !disabled && !error;
        box.Style.Padding = EdgeInsets.Symmetric(horizontal: theme.Input.PaddingX, vertical: theme.Density.Of(theme.Input.PaddingY));
        box.Style.CornerRadius = theme.Input.Radius;
        box.Style.BorderWidth = ring ? theme.FocusRing.Width : theme.Borders.Width;
        box.Style.BorderColor = disabled ? UiColor.Border
            : error ? UiColor.Destructive
            : focused ? theme.FocusRing.Color
            : UiColor.Border;
        box.Style.BackgroundColor = disabled ? UiColor.SurfaceRaised : theme.Input.Fill;
    }

    // The char boundary nearest x on one line, x logical px from the line's
    // start: the cluster under x, and the boundary before it when x is in its
    // left half, after it when in its right half; 0 at or before the start, the
    // line's length past its end. The clusters are the text layer's, as the walk
    // sets them (ScanCluster).
    internal static int CharAtX(Fonts fonts, Font font, ReadOnlySpan<char> line, float x)
    {
        if (x <= 0f || line.IsEmpty) return 0;
        var style = TextLayer.StyleFromFont(fonts, font, font.Scale);
        float target = x * font.Scale;   // the text layer measures in physical px
        float pen = 0f;                  // where the cluster at `at` starts
        int at = 0;
        while (at < line.Length)
        {
            int end = TextLayer.ScanCluster(fonts, style, line, at, +1, out float width);
            if (pen + width / 2f > target) return at;
            pen += width;
            at = end;
        }
        return line.Length;
    }

    // The pointer on one line of text: line holds its chars, x is from where it
    // starts, and the edit state is in the line's offsets. A press puts the
    // cursor at the cluster under it and sets the mark, unless shift extends a
    // field already being edited; held, the cursor follows the pointer.
    internal static void HandlePointer(BibuiRuntime runtime, Font font, Interaction interaction,
        ReadOnlySpan<char> line, TextEditState edit, float x, bool focused)
    {
        int at = CharAtX(runtime.Fonts, font, line, x);
        bool extend = focused && (interaction.Modifiers & KeyModifiers.Shift) != 0;

        // Double click highlights word, and dragged selects by words: the
        // cursor goes to the edge of the word under the pointer that is
        // away from the mark.
        if (interaction.PressCount > 1)
        {
            var style = TextLayer.StyleFromFont(runtime.Fonts, font, font.Scale);
            int start = TextLayer.ScanWord(runtime.Fonts, style, line, at, -1);
            int end = TextLayer.ScanWord(runtime.Fonts, style, line, start, +1);
            if (interaction.Pressed) { edit.Mark = start; edit.Cursor = end; }
            else edit.Cursor = at < edit.Mark ? start : end;
        }
        else
        {
            edit.Cursor = at;
            if (interaction.Pressed && !extend) edit.Mark = at;
        }
    }

    // One line of text, drawn as texts side by side split at the selection —
    // [lo, hi) in the line's offsets — the selected one in a box with the
    // highlight behind it, so layout puts the highlight under its glyphs. The
    // atoms, in the text's offsets, the line starting at lineStart, are pills.
    internal static void DrawLine(BibuiRuntime runtime, ReadOnlySpan<char> line, int lo, int hi,
        TextColor color, UiColor highlight, List<TextAtom>? atoms = null, int lineStart = 0)
    {
        if (lo > 0) DrawRun(runtime, line, 0, lo, color, atoms, lineStart, selected: false);
        if (hi > lo)
        {
            Box selection = runtime.Box();
            selection.ChildLayoutAxis = LayoutAxis.X;
            selection.SizeX = SemanticSize.ChildrenSum();
            selection.SizeY = SemanticSize.ParentPct(1f);
            selection.Style.BackgroundColor = highlight;
            using (runtime.Parent(selection)) DrawRun(runtime, line, lo, hi, color, atoms, lineStart, selected: true);
        }
        if (hi < line.Length) DrawRun(runtime, line, hi, line.Length, color, atoms, lineStart, selected: false);
    }

    // [from, to) of a line as texts, each atom's part of it on a pill: a box as
    // wide as its text, rounded, in the atom's colour — the highlight's while
    // selected, so a selected atom shows as one. The pill adds no width, so the
    // caret and a press measure the line as text.
    internal static void DrawRun(BibuiRuntime runtime, ReadOnlySpan<char> line, int from, int to,
        TextColor color, List<TextAtom>? atoms, int lineStart, bool selected)
    {
        int at = from;
        if (atoms is not null)
            foreach (var atom in atoms)
            {
                int start = Math.Max(atom.Start - lineStart, at), end = Math.Min(atom.End - lineStart, to);
                if (end <= start) continue;
                if (start > at) Part(runtime, line[at..start], color);
                Box pill = runtime.Box();
                pill.ChildLayoutAxis = LayoutAxis.X;
                pill.SizeX = SemanticSize.ChildrenSum();
                pill.SizeY = SemanticSize.ParentPct(1f);
                pill.Style.BackgroundColor = selected ? Highlight : atom.Color;
                pill.Style.CornerRadius = AtomRadius;
                using (runtime.Parent(pill)) Part(runtime, line[start..end], color);
                at = end;
            }
        if (to > at) Part(runtime, line[at..to], color);
    }

    // A slice of the line, sized by its text whatever size is pushed.
    internal static void Part(BibuiRuntime runtime, ReadOnlySpan<char> text, TextColor color)
    {
        using (runtime.SizeX(SemanticSize.Text()))
        using (runtime.SizeY(SemanticSize.Text()))
            runtime.Text(text, textColor: color);
    }

    // Moves the view's target so the caret, the box [at, at + size), is in
    // sight with step beyond it, without passing end. The view's clamp keeps
    // it from going before the start.
    internal static void ScrollToCaret(Box view, Vector2 at, Vector2 size, Vector2 end, Vector2 step)
    {
        Vector2 room = view.Extent;
        Vector2 far = at + size;
        Vector2 target = view.TargetViewOffset;

        if (room.X > 0f && far.X - target.X > room.X) target.X = far.X - room.X + MathF.Min(step.X, end.X - far.X);
        else if (at.X < target.X) target.X = at.X - step.X;

        if (room.Y > 0f && far.Y - target.Y > room.Y) target.Y = far.Y - room.Y + MathF.Min(step.Y, end.Y - far.Y);
        else if (at.Y < target.Y) target.Y = at.Y - step.Y;

        view.TargetViewOffset = target;
    }

    // The caret on a line top below the first, after the text before it. It
    // glides there, but jumps right after an edit so it never trails a typed character.
    // Answers the caret's box and how far it is from where it is going.
    internal static (Box Bar, Vector2 Lag) DrawCaret(BibuiRuntime runtime, Box view, Font font, ReadOnlySpan<char> line,
        int lo, int hi, int caret, float top, SemanticSize height, bool edited)
    {
        var style = TextLayer.StyleFromFont(runtime.Fonts, font, font.Scale);
        float before = TextLayer.WidthFromChars(runtime.Fonts, line[..lo], style, font.Scale);
        if (caret == hi && hi > lo) before += TextLayer.WidthFromChars(runtime.Fonts, line[lo..hi], style, font.Scale);
        return DrawCaretAt(runtime, view, before, top, height, edited);
    }

    // The lines a page moves in a view: those it showed, one line's height then
    // an advance for each more, less one. At least one, so a field one row tall
    // still pages (0 would leave the key to the app), and one before the first
    // layout.
    internal static int PageRows(float viewHeight, float lineHeight, float lineAdvance)
        => Math.Max(1, (int)MathF.Floor((viewHeight - lineHeight) / lineAdvance + RowSlack));

    // The same, at x from the line's start, measured by the caller.
    internal static (Box Bar, Vector2 Lag) DrawCaretAt(BibuiRuntime runtime, Box view, float before, float top, SemanticSize height, bool edited)
    {
        // The caret follows the cursor: 60 halvings a second by default, half the way each frame at 60 Hz.
        float rate = edited ? 1f : runtime.Rates.Follow;
        float easedX = runtime.Animate(view.Id!, "caret-x", before, rate);
        float easedY = runtime.Animate(view.Id!, "caret-y", top, rate);
        float x = edited ? before : easedX, y = edited ? top : easedY;
        Box bar = runtime.Box();
        bar.SizeX = SemanticSize.Pixels(CaretWidth);
        bar.SizeY = height;
        bar.At(x - CaretWidth / 2f, y);
        bar.Style.BackgroundColor = UiColor.TextPrimary;
        return (bar, new Vector2(before - x, top - y));
    }

    // The text as it shows while an input method composes: the composition in
    // place of the selection [lo, hi).
    internal static string Composed(ReadOnlySpan<char> text, int lo, int hi, string composition) =>
        string.Concat(text[..lo], composition, text[hi..]);

    // An input method taking back text beside the caret: before the selection and after it, the
    // selection kept. A count that would end inside a surrogate pair takes the whole pair.
    internal static bool DeleteSurrounding(BibuiStr text, TextEditState edit, int before, int after)
    {
        var s = text.Str;
        int lo = Math.Clamp(Math.Min(edit.Cursor, edit.Mark), 0, s.Length), hi = Math.Clamp(Math.Max(edit.Cursor, edit.Mark), 0, s.Length);
        int start = Math.Max(0, lo - before), end = Math.Min(s.Length, hi + after);
        if (start > 0 && char.IsLowSurrogate(s[start])) start--;
        if (end < s.Length && char.IsLowSurrogate(s[end])) end++;
        bool changed = false;
        if (end > hi)
        {
            edit.Apply(text, hi, end, [], edit.Cursor, edit.Mark, TextEditState.StepKind.Other);
            changed = true;
        }
        if (start < lo)
        {
            int taken = lo - start;
            edit.Apply(text, start, lo, [], edit.Cursor - taken, edit.Mark - taken, TextEditState.StepKind.Other);
            changed = true;
        }
        return changed;
    }

    // Applies and eats the frame's events of the given kinds, in order. A move
    // between lines is the field's, and so are undo and redo on a field that
    // edits; the rest is TextOp's, recorded in the edit state's history. A page
    // is pageRows lines; with pageRows 0 (a single line) a page is left to the
    // app, not eaten. pagedLines is how many lines the frame's pages moved the
    // caret, down when positive, for the field to move its view as far. A Submit
    // that is submitKey's chord is not applied: it is reported in submitted, and
    // the events after it are left for the next frame's reader. Answers whether
    // the text changed.
    internal static bool ApplyEdits(BibuiRuntime runtime, BibuiStr text, TextEditState edit, uint kinds,
        Font font, float wrapWidth, TextWrap wrap, int pageRows, SubmitKey submitKey, out int pagedLines, out bool submitted)
    {
        pagedLines = 0;
        bool edited = false;
        submitted = false;
        bool edits = (kinds & 1u << (int)BibUiEventKind.Edit) != 0;
        Span<char> charBuf = stackalloc char[TextOp.MaxCharsPerCodePoint];
        edit.KeepOffAtoms();   // a caret the caller put inside one
        foreach (var ev in runtime.UnconsumedEvents)
        {
            if (edits && IsUndo(ev, out bool redo))
            {
                edited |= redo ? edit.Redo(text) : edit.Undo(text);
                ev.Eat();
                continue;
            }
            if (edits && ev.Kind == BibUiEventKind.DeleteSurrounding)
            {
                edited |= DeleteSurrounding(text, edit, ev.Delta, ev.DeltaY);
                ev.Eat();
                continue;
            }
            if ((kinds & 1u << (int)ev.Kind) == 0) continue;
            if (ev.Kind == BibUiEventKind.Submit && Submits(ev, submitKey))
            {
                submitted = true;
                edit.Seal();
                ev.Eat();
                break;
            }
            if (ev.Kind == BibUiEventKind.Navigate && ev.DeltaY != 0)
            {
                if ((ev.Flags & TextActionFlags.PageScan) != 0 && pageRows == 0) continue;
                pagedLines += MoveVertically(runtime, font, text, edit, wrapWidth, wrap, ev, pageRows);
                edit.KeepOffAtoms();
                edit.Seal();
                ev.Eat();
                continue;
            }
            var op = TextOp.FromStateAndEvent(runtime.Fonts, font, text, edit, ev, charBuf);
            // Copied before the edit, which moves the text the copy is a view of.
            if (op.CopyString.Length > 0) runtime.ClipboardSet(new string(op.CopyString));
            if (op.Range.Item1 != op.Range.Item2 || op.ReplaceString.Length > 0)
            {
                // A delete that reaches into an atom takes all of it. What is typed or
                // pasted replaces the selection, which already covers whole atoms.
                var (start, end) = edit.Cover(op.Range.Item1, op.Range.Item2);
                int cursor = op.NewCursor, mark = op.NewMark;
                if ((start, end) != op.Range) cursor = mark = start;
                edit.Apply(text, start, end, op.ReplaceString, cursor, mark, StepKindOf(ev, edit));
                edited = true;
            }
            else
            {
                if (ev.Kind == BibUiEventKind.Navigate) edit.Seal();
                // A move into an atom goes on over it.
                int cursor = edit.OffAtom(op.NewCursor, Math.Sign(op.NewCursor - edit.Cursor));
                edit.Mark = op.NewMark == op.NewCursor ? cursor : op.NewMark;   // a collapsed caret stays collapsed
                edit.Cursor = cursor;
            }
            ev.Eat();
        }
        return edited;
    }

    // Whether an Enter submits rather than breaks the line.
    internal static bool Submits(BibUiEvent ev, SubmitKey submitKey) => submitKey switch
    {
        SubmitKey.Enter => !ev.Shift,
        SubmitKey.CtrlEnter => ev.Ctrl,
        _ => false,
    };

    // Ctrl+Z undoes; Ctrl+Shift+Z and Ctrl+Y redo.
    internal static bool IsUndo(BibUiEvent ev, out bool redo)
    {
        redo = false;
        if (ev.Kind != BibUiEventKind.Press || !ev.Ctrl) return false;
        if (ev.Key == Key.Z) { redo = ev.Shift; return true; }
        if (ev.Key == Key.Y) { redo = true; return true; }
        return false;
    }

    // What an edit is to the history: typing (a line break included) runs on,
    // and so does a run of Backspaces or of Deletes with nothing selected.
    internal static TextEditState.StepKind StepKindOf(BibUiEvent ev, TextEditState edit)
    {
        if (ev.Kind is BibUiEventKind.Text or BibUiEventKind.Submit) return TextEditState.StepKind.Typing;
        if (ev.Kind == BibUiEventKind.Edit && ev.Flags.HasFlag(TextActionFlags.Delete)
            && !ev.Flags.HasFlag(TextActionFlags.Copy) && edit.Cursor == edit.Mark)
            return ev.Delta < 0 ? TextEditState.StepKind.DeleteBack : TextEditState.StepKind.DeleteForward;
        return TextEditState.StepKind.Other;
    }

    // The keys that end an edit, read after the field took its own: Escape on
    // any field, Enter on one that submits (a single line that edits; a
    // multi-line field took Enter as a line break). Eaten, reported, and focus
    // given up.
    internal static void EndingKeys(BibuiRuntime runtime, ref Interaction interaction, bool submits)
    {
        foreach (var ev in runtime.UnconsumedEvents)
        {
            if (submits && ev.Kind == BibUiEventKind.Submit) { interaction.Submitted = true; ev.Eat(); }
            else if (ev is { IsKeyDown: true, Key: Key.Escape }) { interaction.Cancelled = true; ev.Eat(); }
        }
        if (interaction.Submitted || interaction.Cancelled) runtime.Focus("");
    }

    // Up or down a line, by the sign of ev.DeltaY, to the char nearest the
    // caret's x on that line; with PageScan, pageRows lines, or as many as
    // there are. With no line there — the caret already on the first line, or
    // the last, or anywhere in a single line — the start or end of the text.
    // Shift keeps the mark. Answers how many lines a page moved the caret
    // (0 for a line, or to the start or end), for the field to move its view
    // as far, so the caret keeps its place on screen.
    internal static int MoveVertically(BibuiRuntime runtime, Font font, BibuiStr text, TextEditState edit,
        float wrapWidth, TextWrap wrap, BibUiEvent ev, int pageRows)
    {
        var fonts = runtime.Fonts;
        var style = TextLayer.StyleFromFont(fonts, font, font.Scale);
        var lines = TextLayer.LinesFromText(fonts, text.Str, style, font.Scale, wrapWidth, wrap);
        bool page = (ev.Flags & TextActionFlags.PageScan) != 0;
        int on = LineOf(lines, edit.Cursor);
        int to = Math.Clamp(on + Math.Sign(ev.DeltaY) * (page ? pageRows : 1), 0, lines.Length - 1);
        if (to == on)
        {
            edit.Cursor = ev.DeltaY > 0 ? (int)text.Length : 0;
        }
        else
        {
            float caretX = TextLayer.WidthFromChars(fonts, text.Str[lines[on].Start..edit.Cursor], style, font.Scale);
            edit.Cursor = lines[to].Start + CharAtX(fonts, font, text.Str[lines[to].Start..lines[to].End], caretX);
        }
        if ((ev.Flags & TextActionFlags.KeepMark) == 0) edit.Mark = edit.Cursor;
        return page && to != on ? to - on : 0;
    }

    // The line an offset is on: the last that starts at or before it.
    internal static int LineOf(ReadOnlySpan<TextLine> lines, int at)
    {
        int k = 0;
        while (k + 1 < lines.Length && at >= lines[k + 1].Start) k++;
        return k;
    }
}

/// <summary>
/// Which Enter submits a multi-line field (<c>MultilineTextField</c>), reported
/// as <see cref="Interaction.Submitted"/>; any other Enter breaks the line.
/// </summary>
public enum SubmitKey
{
    /// <summary>None: every Enter breaks the line.</summary>
    None,
    /// <summary>Enter submits, with or without Ctrl; Shift+Enter breaks the line. A chat box.</summary>
    Enter,
    /// <summary>Ctrl+Enter submits; Enter and Shift+Enter break the line. A message composed at length.</summary>
    CtrlEnter,
}

/// <summary>The TextField component, called on the runtime that builds it.</summary>
public static class TextFieldExtensions
{
    /// <summary>
    /// One line of <paramref name="text"/>, the field named <paramref name="id"/>
    /// in the box in scope, edited while it has focus. A line tall,
    /// cut at the box's edge, and scrolled a quarter of its width at a time to
    /// keep the caret in sight.
    /// <paramref name="events"/>: <see cref="SingleLineEvents"/> to edit,
    /// <see cref="SingleLineReadOnlyEvents"/> to select, none to only show it
    /// (it never takes focus). Enter, when it edits, reports
    /// <see cref="Interaction.Submitted"/>.
    /// </summary>
    public static BibuiWidget TextField(this BibuiRuntime runtime, string id, BibuiStr text,
        TextEditState edit, uint events = global::Bibui.Core.Runtime.TextField.SingleLineEvents,
        TextColor textColor = TextColor.Primary, ReadOnlySpan<char> placeholder = default) =>
        runtime.SingleLine(id, text, edit, events, textColor, placeholder, int.MaxValue);

    // A TextField that, without focus, shows only its first `cut` chars: an EllipsisTextField's line.
    private static BibuiWidget SingleLine(this BibuiRuntime runtime, string id, BibuiStr text,
        TextEditState edit, uint events, TextColor textColor, ReadOnlySpan<char> placeholder, int cut)
    {
        Font font = runtime.FontInScope();
        float lineHeight = runtime.Fonts.LineHeight(font);

        // The field's own view: a line tall, cut at its edge, scrolling along the line.
        var claims = InteractionKinds.Clip | InteractionKinds.ClampX
            | (events != 0 ? InteractionKinds.LeftPress | InteractionKinds.Keyboard : InteractionKinds.None);
        Box view = runtime.BoxFromId(id, claims);
        Interaction interaction = runtime.InteractionsFor(view);
        bool focused = interaction.Focused;
        // The text cursor over a field that can be typed in, and while a drag selects in it.
        if (events != 0 && (interaction.Hovering || interaction.Dragging)) runtime.Cursor = CursorShape.Text;
        view.ChildLayoutAxis = LayoutAxis.X;
        view.SizeX = SemanticSize.ParentPct(1f);
        view.SizeY = SemanticSize.Pixels(lineHeight);
        view.AllowOverflowX = true;
        edit.Sync(text);   // a text the caller changed has no atoms

        if (interaction.Pressed || interaction.Dragging)
        {
            float pointerX = interaction.X - view.Rect.X + view.ViewOffset.X;
            HandlePointer(runtime, font, interaction, text.Str, edit, pointerX, focused);
            edit.KeepOffAtoms();
            if (interaction.Pressed) edit.Seal();   // the caret moved: typing starts a new step
        }

        bool edited = focused && ApplyEdits(runtime, text, edit, events, font, float.PositiveInfinity, TextWrap.Words,
            0, SubmitKey.None, out _, out _);
        bool types = (events & 1u << (int)BibUiEventKind.Text) != 0;
        if (focused) EndingKeys(runtime, ref interaction, submits: types);
        // What an input method is composing shows in the line, not in the text.
        var composing = focused && types ? runtime.Composition : null;

        // An empty buffer shows the placeholder, in a quieter colour, the same way.
        bool empty = text.Length == 0 && composing is null;
        ReadOnlySpan<char> shown = empty ? placeholder : text.Str;
        if (!focused && cut < shown.Length) shown = shown[..cut];
        TextColor color = empty ? TextColor.Secondary : textColor;

        // Not focused: no caret, and the selection drawn dimmer. Empty: the
        // caret is before the placeholder, which is not text to select.
        int caret = !empty ? Math.Clamp(edit.Cursor, 0, shown.Length) : 0;
        int mark = !empty ? Math.Clamp(edit.Mark, 0, shown.Length) : 0;
        int lo = Math.Min(caret, mark), hi = Math.Max(caret, mark);
        UiColor highlight = focused ? Highlight : UnfocusedHighlight;
        var atoms = empty ? null : edit.AtomList;
        if (composing is not null)
        {
            // The composition in place of the selection, marked, and the input method's caret in it.
            shown = Composed(text.Str, lo, hi, composing.Text);
            (caret, hi, highlight, atoms) = (lo + composing.CursorEnd, lo + composing.Text.Length, ComposingHighlight, null);
        }

        // Edited, the caret is kept in sight; otherwise the line shows from its start.
        if (!focused || empty)
            view.TargetViewOffset = view.TargetViewOffset with { X = 0f };
        else
        {
            var style = TextLayer.StyleFromFont(runtime.Fonts, font, font.Scale);
            ScrollToCaret(view, new Vector2(TextLayer.WidthFromChars(runtime.Fonts, shown[..caret], style, font.Scale), 0f), Vector2.Zero,
                new Vector2(TextLayer.WidthFromChars(runtime.Fonts, shown, style, font.Scale), 0f), view.Extent / 4f);
        }

        using (runtime.Parent(view))
        {
            DrawLine(runtime, shown, lo, hi, color, highlight, atoms, lineStart: 0);
            // Draw carret last so it appears over text
            if (focused)
            {
                var (bar, lag) = composing is null
                    ? DrawCaret(runtime, view, font, shown, lo, hi, caret, top: 0f, SemanticSize.Pixels(lineHeight), edited)
                    : DrawCaret(runtime, view, font, shown, caret, caret, caret, top: 0f, SemanticSize.Pixels(lineHeight), edited);
                // A field that takes typing asks the window for it: a keyboard on a phone, an input method's candidates by the caret.
                if (types) runtime.RequestTextInput(id, bar, lag, text, edit.Cursor, edit.Mark, multiline: false);
            }
        }
        return new BibuiWidget(view, interaction);
    }

    /// <summary>
    /// <paramref name="text"/> as lines, the field named <paramref name="id"/> in
    /// the box in scope, wrapped at its width and edited while it has focus;
    /// Enter breaks the line. Given a <paramref name="submitKey"/>, that chord
    /// reports <see cref="Interaction.Submitted"/> instead, inserting nothing,
    /// and the field keeps focus; the other Enter still breaks the line.
    /// Its height is the size pushed on the stack — <c>ChildrenSum()</c>,
    /// <see cref="Rows"/> or a share — and the wheel scrolls past it. Lines
    /// break as <paramref name="wrap"/> says: between words, or anywhere.
    /// </summary>
    public static BibuiWidget MultilineTextField(this BibuiRuntime runtime, string id, BibuiStr text,
        TextEditState edit, uint events = global::Bibui.Core.Runtime.TextField.MultiLineEvents,
        TextColor textColor = TextColor.Primary, ReadOnlySpan<char> placeholder = default, TextWrap wrap = TextWrap.Words,
        SubmitKey submitKey = SubmitKey.None)
    {
        Font font = runtime.FontInScope();
        var style = TextLayer.StyleFromFont(runtime.Fonts, font, font.Scale);

        // The field's own view: as tall as the size pushed, scrolling, cut at its edge.
        var claims = InteractionKinds.ViewScrollY | InteractionKinds.ClampY | InteractionKinds.Clip
            | (events != 0 ? InteractionKinds.LeftPress | InteractionKinds.Keyboard : InteractionKinds.None);
        Box view = runtime.BoxFromId(id, claims);
        Interaction interaction = runtime.InteractionsFor(view);
        bool focused = interaction.Focused;
        // The text cursor over a field that can be typed in, and while a drag selects in it.
        if (events != 0 && (interaction.Hovering || interaction.Dragging)) runtime.Cursor = CursorShape.Text;
        view.ChildLayoutAxis = LayoutAxis.Y;
        view.SizeX = SemanticSize.ParentPct(1f);
        view.AllowOverflowY = true;
        edit.Sync(text);   // a text the caller changed has no atoms
        int caretBefore = edit.Cursor;
        float lineHeight = runtime.Fonts.LineHeight(font);
        float lineAdvance = runtime.Fonts.LineAdvance(font);
        // Wrapped at last frame's width; unwrapped before the first layout.
        float room = view.Extent.X > 0f ? view.Extent.X : float.PositiveInfinity;

        if (interaction.Pressed || interaction.Dragging)
        {
            // The line under the pointer, and the pointer on it as on a single
            // line: the edit state moved into the line's offsets, and back.
            float pointerX = interaction.X - view.Rect.X;   // from where the text starts
            float pointerY = interaction.Y - view.Rect.Y + view.ViewOffset.Y;   // in the lines, scrolled
            int lineUnderPointer = (int)MathF.Floor(pointerY / lineAdvance);
            var pointerLines = TextLayer.LinesFromText(runtime.Fonts, text.Str, style, font.Scale, room, wrap);
            var line = pointerLines[Math.Clamp(lineUnderPointer, 0, pointerLines.Length - 1)];
            int lineStart = line.Start;
            ReadOnlySpan<char> lineText = text.Str[line.Start..line.End];

            edit.Cursor -= lineStart; edit.Mark -= lineStart;
            HandlePointer(runtime, font, interaction, lineText, edit, pointerX, focused);
            edit.Cursor += lineStart; edit.Mark += lineStart;
            edit.KeepOffAtoms();
            if (interaction.Pressed) edit.Seal();   // the caret moved: typing starts a new step
        }

        // A page is the lines the view showed last frame less one, kept from the
        // page before (PageRows). A field sized to its text shows all of it, so
        // its page goes to its end. The view moves as far as the pages moved the
        // caret; its clamp keeps it in range.
        int pagedLines = 0;
        bool submitted = false;
        bool edited = focused && ApplyEdits(runtime, text, edit, events, font, room, wrap, PageRows(view.Extent.Y, lineHeight, lineAdvance),
            submitKey, out pagedLines, out submitted);
        if (pagedLines != 0)
            view.TargetViewOffset = view.TargetViewOffset with { Y = view.TargetViewOffset.Y + pagedLines * lineAdvance };
        if (focused) EndingKeys(runtime, ref interaction, submits: false);
        // Reported after the ending keys, so the field keeps focus: a prompt is typed into again.
        interaction.Submitted |= submitted;
        bool types = (events & 1u << (int)BibUiEventKind.Text) != 0;
        // What an input method is composing shows in the lines, not in the text.
        var composing = focused && types ? runtime.Composition : null;

        // An empty buffer shows the placeholder, in a quieter colour, the same way.
        bool empty = text.Length == 0 && composing is null;
        ReadOnlySpan<char> shown = empty ? placeholder : text.Str;
        TextColor color = empty ? TextColor.Secondary : textColor;

        // Not focused: no caret, and the selection drawn dimmer. Empty: the
        // caret is before the placeholder, which is not text to select.
        int caret = !empty ? Math.Clamp(edit.Cursor, 0, shown.Length) : 0;
        int mark = !empty ? Math.Clamp(edit.Mark, 0, shown.Length) : 0;
        int lo = Math.Min(caret, mark), hi = Math.Max(caret, mark);
        UiColor highlight = focused ? Highlight : UnfocusedHighlight;
        var atoms = empty ? null : edit.AtomList;
        if (composing is not null)
        {
            // The composition in place of the selection, marked, and the input method's caret in it.
            shown = Composed(text.Str, lo, hi, composing.Text);
            (caret, hi, highlight, atoms) = (lo + composing.CursorEnd, lo + composing.Text.Length, ComposingHighlight, null);
        }
        var lines = TextLayer.LinesFromText(runtime.Fonts, shown, style, font.Scale, room, wrap);

        using var inView = runtime.Parent(view);

        // A row per line, LineAdvance apart.
        int caretLine = -1;
        for (int index = 0; index < lines.Length; index++)
        {
            var line = lines[index];
            if (index > 0) runtime.Gap(lineAdvance - lineHeight);
            // The caret's line: the first that holds it, or the space after it does.
            if (caretLine < 0 && caret <= (index + 1 < lines.Length ? line.Next - 1 : int.MaxValue)) caretLine = index;

            Box row = runtime.Box();
            row.ChildLayoutAxis = LayoutAxis.X;
            row.SizeX = SemanticSize.ParentPct(1f);
            row.SizeY = SemanticSize.Pixels(lineHeight);
            // The selection's part on this line, in the line's offsets.
            int selectionStart = Math.Clamp(lo, line.Start, line.End) - line.Start;
            int selectionEnd = Math.Clamp(hi, line.Start, line.End) - line.Start;
            using (runtime.Parent(row))
                DrawLine(runtime, shown[line.Start..line.End], selectionStart, selectionEnd, color,
                    highlight, atoms, line.Start);
        }

        // Draw carret last so it appears over text: on its line as on a single line, at that line's place.
        if (focused)
        {
            int caretLineIndex = Math.Max(0, caretLine);
            int lineStart = lines[caretLineIndex].Start, lineEnd = lines[caretLineIndex].End;
            // The caret and the selection in the caret's line's offsets.
            int selectionStart = Math.Clamp(lo, lineStart, lineEnd) - lineStart;
            int selectionEnd = Math.Clamp(hi, lineStart, lineEnd) - lineStart;
            int caretOnLine = caret - lineStart;
            float lineTop = caretLineIndex * lineAdvance;
            var caretHeight = SemanticSize.Pixels(lineHeight);
            // Composing, the caret is the input method's, inside the composition.
            if (composing is not null) selectionStart = selectionEnd = caretOnLine;
            var (bar, lag) = DrawCaret(runtime, view, font, shown[lineStart..lineEnd], selectionStart, selectionEnd,
                caretOnLine, lineTop, caretHeight, edited);
            // A field that takes typing asks the window for it: a keyboard on a phone, an input method's candidates by the caret.
            if (types) runtime.RequestTextInput(id, bar, lag, text, edit.Cursor, edit.Mark, multiline: true);

            // Its line is kept in sight when it moves, so a wheel scroll is left alone.
            if (!empty && (edited || edit.Cursor != caretBefore))
                ScrollToCaret(view, new Vector2(0f, lineTop), new Vector2(0f, lineHeight),
                    new Vector2(0f, lineHeight + Math.Max(0, lines.Length - 1) * lineAdvance), new Vector2(0f, lineHeight));
        }
        return new BibuiWidget(view, interaction);
    }

    /// <summary>
    /// A <see cref="TextField"/> named <paramref name="id"/> in the box in scope,
    /// ending in "…" when it is wider than the box: cut after the last word that
    /// fits with the "…" (or the last letter, when not even the first word does),
    /// the "…" right after it. Focused, it shows the whole line and scrolls
    /// instead. The box must not be sized by its children, and whether the line
    /// fits is told by its width last frame.
    /// </summary>
    public static BibuiWidget EllipsisTextField(this BibuiRuntime runtime, string id, BibuiStr text,
        TextEditState edit, uint events = 0,
        TextColor textColor = TextColor.Primary, ReadOnlySpan<char> placeholder = default)
    {
        UiNode box = runtime.ParentInScope;   // holds the line, and the "…" when it is cut
        float room = box.Extent.X > 0f
            ? box.Extent.X - box.Style.Padding.Left - box.Style.Padding.Right
            : float.PositiveInfinity;
        box.ChildLayoutAxis = LayoutAxis.X;

        bool empty = text.Length == 0;
        ReadOnlySpan<char> shown = empty ? placeholder : text.Str;
        Font font = runtime.FontInScope();
        var style = TextLayer.StyleFromFont(runtime.Fonts, font, font.Scale);
        if (runtime.IsFocused(id) || TextLayer.WidthFromChars(runtime.Fonts, shown, style, font.Scale) <= room)
            return runtime.TextField(id, text, edit, events, textColor, placeholder);   // fits, or being edited: it scrolls instead

        // The words that fit beside the "…"; a first word wider than that is cut at a letter.
        float width = room - DotsGap - TextLayer.WidthFromChars(runtime.Fonts, Dots, style, font.Scale);
        int cut = TextLayer.LineFromText(runtime.Fonts, shown, style, font.Scale, width, TextWrap.Words, 0).End;
        if (TextLayer.WidthFromChars(runtime.Fonts, shown[..cut], style, font.Scale) > width)
            cut = TextLayer.LineFromText(runtime.Fonts, shown, style, font.Scale, width, TextWrap.Characters, 0).End;
        cut = shown[..cut].TrimEnd(' ').Length;

        var line = runtime.SingleLine(id, text, edit, events, textColor, placeholder, cut);
        line.Node.SizeX = SemanticSize.Pixels(TextLayer.WidthFromChars(runtime.Fonts, shown[..cut], style, font.Scale));
        runtime.Gap(DotsGap);
        using (runtime.SizeX(SemanticSize.Text()))
        using (runtime.SizeY(SemanticSize.Text()))
            runtime.Text(Dots, textColor: empty ? TextColor.Secondary : textColor);
        return line;
    }
}
