using Bibui.Core;
using Bibui.Core.Runtime;
using Bibui.Core.Runtime.Platform;
using Bibui.Core.TextEdit;

/// <summary>
/// What a phone's window needs from the runtime, as a desktop's sends it: the
/// edges the system covers, which field wants the keyboard and where its caret
/// is, an input method's composition and corrections, and whether a pointer
/// was a finger. No window: the events are the ones a platform would send.
/// </summary>
static class TextInputTests
{
    static void Eq<T>(T expected, T actual, string message)
    {
        if (!Equals(expected, actual)) throw new Exception($"{message}: expected {expected} but got {actual}");
    }

    static void IsTrue(bool value, string message)
    {
        if (!value) throw new Exception(message);
    }

    /// <summary>A field, single or multi-line, in a 300 px parent, and a "pad" beside it to hover; the field focused.</summary>
    sealed class Lab
    {
        public readonly BibuiRuntime Runtime = BibuiRuntime.Create();
        public readonly BibuiStr Text;
        public readonly TextEditState Edit = new();
        public Interaction Field, Pad;
        public PointerKind SeenPointer;

        public Lab(string initial = "", bool multiline = false, uint events = uint.MaxValue)
        {
            Text = BibuiStr.FromStrLit(initial);
            Edit.Cursor = Edit.Mark = initial.Length;
            Runtime.SetBuild(() =>
            {
                var parent = Runtime.BoxFromId("parent");
                parent.ChildLayoutAxis = LayoutAxis.Y;
                parent.Sized(Size.Px(300f), Size.Px(260f));
                using (Runtime.Parent(parent))
                {
                    if (multiline)
                        using (Runtime.SizeY(TextField.Rows(Runtime, 3)))
                            Field = Runtime.MultilineTextField("field", Text, Edit,
                                events == uint.MaxValue ? TextField.MultiLineEvents : events).Interaction;
                    else
                        Field = Runtime.TextField("field", Text, Edit,
                            events == uint.MaxValue ? TextField.SingleLineEvents : events).Interaction;
                    var pad = Runtime.BoxFromId("pad", InteractionKinds.LeftPress).Sized(Size.Px(100f), Size.Px(100f));
                    Pad = Runtime.InteractionsFor(pad);
                }
                foreach (var ev in Runtime.UnconsumedEvents)
                    if (ev.Kind is BibUiEventKind.MouseDown or BibUiEventKind.MouseUp) SeenPointer = ev.Pointer;
                return parent;
            }, TestBuild.Window(400, 300));
            Runtime.Focus("field");
            Runtime.Step();
            Runtime.Step();
        }

        public string Value => Text.ToString();
        public Box View => (Box)Runtime.FindById("field")!;

        public void Frame(params WindowEvent[] events) => Runtime.Step([.. events]);

        public void Type(string chars) => Frame([.. chars.EnumerateRunes().Select(WindowEvent.Text)]);

        // The words the field shows, its lines joined: the text, or the text with a composition in it.
        public string Shown
        {
            get
            {
                var all = new System.Text.StringBuilder();
                Walk(View);
                return all.ToString();

                void Walk(UiNode node)
                {
                    if (node is Text t) all.Append(t.Content);
                    for (var c = node.FirstChild; c is not null; c = c.Next == c ? null : c.Next) Walk(c);
                }
            }
        }
    }

