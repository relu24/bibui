namespace Bibui.Core;

/// <summary>
/// A text whose stretches are set differently, wrapped as one: the UTF-16
/// <see cref="Content"/>, and <see cref="Runs"/> saying how the chars they cover
/// differ from the text's own colour, weight and family. A line of highlighted
/// code, a diff line with its changed words, a paragraph with a bold word and
/// an inline code span. Built with <c>runtime.RichText</c>, which says everything
/// about it in the call.
///
/// <para>Measured, broken into lines and drawn as one text: a run that goes on
/// past a line's end keeps its style on the next line, and every run on a line
/// stands on the line's one baseline. As wide as its longest line on an axis
/// with nothing said; given a width (<c>.Sized(Size.Fill)</c>, or pixels), it
/// breaks at that width as its <see cref="Wrap"/> says, and is as tall as its
/// lines.</para>
/// </summary>
public sealed class RichText : UiComponent
{
    internal RichText() { }

    // Its own copy of what it shows, and of its runs: a pooled text keeps both
    // buffers from frame to frame, so they are allocated again only when longer.
    internal readonly BibuiStr ContentStr = new(0);
    internal TextStyleRun[] RunBuffer = [];
    internal int RunCount;

    // The text cut where its style changes (RichTextLines.Pieces): every char in
    // exactly one piece, in order, each naming the run it is in (-1: none, the
    // text's own style). Said at build, from the runs.
    internal RichPiece[] Pieces = [];
    internal int PieceCount;

    // Each piece's style, and what the text's own chars are set in, for the pass
    // measuring or drawing it (RichTextLines.Styles): filled again by each, at its scale.
    internal FontStyle[] PieceStyles = [];
    internal FontStyle? OwnStyle;

    // Its lines as layout last broke them (RichTextLines.Measure): the width they
    // were broken at, in logical px, and the layout they belong to (Fonts.RunFrame).
    // The painter draws these when they are this frame's and at its width.
    internal RichLine[] Lines = new RichLine[4];
    internal int LineCount;
    internal float LinesWidth = float.NaN;
    internal int LinesFrame = -1;

    /// <summary>
    /// What it shows: a copy of the text it was built with, so what the
    /// caller passed may change as soon as the call returns.
    /// </summary>
    public ReadOnlySpan<char> Content => ContentStr.Str;

    /// <summary>The stretches set differently from the text's own style: a copy of those it was built with, in order.</summary>
    public ReadOnlySpan<TextStyleRun> Runs => RunBuffer.AsSpan(0, RunCount);

    /// <summary>
    /// Its size, always said, for every run: what it was built with, or the size
    /// pushed with <c>runtime.BeginFontSize</c>, or <see cref="ComponentSize.Md"/>.
    /// </summary>
    public FontSize Size { get; set; } = ComponentSize.Md;

    /// <summary>The weight of a char no run gives one: what it was built with, or the one pushed with <c>runtime.BeginFontFace</c>.</summary>
    public FontWeight Weight { get; internal set; }

    /// <summary>The family of a char no run gives one.</summary>
    public FontSlot Family { get; internal set; }

    /// <summary>The colour of a char no run gives one; null is <see cref="UiColor.TextPrimary"/>.</summary>
    public UiColor? Color { get; internal set; }

    /// <summary>Where a line too long for the text's width breaks: between words, or anywhere.</summary>
    public TextWrap Wrap { get; set; }
}

/// <summary>
/// A stretch of a <see cref="RichText"/>: the <see cref="Length"/> chars from
/// <see cref="Start"/>, and what is different about them. A style it leaves null
/// is the text's own, so a run that only colours keeps the text's weight and
/// family:
/// <code>
/// new TextStyleRun(0, 3) { Color = UiColor.Accent }                                 // a keyword
/// new TextStyleRun(8, 5) { Weight = FontWeight.Bold }                               // **bold**
/// new TextStyleRun(14, 6) { Family = FontSlot.Mono, Background = UiColor.SurfaceRaised }   // `code`
/// </code>
/// Offsets count chars, as every offset into bibui's text does.
/// </summary>
public readonly record struct TextStyleRun(int Start, int Length)
{
    /// <summary>Its colour, a token resolved at paint; null is the text's.</summary>
    public UiColor? Color { get; init; }

    /// <summary>Its weight; null is the text's.</summary>
    public FontWeight? Weight { get; init; }

    /// <summary>Which of the theme's families it is set in; null is the text's.</summary>
    public FontSlot? Family { get; init; }

    /// <summary>
    /// A tint behind it, a token resolved at paint: as wide as its chars on each
    /// line it is on, and as tall as the line, its corners rounded by the theme's
    /// small radius. It takes no room of its own, so the text measures the same
    /// with it or without it. Null draws none.
    /// </summary>
    public UiColor? Background { get; init; }

    /// <summary>Where it ends: the first char after it.</summary>
    public int End => Start + Length;
}

// One stretch of a rich text in one style: the chars [Start, End), and the run
// they are in, -1 when none is (the text's own style).
internal readonly record struct RichPiece(int Start, int End, int Run);

// One line of a rich text: the chars [Start, End), where the next line starts
// (Next, past the space it broke at or the line break), and how wide the line
// is, in physical px as layout measured it.
internal readonly record struct RichLine(int Start, int End, int Next, float Width);
