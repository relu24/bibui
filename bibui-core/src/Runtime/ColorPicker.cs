using System.Globalization;
using System.Runtime.CompilerServices;
using Bibui.Core;
using Bibui.Core.TextEdit;
using Bibui.Core.Theming;
using static Bibui.Core.Runtime.ColorPicker;

namespace Bibui.Core.Runtime;

/// <summary>
/// A colour picker and what happened to it this frame: the node to place, the
/// colour as <c>#rrggbb</c> — the one picked this frame, or the one it was given
/// — whether it was picked this frame, whether its popover is open, and the
/// trigger's interaction. An untouched picker hands back the value it was
/// given, as it was given, so applying <see cref="Value"/> every frame is a no-op.
/// </summary>
public readonly record struct ColorPickerWidget(UiNode Node, string Value, bool Changed, bool Open, Interaction Interaction)
{
    /// <summary>So it goes straight into <c>Row(...)</c> or <c>Column(...)</c>.</summary>
    public static implicit operator UiNode(ColorPickerWidget widget) => widget.Node;
}

/// <summary>
/// A colour picker: a trigger showing a swatch of the colour and its hex, which
/// opens a popover holding a saturation and value square, a hue strip, a hex
/// field and, given some, a row of preset swatches. The component owns no
/// colour: it is given one and reports the one picked. What it keeps between
/// frames is what a hex cannot say — the hue of a grey, the saturation of
/// black — and the hex field's text while it is typed into.
///
/// <para>The colour maths is HSV over RGB bytes; the hex shown is always the
/// value's own, so a colour picked from a swatch or typed reads the same when
/// the picker is opened again.</para>
/// </summary>
public static class ColorPicker
{
    /// <summary>How wide the popover is, and so the square and the strip in it.</summary>
    public const float PopoverWidth = 232f;
    internal const float PopoverPad = 12f;
    internal const float Inner = PopoverWidth - 2f * PopoverPad;
    internal const float SquareHeight = 150f;
    internal const float StripHeight = 12f;
    internal const float SectionGap = 10f;
    internal const float SwatchSide = 20f;
    internal const float SwatchGap = 6f;
    internal const int SwatchesPerRow = 8;
    internal const float ThumbSide = 14f;
    internal const float Radius = 6f;
    internal const float Gap = 8f;   // between the trigger and the popover
    internal const float LabelGap = 4f;

    // What one picker keeps between frames, per runtime and id.
    internal sealed class Entry
    {
        public string Hex = "";   // the colour the HSV below belongs to
        public double H, S, V;
        public readonly BibuiStr Text = new(8);
        public readonly TextEditState Edit = new();
    }

    private static readonly ConditionalWeakTable<BibuiRuntime, Dictionary<string, Entry>> States = new();

    internal static Entry EntryFor(BibuiRuntime runtime, string id)
    {
        var entries = States.GetValue(runtime, static _ => new Dictionary<string, Entry>(StringComparer.Ordinal));
        if (!entries.TryGetValue(id, out var entry)) entries[id] = entry = new Entry();
        return entry;
    }

    // ── Colour maths ────────────────────────────────────────────────────────

    /// <summary>
    /// <paramref name="text"/> as a colour: <c>#rrggbb</c> or <c>#rgb</c>, the
    /// <c>#</c> optional, either case, blanks around it ignored. False for anything else.
    /// </summary>
    public static bool TryParseHex(ReadOnlySpan<char> text, out byte r, out byte g, out byte b)
    {
        r = g = b = 0;
        text = text.Trim();
        if (text.Length > 0 && text[0] == '#') text = text[1..];
        if (text.Length == 3)
        {
            if (!Nibble(text[0], out int x) || !Nibble(text[1], out int y) || !Nibble(text[2], out int z)) return false;
            (r, g, b) = ((byte)(x * 17), (byte)(y * 17), (byte)(z * 17));
            return true;
        }
        if (text.Length != 6) return false;
        return byte.TryParse(text[0..2], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out r)
            && byte.TryParse(text[2..4], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out g)
            && byte.TryParse(text[4..6], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out b);

        static bool Nibble(char c, out int v)
        {
            v = c is >= '0' and <= '9' ? c - '0' : c is >= 'a' and <= 'f' ? c - 'a' + 10 : c is >= 'A' and <= 'F' ? c - 'A' + 10 : -1;
            return v >= 0;
        }
    }

