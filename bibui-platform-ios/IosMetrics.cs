using Bibui.Core;
using Bibui.Core.Runtime.Platform;

namespace Bibui.Platform.iOS;

/// <summary>
/// The window's frame from what UIKit measures, in its points: the view's
/// size, the screen's scale, the display's rate, the safe area, and where the
/// keyboard's top is. No UIKit in it, so it is tested on any OS.
/// </summary>
public static class IosMetrics
{
    /// <summary>
    /// The frame for a view <paramref name="width"/> × <paramref name="height"/>
    /// points at <paramref name="scale"/> (UIScreen.nativeScale) and
    /// <paramref name="hz"/>: its framebuffer in pixels, its safe area, and the
    /// keyboard as the part of the view below <paramref name="keyboardTop"/>
    /// (the keyboard frame's top in the view's points; null while none shows).
    /// </summary>
    public static WindowFrame Frame(double width, double height, double scale, double hz,
        EdgeInsets safeArea, double? keyboardTop)
    {
        float s = scale > 0 && double.IsFinite(scale) ? (float)scale : 1f;
        int w = Math.Max(1, (int)Math.Round(width)), h = Math.Max(1, (int)Math.Round(height));
        float keyboard = keyboardTop is { } top && double.IsFinite(top) ? (float)Math.Clamp(height - top, 0, height) : 0f;
        return new WindowFrame(WindowFrame.PhysicalSize(w, s), WindowFrame.PhysicalSize(h, s), s, hz > 0 && double.IsFinite(hz) ? (float)hz : 60f)
        {
            SafeArea = new EdgeInsets(Inset(safeArea.Top), Inset(safeArea.Right), Inset(safeArea.Bottom), Inset(safeArea.Left)),
            KeyboardHeight = keyboard,
        };
    }

    // A safe-area inset as the runtime takes one: none or more, finite.
    private static float Inset(float v) => float.IsFinite(v) && v > 0f ? v : 0f;
}
