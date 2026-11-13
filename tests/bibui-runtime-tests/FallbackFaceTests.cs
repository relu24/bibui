using Bibui.Core;
using Bibui.Core.Draw;
using Bibui.Core.Runtime;
using Bibui.Core.Theming;
using Bibui.Raster.Managed.Backend;
using Bibui.Text;
using Bibui.Text.FreeType;
using Size = Bibui.Core.Size;

/// <summary>
/// Fallback faces: a character the text's face lacks is set in a font registered
/// with FontRegistry.RegisterFallback, else in the face a platform's finder gives
/// (Fonts.UseFallbackFonts; on Linux, Fontconfig.UseFallbackFonts), a grapheme
/// cluster at a time, and drawn from that face. The fixture is a subset of Noto
/// Sans Mono: ASCII and box-drawing lines (─ │ ┌ ┐ └ ┘ █), which Inter lacks.
/// </summary>
static class FallbackFaceTests
{
    static readonly string Mono = Path.Combine(AppContext.BaseDirectory, "Fixtures", "NotoSansMono-subset.ttf");
    static readonly string Emoji = Path.Combine(AppContext.BaseDirectory, "Fixtures", "NotoColorEmoji-subset.ttf");

    public static void Register(Action<string, Action> run)
    {
        run("Fallback: with none, a character the text's face lacks stays in it, its missing glyph, in one run", () => Isolated(() =>
        {
            var (fonts, style, runs) = Walk("a─b");
            using var _ = fonts;
            Check(runs.Length == 1 && runs[0].Style == style, Describe(fonts, runs));
            Check(fonts.RunGlyphs[runs[0].GlyphStart + 1] == 0, "the line is .notdef");
        }));

        run("Fallback: a registered font sets what the text's face lacks, a run of its own between the text's", () => Isolated(() =>
        {
            FontRegistry.RegisterFallback(File.ReadAllBytes(Mono));
            var (fonts, style, runs) = Walk("a┌─┐b");
            using var _ = fonts;
            Check(runs.Length == 3, Describe(fonts, runs));
            Check(runs[0].Style == style && runs[2].Style == style && runs[0].GlyphCount == 1 && runs[2].GlyphCount == 1, "a and b in the text's face: " + Describe(fonts, runs));
            var face = runs[1].Style.Face;
            Check(face != style.Face && face.HasGlyph(0x2500) && runs[1].GlyphCount == 3, "the three lines in the fallback face: " + Describe(fonts, runs));
            Check(runs[1].Style.Strike.Size == style.Strike.Size, "at the text's size");
            for (int k = 0; k < 3; k++) Check(fonts.RunGlyphs[runs[1].GlyphStart + k] != 0, "a glyph, not .notdef");
            Check(runs[1].X == runs[0].Width && runs[2].X == runs[1].X + runs[1].Width, "each run starts where the one before ends");
            float cell = face.Strike(16f).Advance(face.FreeType.GlyphIndex('M'));
            Check(Math.Abs(runs[1].Width - 3 * cell) < 1e-3f, $"three cells of the fallback's width: {runs[1].Width} vs 3 × {cell}");
            Check(Math.Abs(TextLayer.WidthFromChars(fonts, "a┌─┐b", style, 1f) - (runs[2].X + runs[2].Width)) < 1e-4f, "measured as walked");
        }));

        run("Fallback: the character is drawn from the fallback face, by both renderers", () => Isolated(() =>
        {
            FontRegistry.RegisterFallback(File.ReadAllBytes(Mono));
            string text = "ab █ cd";
            var runtime = BibuiRuntime.Create();
            runtime.SetBuild(() =>
            {
                var row = runtime.Row().Sized(Size.Px(160f), Size.Px(40f));
                row.Style.BackgroundColor = UiColor.Rgba(255, 255, 255, 255);
                using (runtime.Parent(row)) runtime.Text(text, FontSize.Px(24f), UiColor.Rgba(0, 0, 0, 255));
                return row;
            }, TestBuild.Window(160, 40));
            runtime.Step();
            var list = runtime.DrawList;
            var faces = new List<(FontFace Face, ushort[] Glyphs)>();
            foreach (var op in list.Ops)
                if (op.Kind == DrawOpKind.Glyphs) faces.Add((list.FaceAt(op.Resource), list.Glyphs.Slice(op.Start, op.Count).ToArray()));
            string Show() => string.Join(" | ", faces.Select(g => $"{g.Face} [{string.Join(",", g.Glyphs)}]"));
            Check(faces.Count == 3, "three Glyphs ops, one a run: " + Show());
            var block = faces[1];
            Check(block.Face.HasGlyph(0x2588) && !faces[0].Face.HasGlyph(0x2588), "the middle op is in the fallback face: " + Show());
            Check(block.Glyphs.Length == 1 && block.Glyphs[0] == block.Face.FreeType.GlyphIndex(0x2588), "its glyph is the block's: " + Show());
            Check(faces[0].Face == faces[2].Face, "the text either side in the text's face");

            // Both renderers ink the block: a full block is a solid run of black pixels.
            foreach (var (name, draw) in new (string, DrawToPixels)[] { ("Skia", Frames.Skia.Draw), ("managed", new ManagedRenderer().Draw) })
            {
                var px = runtime.LastFrame(draw).RawBgraBytes;
                int black = 0;
                for (int i = 0; i < px.Length; i += 4) if (px[i] < 16 && px[i + 1] < 16 && px[i + 2] < 16) black++;
                text = "ab   cd";
                runtime.Step();
                var without = runtime.LastFrame(draw).RawBgraBytes;
                int blackWithout = 0;
                for (int i = 0; i < without.Length; i += 4) if (without[i] < 16 && without[i + 1] < 16 && without[i + 2] < 16) blackWithout++;
                Check(black - blackWithout > 100, $"{name} draws the block: {black} black pixels, {blackWithout} without it");
                text = "ab █ cd";
                runtime.Step();
            }
        }));

        run("Fallback: a platform's finder is asked once a code point, after the registered fonts, monospace for monospace text", () => Isolated(() =>
        {
            var asked = new List<(int, bool)>();
            var lines = FontData.FromFile(Mono);
            using var fonts = new Fonts();
            fonts.UseFallbackFonts((cp, mono) => { asked.Add((cp, mono)); return cp is >= 0x2500 and <= 0x25FF ? lines : null; });
            var inter = TextLayer.FaceBuiltIn(fonts, 400);
            var style = TextLayer.StyleFromFaceSize(fonts, inter, 16f);
            for (int frame = 0; frame < 3; frame++)
            {
                TextLayer.RunsBegin(fonts);
                var runs = TextLayer.RunsOf(fonts, TextLayer.RunsFromChars(fonts, "x─│\u0378y", style)).ToArray();
                Check(runs.Length == 3 && runs[1].Style.Face.HasGlyph(0x2502) && runs[1].GlyphCount == 2, Describe(fonts, runs));
            }
            Check(asked.SequenceEqual([(0x2500, false), (0x0378, false)]),
                $"asked for ─ and for the unassigned U+0378, once each; │ came from the face found for ─: {string.Join(", ", asked)}");

            var mono = fonts.Provider.Face(fonts.Engine.Load(lines));
            Check(mono.FreeType.IsFixedWidth && !inter.FreeType.IsFixedWidth, "the fixture is monospace, by its letters; Inter is not");
            TextLayer.RunsBegin(fonts);
            TextLayer.RunsFromChars(fonts, "x\u0378", TextLayer.StyleFromFaceSize(fonts, mono, 16f));
            Check(asked.Last() == (0x0378, true), $"monospace text asks for a monospace face: {string.Join(", ", asked)}");
        }));

        run("Fallback: an emoji, then a fallback's character, are a run each, in their own faces", () => Isolated(() =>
        {
            using var fonts = new Fonts();
            fonts.UseClusterFont(FontData.FromFile(Emoji));
            var lines = FontData.FromFile(Mono);
            fonts.UseFallbackFonts((cp, _) => cp == 0x2500 ? lines : null);
            TextLayer.RunsBegin(fonts);
            var style = TextLayer.StyleFromFaceSize(fonts, TextLayer.FaceBuiltIn(fonts, 400), 16f);
            var runs = TextLayer.RunsOf(fonts, TextLayer.RunsFromChars(fonts, "a👍─b", style)).ToArray();
            Check(runs.Length == 4, Describe(fonts, runs));
            Check(runs[1].Style.Face == fonts.ClusterFace && runs[1].GlyphCount == 1, "the thumb in the cluster face: " + Describe(fonts, runs));
            Check(runs[2].Style.Face.HasGlyph(0x2500) && runs[2].Style.Face != fonts.ClusterFace && runs[2].GlyphCount == 1, "the line in the fallback: " + Describe(fonts, runs));
            Check(runs[2].X == runs[1].X + runs[1].Width, "from where the thumb ends");

            TextLayer.RunsBegin(fonts);
            runs = TextLayer.RunsOf(fonts, TextLayer.RunsFromChars(fonts, "a─👍b", style)).ToArray();
            Check(runs.Length == 4 && runs[1].Style.Face.HasGlyph(0x2500) && runs[2].Style.Face == fonts.ClusterFace, "and the other way round: " + Describe(fonts, runs));
        }));

        run("Fallback: a cluster stays whole in the fallback, and the caret steps over it whole", () => Isolated(() =>
        {
            FontRegistry.RegisterFallback(File.ReadAllBytes(Mono));
            using var fonts = new Fonts();
            TextLayer.RunsBegin(fonts);
            var style = TextLayer.StyleFromFaceSize(fonts, TextLayer.FaceBuiltIn(fonts, 400), 16f);
            string text = "a─\u20D7b";   // the line with a combining arrow on it, which Inter lacks too: one cluster
            var runs = TextLayer.RunsOf(fonts, TextLayer.RunsFromChars(fonts, text, style)).ToArray();
            Check(runs.Length == 3 && runs[1].Style.Face.HasGlyph(0x2500), "the line and its mark in the fallback: " + Describe(fonts, runs));
            int after = TextLayer.ScanCluster(fonts, style, text, 1, +1, out float advance);
            Check(after == 3, $"one step over the line and its mark: {after}");
            Check(Math.Abs(advance - runs[1].Width) < 1e-4f, "with the cluster's width");
            Check(TextLayer.ScanCluster(fonts, style, text, after, -1, out _) == 1, "and back");
        }));

        run("Fallback: registering one takes effect from the next frame, lines broken before it included", () => Isolated(() =>
        {
            using var fonts = new Fonts();
            TextLayer.RunsBegin(fonts);
            var style = TextLayer.StyleFromFaceSize(fonts, TextLayer.FaceBuiltIn(fonts, 400), 16f);
            string text = "████████";
            float boxes = TextLayer.WidthFromChars(fonts, "█", style, 1f);
            float block;
            using (var other = new Fonts())
            {
                var face = other.Provider.Face(other.Engine.Load(FontData.FromFile(Mono)));
                block = face.Strike(16f).Advance(face.FreeType.GlyphIndex(0x2588));
            }
            // A width that fits a different number of missing glyphs than of blocks.
            float room = Enumerable.Range(2, 8).Select(k => k * block + 0.5f).First(r => (int)(r / boxes) != (int)(r / block));
            int Lines(float each) => (8 + Math.Max(1, (int)(room / each)) - 1) / Math.Max(1, (int)(room / each));
            int before = TextLayer.LinesFromText(fonts, text, style, 1f, room, TextWrap.Characters).Length;
            Check(before == Lines(boxes), $"{before} lines of missing glyphs, {Lines(boxes)} expected");
            FontRegistry.RegisterFallback(File.ReadAllBytes(Mono));
            Check(TextLayer.LinesFromText(fonts, text, style, 1f, room, TextWrap.Characters).Length == before, "kept until the frame ends");
            TextLayer.RunsBegin(fonts);
            Check(Math.Abs(TextLayer.WidthFromChars(fonts, "█", style, 1f) - block) < 1e-4f, $"the block's width is the fallback's now ({boxes} → {block})");
            int lines = TextLayer.LinesFromText(fonts, text, style, 1f, room, TextWrap.Characters).Length;
            Check(lines == Lines(block) && lines != before, $"broken again at the new width: {before} → {lines} lines, {Lines(block)} expected");
            FontRegistry.RegisterFallback(File.ReadAllBytes(Mono));
            Check(FontRegistry.Fallbacks().Length == 1, "the same bytes again are added once");
        }));

        run("Fallback: a face of a collection is opened at its index, on the bytes read once", () =>
        {
            var data = FontData.FromFile(Mono);
            Check(data.FaceIndex == 0 && data.WithFaceIndex(0) == data, "a file is face 0, and asking for it is the same data");
            var second = data.WithFaceIndex(1);
            Check(second.FaceIndex == 1 && second.Length == data.Length, "another face is on the same bytes");
            using var fonts = new Fonts();
            bool refused = false;
            try { fonts.Engine.Load(second); } catch (InvalidOperationException) { refused = true; }
            Check(refused, "FreeType is asked for that face: the fixture has only one");
        });

        // The machine's own fonts, through fontconfig: what an app on Linux gets.
        // Skipped where fontconfig finds no font for a character (no fontconfig,
        // or no font that has it installed).
        run("Fontconfig: box drawing and CJK in a monospace or proportional text come from system faces, never .notdef", () => Isolated(() =>
        {
            if (Fontconfig.FallbackFont(0x4E2D, monospace: false) is null || Fontconfig.FallbackFont(0x2500, monospace: true) is null)
            {
                Console.WriteLine("         (skipped: fontconfig has no font for 中 or ─ here)");
                return;
            }
            using var fonts = new Fonts();
            Fontconfig.UseFallbackFonts(fonts);
            var inter = TextLayer.FaceBuiltIn(fonts, 400);
            var mono = fonts.Provider.Face(fonts.Engine.Load(FontData.FromFile(Mono)));
            const string text = "a ┌─┐ │ 中文 └─┘ ꙮ ╔═╗";
            foreach (var (name, face) in new[] { ("Inter", inter), ("monospace", mono) })
            {
                TextLayer.RunsBegin(fonts);
                var style = TextLayer.StyleFromFaceSize(fonts, face, 16f);
                var runs = TextLayer.RunsOf(fonts, TextLayer.RunsFromChars(fonts, text, style)).ToArray();
                int glyphs = 0;
                foreach (var r in runs)
                    for (int k = 0; k < r.GlyphCount; k++, glyphs++)
                        Check(fonts.RunGlyphs[r.GlyphStart + k] != 0, $"{name}: glyph {glyphs} is .notdef in {r.Style.Face}: {Describe(fonts, runs)}");
                Check(runs.Any(r => r.Style.Face.HasGlyph(0x4E2D) && r.Style.Face != face), $"{name}: 中 from a system face: {Describe(fonts, runs)}");
                Check(runs.Any(r => r.Style.Face.HasGlyph(0x2554) && r.Style.Face != face), $"{name}: ╔, which the fixture lacks, from a system face: {Describe(fonts, runs)}");
            }

            // And drawn: Skia opens the collection's face at its index too.
            var runtime = BibuiRuntime.Create();
            Fontconfig.UseFallbackFonts(runtime.Fonts);
            runtime.SetBuild(() =>
            {
                var row = runtime.Row().Sized(Size.Px(160f), Size.Px(40f));
                using (runtime.Parent(row)) runtime.Text("中文", FontSize.Px(24f));
                return row;
            }, TestBuild.Window(160, 40));
            foreach (var (name, draw) in new (string, DrawToPixels)[] { ("Skia", Frames.Skia.Draw), ("managed", new ManagedRenderer().Draw) })
            {
                var px = runtime.Frame(draw).RawBgraBytes;
                int ink = 0;
                for (int i = 0; i < px.Length; i += 4) if (px[i + 3] > 0 && px[i] < 128) ink++;
                Check(ink > 40, $"{name} inks 中文 ({ink} dark pixels)");
            }
        }));

        run("Mono slot: UseMonoFont sets the face it is set in, both weights; the other slots keep theirs", () => Isolated(() =>
        {
            var runtime = BibuiRuntime.Create();
            runtime.Fonts.UseMonoFont(FontData.FromFile(Mono));
            runtime.SetBuild(() => runtime.Into(runtime.Column(), () =>
            {
                runtime.TextFromId("mono", "iii".ToArray(), family: FontSlot.Mono);
                runtime.TextFromId("wide", "MMM".ToArray(), family: FontSlot.Mono);
            }), TestBuild.Window(300, 80));
            using var page = runtime.Page();
            var mono = runtime.FontInScope(family: FontSlot.Mono);
            Check(mono.Face.FreeType.IsFixedWidth && mono.Face.HasGlyph(0x2500), $"the Mono slot is the fixture: {mono.Face}");
            Check(MonoBold(runtime).Face == mono.Face, "bold too, with no bold given");
            Check(runtime.FontInScope().Face == TextLayer.FaceBuiltIn(runtime.Fonts, 400), "the body is still Inter");
            Check(page.GetBounds("mono").Width == page.GetBounds("wide").Width, $"laid out monospace: iii {page.GetBounds("mono").Width}, MMM {page.GetBounds("wide").Width}");

            runtime.Fonts.UseMonoFont(new FontData("not a font"u8));
            Check(runtime.FontInScope(family: FontSlot.Mono).Face == mono.Face, "bytes that are no font leave it");
        }));

        run("Mono slot: a mono family the app registers and the theme names wins over the platform's", () => Isolated(() =>
        {
            FontRegistry.Register("Fixture Emoji", File.ReadAllBytes(Emoji));
            var runtime = BibuiRuntime.Create();
            runtime.Fonts.UseMonoFont(FontData.FromFile(Mono));
            runtime.SetBuild(() => runtime.Text("a".ToArray(), family: FontSlot.Mono),
                new ThemeTokens { Name = "registered-mono", Typography = new TypographyTokens { FontFamilyMono = "Fixture Emoji" } },
                TestBuild.Window(100, 40));
            runtime.Step();
            Check(runtime.FontInScope(family: FontSlot.Mono).Face.HasGlyph(0x1F44D), "the registered family at 400 (the emoji fixture, standing in)");
            Check(MonoBold(runtime).Face.FreeType.IsFixedWidth,
                "and the platform's where it is not registered (600)");
        }));

        run("Mono slot: a monospace text's fallbacks are asked for monospace", () => Isolated(() =>
        {
            var asked = new List<(int, bool)>();
            using var fonts = new Fonts();
            // A face that is no monospace font by its letters is one still, as the Mono slot's.
            fonts.UseMonoFont(FontData.InterRegular);
            fonts.UseFallbackFonts((cp, mono) => { asked.Add((cp, mono)); return null; });
            TextLayer.RunsBegin(fonts);
            TextLayer.RunsFromChars(fonts, "─", TextLayer.StyleFromFaceSize(fonts, fonts.MonoRegular!, 16f));
            Check(asked.SequenceEqual([(0x2500, true)]), string.Join(", ", asked));
        }));

        run("Fontconfig: UseSystemFonts sets the Mono slot to the system's monospace face; box drawing and CJK in it are never .notdef", () => Isolated(() =>
        {
            if (Fontconfig.MonospaceFile.Length == 0)
            {
                Console.WriteLine("         (skipped: fontconfig has no monospace font here)");
                return;
            }
            var runtime = BibuiRuntime.Create();
            Fontconfig.UseSystemFonts(runtime.Fonts);
            const string text = "┌──┐ │中文│ └──┘ ━━ ▶ ✓ 한";
            runtime.SetBuild(() => runtime.Into(runtime.Column(), () =>
            {
                runtime.TextFromId("narrow", "iii".ToArray(), family: FontSlot.Mono);
                runtime.TextFromId("wide", "MMM".ToArray(), family: FontSlot.Mono);
                runtime.TextFromId("box", text.ToArray(), family: FontSlot.Mono);
            }), TestBuild.Window(400, 120));
            using var page = runtime.Page();
            var mono = runtime.FontInScope(family: FontSlot.Mono);
            Check(mono.Face.FreeType.Data.Name == Path.GetFileNameWithoutExtension(Fontconfig.MonospaceFile), $"the Mono slot is fontconfig's monospace: {mono.Face} vs {Fontconfig.MonospaceFile}");
            Check(mono.Face.FreeType.IsFixedWidth, "a monospace face");
            Check(MonoBold(runtime).Face.FreeType.IsFixedWidth, "bold too");
            Check(page.GetBounds("narrow").Width == page.GetBounds("wide").Width, "iii is as wide as MMM");

            var list = runtime.DrawList;
            int glyphs = 0;
            var faces = new HashSet<FontFace>();
            foreach (var op in list.Ops)
            {
                if (op.Kind != DrawOpKind.Glyphs) continue;
                var face = list.FaceAt(op.Resource);
                if (face != mono.Face && !face.HasGlyph(0x4E2D) && !face.HasGlyph(0x2500) && !face.HasGlyph(0xD55C) && !face.HasGlyph(0x25B6) && !face.HasGlyph(0x2713)) continue;
                faces.Add(face);
                foreach (ushort g in list.Glyphs.Slice(op.Start, op.Count)) { Check(g != 0, $"a .notdef in {face}"); glyphs++; }
            }
            Check(glyphs >= text.Replace(" ", "").Length, $"every character of the box text drawn: {glyphs}");
            Check(faces.Any(f => f != mono.Face && f.HasGlyph(0x4E2D)), $"中 from a fallback face: {string.Join(", ", faces)}");
        }));
    }