    /// <summary><paramref name="text"/> as <c>#rrggbb</c> in lower case, or null when it is not a colour.</summary>
    public static string? NormalizeHex(ReadOnlySpan<char> text)
        => TryParseHex(text, out byte r, out byte g, out byte b) ? ToHex(r, g, b) : null;

    /// <summary>The colour as <c>#rrggbb</c>, in lower case.</summary>
    public static string ToHex(byte r, byte g, byte b) => string.Create(7, (r, g, b), static (span, c) =>
    {
        const string digits = "0123456789abcdef";
        span[0] = '#';
        span[1] = digits[c.r >> 4]; span[2] = digits[c.r & 15];
        span[3] = digits[c.g >> 4]; span[4] = digits[c.g & 15];
        span[5] = digits[c.b >> 4]; span[6] = digits[c.b & 15];
    });

    /// <summary>
    /// Hue in degrees 0..360, saturation and value 0..1, to bytes, rounded to
    /// the nearest. A colour from <see cref="RgbToHsv"/> comes back to the
    /// bytes it came from.
    /// </summary>
    public static (byte R, byte G, byte B) HsvToRgb(double h, double s, double v)
    {
        h = ((h % 360.0) + 360.0) % 360.0;
        s = Math.Clamp(s, 0.0, 1.0);
        v = Math.Clamp(v, 0.0, 1.0);
        double c = v * s;
        double hp = h / 60.0;
        double x = c * (1.0 - Math.Abs(hp % 2.0 - 1.0));
        (double r, double g, double b) = (int)hp switch
        {
            0 => (c, x, 0.0),
            1 => (x, c, 0.0),
            2 => (0.0, c, x),
            3 => (0.0, x, c),
            4 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        double m = v - c;
        return (Byte(r + m), Byte(g + m), Byte(b + m));

        static byte Byte(double unit) => (byte)Math.Clamp(Math.Round(unit * 255.0, MidpointRounding.AwayFromZero), 0, 255);
    }

    /// <summary>Bytes to hue in degrees 0..360 (0 for a grey), saturation and value 0..1.</summary>
    public static (double H, double S, double V) RgbToHsv(byte r, byte g, byte b)
    {
        double rf = r / 255.0, gf = g / 255.0, bf = b / 255.0;
        double max = Math.Max(rf, Math.Max(gf, bf)), min = Math.Min(rf, Math.Min(gf, bf));
        double d = max - min;
        double h = 0.0;
        if (d > 0.0)
        {
            if (max == rf) h = 60.0 * (((gf - bf) / d) % 6.0);
            else if (max == gf) h = 60.0 * ((bf - rf) / d + 2.0);
            else h = 60.0 * ((rf - gf) / d + 4.0);
            if (h < 0.0) h += 360.0;
        }
        double s = max > 0.0 ? d / max : 0.0;
        return (h, s, max);
    }

    // The hex's HSV, keeping the hue of a grey and the saturation of black
    // from what the picker had: neither can be read back from the bytes.
    internal static void Adopt(Entry entry, string hex)
    {
        TryParseHex(hex, out byte r, out byte g, out byte b);
        var (h, s, v) = RgbToHsv(r, g, b);
        if (v > 0.0)
        {
            if (s > 0.0) entry.H = h;
            entry.S = s;
        }
        entry.V = v;
        entry.Hex = hex;
    }

    // The fully saturated colour of a hue, for the square's ground.
    internal static UiColor PureHue(double h)
    {
        var (r, g, b) = HsvToRgb(h, 1.0, 1.0);
        return UiColor.Rgb(r, g, b);
    }

    internal static readonly Gradient HueGradient = Gradient.Horizontal(
        new ColorStop(0f, "#ff0000"), new ColorStop(1f / 6f, "#ffff00"), new ColorStop(2f / 6f, "#00ff00"),
        new ColorStop(3f / 6f, "#00ffff"), new ColorStop(4f / 6f, "#0000ff"), new ColorStop(5f / 6f, "#ff00ff"),
        new ColorStop(1f, "#ff0000"));

    internal static readonly Gradient ToBlack = Gradient.Vertical(
        new ColorStop(0f, UiColor.Rgba(0, 0, 0, 0)), new ColorStop(1f, UiColor.Rgba(0, 0, 0, 255)));

    // ── Pieces ──────────────────────────────────────────────────────────────

    internal static float SwatchFor(ComponentSize size) => size switch
    {
        ComponentSize.Sm => 14f,
        ComponentSize.Md => 16f,
        _ => 20f,
    };

    // A small square of a colour, edged so a colour near the surface's still shows.
    internal static Box Swatch(BibuiRuntime runtime, Box box, float side, UiColor? color, bool chosen = false)
    {
        box.SizeX = box.SizeY = SemanticSize.Pixels(side);
        box.Style.CornerRadius = 4f;
        box.Style.BackgroundColor = color;
        box.Style.BorderWidth = chosen ? 2f : runtime.Theme.Borders.Width;
        box.Style.BorderColor = chosen ? UiColor.TextPrimary : UiColor.Border;
        return box;
    }

    // A round thumb: white, ringed in black, so it shows on any colour.
    internal static void Thumb(BibuiRuntime runtime, float x, float y, float width, float height, UiColor? fill)
    {
        var ring = runtime.Box();
        ring.SizeX = SemanticSize.Pixels(width);
        ring.SizeY = SemanticSize.Pixels(height);
        ring.Style.CornerRadius = Math.Min(width, height) / 2f;
        ring.Style.BorderWidth = 1f;
        ring.Style.BorderColor = UiColor.Rgba(0, 0, 0, 140);
        ring.At(x - width / 2f, y - height / 2f);
        using (runtime.Parent(ring))
        {
            var inner = runtime.Box();
            inner.SizeX = SemanticSize.Pixels(width - 2f);
            inner.SizeY = SemanticSize.Pixels(height - 2f);
            inner.Style.CornerRadius = Math.Min(width, height) / 2f - 1f;
            inner.Style.BorderWidth = 2f;
            inner.Style.BorderColor = UiColor.Rgb(255, 255, 255);
            inner.Style.BackgroundColor = fill;
            inner.At(1f, 1f);
        }
    }
}

/// <summary>The ColorPicker component, called on the runtime that builds it.</summary>
public static class ColorPickerExtensions
{
    /// <summary>
    /// Builds the colour picker named <paramref name="id"/> under the parent in
    /// scope: a trigger with a swatch of <paramref name="value"/> and its hex,
    /// which opens a popover to pick another in. <paramref name="value"/> is
    /// <c>#rrggbb</c> or <c>#rgb</c>; one that is neither shows as it is, on an
    /// empty swatch. <paramref name="swatches"/>, when given, are presets in the
    /// popover, a click picking one. <paramref name="label"/> is a caption above
    /// the trigger. A colour picked comes back as <c>#rrggbb</c> in lower case,
    /// on the frame it is picked.
    /// </summary>
    public static ColorPickerWidget ColorPicker(this BibuiRuntime runtime, string id, string value,
        IReadOnlyList<string>? swatches = null, ReadOnlySpan<char> label = default, bool disabled = false,
        ComponentSize size = ComponentSize.Md)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(id);
        value ??= "";

