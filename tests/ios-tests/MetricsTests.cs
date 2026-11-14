using Bibui.Core;
using Bibui.Platform.iOS;

namespace Bibui.IosTests;

/// <summary>The frame from UIKit's points: its pixels, the safe area, the keyboard.</summary>
internal static class MetricsTests
{
    public static void Register(Harness t)
    {
        t.Run("metrics: an iPhone's view in points is its framebuffer in pixels, with its safe area", () =>
        {
            var f = IosMetrics.Frame(393, 852, 3, 120, new EdgeInsets(59f, 0f, 34f, 0f), keyboardTop: null);
            Assert.Eq((1179, 2556), (f.Width, f.Height), "pixels");
            Assert.Eq(3f, f.Scale, "scale");
            Assert.Eq(120f, f.RefreshRate, "ProMotion");
            Assert.Eq((393, 852), (f.LogicalWidth, f.LogicalHeight), "laid out in points");
            Assert.Eq(new EdgeInsets(59f, 0f, 34f, 0f), f.SafeArea, "the notch and the home indicator");
            Assert.Eq(0f, f.KeyboardHeight, "no keyboard");
        });

        t.Run("metrics: the keyboard is the view below its top, and covers the home indicator's inset", () =>
        {
            var f = IosMetrics.Frame(393, 852, 3, 120, new EdgeInsets(59f, 0f, 34f, 0f), keyboardTop: 516);
            Assert.Eq(336f, f.KeyboardHeight, "852 - 516");
            Assert.Eq(new EdgeInsets(59f, 0f, 336f, 0f), f.Insets, "the room left to lay out in");
        });

        t.Run("metrics: a keyboard off the view, or a nonsense measure, covers nothing", () =>
        {
            Assert.Eq(0f, IosMetrics.Frame(393, 852, 3, 60, EdgeInsets.Zero, keyboardTop: 900).KeyboardHeight, "below the view");
            Assert.Eq(852f, IosMetrics.Frame(393, 852, 3, 60, EdgeInsets.Zero, keyboardTop: -20).KeyboardHeight, "at most the view");
            var odd = IosMetrics.Frame(0, 0, double.NaN, 0, new EdgeInsets(float.NaN, -3f, 10f, 0f), keyboardTop: double.NaN);
            Assert.Eq((1, 1), (odd.Width, odd.Height), "at least a pixel");
            Assert.Eq((1f, 60f), (odd.Scale, odd.RefreshRate), "a scale and a rate the runtime takes");
            Assert.Eq(new EdgeInsets(0f, 0f, 10f, 0f), odd.SafeArea, "insets none or more, finite");
            Assert.Eq(0f, odd.KeyboardHeight, "no keyboard");
        });
    }
}