    // The font a bold text in the Mono slot is set in.
    static Bibui.Text.Font MonoBold(BibuiRuntime runtime)
    {
        using (runtime.FontFace(FontSlot.Mono, FontWeight.Bold)) return runtime.FontInScope();
    }

    // With FontRegistry's fallbacks emptied before and after: they are process-wide.
    static void Isolated(Action body)
    {
        FontRegistry.Clear();
        try { body(); }
        finally { FontRegistry.Clear(); }
    }

    // The runs a text is walked into at 16 px in the built-in Inter.
    static (Fonts Fonts, FontStyle Text, TextRun[] Runs) Walk(string text)
    {
        var fonts = new Fonts();
        TextLayer.RunsBegin(fonts);
        var style = TextLayer.StyleFromFaceSize(fonts, TextLayer.FaceBuiltIn(fonts, 400), 16f);
        var runs = TextLayer.RunsOf(fonts, TextLayer.RunsFromChars(fonts, text, style)).ToArray();
        return (fonts, style, runs);
    }

    static string Describe(Fonts fonts, TextRun[] runs) => string.Join(" | ", runs.Select(r =>
        $"{r.Style.Face} {r.GlyphCount} glyphs at {r.X:F2} wide {r.Width:F2}"));

    static void Check(bool value, string message)
    {
        if (!value) throw new Exception(message);
    }
}