    public static void Register(Action<string, Action> run)
    {
        // ── Insets ──────────────────────────────────────────────────────────

        run("Insets: the window's safe area and keyboard reach the runtime, the keyboard over the home bar", () =>
        {
            var window = TestBuild.Window(390, 844, 3f) with { SafeArea = new EdgeInsets(47f, 0f, 34f, 0f) };
            var runtime = TestBuild.Launch(rt => rt.Box().Sized(Size.Fill, Size.Fill), window);
            Eq(new EdgeInsets(47f, 0f, 34f, 0f), runtime.SafeArea, "the safe area");
            Eq(0f, runtime.KeyboardHeight, "no keyboard");
            Eq(runtime.SafeArea, runtime.Insets, "without a keyboard, the insets are the safe area");

            runtime.SetWindow(window with { KeyboardHeight = 336f });
            runtime.Step();
            Eq(336f, runtime.KeyboardHeight, "the keyboard");
            Eq(new EdgeInsets(47f, 0f, 336f, 0f), runtime.Insets, "the keyboard covers the home bar's inset");
            Eq(TestBuild.Window(390, 844, 3f), TestBuild.Window(390, 844, 3f) with { SafeArea = EdgeInsets.Zero }, "a desktop's frame has none");
        });

        run("Insets: a negative or non-finite safe area or keyboard is refused", () =>
        {
            var runtime = BibuiRuntime.Create();
            foreach (var bad in new[]
            {
                TestBuild.DefaultWindow with { KeyboardHeight = -1f },
                TestBuild.DefaultWindow with { KeyboardHeight = float.NaN },
                TestBuild.DefaultWindow with { SafeArea = new EdgeInsets(0f, 0f, float.PositiveInfinity, 0f) },
                TestBuild.DefaultWindow with { SafeArea = new EdgeInsets(-2f, 0f, 0f, 0f) },
            })
            {
                bool threw = false;
                try { runtime.BeginBuild(bad); } catch (ArgumentOutOfRangeException) { threw = true; }
                IsTrue(threw, $"refused: {bad}");
            }
        });

        // ── Pointer kind ────────────────────────────────────────────────────

        run("Pointer kind: a touch says so on its events and on the runtime; a mouse after it, again", () =>
        {
            var lab = new Lab();
            Eq(PointerKind.Mouse, lab.Runtime.PointerKind, "a mouse until a pointer says otherwise");
            lab.Frame(WindowEvent.Mouse(WindowEventKind.MouseDown, 350f, 100f, MouseButton.Left, pointer: PointerKind.Touch),
                WindowEvent.Mouse(WindowEventKind.MouseUp, 350f, 100f, MouseButton.Left, pointer: PointerKind.Touch));
            Eq(PointerKind.Touch, lab.SeenPointer, "the press and release were a finger's");
            Eq(PointerKind.Touch, lab.Runtime.PointerKind, "the last pointer was a finger");
            lab.Frame(WindowEvent.Mouse(WindowEventKind.MouseMove, 50f, 50f, MouseButton.Left));
            Eq(PointerKind.Mouse, lab.Runtime.PointerKind, "then a mouse moved");
        });

        run("Pointer kind: a finger lifted leaves nothing hot; a mouse let go stays over what it was on", () =>
        {
            var lab = new Lab();
            float x = lab.Runtime.GetBounds("pad").X + 50f, y = lab.Runtime.GetBounds("pad").Y + 50f;
            lab.Frame(WindowEvent.Mouse(WindowEventKind.MouseDown, x, y, MouseButton.Left, pointer: PointerKind.Touch),
                WindowEvent.Mouse(WindowEventKind.MouseUp, x, y, MouseButton.Left, pointer: PointerKind.Touch));
            IsTrue(lab.Pad.Clicked, "the tap clicked the pad");
            lab.Frame();
            IsTrue(!lab.Pad.Hovering, "after the tap, the pad is not hovered");

            lab.Frame(WindowEvent.Mouse(WindowEventKind.MouseDown, x, y, MouseButton.Left),
                WindowEvent.Mouse(WindowEventKind.MouseUp, x, y, MouseButton.Left));
            lab.Frame();
            IsTrue(lab.Pad.Hovering, "after a click, the mouse is still over the pad");
        });

        // ── Text input ──────────────────────────────────────────────────────

        run("Text input: a focused field that edits asks for it, its caret in the window; none once it lets go", () =>
        {
            var lab = new Lab("abc");
            var input = lab.Runtime.TextInput;
            IsTrue(input is not null, "the focused field asks for text input");
            Eq("field", input!.Id, "the field's id");
            IsTrue(!input.Multiline, "a single line");
            IsTrue(ReferenceEquals(lab.Text, input.Text), "the field's own text");
            Eq((3, 3), (input.Cursor, input.Mark), "the caret at the end");
            var view = lab.View;
            IsTrue(input.Caret.Left > view.Rect.X + 5f && input.Caret.Right < view.Rect.X + view.Extent.X, "the caret is after the text, in the field");
            IsTrue(input.Caret.Top >= view.Rect.Y - 0.5f && input.Caret.Bottom <= view.Rect.Y + view.Extent.Y + 0.5f, "and inside it from top to bottom");
            IsTrue(input.Caret.Height > 8f, "a line tall");

            lab.Frame(WindowEvent.KeyPress(Key.Escape));
            Eq<TextInput?>(null, lab.Runtime.TextInput, "Escape ends the edit: no text input");
        });

        run("Text input: the same instance while nothing changes, a new one when the caret moves", () =>
        {
            var lab = new Lab("abc");
            var first = lab.Runtime.TextInput;
            lab.Frame();
            IsTrue(ReferenceEquals(first, lab.Runtime.TextInput), "nothing changed: the same");
            lab.Frame(WindowEvent.KeyPress(Key.Left));
            IsTrue(!ReferenceEquals(first, lab.Runtime.TextInput), "the caret moved: a new one");
            Eq(2, lab.Runtime.TextInput!.Cursor, "with the caret where it went");
        });

        run("Text input: the caret is where it is going, not where it glides through", () =>
        {
            var lab = new Lab("abc");
            lab.Frame(WindowEvent.KeyPress(Key.Home));
            float at = lab.Runtime.TextInput!.Caret.Left;
            for (int i = 0; i < 60; i++) lab.Frame();
            Eq(lab.Runtime.TextInput!.Caret.Left, at, "the frame after the move already says where it ends");
        });

        run("Text input: a field that only selects, or one not focused, asks for none", () =>
        {
            var readOnly = new Lab("abc", events: TextField.SingleLineReadOnlyEvents);
            Eq<TextInput?>(null, readOnly.Runtime.TextInput, "a read-only field has focus but takes no typing");
            var unfocused = new Lab("abc");
            var pad = unfocused.Runtime.GetBounds("pad");
            unfocused.Frame(WindowEvent.Mouse(WindowEventKind.MouseDown, pad.X + 50f, pad.Y + 50f, MouseButton.Left),
                WindowEvent.Mouse(WindowEventKind.MouseUp, pad.X + 50f, pad.Y + 50f, MouseButton.Left));
            Eq<TextInput?>(null, unfocused.Runtime.TextInput, "a press elsewhere took the focus: no text input");
        });

        run("Text input: a multi-line field says so, its caret on the line it is on", () =>
        {
            var lab = new Lab("one\ntwo", multiline: true);
            var input = lab.Runtime.TextInput!;
            IsTrue(input.Multiline, "multi-line");
            lab.Frame(WindowEvent.KeyPress(Key.Up));
            IsTrue(lab.Runtime.TextInput!.Caret.Top < input.Caret.Top, "the first line's caret is above the second's");
        });

        // ── Composition ─────────────────────────────────────────────────────

        run("Composition: shown at the caret and not in the text, until committed as typing", () =>
        {
            var lab = new Lab("ab");
            lab.Frame(WindowEvent.KeyPress(Key.Left));
            lab.Frame(WindowEvent.Compose("かな", 2, 2));
            Eq("ab", lab.Value, "the text holds none of it");
            Eq("aかなb", lab.Shown, "the field shows it at the caret");
            Eq(new Composition("かな", 2, 2), lab.Runtime.Composition, "the runtime holds it");
            float caretWithComposition = lab.Runtime.TextInput!.Caret.Left;

            lab.Frame(WindowEvent.Compose("", 0, 0), WindowEvent.Text(new System.Text.Rune('仮')), WindowEvent.Text(new System.Text.Rune('名')));
            Eq("a仮名b", lab.Value, "committed: typed into the text");
            Eq<Composition?>(null, lab.Runtime.Composition, "and over");
            Eq("a仮名b", lab.Shown, "shown once");
            IsTrue(caretWithComposition > lab.Runtime.GetBounds("field").X, "the caret stood after the composition");
        });

        run("Composition: in place of the selection while it lasts, and dropped when the field lets go", () =>
        {
            var lab = new Lab("hello");
            lab.Frame(WindowEvent.KeyPress(Key.A, KeyModifiers.Ctrl));
            lab.Frame(WindowEvent.Compose("é", 1, 1));
            Eq("é", lab.Shown, "the selection is covered by the composition");
            Eq("hello", lab.Value, "and still in the text");
            lab.Frame(WindowEvent.KeyPress(Key.Escape));
            Eq<Composition?>(null, lab.Runtime.Composition, "focus left the field: the composition with it");
            lab.Frame();
            Eq("hello", lab.Shown, "the next frame shows the text as it was");
        });

        run("Composition: an empty field shows it, not its placeholder", () =>
        {
            var lab = new Lab("");
            lab.Frame(WindowEvent.Compose("ni", 2, 2));
            Eq("ni", lab.Shown, "the composition");
            lab.Frame(WindowEvent.Compose("", 0, 0));
            Eq("", lab.Value, "taken back: nothing typed");
        });

        run("Composition: a multi-line field shows it on the caret's line", () =>
        {
            var lab = new Lab("one\ntwo", multiline: true);
            lab.Frame(WindowEvent.Compose("!", 1, 1));
            Eq("onetwo!", lab.Shown, "after the second line's text (each line a text of its own)");
            Eq("one\ntwo", lab.Value, "not in the text");
        });

        // ── Corrections ─────────────────────────────────────────────────────

        run("Delete surrounding: a correction takes back the word before the caret and types its own", () =>
        {
            var lab = new Lab("I teh");
            lab.Frame(WindowEvent.DeleteSurrounding(3, 0), WindowEvent.Text(new System.Text.Rune('t')),
                WindowEvent.Text(new System.Text.Rune('h')), WindowEvent.Text(new System.Text.Rune('e')));
            Eq("I the", lab.Value, "corrected");
            Eq(5, lab.Edit.Cursor, "the caret after it");
        });

        run("Delete surrounding: after the caret too, the selection kept; never half a surrogate pair", () =>
        {
            var lab = new Lab("abcdef");
            lab.Edit.Cursor = 2; lab.Edit.Mark = 4;   // "cd" selected
            lab.Frame(WindowEvent.DeleteSurrounding(1, 1));
            Eq("acdf", lab.Value, "one before and one after the selection");
            Eq((1, 3), (lab.Edit.Cursor, lab.Edit.Mark), "the selection moved with what went before it");

            var emoji = new Lab("a😀");
            emoji.Frame(WindowEvent.DeleteSurrounding(1, 0));
            Eq("a", emoji.Value, "the whole emoji, not its low half");
        });

        run("Delete surrounding: a field that only selects leaves the text alone", () =>
        {
            var lab = new Lab("abc", events: TextField.SingleLineReadOnlyEvents);
            lab.Frame(WindowEvent.DeleteSurrounding(2, 0));
            Eq("abc", lab.Value, "unchanged");
        });
    }
}
