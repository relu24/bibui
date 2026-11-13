using Bibui.Core;
using Bibui.Text;
using Bibui.Core.Draw;
using Bibui.Core.Runtime;
using Size = Bibui.Core.Size;

/// <summary>
/// A text in runs of their own style (runtime.RichText): how wide a run makes
/// it, where it breaks across runs, how tall its lines are, and that each run's
/// glyphs are drawn in its own colour on the line's one baseline.
/// </summary>
static class RichTextTests
{
    const string Words = "one two three four";
    // "two three": a bold run that starts on the first line and ends on the second.
    static readonly TextStyleRun Across = new(4, 9) { Weight = FontWeight.Bold, Color = UiColor.Accent };

    public static void Register(Action<string, Action> run)
    {
        static void Eq<T>(T expected, T actual, string message)
        {
            if (!Equals(expected, actual)) throw new Exception($"{message}: expected {expected} but got {actual}");
        }
        static void IsTrue(bool value, string message)
        {
            if (!value) throw new Exception(message);
        }

        // The runtime, the text it built with these runs (in a column `width`
        // wide when given one, filling it), after one frame.
        static (BibuiRuntime Runtime, RichText Text) Built(string content, TextStyleRun[] runs, float? width = null,
            TextWrap wrap = TextWrap.Words)
        {
            var runtime = BibuiRuntime.Create();
            RichText? text = null;
            runtime.SetBuild(() =>
            {
                // The frame's one top node fills the window: the column goes in another.
                var page = runtime.BeginParent(runtime.Column());
                var column = runtime.BeginParent(runtime.Column().Sized(width is { } w ? Size.Px(w) : Size.Fit));
                text = runtime.RichTextFromId("rich", content, runs, wrap: wrap);
                if (width is not null) text.Sized(Size.Fill);
                runtime.EndParent(column);
                runtime.EndParent(page);
                return page;
            }, TestBuild.Window(600, 300));
            runtime.Step();
            return (runtime, text!);
        }

        // Fonts as a text built at the top of a frame would be set: regular, and bold.
        static (Font Regular, Font Bold) FontsOf(BibuiRuntime runtime)
        {
            var regular = runtime.FontInScope();
            Font bold;
            using (runtime.FontFace(weight: FontWeight.Bold)) bold = runtime.FontInScope();
            return (regular, bold);
        }

        static float WidthIn(BibuiRuntime runtime, string chars, Font font)
            => TextLayer.WidthFromChars(runtime.Fonts, chars, TextLayer.StyleFromFont(runtime.Fonts, font, font.Scale), 1f);

        run("RichText: with no runs it is as wide and tall as a Text of the same chars", () =>
        {
            var (runtime, rich) = Built(Words, []);
            var font = runtime.FontInScope();
            Eq(TextLayer.WidthFromChars(runtime.Fonts, Words, TextLayer.StyleFromFont(runtime.Fonts, font, font.Scale), font.Scale),
                rich.Extent.X, "its width is the Text's");
            Eq(runtime.Fonts.LineHeight(font), rich.Extent.Y, "and one line of it tall");
        });

        run("RichText: a bold run's width counts, in the bold face", () =>
        {
            var (runtime, rich) = Built(Words, [Across]);
            var (regular, bold) = FontsOf(runtime);
            float expected = WidthIn(runtime, "one ", regular) + WidthIn(runtime, "two three", bold) + WidthIn(runtime, " four", regular);
            Eq(expected, rich.Extent.X, "the regular chars in the regular face, the run's in the bold");
            IsTrue(WidthIn(runtime, "two three", bold) > WidthIn(runtime, "two three", regular),
                "and the bold face is wider here, so a run measured in the text's own face would come out short");
            IsTrue(rich.Extent.X > WidthIn(runtime, Words, regular), "wider than the same chars all regular");
        });

        run("RichText: a run breaks across lines where a one-style text would", () =>
        {
            // Room for "one two" in the run's weight and a little more, not for "three".
            var probe = BibuiRuntime.Create();
            probe.SetBuild(() => probe.Text("x"), TestBuild.Window(600, 300));
            probe.Step();
            var (regular, bold) = FontsOf(probe);
            float width = WidthIn(probe, "one ", regular) + WidthIn(probe, "two", bold) + 4f;

            var (_, rich) = Built(Words, [Across], width);
            Eq(3, rich.LineCount, "\"one two\", \"three\" and \"four\", at that width");
            Eq((0, 7, 8), (rich.Lines[0].Start, rich.Lines[0].End, rich.Lines[0].Next), "the run's first word ends the first line, past its space");
            Eq((8, 13, 14), (rich.Lines[1].Start, rich.Lines[1].End, rich.Lines[1].Next), "the rest of the run is the second line");
            Eq((14, 18, 18), (rich.Lines[2].Start, rich.Lines[2].End, rich.Lines[2].Next), "and the text's own chars after it the third");
            IsTrue(width < WidthIn(probe, "one ", regular) + WidthIn(probe, "two three", bold),
                "the width holds \"one two\" with \"two\" bold, and not \"one two three\"");

            // A one-style text of the same chars breaks there too, at the width
            // that holds its first two words.
            var plain = Built(Words, [], WidthIn(probe, "one two", regular) + 4f).Text;
            var lines = TextLayer.LinesFromText(probe.Fonts, Words, TextLayer.StyleFromFont(probe.Fonts, regular, 1f), 1f,
                WidthIn(probe, "one two", regular) + 4f, TextWrap.Words);
            Eq(lines.Length, plain.LineCount, "with no runs, as many lines as the text layer breaks");
            for (int l = 0; l < lines.Length; l++)
                Eq((lines[l].Start, lines[l].End, lines[l].Next), (plain.Lines[l].Start, plain.Lines[l].End, plain.Lines[l].Next), $"line {l} where the text layer puts it");
        });

        run("RichText: a word half in a run is one word, measured in both faces", () =>
        {
            // "boldword" with "word" bold: as wide as it is set, it does not fit
            // where the same chars all regular would.
            var probe = BibuiRuntime.Create();
            probe.SetBuild(() => probe.Text("x"), TestBuild.Window(600, 300));
            probe.Step();
            var (regular, bold) = FontsOf(probe);
            float width = WidthIn(probe, "plain boldword", regular) + 0.5f;
            IsTrue(WidthIn(probe, "plain bold", regular) + WidthIn(probe, "word", bold) > width, "the bold half makes the word too wide for the line");

            var (_, rich) = Built("plain boldword", [new(10, 4) { Weight = FontWeight.Bold }], width);
            Eq(2, rich.LineCount, "the word goes to the next line whole");
            Eq((0, 5, 6), (rich.Lines[0].Start, rich.Lines[0].End, rich.Lines[0].Next), "the first line ends before it");
        });

        run("RichText: breaking by characters cuts inside a run, and the run goes on", () =>
        {
            var probe = BibuiRuntime.Create();
            probe.SetBuild(() => probe.Text("x"), TestBuild.Window(600, 300));
            probe.Step();
            var (regular, bold) = FontsOf(probe);
            float width = WidthIn(probe, "one ", regular) + WidthIn(probe, "tw", bold) + 0.5f;

            var (_, rich) = Built(Words, [Across], width, TextWrap.Characters);
            Eq(6, rich.Lines[0].End, "the first line ends inside \"two\", where the bold chars stop fitting");
            Eq(6, rich.Lines[1].Start, "and the next line takes the run up from there");
        });

        run("RichText: a wrapped paragraph with a bold run is as tall as its lines in the taller face", () =>
        {
            var probe = BibuiRuntime.Create();
            probe.SetBuild(() => probe.Text("x"), TestBuild.Window(600, 300));
            probe.Step();
            var (regular, bold) = FontsOf(probe);
            float width = WidthIn(probe, "one ", regular) + WidthIn(probe, "two", bold) + 4f;

            var (runtime, rich) = Built(Words, [Across], width);
            float lineHeight = MathF.Max(runtime.Fonts.LineHeight(regular), runtime.Fonts.LineHeight(bold));
            float advance = MathF.Max(lineHeight, runtime.Fonts.LineAdvance(regular));
            Eq(3, rich.LineCount, "three lines");
            Eq(lineHeight + 2 * advance, rich.Extent.Y, "a line's height, and two advances to the last line's top");
            Eq(width, rich.Extent.X, "as wide as it was given");
        });

        run("RichText: each run's glyphs are drawn in its colour, on its line's one baseline", () =>
        {
            var probe = BibuiRuntime.Create();
            probe.SetBuild(() => probe.Text("x"), TestBuild.Window(600, 300));
            probe.Step();
            var (regular, bold) = FontsOf(probe);
            float width = WidthIn(probe, "one ", regular) + WidthIn(probe, "two", bold) + 4f;

            var (runtime, rich) = Built(Words, [Across], width);
            var theme = runtime.Theme;
            Rgba primary = Rgba.Parse(UiColor.TextPrimary.Resolve(theme.Colors));
            Rgba accent = Rgba.Parse(UiColor.Accent.Resolve(theme.Colors));
            IsTrue(primary != accent, "the theme tells the two colours apart");

            var glyphs = new List<DrawOp>();
            foreach (var op in runtime.DrawList.Ops)
                if (op.Kind == DrawOpKind.Glyphs) glyphs.Add(op);
            // "one " regular | "two" bold; "three" bold; "four" regular.
            Eq(4, glyphs.Count, "a glyph op per piece of a line");
            Eq((primary, 4), (glyphs[0].Color, glyphs[0].Count), "\"one \", its space a glyph too, in the text's colour");
            Eq((accent, 3), (glyphs[1].Color, glyphs[1].Count), "\"two\" in the run's");
            Eq((accent, 5), (glyphs[2].Color, glyphs[2].Count), "\"three\", on the next line, still in the run's");
            Eq((primary, 4), (glyphs[3].Color, glyphs[3].Count), "\"four\" in the text's again");

            Eq(glyphs[0].B, glyphs[1].B, "the regular and the bold piece of a line share its baseline");
            float advance = MathF.Max(runtime.Fonts.LineHeight(regular), runtime.Fonts.LineHeight(bold));
            advance = MathF.Max(advance, runtime.Fonts.LineAdvance(regular));
            Eq(glyphs[0].B + advance, glyphs[2].B, "the next line's baseline an advance below");
            var faces = FontsOf(runtime);
            Eq(faces.Bold.Face, runtime.DrawList.FaceAt(glyphs[1].Resource), "the run's glyphs in the bold face");
            Eq(faces.Regular.Face, runtime.DrawList.FaceAt(glyphs[0].Resource), "the text's own in the regular");
            Eq(glyphs[0].A + WidthIn(runtime, "one ", regular), glyphs[1].A, "the run's pen starts where the text's chars before it end");
            Eq(rich.Rect.X, glyphs[2].A, "and a line starts at the text's left edge");
        });

        run("RichText: faces of different heights on one line stand on one baseline, in a line as tall as both", () =>
        {
            // A family whose ascent is not the body's: the fixture emoji face,
            // registered under a name of this test's, as the theme's mono family.
            const string Family = "RichText fixture tall";
            if (!FontRegistry.IsRegistered(Family))
                FontRegistry.Register(Family, File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "NotoColorEmoji-subset.ttf")));
            var theme = new Bibui.Core.Theming.ThemeTokens
            {
                Name = "rich-text-tall-mono",
                Typography = new Bibui.Core.Theming.TypographyTokens { FontFamilyMono = Family },
            };
            var runtime = BibuiRuntime.Create();
            RichText? rich = null;
            runtime.SetBuild(() =>
            {
                var page = runtime.BeginParent(runtime.Column());
                rich = runtime.RichText("let x", [new(4, 1) { Family = FontSlot.Mono }]);
                runtime.EndParent(page);
                return page;
            }, theme, TestBuild.Window(400, 200));
            runtime.Step();

            var body = runtime.FontInScope();
            var mono = runtime.FontInScope(family: FontSlot.Mono);
            var bodyMetrics = TextLayer.StyleFromFont(runtime.Fonts, body, body.Scale).Metrics;
            var monoMetrics = TextLayer.StyleFromFont(runtime.Fonts, mono, mono.Scale).Metrics;
            IsTrue(bodyMetrics.Ascent != monoMetrics.Ascent, $"the two faces rise to different heights ({bodyMetrics.Ascent}, {monoMetrics.Ascent})");

            var glyphs = new List<DrawOp>();
            foreach (var op in runtime.DrawList.Ops)
                if (op.Kind == DrawOpKind.Glyphs) glyphs.Add(op);
            Eq(2, glyphs.Count, "\"let \" in the body face, \"x\" in the other");
            Eq(glyphs[0].B, glyphs[1].B, "both on the line's one baseline");
            Eq(rich!.Rect.Y * body.Scale - MathF.Min(bodyMetrics.Ascent, monoMetrics.Ascent), glyphs[0].B, "the higher ascent below the line's top");
            Eq((MathF.Max(bodyMetrics.Descent, monoMetrics.Descent) - MathF.Min(bodyMetrics.Ascent, monoMetrics.Ascent)) / body.Scale,
                rich.Extent.Y, "and the line as tall as the higher ascent to the lower descent");
        });

        run("RichText: a run's tint is drawn behind its chars on each line, before their glyphs", () =>
        {
            var probe = BibuiRuntime.Create();
            probe.SetBuild(() => probe.Text("x"), TestBuild.Window(600, 300));
            probe.Step();
            var (regular, bold) = FontsOf(probe);
            float width = WidthIn(probe, "one ", regular) + WidthIn(probe, "two", bold) + 4f;

            var tinted = Across with { Background = UiColor.Rgba(10, 200, 30) };
            var (runtime, _) = Built(Words, [tinted], width);
            var ops = runtime.DrawList.Ops.ToArray();
            var tints = ops.Select((op, i) => (op, i)).Where(x => x.op.Kind == DrawOpKind.Rect && x.op.Paint.Color == new Rgba(10, 200, 30, 255)).ToList();
            Eq(2, tints.Count, "a tint on each of the two lines the run is on");
            Eq(WidthIn(runtime, "two", bold), tints[0].op.Rect.Right - tints[0].op.Rect.Left, "as wide as the run's chars on the first line");
            Eq(WidthIn(runtime, "three", bold), tints[1].op.Rect.Right - tints[1].op.Rect.Left, "and on the second");
            int firstGlyphs = Array.FindIndex(ops, op => op.Kind == DrawOpKind.Glyphs);
            IsTrue(tints[0].i < firstGlyphs, "the first line's tint goes down before its glyphs");
        });

        run("RichText: runs out of order, overlapping or outside the text throw where they are built", () =>
        {
            foreach (var runs in new TextStyleRun[][] { [new(4, 3), new(2, 1)], [new(0, 5), new(4, 2)], [new(15, 4)], [new(-1, 2)] })
            {
                bool threw = false;
                try { Built(Words, runs); }
                catch (ArgumentException) { threw = true; }
                IsTrue(threw, $"[{string.Join(", ", runs)}] throws");
            }
        });
    }
}
