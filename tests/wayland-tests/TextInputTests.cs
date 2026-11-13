using System.Text;
using Bibui.Core;
using Bibui.Core.Runtime;
using Bibui.Core.Runtime.Platform;
using Bibui.Platform.Wayland;

namespace Bibui.WaylandTests;

/// <summary>
/// zwp_text_input_v3's text without a compositor: the surrounding text an
/// input method is told (in UTF-8 bytes, under 4000 of them) and what its
/// events at a done become (window events, in UTF-16), as <see cref="ImeText"/>
/// works them out.
/// </summary>
internal static class TextInputTests
{
    private static TextInput Field(string text, int cursor, int? mark = null) =>
        new("field", new RectF(10f, 20f, 12f, 37f), Multiline: false, BibuiStr.FromStrLit(text), cursor, mark ?? cursor);

    private static List<WindowEvent> Done(ImeText ime)
    {
        var events = new List<WindowEvent>();
        ime.Done(events.Add);
        return events;
    }

    private static string Describe(IEnumerable<WindowEvent> events) => string.Join(" ", events.Select(e => e.Kind switch
    {
        WindowEventKind.KeyChar => "'" + e.CodePoint + "'",
        WindowEventKind.KeyDown => "down:" + e.Key,
        WindowEventKind.KeyUp => "up:" + e.Key,
        WindowEventKind.DeleteSurrounding => $"delete:{e.DeleteBefore},{e.DeleteAfter}",
        WindowEventKind.Compose => e.Composition is { } c ? $"compose:{c.Text}@{c.CursorStart}-{c.CursorEnd}" : "compose:end",
        _ => e.Kind.ToString(),
    }));

    public static void Register(Harness t)
    {
        // ── Surrounding text ─────────────────────────────────────────────────

        t.Run("text input: a short text goes whole, the caret and anchor in UTF-8 bytes", () =>
        {
            var s = ImeText.Excerpt(Field("aé日😀b", cursor: 5, mark: 1));   // after the emoji, the selection back to after "a"
            Assert.Eq("aé日😀b", s.Text);
            Assert.Eq(1 + 2 + 3 + 4, s.Cursor, "after a, é, 日 and 😀");
            Assert.Eq(1, s.Anchor, "after a");
        });

        t.Run("text input: a long text goes as an excerpt around the caret, under 4000 bytes", () =>
        {
            var text = string.Concat(Enumerable.Range(0, 2000).Select(i => $"w{i} "));
            int cursor = text.Length / 2;
            var s = ImeText.Excerpt(Field(text, cursor));
            Assert.True(Encoding.UTF8.GetByteCount(s.Text) < ImeText.MaxSurroundingBytes, "under the protocol's bound");
            Assert.True(Encoding.UTF8.GetByteCount(s.Text) > ImeText.MaxSurroundingBytes - 8, "and as much of it as fits");
            int start = text.IndexOf(s.Text, StringComparison.Ordinal);
            Assert.True(start >= 0, "a stretch of the text");
            Assert.Eq(cursor - start, s.Cursor, "the caret where it is in that stretch (ASCII: bytes are characters)");
            Assert.True(s.Cursor > 1500 && s.Cursor < 2500, "with text on both sides of it");
        });

        t.Run("text input: an excerpt never cuts a character, wide ones and emoji included", () =>
        {
            var text = string.Concat(Enumerable.Repeat("日😀", 3000));
            var s = ImeText.Excerpt(Field(text, cursor: 3 * 1500));
            Assert.True(Encoding.UTF8.GetByteCount(s.Text) < ImeText.MaxSurroundingBytes, "under the bound");
            Assert.True(!char.IsLowSurrogate(s.Text[0]) && !char.IsHighSurrogate(s.Text[^1]), "whole characters at both ends");
            Assert.Eq(s.Text, Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(s.Text)), "and in between");
        });

        t.Run("text input: an excerpt of the same field, caret and text is equal, so nothing is sent again", () =>
        {
            Assert.Eq(ImeText.Excerpt(Field("hello", 3)), ImeText.Excerpt(Field("hello", 3)));
            Assert.True(ImeText.Excerpt(Field("hello", 3)) != ImeText.Excerpt(Field("hellp", 3)), "a changed letter differs");
        });

        // ── A done ───────────────────────────────────────────────────────────

        t.Run("text input: a correction deletes before the caret, then types what it commits", () =>
        {
            var ime = new ImeText();
            ime.Sent(ImeText.Excerpt(Field("I teh", 5)));
            ime.DeleteSurrounding(3, 0);
            ime.Commit("the");
            Assert.Eq("delete:3,0 't' 'h' 'e'", Describe(Done(ime)));
        });

        t.Run("text input: a deletion's bytes become whole characters of what was sent", () =>
        {
            var ime = new ImeText();
            ime.Sent(ImeText.Excerpt(Field("x日本😀y", cursor: 5, mark: 3)));   // "😀" selected
            ime.DeleteSurrounding(3, 1);   // 本 before the selection, y after it
            Assert.Eq("delete:1,1", Describe(Done(ime)));

            ime.Sent(ImeText.Excerpt(Field("ab😀", cursor: 4)));
            ime.DeleteSurrounding(4, 0);
            Assert.Eq("delete:2,0", Describe(Done(ime)), "an emoji is two UTF-16 units");
        });

        t.Run("text input: a preedit's caret in bytes becomes UTF-16, at its end when it has none", () =>
        {
            var ime = new ImeText();
            ime.Preedit("かな", 3, 3);
            Assert.Eq("compose:かな@1-1", Describe(Done(ime)));
            ime.Preedit("かな漢", 0, 9);
            Assert.Eq("compose:かな漢@0-3", Describe(Done(ime)), "the part being converted");
            ime.Preedit("かな", -1, -1);
            Assert.Eq("compose:かな@2-2", Describe(Done(ime)));
        });

        t.Run("text input: a commit ends the composition after typing it; an empty done ends nothing more", () =>
        {
            var ime = new ImeText();
            ime.Preedit("に", 3, 3);
            Done(ime);
            ime.Commit("日");
            Assert.Eq("'日' compose:end", Describe(Done(ime)), "typed, then the composition is gone");
            Assert.Eq("", Describe(Done(ime)), "nothing composing: nothing to end");
        });

        t.Run("text input: the protocol's order — deletion, commit, then the new composition", () =>
        {
            var ime = new ImeText();
            ime.Sent(ImeText.Excerpt(Field("ab", 2)));
            ime.Preedit("c", 1, 1);
            ime.Commit("X");
            ime.DeleteSurrounding(1, 0);
            Assert.Eq("delete:1,0 'X' compose:c@1-1", Describe(Done(ime)));
        });

        t.Run("text input: a committed line break is Enter, so a field takes it as one", () =>
        {
            var ime = new ImeText();
            ime.Commit("a\nb");
            Assert.Eq("'a' down:Enter up:Enter 'b'", Describe(Done(ime)));
        });

        t.Run("text input: a reset ends a composition showing, and drops what was pending", () =>
        {
            var ime = new ImeText();
            ime.Preedit("か", 3, 3);
            Done(ime);
            ime.Commit("lost");
            var events = new List<WindowEvent>();
            ime.Reset(events.Add);
            Assert.Eq("compose:end", Describe(events));
            Assert.Eq("", Describe(Done(ime)), "the commit went with it");
            events.Clear();
            ime.Reset(events.Add);
            Assert.Eq("", Describe(events), "nothing composing: nothing to end");
        });
    }
}
