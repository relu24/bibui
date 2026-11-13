using Bibui.Core;
using Bibui.Core.Runtime;
using Bibui.Core.TextEdit;
using Bibui.Text;

/// <summary>
/// A text field as a prompt box: undo and redo, submitting from many lines,
/// growing with its text, and atoms that edit as one.
/// </summary>
static class TextFieldEditTests
{
    static void Eq<T>(T expected, T actual, string message)
    {
        if (!Equals(expected, actual)) throw new Exception($"{message}: expected {expected} but got {actual}");
    }

    static void IsTrue(bool value, string message)
    {
        if (!value) throw new Exception(message);
    }

    const string Label = "[shot.png]";
    static readonly UiColor Chip = UiColor.SurfaceRaised;

    // The pills the field drew: boxes in its view, rounded and filled.
    static List<Box> Pills(Lab lab)
    {
        var pills = new List<Box>();
        Walk(lab.View);
        return pills;

        void Walk(UiNode node)
        {
            if (node is Box { Style.CornerRadius: TextField.AtomRadius } box && box.Style.BackgroundColor is not null) pills.Add(box);
            for (var c = node.FirstChild; c is not null; c = c.Next == c ? null : c.Next) Walk(c);
        }
    }

    /// <summary>One field, single or multi-line, in a 300 px parent, focused, with the caller's buffer and state.</summary>
    sealed class Lab
    {
        public readonly BibuiRuntime Runtime = BibuiRuntime.Create();
        public readonly BibuiStr Text;
        public readonly TextEditState Edit = new();
        public Interaction Last;
        public bool CtrlZLeft;   // a Ctrl+Z nobody took, seen after the field was built

        public Lab(string initial = "", bool multiline = false, uint events = uint.MaxValue,
            SubmitKey submitKey = SubmitKey.None, (int Min, int Max)? fit = null)
        {
            Text = BibuiStr.FromStrLit(initial);
            Edit.Cursor = Edit.Mark = initial.Length;
            Runtime.SetBuild(() =>
            {
                var parent = Runtime.BoxFromId("parent");
                parent.ChildLayoutAxis = LayoutAxis.Y;
                parent.Sized(Size.Px(300f), Size.Px(200f));
                using (Runtime.Parent(parent))
                {
                    var frame = Runtime.Box().Sized(Size.Fill, Size.Fit);
                    using (Runtime.Parent(frame))
                    {
                        if (multiline)
                        {
                            using (Runtime.SizeY(fit is { } f ? TextField.FitRows(Runtime, "field", Text, f.Min, f.Max)
                                                              : TextField.Rows(Runtime, 3)))
                                Last = Runtime.MultilineTextField("field", Text, Edit,
                                    events == uint.MaxValue ? TextField.MultiLineEvents : events,
                                    submitKey: submitKey).Interaction;
                        }
                        else
                        {
                            Last = Runtime.TextField("field", Text, Edit,
                                events == uint.MaxValue ? TextField.SingleLineEvents : events).Interaction;
                        }
                    }
                    CtrlZLeft = false;
                    foreach (var ev in Runtime.UnconsumedEvents)
                        if (ev is { Kind: BibUiEventKind.Press, Key: Key.Z, Ctrl: true }) CtrlZLeft = true;
                }
                return parent;
            }, TestBuild.Window(400, 300));
            Runtime.Focus("field");
            Runtime.Step();
            Runtime.Step();
        }

        public string Value => Text.ToString();

        // The height n rows are, in the field's font.
        public float RowsTall(int n) => TextField.Rows(Runtime, n).Value;
        public Box View => (Box)Runtime.FindById("field")!;

        public void Type(string chars)
        {
            foreach (var c in chars)
                Runtime.ProcessEvent(new BibUiEvent { Kind = BibUiEventKind.Text, Char = c, CodePoint = c });
            Runtime.Step();
        }

        public void Press(Key key, bool ctrl = false, bool shift = false)
        {
            Runtime.ProcessEvent(BibUiEvent.FromKey(key, ctrl, shift));
            Runtime.Step();
        }

        public void Click(float x, float y, bool shift = false)
        {
            var held = shift ? KeyModifiers.Shift : KeyModifiers.None;
            Runtime.ProcessEvent(new BibUiEvent { Kind = BibUiEventKind.MouseMove, X = x, Y = y, Modifiers = held });
            Runtime.ProcessEvent(new BibUiEvent { Kind = BibUiEventKind.MouseDown, Button = MouseButton.Left, X = x, Y = y, Modifiers = held });
            Runtime.ProcessEvent(new BibUiEvent { Kind = BibUiEventKind.MouseUp, Button = MouseButton.Left, X = x, Y = y, Modifiers = held });
            Runtime.Step();
            Runtime.Step();
        }

