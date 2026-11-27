using System.Numerics;
using Bibui.Core.Theming;

namespace Bibui.Core;

/// <summary>
/// What a <see cref="RichText"/> is made of between its build and its paint: its
/// runs cut into pieces of one style, each piece's style, and its lines.
///
/// <para>Line breaking is <see cref="TextLayer.LineFromText"/>'s, across styles:
/// the same greedy rules, the same fit (<see cref="TextLayer.Fits"/>), the same
/// line breaks, with each word measured piece by piece in the style its chars
/// are in, and each space in its own. So a rich text with no runs breaks where a
/// one-style text would, and a word half bold is one word.</para>
///
/// <para>Every line is as tall as the tallest style the text uses, ascent to
/// descent, and they are <see cref="TextLayer.LineAdvanceFromSize"/> apart, as a
/// field's wrapped lines are; every piece on a line is drawn on its one baseline.</para>
/// </summary>
internal static class RichTextLines
{
    /// <summary>
    /// Copies <paramref name="runs"/> into <paramref name="text"/>, and cuts its
    /// content into pieces where the style changes. Throws for a run that reaches
    /// outside the content, and for runs that overlap or are out of order.
    /// </summary>
    internal static void SetRuns(RichText text, ReadOnlySpan<TextStyleRun> runs)
    {
        int length = text.Content.Length;
        if (text.RunBuffer.Length < runs.Length) text.RunBuffer = new TextStyleRun[Math.Max(runs.Length, text.RunBuffer.Length * 2)];
        runs.CopyTo(text.RunBuffer);
        text.RunCount = runs.Length;

        // At most a gap before each run, the run, and a gap after the last.
        int most = runs.Length * 2 + 1;
        if (text.Pieces.Length < most) text.Pieces = new RichPiece[Math.Max(most, text.Pieces.Length * 2)];
        int n = 0, at = 0;
        for (int k = 0; k < runs.Length; k++)
        {
            var run = runs[k];
            if (run.Start < 0 || run.Length < 0 || run.Start + run.Length > length)
                throw new ArgumentOutOfRangeException(nameof(runs), run,
                    $"Run {k} covers chars [{run.Start}, {run.Start + run.Length}), outside the text's {length}.");
            if (run.Start < at)
                throw new ArgumentException($"Run {k} starts at {run.Start}, before the run before it ends ({at}): runs are in order and do not overlap.", nameof(runs));
            if (run.Length == 0) continue;
            if (run.Start > at) text.Pieces[n++] = new RichPiece(at, run.Start, -1);
            text.Pieces[n++] = new RichPiece(run.Start, run.End, k);
            at = run.End;
        }
        if (at < length) text.Pieces[n++] = new RichPiece(at, length, -1);
        text.PieceCount = n;
        text.LinesFrame = -1;
    }

    /// <summary>
    /// Fills <paramref name="text"/>'s styles for a pass at <paramref name="scale"/>:
    /// its own, and each piece's, from the frame's slot faces.
    /// </summary>
    internal static void Styles(Fonts fonts, FontFace?[] faces, RichText text, ThemeTokens theme, float scale)
    {
        text.OwnStyle = StyleOf(fonts, faces, text, text.Family, text.Weight, theme, scale);
        if (text.PieceStyles.Length < text.PieceCount) text.PieceStyles = new FontStyle[Math.Max(text.PieceCount, text.PieceStyles.Length * 2)];
        var runs = text.Runs;
        for (int k = 0; k < text.PieceCount; k++)
        {
            int r = text.Pieces[k].Run;
            text.PieceStyles[k] = r < 0 ? text.OwnStyle
                : StyleOf(fonts, faces, text, runs[r].Family ?? text.Family, runs[r].Weight ?? text.Weight, theme, scale);
        }
    }

    private static FontStyle StyleOf(Fonts fonts, FontFace?[] faces, RichText text, FontSlot family, FontWeight weight,
        ThemeTokens theme, float scale)
    {
        var font = FontResolution.FontFromSize(fonts, faces, text.Size, family, weight, theme, scale);
        return TextLayer.StyleFromFont(fonts, font, scale);
    }

    /// <summary>
    /// The ascent (negative) and descent every line of <paramref name="text"/>
    /// shares, physical px: the furthest of the styles its chars are set in, its
    /// own when it has none. After <see cref="Styles"/>.
    /// </summary>
    internal static (float Ascent, float Descent) Extents(RichText text)
    {
        if (text.PieceCount == 0) return (text.OwnStyle!.Metrics.Ascent, text.OwnStyle.Metrics.Descent);
        float ascent = 0f, descent = 0f;
        for (int k = 0; k < text.PieceCount; k++)
        {
            var m = text.PieceStyles[k].Metrics;
            ascent = MathF.Min(ascent, m.Ascent);
            descent = MathF.Max(descent, m.Descent);
        }
        return (ascent, descent);
    }

    /// <summary>
    /// The distance from one line's top to the next's, logical px: the leading
    /// a field's lines have, or the line's own height when that is more.
    /// </summary>
    internal static float Advance(RichText text, float lineHeight, ThemeTokens theme)
        => MathF.Max(lineHeight, TextLayer.LineAdvanceFromSize(text.Size.In(theme)));

    /// <summary>
    /// How large <paramref name="text"/> is broken at <paramref name="width"/>
    /// logical px (unbounded: only at its line breaks): its widest line, and its
    /// lines' height. The lines are kept on the text for the painter.
    /// </summary>
    internal static Vector2 Measure(Fonts fonts, FontFace?[] faces, RichText text, ThemeTokens theme, float scale, float width)
    {
        Styles(fonts, faces, text, theme, scale);
        Break(fonts, text, scale, width);
        float widest = 0f;
        for (int l = 0; l < text.LineCount; l++) widest = MathF.Max(widest, text.Lines[l].Width);
        var (ascent, descent) = Extents(text);
        float lineHeight = (descent - ascent) / scale;
        return new Vector2(widest / scale, lineHeight + (text.LineCount - 1) * Advance(text, lineHeight, theme));
    }

