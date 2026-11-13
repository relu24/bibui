using Bibui.Core;
using Bibui.Core.Runtime;
using Bibui.Core.Runtime.Platform;
using Bibui.Core.Theming;

/// <summary>Splitter: what a drag on the band makes of the pane before it, checked against the laid-out panes.</summary>
static class SplitterTests
{
    const float Min = 100f, Max = 400f, Reset = 250f;

    static void Eq<T>(T expected, T actual, string message)
    {
        if (!Equals(expected, actual)) throw new Exception($"{message}: expected {expected} but got {actual}");
    }

    static void Near(double expected, double actual, double tolerance, string message)
    {
        if (Math.Abs(expected - actual) > tolerance) throw new Exception($"{message}: expected {expected} ± {tolerance} but got {actual}");
    }

    /// <summary>Two panes in a 600×600 surface, either side of a splitter, the first 200 px to start with and sized from what the splitter reports.</summary>
    sealed class Lab
    {
        public float Size = 200f;
        public readonly BibuiRuntime Runtime = BibuiRuntime.Create();

        public Lab(LayoutAxis axis = LayoutAxis.X)
        {
            Runtime.SetBuild(() =>
            {
                var split = Runtime.BoxFromId("split").Sized(Bibui.Core.Size.Fill, Bibui.Core.Size.Fill);
                split.ChildLayoutAxis = axis;
                using (Runtime.Parent(split))
                {
                    var first = Runtime.BoxFromId("first");   // sized once the splitter has said how large
                    Size = Runtime.Splitter("divider", Size, Min, Max, axis, reset: Reset).Size;
                    Runtime.BoxFromId("second").Sized(Bibui.Core.Size.Fill, Bibui.Core.Size.Fill);
                    if (axis == LayoutAxis.X) first.Sized(Bibui.Core.Size.Px(Size), Bibui.Core.Size.Fill);
                    else first.Sized(Bibui.Core.Size.Fill, Bibui.Core.Size.Px(Size));
                }
                return split;
            }, ThemeRegistry.Load("bibui-dark"), TestBuild.Window(600, 600, 1f));
            Frame();
            Frame();   // laid out: the band has its rect
        }

        public void Frame(params WindowEvent[] events) => Runtime.Step([.. events]);
        public Box Band => (Box)Runtime.FindById("divider")!;
        public float First => ((Box)Runtime.FindById("first")!).Extent.X;

        public static WindowEvent Down(float x, float y) => WindowEvent.Mouse(WindowEventKind.MouseDown, x, y, MouseButton.Left);
        public static WindowEvent Move(float x, float y) => WindowEvent.Mouse(WindowEventKind.MouseMove, x, y, MouseButton.Left);
        public static WindowEvent Up(float x, float y) => WindowEvent.Mouse(WindowEventKind.MouseUp, x, y, MouseButton.Left);
    }

    public static void Register(Action<string, Action> run)
    {
        run("Splitter: a drag moves the pane before it by the pointer's travel, wherever on the band it was pressed", () =>
        {
            var lab = new Lab();
            Near(200f, lab.Band.Rect.X, 0.01, "the band after the first pane");
            Near(Splitter.Thickness, lab.Band.Extent.X, 0.01, "as thick as the band");
            lab.Frame(Lab.Down(201f, 100f));
            Eq(200f, lab.Size, "pressed, not moved");
            lab.Frame(Lab.Move(251f, 140f));
            Eq(250f, lab.Size, "50 px right, 50 px larger: the cross axis moves nothing");
            Near(250f, lab.First, 0.01, "and the first pane laid out at it, in the same frame");
            Near(250f, lab.Band.Rect.X, 0.01, "the band beside it, still under the pointer where it was pressed");
            lab.Frame(Lab.Move(171f, 140f));
            lab.Frame(Lab.Up(171f, 140f));
            Eq(170f, lab.Size, "back 80 px, and let go");
            lab.Frame(Lab.Move(300f, 100f));
            lab.Frame();
            Eq(170f, lab.Size, "the pointer moving after the release moves nothing");
        });

        run("Splitter: the size stays between the bounds, and past one waits there for the pointer to come back", () =>
        {
            var lab = new Lab();
            lab.Frame(Lab.Down(204f, 100f));
            lab.Frame(Lab.Move(590f, 100f));
            Eq(Max, lab.Size, "dragged past the maximum");
            lab.Frame(Lab.Move(10f, 100f));
            Eq(Min, lab.Size, "and past the minimum");
            lab.Frame(Lab.Move(74f, 100f));
            Eq(Min, lab.Size, "64 px back, still short of where the minimum was reached");
            lab.Frame(Lab.Move(224f, 100f));
            Eq(220f, lab.Size, "past it: the pointer's travel since the press again");
            lab.Frame(Lab.Up(224f, 100f));

            var given = new Lab { Size = 900f };
            given.Frame();
            Eq(Max, given.Size, "given more than the maximum, untouched: the maximum");
        });

        run("Splitter: a press, a drag and the release in one frame move it as far as they travelled", () =>
        {
            var lab = new Lab();
            lab.Frame(Lab.Down(204f, 100f), Lab.Move(244f, 100f), Lab.Move(284f, 100f), Lab.Up(284f, 100f));
            Eq(280f, lab.Size, "the whole gesture in one frame");
            lab.Frame();
            Near(280f, lab.First, 0.01, "and laid out");
            lab.Frame(Lab.Down(284f, 100f), Lab.Up(234f, 100f));
            Eq(230f, lab.Size, "a press and a release elsewhere, nothing between");
        });

        run("Splitter: a double press resets it", () =>
        {
            var lab = new Lab();
            lab.Frame(Lab.Down(204f, 100f), Lab.Move(354f, 100f), Lab.Up(354f, 100f));
            Eq(350f, lab.Size, "dragged");
            lab.Frame(Lab.Down(354f, 100f), Lab.Up(354f, 100f));
            Eq(350f, lab.Size, "one press: nothing");
            lab.Frame(Lab.Down(354f, 100f), Lab.Up(354f, 100f));
            Eq(Reset, lab.Size, "the second: the reset");
        });

        run("Splitter: the pointer is the resize shape for its axis while the band is under it or held", () =>
        {
            var lab = new Lab();
            Eq(CursorShape.Default, lab.Runtime.Cursor, "the pointer elsewhere");
            lab.Frame(WindowEvent.Mouse(WindowEventKind.MouseMove, 204f, 100f, MouseButton.Unknown));
            Eq(CursorShape.ResizeHorizontal, lab.Runtime.Cursor, "over the band");
            lab.Frame(Lab.Down(204f, 100f), Lab.Move(500f, 400f));
            Eq(CursorShape.ResizeHorizontal, lab.Runtime.Cursor, "held, the pointer off the band");
            lab.Frame(Lab.Up(500f, 400f));
            lab.Frame(WindowEvent.Mouse(WindowEventKind.MouseMove, 520f, 400f, MouseButton.Unknown));
            Eq(CursorShape.Default, lab.Runtime.Cursor, "let go, and away");

            var rows = new Lab(LayoutAxis.Y);
            Near(200f, rows.Band.Rect.Y, 0.01, "one above the other: the band under the first pane");
            rows.Frame(WindowEvent.Mouse(WindowEventKind.MouseMove, 300f, 204f, MouseButton.Unknown));
            Eq(CursorShape.ResizeVertical, rows.Runtime.Cursor, "over it, the vertical shape");
            rows.Frame(Lab.Down(300f, 204f), Lab.Move(300f, 264f), Lab.Up(300f, 264f));
            Eq(260f, rows.Size, "and dragged down, along Y");
        });
    }
}
