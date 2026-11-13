using System.Text;
using Bibui.Core;
using Bibui.Core.Runtime;
using Bibui.Core.TextEdit;
using Bibui.Core.Theming;

/// <summary>InputTokens and SliderTokens: read from a theme file, and what a field and a slider draw with them.</summary>
static class ControlTokensTests
{
    static void Eq<T>(T expected, T actual, string message)
    {
        if (!Equals(expected, actual)) throw new Exception($"{message}: expected {expected} but got {actual}");
    }

    static ThemeTokens Parse(string json) => ThemeFile.Parse(Encoding.UTF8.GetBytes(json), "controls.json").Resolve();

    static int Count(UiNode node)
    {
        int n = 0;
        for (var c = node.FirstChild; c is not null; c = c.Next) n++;
        return n;
    }

    // The slider "s" and the field frame "f", built once under the theme and laid out.
    static (Box Track, Box Frame) Build(ThemeTokens theme)
    {
        var runtime = BibuiRuntime.Create();
        var text = new BibuiStr(8);
        var edit = new TextEditState();
        Box frame = null!;
        runtime.SetBuild(() =>
        {
            var column = runtime.BeginParent(runtime.Column().Sized(Bibui.Core.Size.Px(300f)));
            runtime.Slider("s", 0.5f);
            frame = runtime.Box();
            frame.SizeX = SemanticSize.ParentPct(1f);
            TextField.InputStyle(runtime, frame, focused: false);
            frame.SizeY = SemanticSize.ChildrenSum();
            using (runtime.Parent(frame)) runtime.TextField("f", text, edit);
            runtime.EndParent(column);
            return column;
        }, theme, TestBuild.Window(400, 300, 1f));
        runtime.Step([]);
        runtime.Step([]);
        return ((Box)runtime.FindById("s")!, frame);
    }

    public static void Register(Action<string, Action> run)
    {
        run("Control tokens: the defaults draw what a field and a slider drew before", () =>
        {
            var (track, frame) = Build(new ThemeTokens());
            Eq(16f, track.Extent.Y, "the track as tall as the thumb");
            Eq(3, Count(track), "groove, fill and thumb");
            Eq(12f, frame.Style.Padding.Left, "the field's side padding");
            Eq(6f, frame.Style.CornerRadius, "and its corners");
            Eq(UiColor.Surface, frame.Style.BackgroundColor, "filled with the surface");
        });

        run("Control tokens: a theme file sets them, and a slider without a fill draws none", () =>
        {
            var theme = Parse("""
                {
                  "extends": "bibui-dark",
                  "input": { "paddingX": 8, "paddingY": 6, "radius": 5, "fill": "surfaceRaised" },
                  "slider": { "grooveHeight": 3, "thumbSize": 18, "groove": "border", "fill": null, "thumb": "#FFFFFF" },
                }
                """);
            Eq(8f, theme.Input.PaddingX, "input.paddingX");
            Eq(5f, theme.Input.Radius, "input.radius");
            Eq(18f, theme.Slider.ThumbSize, "slider.thumbSize");
            Eq((UiColor?)null, theme.Slider.Fill, "slider.fill null: none");
            var (track, frame) = Build(theme);
            Eq(18f, track.Extent.Y, "the track as tall as the larger thumb");
            Eq(2, Count(track), "groove and thumb, no fill");
            Eq(8f, frame.Style.Padding.Left, "the field's side padding");
            Eq(5f, frame.Style.CornerRadius, "its corners");
            // A role read from a file is a role of its own: compared by the colour it gives.
            Eq(UiColor.SurfaceRaised.Resolve(theme.Colors), frame.Style.BackgroundColor!.Value.Resolve(theme.Colors), "its fill");
        });

        run("Control tokens: an unknown key names the ones there are", () =>
        {
            try { Parse("""{ "slider": { "thumbsize": 18 } }"""); }
            catch (FormatException e)
            {
                if (!e.Message.Contains("grooveHeight, thumbSize, groove, fill, thumb, thumbBorder")) throw new Exception("the message: " + e.Message);
                return;
            }
            throw new Exception("no error for slider.thumbsize");
        });
    }
}