        var entry = EntryFor(runtime, id);
        string? given = NormalizeHex(value);
        string hex = given ?? "";
        // A colour from outside — the first, or one the caller set — is the
        // picker's from here on; its own, handed back, changes nothing.
        bool fromOutside = given is not null && given != entry.Hex;
        if (fromOutside) Adopt(entry, given!);

        Box? column = !label.IsEmpty ? runtime.Box() : null;
        using var inColumn = column is not null ? runtime.Parent(column) : default;
        if (column is not null)
        {
            column.ChildLayoutAxis = LayoutAxis.Y;
            column.SizeX = column.SizeY = SemanticSize.ChildrenSum();
            runtime.Text(label, ComponentSize.Sm, TextColor.Secondary);
            runtime.Gap(LabelGap);
        }

        // The trigger: a swatch and the hex, in a framed box that opens the popover.
        string popoverId = id + "-popover";
        Box trigger = runtime.BoxFromId(id, disabled ? InteractionKinds.Disabled : InteractionKinds.LeftPress);
        Interaction interaction = runtime.InteractionsFor(trigger);
        if (interaction.Clicked)
        {
            if (runtime.IsDropDownOpen(popoverId)) runtime.CloseDropDown(popoverId);
            else runtime.OpenDropDown(popoverId, trigger);
        }
        if (disabled) runtime.CloseDropDown(popoverId);