    /// <summary>
    /// Breaks <paramref name="text"/> into lines at <paramref name="width"/>
    /// logical px, measured over <paramref name="scale"/>, into its
    /// <see cref="RichText.Lines"/>, stamped with this layout's frame. After
    /// <see cref="Styles"/> at that scale. An empty text is one empty line.
    /// </summary>
    internal static void Break(Fonts fonts, RichText text, float scale, float width)
    {
        var chars = text.Content;
        int n = 0;
        for (int at = 0; ; )
        {
            var line = LineFrom(fonts, text, scale, width, at);
            if (n == text.Lines.Length) Array.Resize(ref text.Lines, n * 2);
            text.Lines[n++] = line;
            if (line.End == chars.Length) break;
            at = line.Next;
        }
        text.LineCount = n;
        text.LinesWidth = width;
        text.LinesFrame = fonts.RunFrame;
    }

    // The line that starts at `at`, as TextLayer.LineFromText breaks one, but
    // measured piece by piece. Its width is what its chars measure, leading and
    // trailing spaces included: what is drawn.
    private static RichLine LineFrom(Fonts f, RichText text, float scale, float width, int at)
    {
        var chars = text.Content;
        int n = chars[at..].IndexOfAny('\n', '\r');
        int end = n < 0 ? chars.Length : at + n;
        int after = end == chars.Length ? end
            : chars[end] == '\r' && end + 1 < chars.Length && chars[end + 1] == '\n' ? end + 2 : end + 1;

        if (text.Wrap == TextWrap.Characters) return Clusters(f, text, scale, width, at, end, after);

        // Words: greedy at single spaces, each word summed across the pieces it
        // is in, each space in the style of its own char. Physical px.
        int textStart = -1;    // the line's first word with text, none yet
        int lastEnd = at;      // the end of the last word that fit
        float lineWidth = 0f;  // [textStart, lastEnd)
        int i = at;
        while (true)
        {
            int wordStart = i;
            int s = chars[i..end].IndexOf(' ');
            i = s < 0 ? end : i + s;
            float word = Width(f, text, wordStart, i);
            float w = textStart < 0 ? word : lineWidth + Width(f, text, wordStart - 1, wordStart) + word;
            // The line's first word, wider than the line: broken where it reaches the edge.
            if (textStart < 0 && text.Wrap == TextWrap.WordsOrCharacters && !TextLayer.Fits(w / scale, width))
                return Clusters(f, text, scale, width, at, end, after);
            if (textStart >= 0 && !TextLayer.Fits(w / scale, width))
            {
                // Breaks before this word, past the space, when text follows on the
                // hard line; spaces with no text after them are the line's own.
                if (chars[wordStart..end].IndexOfAnyExcept(' ') >= 0) return Line(f, text, at, lastEnd, wordStart);
                return Line(f, text, at, end, after);
            }
            if (textStart < 0 && i > wordStart) textStart = wordStart;
            lineWidth = w;
            lastEnd = i;
            if (i >= end) break;
            i++;   // the space between words
        }
        return Line(f, text, at, end, after);
    }

    // The line from `at` broken at clusters, as many as fit and one at least.
    private static RichLine Clusters(Fonts f, RichText text, float scale, float width, int at, int end, int after)
    {
        if (at == end) return new RichLine(at, at, after, 0f);
        int stop = ClusterAt(f, text, at, out float clusters);
        while (stop < end)
        {
            int next = ClusterAt(f, text, stop, out float advance);
            if (!TextLayer.Fits((clusters + advance) / scale, width)) break;
            (stop, clusters) = (next, clusters + advance);
        }
        return Line(f, text, at, stop, stop == end ? after : stop);
    }

    private static RichLine Line(Fonts f, RichText text, int start, int end, int next)
        => new(start, end, next, Width(f, text, start, end));

    /// <summary>How wide the chars [<paramref name="from"/>, <paramref name="to"/>) are, physical px: each piece's in its style.</summary>
    internal static float Width(Fonts f, RichText text, int from, int to)
    {
        if (from >= to) return 0f;
        var chars = text.Content;
        float width = 0f;
        for (int k = PieceAt(text, from); k < text.PieceCount && text.Pieces[k].Start < to; k++)
        {
            var piece = text.Pieces[k];
            int a = Math.Max(from, piece.Start), b = Math.Min(to, piece.End);
            width += TextLayer.WidthFromChars(f, chars[a..b], text.PieceStyles[k], 1f);
        }
        return width;
    }

    // The cluster at i, scanned in its piece's style and never past the piece:
    // where it ends, and its width (physical px).
    private static int ClusterAt(Fonts f, RichText text, int i, out float advance)
    {
        int k = PieceAt(text, i);
        var piece = text.Pieces[k];
        var chars = text.Content[piece.Start..piece.End];
        return TextLayer.ScanCluster(f, text.PieceStyles[k], chars, i - piece.Start, +1, out advance) + piece.Start;
    }

    /// <summary>The piece <paramref name="i"/> is in: the first that ends after it; the count when none does.</summary>
    internal static int PieceAt(RichText text, int i)
    {
        int lo = 0, hi = text.PieceCount;
        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            if (text.Pieces[mid].End <= i) lo = mid + 1; else hi = mid;
        }
        return lo;
    }
}
