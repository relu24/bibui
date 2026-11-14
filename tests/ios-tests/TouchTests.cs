using Bibui.Core;
using Bibui.Core.Runtime;
using Bibui.Core.Runtime.Platform;
using Bibui.Platform.iOS;

namespace Bibui.IosTests;

/// <summary>A finger's touches as the runtime hears them: a tap, a scroll and its fling, a drag across, a hold, a pen.</summary>
internal static class TouchTests
{
    private sealed class Lab
    {
        public readonly List<WindowEvent> Events = [];
        public readonly TouchGesture Touch;
        public Lab() => Touch = new TouchGesture(Events.Add);

        public string Take()
        {
            var s = string.Join(" ", Events.Select(Describe));
            Events.Clear();
            return s;
        }
    }

    private static string Describe(WindowEvent e) => e.Kind switch
    {
        WindowEventKind.MouseMove => $"move:{e.X:0},{e.Y:0}",
        WindowEventKind.MouseDown => "down:" + e.Button,
        WindowEventKind.MouseUp => "up:" + e.Button,
        WindowEventKind.Scroll => $"scroll:{e.ScrollX:0.###},{e.ScrollY:0.###}",
        _ => e.Kind.ToString(),
    };

    public static void Register(Harness t)
    {
        t.Run("touch: a tap is a click where the finger landed, said to be a finger's", () =>
        {
            var lab = new Lab();
            lab.Touch.Began(100f, 200f, 0.0);
            lab.Touch.Moved(104f, 203f, 0.05);   // inside the slop: still a tap
            Assert.Eq("", lab.Take(), "nothing until it is known what the touch is");
            lab.Touch.Ended(104f, 203f, 0.1);
            Assert.True(lab.Events.All(e => e.Pointer == PointerKind.Touch), "every event a finger's");
            Assert.Eq("move:100,200 down:Left up:Left", lab.Take());
        });

        t.Run("touch: a drag up scrolls the page with the finger, from past the slop, pressing nothing", () =>
        {
            var lab = new Lab();
            lab.Touch.Began(100f, 300f, 0.0);
            lab.Touch.Moved(100f, 280f, 0.05);   // past the slop: scrolling, from here
            Assert.Eq("", lab.Take(), "the slop itself is no jump");
            lab.Touch.Moved(100f, 248f, 0.1);
            // A finger up 32 points is a wheel notch down: ScrollY -1 is +32 px of offset, the content up.
            Assert.Eq("scroll:-0,-1", lab.Take());
        });

        t.Run("touch: a flick goes on scrolling after the finger lifts, slowing, then stops", () =>
        {
            var lab = new Lab();
            lab.Touch.Began(100f, 600f, 0.0);
            for (int i = 1; i <= 6; i++) lab.Touch.Moved(100f, 600f - 40f * i, i * 0.016);
            lab.Touch.Ended(100f, 340f, 0.112);
            lab.Take();
            Assert.True(lab.Touch.NeedsTicks, "the fling keeps the display link running");
            lab.Touch.Tick(0.128);
            float first = lab.Events.Sum(e => e.ScrollY);
            lab.Take();
            lab.Touch.Tick(0.5);
            lab.Take();
            lab.Touch.Tick(0.516);
            float later = lab.Events.Sum(e => e.ScrollY);
            lab.Take();
            Assert.True(first < 0f && later < 0f, "still scrolling the way the finger went");
            Assert.True(MathF.Abs(later) < MathF.Abs(first), $"slower each frame ({first} then {later})");
            lab.Touch.Tick(10.0);
            Assert.True(!lab.Touch.NeedsTicks, "and it stops");
        });

        t.Run("touch: a finger that stopped before lifting flings nothing", () =>
        {
            var lab = new Lab();
            lab.Touch.Began(100f, 600f, 0.0);
            for (int i = 1; i <= 5; i++) lab.Touch.Moved(100f, 600f - 40f * i, i * 0.016);
            lab.Touch.Ended(100f, 400f, 0.5);   // held still for most of half a second
            lab.Take();
            Assert.True(!lab.Touch.NeedsTicks, "no fling");
        });

        t.Run("touch: a touch during a fling stops it, and is no tap on what passed under it", () =>
        {
            var lab = new Lab();
            lab.Touch.Began(100f, 600f, 0.0);
            for (int i = 1; i <= 6; i++) lab.Touch.Moved(100f, 600f - 40f * i, i * 0.016);
            lab.Touch.Ended(100f, 360f, 0.1);
            lab.Touch.Tick(0.12);
            lab.Take();
            lab.Touch.Began(100f, 360f, 0.2);
            lab.Touch.Ended(100f, 360f, 0.25);
            lab.Touch.Tick(0.3);
            Assert.Eq("", lab.Take(), "stopped, and nothing clicked");
        });

        t.Run("touch: a drag across presses what it started on and drags it, as a slider wants", () =>
        {
            var lab = new Lab();
            lab.Touch.Began(100f, 100f, 0.0);
            lab.Touch.Moved(115f, 102f, 0.05);
            Assert.Eq("move:100,100 down:Left move:115,102", lab.Take());
            lab.Touch.Moved(160f, 104f, 0.1);
            lab.Touch.Ended(170f, 104f, 0.15);
            Assert.Eq("move:160,104 move:170,104 up:Left", lab.Take());
        });

        t.Run("touch: a finger held still is a right click, once; lifting it then does nothing more", () =>
        {
            var lab = new Lab();
            lab.Touch.Began(50f, 60f, 1.0);
            lab.Touch.Tick(1.3);
            Assert.Eq("", lab.Take(), "not yet");
            lab.Touch.Tick(1.55);
            Assert.Eq("move:50,60 down:Right up:Right", lab.Take());
            lab.Touch.Tick(2.0);
            lab.Touch.Moved(80f, 60f, 2.1);
            lab.Touch.Ended(80f, 60f, 2.2);
            Assert.Eq("", lab.Take());
        });

        t.Run("touch: a pen presses where it lands and drags, said to be a pen's", () =>
        {
            var lab = new Lab();
            lab.Touch.Began(10f, 20f, 0.0, PointerKind.Pen);
            lab.Touch.Moved(12f, 30f, 0.02);
            lab.Touch.Ended(12f, 31f, 0.04);
            Assert.True(lab.Events.All(e => e.Pointer == PointerKind.Pen), "every event a pen's");
            Assert.Eq("move:10,20 down:Left move:12,30 move:12,31 up:Left", lab.Take());
        });

        t.Run("touch: through the runtime, a finger dragged up moves a scrolling page's content up as far", () =>
        {
            var runtime = BibuiRuntime.Create();
            var window = new WindowFrame(400, 800, 1f, 60f);
            Box? page = null;
            void Frame(List<WindowEvent> events)
            {
                runtime.BeginBuild(window, events);
                page = runtime.BoxFromId("page", InteractionKinds.ViewScrollY | InteractionKinds.ClampY | InteractionKinds.Clip);
                page.ChildLayoutAxis = LayoutAxis.Y;
                page.Sized(Size.Fill, Size.Fill);
                page.AllowOverflowY = true;
                using (runtime.Parent(page)) runtime.Box().Sized(Size.Fill, Size.Px(5000f));
                runtime.InteractionsFor(page);
                runtime.EndBuild();
            }
            Frame([]);
            Frame([]);
            var lab = new Lab();
            lab.Touch.Began(200f, 600f, 0.0);
            lab.Touch.Moved(200f, 588f, 0.05);   // past the slop
            lab.Touch.Moved(200f, 488f, 0.10);   // 100 points up
            Frame([.. lab.Events]);
            Assert.Eq(100f, page!.TargetViewOffset.Y, "the content went up with the finger: 100 px further down the page");
        });

        t.Run("touch: through the runtime, the content is under the finger in the frame that moved it, not eased after it", () =>
        {
            var runtime = BibuiRuntime.Create();
            var window = new WindowFrame(400, 800, 1f, 60f);
            Box? page = null, content = null;
            void Frame(List<WindowEvent> events)
            {
                runtime.BeginBuild(window, events);
                page = runtime.BoxFromId("page", InteractionKinds.ViewScrollY | InteractionKinds.ClampY | InteractionKinds.Clip);
                page.ChildLayoutAxis = LayoutAxis.Y;
                page.Sized(Size.Fill, Size.Fill);
                page.AllowOverflowY = true;
                using (runtime.Parent(page)) content = runtime.Box().Sized(Size.Fill, Size.Px(5000f));
                runtime.InteractionsFor(page);
                runtime.EndBuild();
            }
            Frame([]);
            Frame([]);
            float top = content!.Rect.Y;
            var lab = new Lab();
            lab.Touch.Began(200f, 600f, 0.0);
            lab.Touch.Moved(200f, 588f, 0.05);
            lab.Touch.Moved(200f, 488f, 0.10);   // 100 points up
            Frame([.. lab.Events]);
            Assert.Eq(100f, page!.ViewOffset.Y, "the view is where the finger put it");
            Assert.Eq(top - 100f, content.Rect.Y, "and laid out there in the same frame");
            lab.Touch.Ended(200f, 488f, 0.5);   // held still before lifting: no fling
            lab.Events.Clear();
            lab.Touch.Began(200f, 100f, 1.0);
            lab.Touch.Moved(200f, 112f, 1.05);
            lab.Touch.Moved(200f, 400f, 1.10);   // far down: past the top
            Frame([.. lab.Events]);
            Assert.Eq(0f, page.ViewOffset.Y, "never past the top it is clamped to");
        });

        t.Run("touch: a drag across on what scrolls across scrolls it, pressing nothing, and keeps to across", () =>
        {
            var lab = new Lab();
            lab.Touch.ScrollsAcross = (x, y) => y < 150f;   // a strip across the top scrolls that way
            lab.Touch.Began(300f, 100f, 0.0);
            lab.Touch.Moved(285f, 102f, 0.05);   // past the slop, leftwards
            Assert.Eq("", lab.Take(), "the slop itself is no jump");
            lab.Touch.Moved(253f, 110f, 0.1);    // 32 points left, 8 down
            Assert.Eq("scroll:1,0", lab.Take(), "the content follows the finger left, and not down");
            lab.Touch.Ended(253f, 110f, 0.15);
            lab.Touch.Tick(0.2);
            Assert.True(lab.Events.All(e => e.Kind == WindowEventKind.Scroll && e.ScrollY == 0f), "nor does its fling");
        });

        t.Run("touch: a drag across elsewhere still drags, and a drag up keeps to up", () =>
        {
            var lab = new Lab();
            lab.Touch.ScrollsAcross = (x, y) => y < 150f;
            lab.Touch.Began(100f, 400f, 0.0);
            lab.Touch.Moved(115f, 402f, 0.05);
            Assert.Eq("move:100,400 down:Left move:115,402", lab.Take(), "a slider below the strip is dragged");
            lab.Touch.Ended(115f, 402f, 0.1);
            lab.Take();
            lab.Touch.Began(100f, 400f, 1.0);
            lab.Touch.Moved(100f, 388f, 1.05);
            lab.Touch.Moved(108f, 356f, 1.1);   // 32 up, 8 across
            Assert.Eq("scroll:-0,-1", lab.Take(), "the page up, nothing under it nudged across");
        });

        t.Run("touch: through the runtime, a finger across a code block wider than its box scrolls it, and not beside it", () =>
        {
            var runtime = BibuiRuntime.Create();
            var window = new WindowFrame(400, 800, 1f, 60f);
            Box? code = null;
            void Frame(List<WindowEvent> events)
            {
                runtime.BeginBuild(window, events);
                var page = runtime.BeginParent(runtime.Column().Sized(Size.Fill, Size.Fill));
                code = runtime.BoxFromId("code", InteractionKinds.ViewScrollX | InteractionKinds.ClampX | InteractionKinds.Clip);
                code.ChildLayoutAxis = LayoutAxis.X;
                code.Sized(Size.Fill, Size.Px(100f));
                code.AllowOverflowX = true;
                using (runtime.Parent(code)) runtime.Box().Sized(Size.Px(1000f), Size.Px(100f));
                runtime.InteractionsFor(code);
                runtime.EndParent(page);
                runtime.EndBuild();
            }
            Frame([]);
            Frame([]);
            Assert.True(runtime.ScrollsAcrossAt(200f, 50f), "on the code block, which holds more than it shows");
            Assert.True(!runtime.ScrollsAcrossAt(200f, 300f), "not below it");
            var lab = new Lab();
            lab.Touch.ScrollsAcross = runtime.ScrollsAcrossAt;
            lab.Touch.Began(300f, 50f, 0.0);
            lab.Touch.Moved(288f, 50f, 0.05);    // past the slop
            lab.Touch.Moved(188f, 50f, 0.10);    // 100 points left
            Frame([.. lab.Events]);
            Assert.Eq(100f, code!.TargetViewOffset.X, "the code went left with the finger");
        });

        t.Run("touch: a touch the system takes lets go of what it dragged, and does nothing else", () =>
        {
            var lab = new Lab();
            lab.Touch.Began(100f, 100f, 0.0);
            lab.Touch.Moved(130f, 100f, 0.05);
            lab.Take();
            lab.Touch.Cancelled();
            Assert.Eq("up:Left", lab.Take());
            lab.Touch.Began(5f, 5f, 1.0);
            lab.Touch.Cancelled();
            lab.Touch.Tick(2.0);
            Assert.Eq("", lab.Take(), "a pending touch taken away is not held");
        });
    }
}