        // Escape closes the open popover, before it is built, so the frame of
        // the key shows it closed; from the hex field as well, which gives up
        // the keyboard. Eaten, so it does not also close what is under it.
        if (runtime.IsDropDownOpen(popoverId))
            foreach (var ev in runtime.UnconsumedEvents)
                if (ev is { IsKeyDown: true, Key: Key.Escape })
                {
                    ev.Eat();
                    runtime.CloseDropDown(popoverId);
                    if (runtime.IsFocused(id + "-hex")) runtime.Focus("");
                }

        var theme = runtime.Theme;
        trigger.ChildLayoutAxis = LayoutAxis.X;
        trigger.SizeX = trigger.SizeY = SemanticSize.ChildrenSum();
        Style style = trigger.Style;
        style.Padding = EdgeInsets.Symmetric(horizontal: 8f, vertical: theme.Density.Of(6f));
        style.CornerRadius = Radius;
        style.BorderWidth = theme.Borders.Width;
        style.BorderColor = UiColor.Border;
        style.BackgroundColor = disabled ? UiColor.SurfaceRaised : UiColor.Surface;
        if (!disabled) style.HoverBorderColor = UiColor.BorderHover;

        // The popover is built before the trigger's contents, so they show what was picked in it this frame.
        Box? panel = runtime.BeginDropDown(popoverId);
        bool open = panel is not null;
        bool changed = panel is not null && Popover(runtime, id, panel, trigger, entry, ref hex, swatches, fromOutside);

        float side = SwatchFor(size);
        using (runtime.Parent(trigger))
        {
            var cell = runtime.Box();
            cell.ChildLayoutAxis = LayoutAxis.Y;
            cell.SizeX = SemanticSize.ChildrenSum();
            cell.SizeY = SemanticSize.Pixels(runtime.Fonts.LineHeight(runtime.FontInScope(size, FontSlot.Mono)));
            using (runtime.Parent(cell))
            {
                runtime.BeginCenter();
                Swatch(runtime, runtime.Box(), side, hex.Length > 0 ? UiColor.Hex(hex) : (UiColor?)null);
                runtime.EndCenter();
            }
            runtime.Gap(8f);
            runtime.Text(hex.Length > 0 ? hex : value, size, disabled ? TextColor.Disabled : TextColor.Primary, FontSlot.Mono);
        }

        string result = changed ? hex : value;
        return new ColorPickerWidget(column ?? (UiNode)trigger, result, changed, open, interaction);
    }

