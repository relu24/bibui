using Bibui.Core;
using Bibui.Core.Runtime.Platform;

namespace Bibui.Core.Runtime;

/// <summary>
/// A splitter and what happened to it this frame: the node to place, the size
/// of the pane before it — moved by the drag while one is held, the size it was
/// given otherwise, kept between the bounds either way — and the interaction.
/// An untouched splitter hands back the size it was given, so applying
/// <see cref="Size"/> every frame is a no-op.
/// </summary>
public readonly record struct SplitterWidget(UiNode Node, float Size, Interaction Interaction)
{
    /// <summary>So it goes straight into <c>Row(...)</c> or <c>Column(...)</c>.</summary>
    public static implicit operator UiNode(SplitterWidget widget) => widget.Node;
}

/// <summary>
/// A splitter: the band between two panes that a drag moves, sharing the room
/// between them. A retained box <see cref="Thickness"/> across that claims the
/// press, with a grip in its middle. The component owns no state: it is given
/// the size of the pane before it and reports the size the drag makes it.
/// </summary>
public static class Splitter
{
    /// <summary>How thick the band that takes the press is, across the split.</summary>
    public const float Thickness = 8f;

    internal const float GripLength = 32f;
    internal const float GripThickness = 4f;
}

/// <summary>The Splitter component, called on the runtime that builds it.</summary>
public static class SplitterExtensions
{
    /// <summary>
    /// Builds the splitter named <paramref name="id"/> under the parent in
    /// scope, between the pane built before it and the one after.
    /// <paramref name="axis"/> is the axis the panes are laid along: X for
    /// panes side by side, divided by an upright band, Y for one above the
    /// other. <paramref name="size"/> is the pane before it along that axis, kept
    /// between <paramref name="min"/> and <paramref name="max"/> (a max below
    /// the min is the min).
    ///
    /// <para>A drag moves the size by the pointer's travel since the press, so
    /// the band stays under the pointer wherever on it the press landed, and
    /// past a bound the size waits there until the pointer comes back. A press
    /// and its release in one frame move it as far as they travelled. A double
    /// press sets <paramref name="reset"/>, when given. While the band is under
    /// the pointer or held, the pointer is the resize shape for the axis
    /// (<see cref="BibuiRuntime.Cursor"/>).</para>
    /// </summary>
    public static SplitterWidget Splitter(this BibuiRuntime runtime, string id, float size, float min, float max, LayoutAxis axis,
        float? reset = null)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(id);
        float hi = MathF.Max(min, max);
        bool alongX = axis == LayoutAxis.X;

        var band = runtime.BoxFromId(id, InteractionKinds.LeftPress);
        var interaction = runtime.InteractionsFor(band);
        float live = Math.Clamp(size, min, hi);

        // The size the drag moves from is the one it was pressed at, kept on the
        // band: a release in the frame of its press still has it.
        if (interaction.Pressed)
        {
            if (interaction.PressCount >= 2 && reset is { } to) live = Math.Clamp(to, min, hi);
            band.DragFrom = live;
        }
        if (interaction.Dragging || interaction.Released)
            live = Math.Clamp(band.DragFrom + (alongX ? interaction.DragDeltaX : interaction.DragDeltaY), min, hi);
        if (live != size) runtime.RequestFrame();   // for what was built with the size it was given
        if (interaction.Hovering || interaction.Dragging)
            runtime.Cursor = alongX ? CursorShape.ResizeHorizontal : CursorShape.ResizeVertical;

        // ── UI: the band, the panes' full length, and its grip in the middle ──
        band.ChildLayoutAxis = alongX ? LayoutAxis.Y : LayoutAxis.X;
        band.SizeX = alongX ? SemanticSize.Pixels(Bibui.Core.Runtime.Splitter.Thickness) : SemanticSize.ParentPct(1f);
        band.SizeY = alongX ? SemanticSize.ParentPct(1f) : SemanticSize.Pixels(Bibui.Core.Runtime.Splitter.Thickness);
        using (runtime.Parent(band))
        using (runtime.CenterXY())
        {
            float length = Bibui.Core.Runtime.Splitter.GripLength, thickness = Bibui.Core.Runtime.Splitter.GripThickness;
            var grip = runtime.Box().Sized(Size.Px(alongX ? thickness : length), Size.Px(alongX ? length : thickness));
            grip.Style.CornerRadius = thickness / 2f;
            grip.Style.BackgroundColor = band.HotT > 0.5f || interaction.Dragging ? UiColor.BorderHover : UiColor.Border;
        }

        return new SplitterWidget(band, live, interaction);
    }
}