        // How wide s is in the field's font.
        public float Width(string s)
        {
            var font = Runtime.FontInScope();
            return TextLayer.WidthFromChars(Runtime.Fonts, s, TextLayer.StyleFromFont(Runtime.Fonts, font, font.Scale), font.Scale);
        }

        // "see " then the atom, then " now", the caret at the end.
        public TextAtom WithAtom(string label = Label)
        {
            Type("see ");
            Edit.InsertAtom(Text, label, Chip, "/tmp/shot.png");
            Type(" now");
            return Edit.Atoms[0];
        }

        public void Undo() => Press(Key.Z, ctrl: true);
        public void Redo() => Press(Key.Z, ctrl: true, shift: true);
    }

    public static void Register(Action<string, Action> run)
    {
        // ── Atoms ───────────────────────────────────────────────────────────

        run("TextEditState.Insert: text the app puts in at the caret keeps the atoms, moves them, and undoes as a step", () =>
        {
            var lab = new Lab();
            var atom = lab.WithAtom();                                  // "see [shot.png] now"
            lab.Edit.Cursor = lab.Edit.Mark = 0;
            lab.Edit.Insert(lab.Text, "take this: ");
            lab.Runtime.Step();
            Eq("take this: see [shot.png] now", lab.Value, "the text went in at the caret");
            Eq(atom with { Start = atom.Start + 11 }, lab.Edit.Atoms.Single(), "the atom is kept, moved with its text");
            Eq(11, lab.Edit.Cursor, "the caret is after what went in");
            lab.Undo();
            Eq("see [shot.png] now", lab.Value, "undo takes it out");
            Eq(atom, lab.Edit.Atoms.Single(), "and the atom is where it was");
        });

        run("TextField atoms: InsertAtom puts the label in at the caret, and Atoms reads it back", () =>
        {
            var lab = new Lab();
            var atom = lab.WithAtom();
            Eq("see [shot.png] now", lab.Value, "the label is in the text");
            Eq(new TextAtom(4, Label.Length, Chip, "/tmp/shot.png"), atom, "and an atom over it, with its tag");
            lab.Edit.Cursor = lab.Edit.Mark = 0;
            lab.Type("I ");
            Eq(6, lab.Edit.Atoms[0].Start, "typing before it moves it");
            lab.Press(Key.End);
            lab.Type("!");
            Eq(6, lab.Edit.Atoms[0].Start, "typing after it does not");
        });

        run("TextField atoms: the arrows step over one, and the caret never stops inside", () =>
        {
            var lab = new Lab();
            var atom = lab.WithAtom();
            lab.Edit.Cursor = lab.Edit.Mark = atom.End;
            lab.Press(Key.Left);
            Eq(atom.Start, lab.Edit.Cursor, "Left from its end lands at its start");
            lab.Press(Key.Right);
            Eq(atom.End, lab.Edit.Cursor, "Right from its start lands at its end");
            lab.Edit.Cursor = lab.Edit.Mark = atom.Start;
            lab.Press(Key.Right, ctrl: true);
            Eq(atom.End, lab.Edit.Cursor, "a word to the right, past it");

            lab.Click(lab.Width("see [sh") + 0.5f, 5f);
            Eq((atom.Start, atom.Start), (lab.Edit.Cursor, lab.Edit.Mark), "a press in its first half goes to its start");
            lab.Click(lab.Width("see [shot.pn") + 0.5f, 5f);
            Eq((atom.End, atom.End), (lab.Edit.Cursor, lab.Edit.Mark), "and in its second half to its end");

            // The press that focuses it: the frame of the press edits nothing, and the caret is still off the atom.
            lab.Click(10f, 150f);   // a press on nothing ends the edit
            IsTrue(!lab.Runtime.IsFocused("field"), "not focused");
            float x = lab.Width("see [sh") + 0.5f;
            lab.Runtime.ProcessEvent(new BibUiEvent { Kind = BibUiEventKind.MouseMove, X = x, Y = 5f });
            lab.Runtime.ProcessEvent(new BibUiEvent { Kind = BibUiEventKind.MouseDown, Button = MouseButton.Left, X = x, Y = 5f });
            lab.Runtime.Step();
            IsTrue(lab.Last.Pressed && !lab.Last.Focused, "pressed, and not focused in the frame of the press");
            Eq(atom.Start, lab.Edit.Cursor, "and the caret already off the atom");
        });

        run("TextField atoms: Backspace or Delete beside one removes it whole, and undo puts it back", () =>
        {
            var lab = new Lab();
            var atom = lab.WithAtom();
            lab.Edit.Cursor = lab.Edit.Mark = atom.End;
            lab.Press(Key.Backspace);
            Eq("see  now", lab.Value, "Backspace after it took all of it");
            Eq(0, lab.Edit.Atoms.Count, "and the atom");
            Eq(atom.Start, lab.Edit.Cursor, "the caret where it began");
            lab.Undo();
            Eq("see [shot.png] now", lab.Value, "undone, the text");
            Eq(atom, lab.Edit.Atoms.Single(), "and the atom, as it was");
            Eq(atom.End, lab.Edit.Cursor, "and the caret after it");

            lab.Edit.Cursor = lab.Edit.Mark = atom.Start;
            lab.Press(Key.Delete);
            Eq("see  now", lab.Value, "Delete before it takes all of it too");
            lab.Undo();
            lab.Redo();
            Eq("see  now", lab.Value, "redone");
            Eq(0, lab.Edit.Atoms.Count, "with the atom gone again");
        });

        run("TextField atoms: a label with an emoji in it is one atom like any other", () =>
        {
            const string clip = "\U0001F4CE screenshot.png";   // 📎, two chars
            var lab = new Lab(multiline: true);
            var atom = lab.WithAtom(clip);
            Eq(clip.Length, atom.Length, "its length in chars");
            lab.Edit.Cursor = lab.Edit.Mark = atom.End;
            lab.Press(Key.Left);
            Eq(atom.Start, lab.Edit.Cursor, "Left steps over it");
            lab.Press(Key.Delete);
            Eq("see  now", lab.Value, "Delete takes all of it");
        });

        run("TextField atoms: typing or pasting never lands inside one", () =>
        {
            var lab = new Lab();
            var atom = lab.WithAtom();
            lab.Edit.Cursor = lab.Edit.Mark = atom.Start + 3;   // put inside by the caller
            lab.Type("x");
            Eq(Label, lab.Value.Substring(lab.Edit.Atoms[0].Start, Label.Length), "the atom is whole");
            IsTrue(lab.Value is "see x[shot.png] now" or "see [shot.png]x now", $"the x is beside it: {lab.Value}");

            var pasting = new Lab();
            var a2 = pasting.WithAtom();
            pasting.Edit.Cursor = a2.Start + 2; pasting.Edit.Mark = a2.Start + 2;
            pasting.Runtime.ProcessEvent(BibUiEvent.FromKey(Key.V, ctrl: true, shift: false, clipboard: () => "PASTE"));
            pasting.Runtime.Step();
            IsTrue(pasting.Value.Contains("PASTE"), $"pasted: {pasting.Value}");
            Eq(Label, pasting.Value.Substring(pasting.Edit.Atoms[0].Start, Label.Length), "beside it, the atom whole");
        });

        run("TextField atoms: a selection that reaches into one covers it, and copies its text", () =>
        {
            var lab = new Lab();
            string copied = "";
            lab.Runtime.ClipboardSet = t => copied = t;
            var atom = lab.WithAtom();
            lab.Edit.Cursor = lab.Edit.Mark = 2;
            for (int i = 0; i < 3; i++) lab.Press(Key.Right, shift: true);
            Eq((atom.End, 2), (lab.Edit.Cursor, lab.Edit.Mark), "Shift+Right into it selects all of it");
            lab.Press(Key.C, ctrl: true);
            Eq("e [shot.png]", copied, "Ctrl+C copies its text");

            lab.Click(lab.Width("se") + 0.5f, 5f);
            lab.Click(lab.Width("see [sh") + 0.5f, 5f, shift: true);
            Eq((atom.End, 2), (lab.Edit.Cursor, lab.Edit.Mark), "a shift-press inside it covers it, away from the mark");

            lab.Edit.Cursor = 0; lab.Edit.Mark = 7;   // set by the caller, ending inside it
            lab.Press(Key.X, ctrl: true);
            Eq(" now", lab.Value, "a cut that reaches into it takes it whole");
            Eq("see [shot.png]", copied, "and copies all of it");
            lab.Undo();
            Eq(atom, lab.Edit.Atoms.Single(), "undo brings it back");
        });

        run("TextField atoms: AddAtom marks text that is there, and a change by the app forgets them", () =>
        {
            var lab = new Lab("draft with chip.pdf in it");
            lab.Edit.AddAtom(lab.Text, 11, 8, Chip, "chip");
            Eq(new TextAtom(11, 8, Chip, "chip"), lab.Edit.Atoms.Single(), "marked");
            bool threw = false;
            try { lab.Edit.AddAtom(lab.Text, 15, 4, Chip); } catch (ArgumentException) { threw = true; }
            IsTrue(threw, "an atom over another is refused");
            lab.Undo();
            Eq(0, lab.Edit.Atoms.Count, "marking is a step to undo");
            lab.Redo();
            Eq(1, lab.Edit.Atoms.Count, "and redo");

            lab.Text.ReplaceRange((0, (int)lab.Text.Length), "");   // sent: the app clears it
            lab.Runtime.Step();
            Eq(0, lab.Edit.Atoms.Count, "the app's change takes the atoms with it");
        });

        run("TextField atoms: drawn as a pill on its colour, as wide as its text; selected, on the highlight", () =>
        {
            var lab = new Lab();
            lab.WithAtom();
            lab.Runtime.Step();
            var pill = Pills(lab).Single();
            Eq(Chip, pill.Style.BackgroundColor, "on the atom's colour");
            IsTrue(MathF.Abs(lab.Width(Label) - pill.Extent.X) < 0.01f, $"as wide as {Label}: {pill.Extent.X}");
            IsTrue(MathF.Abs(lab.Width("see ") - (pill.Rect.X - lab.View.Rect.X)) < 0.01f, "after \"see \"");

            lab.Press(Key.A, ctrl: true);
            lab.Runtime.Step();
            Eq(TextField.Highlight, Pills(lab).Single().Style.BackgroundColor, "selected, on the highlight");
        });

        run("MultilineTextField atoms: on any line, and a move between lines steps off them", () =>
        {
            var lab = new Lab(multiline: true);
            lab.Type("first line\n");
            lab.Edit.InsertAtom(lab.Text, Label, Chip);
            lab.Type(" second");
            lab.Runtime.Step();
            var pill = Pills(lab).Single();
            IsTrue(pill.Rect.Y - lab.View.Rect.Y > 1f, $"the pill is on the second line: {pill.Rect.Y - lab.View.Rect.Y}");
            lab.Edit.Cursor = lab.Edit.Mark = 4;   // "firs|t line"
            lab.Press(Key.Down);
            var atom = lab.Edit.Atoms[0];
            IsTrue(lab.Edit.Cursor == atom.Start || lab.Edit.Cursor == atom.End, $"below, off the atom: {lab.Edit.Cursor}");
        });

        // ── Growing with its text ─────────────────────────────────────────────

        run("TextField.FitRows: as tall as its lines from the minimum to the maximum, then it scrolls", () =>
        {
            var lab = new Lab(multiline: true, fit: (1, 4));
            Eq(lab.RowsTall(1), lab.View.Extent.Y, "empty, one row");
            lab.Type("one");
            lab.Press(Key.Enter, shift: true);
            lab.Type("two");
            lab.Press(Key.Enter);
            lab.Type("three");
            lab.Runtime.Step();
            Eq(lab.RowsTall(3), lab.View.Extent.Y, "three lines, three rows");
            for (int i = 0; i < 4; i++) { lab.Press(Key.Enter); lab.Type("more"); }
            lab.Runtime.Step();
            Eq(lab.RowsTall(4), lab.View.Extent.Y, "seven lines, the four rows at most");
            for (int i = 0; i < 30; i++) lab.Runtime.Step();
            IsTrue(lab.View.TargetViewOffset.Y > 0f, $"and it scrolls to the caret on the last: {lab.View.TargetViewOffset.Y}");

            var tall = new Lab(multiline: true, fit: (2, 4));
            Eq(tall.RowsTall(2), tall.View.Extent.Y, "empty, the minimum of two");
        });

        run("TextField.FitRows: the lines are the field's, wrapped at its width", () =>
        {
            const string words = "a sentence long enough that a field three hundred pixels wide has to wrap it onto more than one line";
            var lab = new Lab(words, multiline: true, fit: (1, 10));
            lab.Runtime.Step();
            var font = lab.Runtime.FontInScope();
            var style = TextLayer.StyleFromFont(lab.Runtime.Fonts, font, font.Scale);
            int lines = TextLayer.LinesFromText(lab.Runtime.Fonts, words, style, font.Scale, lab.View.Extent.X, TextWrap.Words).Length;
            IsTrue(lines > 1, $"the sentence wraps at {lab.View.Extent.X}: {lines} lines");
            Eq(lab.RowsTall(lines), lab.View.Extent.Y, "as many rows as the field draws lines");
        });

        // ── Submitting from many lines ──────────────────────────────────────

        run("MultilineTextField SubmitKey.Enter: Enter submits and keeps focus, Shift+Enter breaks the line", () =>
        {
            var lab = new Lab(multiline: true, submitKey: SubmitKey.Enter);
            lab.Type("hi");
            lab.Press(Key.Enter, shift: true);
            Eq("hi\n", lab.Value, "Shift+Enter is a line break");
            IsTrue(!lab.Last.Submitted, "and no submit");
            lab.Type("there");
            lab.Press(Key.Enter);
            Eq("hi\nthere", lab.Value, "Enter inserts nothing");
            IsTrue(lab.Last.Submitted, "it is reported as Submitted");
            IsTrue(lab.Runtime.IsFocused("field"), "and the field keeps focus, to be typed into again");
            lab.Runtime.Step();
            IsTrue(!lab.Last.Submitted, "once");
        });

        run("MultilineTextField SubmitKey.CtrlEnter: Ctrl+Enter submits, Enter breaks the line", () =>
        {
            var lab = new Lab(multiline: true, submitKey: SubmitKey.CtrlEnter);
            lab.Type("a");
            lab.Press(Key.Enter);
            Eq("a\n", lab.Value, "Enter is a line break");
            IsTrue(!lab.Last.Submitted, "and no submit");
            lab.Press(Key.Enter, ctrl: true);
            Eq("a\n", lab.Value, "Ctrl+Enter inserts nothing");
            IsTrue(lab.Last.Submitted, "it submits");

            var plain = new Lab(multiline: true);
            plain.Type("a");
            plain.Press(Key.Enter, ctrl: true);
            Eq("a\n", plain.Value, "with no SubmitKey, Ctrl+Enter breaks the line as before");
            IsTrue(!plain.Last.Submitted, "and nothing submits");
        });

        run("MultilineTextField SubmitKey: what is typed after the submit in the same frame is not in the text submitted", () =>
        {
            var lab = new Lab(multiline: true, submitKey: SubmitKey.Enter);
            lab.Runtime.ProcessEvent(new BibUiEvent { Kind = BibUiEventKind.Text, Char = 'a', CodePoint = 'a' });
            lab.Runtime.ProcessEvent(BibUiEvent.FromKey(Key.Enter, ctrl: false, shift: false));
            lab.Runtime.ProcessEvent(new BibUiEvent { Kind = BibUiEventKind.Text, Char = 'b', CodePoint = 'b' });
            lab.Runtime.Step();
            IsTrue(lab.Last.Submitted, "submitted");
            Eq("a", lab.Value, "the text as it was when Enter was pressed");
        });


        // ── Undo and redo ───────────────────────────────────────────────────

        run("TextField undo: a typed word is one step, and a space after it starts the next", () =>
        {
            var lab = new Lab();
            lab.Type("hello");
            lab.Type(" world");
            lab.Undo();
            Eq("hello", lab.Value, "Ctrl+Z takes back the second word, its space with it");
            Eq(5, lab.Edit.Cursor, "the caret where the word ended");
            lab.Undo();
            Eq("", lab.Value, "and again the first");
            lab.Press(Key.Y, ctrl: true);
            Eq("hello", lab.Value, "Ctrl+Y makes the first again");
            lab.Redo();
            Eq("hello world", lab.Value, "and Ctrl+Shift+Z the second");
            Eq(11, lab.Edit.Cursor, "the caret after it");
        });

        run("TextField undo: the caret and the selection come back with the text", () =>
        {
            var lab = new Lab("hello world");
            lab.Edit.Cursor = 11; lab.Edit.Mark = 6;   // "world" selected
            lab.Type("X");
            Eq("hello X", lab.Value, "typing replaced the selection");
            lab.Undo();
            Eq("hello world", lab.Value, "undone");
            Eq((11, 6), (lab.Edit.Cursor, lab.Edit.Mark), "and \"world\" selected as it was");
            lab.Redo();
            Eq("hello X", lab.Value, "redone");
            Eq((7, 7), (lab.Edit.Cursor, lab.Edit.Mark), "the caret after the X");
        });

        run("TextField undo: a caret move ends the typing step, and so does a delete", () =>
        {
            var lab = new Lab();
            lab.Type("ab");
            lab.Press(Key.Left);
            lab.Type("c");
            Eq("acb", lab.Value, "typed, moved, typed");
            lab.Undo();
            Eq("ab", lab.Value, "the c alone");
            lab.Undo();
            Eq("", lab.Value, "then the ab");

            // There and back is still a move: the caret lands where it was, and a new step starts.
            var back = new Lab();
            back.Type("ab");
            back.Press(Key.Left);
            back.Press(Key.Right);
            back.Type("c");
            back.Undo();
            Eq("ab", back.Value, "the c alone, after a move that came back");

            var deleting = new Lab();
            deleting.Type("abcd");
            deleting.Press(Key.Backspace);
            deleting.Press(Key.Backspace);
            deleting.Type("x");
            Eq("abx", deleting.Value, "typed, deleted two, typed");
            deleting.Undo();
            Eq("ab", deleting.Value, "the x");
            deleting.Undo();
            Eq("abcd", deleting.Value, "both Backspaces, as one step");
            Eq(4, deleting.Edit.Cursor, "the caret where they began");
            deleting.Undo();
            Eq("", deleting.Value, "the typing");
            IsTrue(!deleting.Edit.CanUndo, "nothing left to undo");
        });

        run("TextField undo: a new edit forgets what was undone", () =>
        {
            var lab = new Lab();
            lab.Type("one two");
            lab.Undo();
            lab.Type("!");
            lab.Redo();
            Eq("one!", lab.Value, "nothing to redo after typing");
            IsTrue(!lab.Edit.CanRedo, "CanRedo says so");
        });

        run("MultilineTextField undo: a line break is typing, and comes back out", () =>
        {
            var lab = new Lab(multiline: true);
            lab.Type("one");
            lab.Press(Key.Enter);
            lab.Type("two");
            Eq("one\ntwo", lab.Value, "two lines");
            lab.Undo();
            Eq("one", lab.Value, "the break and the line after it");
            lab.Redo();
            Eq("one\ntwo", lab.Value, "and back");
        });

        run("TextField undo: a change the app makes between frames forgets the history", () =>
        {
            var lab = new Lab();
            lab.Type("abc");
            lab.Text.ReplaceRange((0, 3), "xyz");   // the same length: noticed by its content
            lab.Undo();
            Eq("xyz", lab.Value, "the app's text is left alone");
            IsTrue(!lab.Edit.CanUndo, "and there is nothing to undo");

            lab.Type("!");
            lab.Text.ReplaceRange((0, (int)lab.Text.Length), "");
            lab.Edit.Cursor = lab.Edit.Mark = 0;
            lab.Undo();
            Eq("", lab.Value, "cleared by the app, it stays cleared");
        });

        run("TextField: cut copies what it cuts, even where the text after it moves over it", () =>
        {
            var lab = new Lab("hello world");
            string copied = "";
            lab.Runtime.ClipboardSet = t => copied = t;
            lab.Edit.Cursor = 0; lab.Edit.Mark = 6;   // "hello " selected
            lab.Press(Key.X, ctrl: true);
            Eq("world", lab.Value, "cut");
            Eq("hello ", copied, "the clipboard has what was cut");
            lab.Undo();
            Eq("hello world", lab.Value, "and undo puts it back");
        });

        run("TextField undo: a field that does not edit leaves Ctrl+Z to the app", () =>
        {
            var lab = new Lab("hello", events: TextField.SingleLineReadOnlyEvents);
            lab.Runtime.ProcessEvent(BibUiEvent.FromKey(Key.Z, ctrl: true, shift: false));
            lab.Runtime.Step();
            IsTrue(lab.CtrlZLeft, "the read-only field did not eat it");

            var editing = new Lab("hello");
            editing.Runtime.ProcessEvent(BibUiEvent.FromKey(Key.Z, ctrl: true, shift: false));
            editing.Runtime.Step();
            IsTrue(!editing.CtrlZLeft, "an editing field takes it");
        });
    }
}