    // The popover's contents, into panel: the square, the strip, the hex field
    // and the swatches. Whether a colour was picked, which is then hex.
    private static bool Popover(BibuiRuntime runtime, string id, Box panel, Box trigger,
        ColorPicker.Entry entry, ref string hex, IReadOnlyList<string>? swatches, bool fromOutside)
    {
        var theme = runtime.Theme;
        // Under the trigger, where it was drawn last frame, its left edge on the
        // trigger's; over it when there is no room under it and there is over
        // it, and kept inside the window. As tall as it was last frame: built,
        // it is as tall as what is in it.
        var window = runtime.Window;
        float width = window.LogicalWidth, height = window.LogicalHeight;
        float x = Math.Clamp(trigger.Rect.X, 0f, Math.Max(0f, width - PopoverWidth));
        float tall = panel.Extent.Y;
        float y = trigger.Rect.Y + trigger.Extent.Y + Gap;
        if (tall > 0f && y + tall > height)
        {
            float over = trigger.Rect.Y - Gap - tall;
            y = over >= 0f ? over : Math.Max(0f, height - tall);
        }
        panel.SizeX = SemanticSize.Pixels(PopoverWidth);
        panel.SizeY = SemanticSize.ChildrenSum();
        panel.ChildLayoutAxis = LayoutAxis.Y;
        panel.At(x, y);
        Style ps = panel.Style;
        ps.Padding = EdgeInsets.All(PopoverPad);
        ps.CornerRadius = 8f;
        ps.BorderWidth = theme.Borders.Width;
        ps.Shadow = theme.Elevation.Level(ElevationTokens.Overlay);
        ps.BorderColor = UiColor.Border;
        ps.BackgroundColor = UiColor.SurfaceRaised;
        runtime.BeginParent(panel);

        string before = hex;
        bool picked = false;   // by the square or the strip: the colour is the HSV's

        // The square: saturation across, value down, over the hue's pure colour.
        // Its ground and thumb are drawn last, from the colour this frame ends on.
        Box square = runtime.BoxFromId(id + "-sv", InteractionKinds.LeftPress);
        var sv = runtime.InteractionsFor(square);
        square.SizeX = SemanticSize.Pixels(Inner);
        square.SizeY = SemanticSize.Pixels(SquareHeight);
        if ((sv.Pressed || sv.Dragging) && square.Extent.X > 0f && square.Extent.Y > 0f)
        {
            entry.S = Math.Clamp((sv.X - square.Rect.X) / square.Extent.X, 0f, 1f);
            entry.V = 1.0 - Math.Clamp((sv.Y - square.Rect.Y) / square.Extent.Y, 0f, 1f);
            picked = true;
        }
        runtime.Gap(SectionGap);

        // The strip: hue across.
        Box strip = runtime.BoxFromId(id + "-hue", InteractionKinds.LeftPress);
        var hue = runtime.InteractionsFor(strip);
        strip.SizeX = SemanticSize.Pixels(Inner);
        strip.SizeY = SemanticSize.Pixels(StripHeight);
        if ((hue.Pressed || hue.Dragging) && strip.Extent.X > 0f)
        {
            entry.H = 360.0 * Math.Clamp((hue.X - strip.Rect.X) / strip.Extent.X, 0f, 1f);
            if (entry.H >= 360.0) entry.H = 359.999;   // the right end is red, as the left is
            picked = true;
        }
        if (picked)
        {
            var (r, g, b) = HsvToRgb(entry.H, entry.S, entry.V);
            hex = ToHex(r, g, b);
            entry.Hex = hex;
        }

        // The presets, a row of small squares at a time. A click picks one;
        // the one that is the colour is ringed, drawn once the colour is known.
        int count = swatches?.Count ?? 0;
        var presets = count > 0 ? new (Box Box, string? Hex)[count] : [];
        for (int start = 0; start < count; start += SwatchesPerRow)
        {
            runtime.Gap(start == 0 ? SectionGap : SwatchGap);
            var line = runtime.Row().Sized(SemanticSize.Pixels(Inner), SemanticSize.ChildrenSum());
            using (runtime.Parent(line))
                for (int i = start; i < Math.Min(start + SwatchesPerRow, count); i++)
                {
                    if (i > start) runtime.Gap(SwatchGap);
                    Box box = runtime.BoxFromId($"{id}-swatch-{i}", InteractionKinds.LeftPress);
                    string? preset = NormalizeHex(swatches![i]);
                    presets[i] = (box, preset);
                    if (runtime.InteractionsFor(box).Clicked && preset is not null)
                    {
                        Adopt(entry, preset);
                        hex = preset;
                    }
                }
        }
        runtime.Gap(SectionGap);

        // The hex field, beside a swatch of the colour. Its text follows the
        // colour, unless it is being typed into: then only a colour picked some
        // other way, this frame or from outside, replaces it.
        string fieldId = id + "-hex";
        bool focused = runtime.IsFocused(fieldId);
        bool fromElsewhere = hex != before || fromOutside || entry.Text.Length == 0;
        if ((!focused || fromElsewhere) && !entry.Text.Str.SequenceEqual(hex))
        {
            entry.Text.ReplaceRange((0, (int)entry.Text.Length), hex);
            entry.Edit.Cursor = entry.Edit.Mark = (int)entry.Text.Length;
        }
        // As tall as the field: a line of small mono text and its padding.
        float padY = theme.Density.Of(6f);
        float fieldHeight = runtime.Fonts.LineHeight(runtime.FontInScope(ComponentSize.Sm, FontSlot.Mono)) + 2f * padY;
        var row = runtime.Row().Sized(SemanticSize.Pixels(Inner), SemanticSize.Pixels(fieldHeight));
        Box preview;
        using (runtime.Parent(row))
        {
            preview = runtime.Box();
            runtime.Gap(8f);
            var frame = runtime.Box();
            TextField.InputStyle(runtime, frame, focused);
            frame.Style.Padding = EdgeInsets.Symmetric(horizontal: 8f, vertical: padY);
            frame.SizeX = SemanticSize.Pixels(Inner - fieldHeight - 8f);
            frame.SizeY = SemanticSize.Pixels(fieldHeight);
            using (runtime.Parent(frame))
            using (runtime.FontSize(ComponentSize.Sm))
            using (runtime.FontFace(FontSlot.Mono))
                runtime.TextField(fieldId, entry.Text, entry.Edit);
        }
        if (NormalizeHex(entry.Text.Str) is { } typed && typed != hex)
        {
            Adopt(entry, typed);
            hex = typed;
        }

        // Now the colour is known: everything drawn from it.
        UiColor? current = hex.Length > 0 ? UiColor.Hex(hex) : (UiColor?)null;
        Swatch(runtime, preview, fieldHeight, current);
        foreach (var (box, preset) in presets)
        {
            Swatch(runtime, box, SwatchSide, preset is null ? (UiColor?)null : UiColor.Hex(preset), chosen: preset is not null && preset == hex);
            box.Style.HoverBorderColor = UiColor.BorderHover;
        }

        square.Style.CornerRadius = 4f;
        square.Style.BackgroundGradient = Gradient.Horizontal(
            new ColorStop(0f, UiColor.Rgb(255, 255, 255)), new ColorStop(1f, PureHue(entry.H)));
        using (runtime.Parent(square))
        {
            var shade = runtime.Box();
            shade.SizeX = SemanticSize.Pixels(Inner);
            shade.SizeY = SemanticSize.Pixels(SquareHeight);
            shade.Style.CornerRadius = 4f;
            shade.Style.BackgroundGradient = ToBlack;
            Thumb(runtime, (float)entry.S * Inner, (float)(1.0 - entry.V) * SquareHeight, ThumbSide, ThumbSide, current);
        }

        strip.Style.CornerRadius = StripHeight / 2f;
        strip.Style.BackgroundGradient = HueGradient;
        using (runtime.Parent(strip))
            Thumb(runtime, (float)(entry.H / 360.0) * Inner, StripHeight / 2f, ThumbSide, ThumbSide, PureHue(entry.H));

        runtime.EndParent(panel);
        panel.Claims = InteractionKinds.Press;
        runtime.InteractionsFor(panel);

        entry.Hex = hex;
        return hex != before;
    }
}
