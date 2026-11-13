using System.Text;
using Bibui.Core;
using Bibui.Core.Runtime;
using Bibui.Core.Runtime.Platform;

namespace Bibui.Platform.Wayland;

/// <summary>
/// The text side of zwp_text_input_v3, with no protocol in it: what is told
/// to the input method about the field (its text around the caret, in UTF-8
/// byte offsets) and what the input method's events at a <c>done</c> become
/// (<see cref="WindowEvent"/>s, in UTF-16). Kept apart from the proxies so it
/// is tested without a compositor.
///
/// <para>The protocol counts in bytes of UTF-8 and the runtime in UTF-16 units;
/// every count that crosses is converted here, against the text it counts in:
/// a deletion against the surrounding text last sent, a preedit's caret
/// against the preedit.</para>
/// </summary>
internal sealed class ImeText
{
    /// <summary>The protocol's bound on set_surrounding_text: fewer bytes than this.</summary>
    public const int MaxSurroundingBytes = 4000;

    /// <summary>The field's text sent as surrounding text: an excerpt around the caret, and where the caret and anchor are in it, in bytes.</summary>
    public readonly record struct Surrounding(string Text, int Cursor, int Anchor);

    // What the input method was last told, in UTF-16 units of the excerpt: its deletions count from here.
    private string _sent = "";
    private int _sentLo, _sentHi;

    // This done's pending events; a done applies them and starts over.
    private string? _preedit;
    private int _preeditBegin, _preeditEnd;
    private string? _commit;
    private uint _deleteBefore, _deleteAfter;

    // Whether a composition is showing: an empty Compose is sent only to end one.
    private bool _composing;

    /// <summary>
    /// The text of <paramref name="input"/> around its caret, under
    /// <see cref="MaxSurroundingBytes"/>, as the input method would be told it.
    /// </summary>
    public static Surrounding Excerpt(TextInput input)
    {
        var all = input.Text.Str;
        int cursor = Math.Clamp(input.Cursor, 0, all.Length), anchor = Math.Clamp(input.Mark, 0, all.Length);
        int lo = Math.Min(cursor, anchor), hi = Math.Max(cursor, anchor);

        // Out from the selection a character at a time, before and after in turn, while the bytes fit.
        int start = lo, end = hi;
        int bytes = Encoding.UTF8.GetByteCount(all[lo..hi]);
        if (bytes >= MaxSurroundingBytes)
        {
            // A selection too long to send whole: the caret's end of it.
            (start, end) = cursor >= anchor ? (Math.Max(lo, Back(all, hi, MaxSurroundingBytes - 4)), hi) : (lo, Forward(all, lo, MaxSurroundingBytes - 4));
            bytes = Encoding.UTF8.GetByteCount(all[start..end]);
        }
        bool grew = true;
        while (grew)
        {
            grew = false;
            if (start > 0)
            {
                int step = start >= 2 && char.IsLowSurrogate(all[start - 1]) && char.IsHighSurrogate(all[start - 2]) ? 2 : 1;
                int b = Encoding.UTF8.GetByteCount(all[(start - step)..start]);
                if (bytes + b < MaxSurroundingBytes) { start -= step; bytes += b; grew = true; }
            }
            if (end < all.Length)
            {
                int step = end + 1 < all.Length && char.IsHighSurrogate(all[end]) && char.IsLowSurrogate(all[end + 1]) ? 2 : 1;
                int b = Encoding.UTF8.GetByteCount(all[end..(end + step)]);
                if (bytes + b < MaxSurroundingBytes) { end += step; bytes += b; grew = true; }
            }
        }

        string text = new(all[start..end]);
        int cursorInText = Math.Clamp(cursor - start, 0, text.Length), anchorInText = Math.Clamp(anchor - start, 0, text.Length);
        return new Surrounding(text, Utf8Length(text.AsSpan(0, cursorInText)), Utf8Length(text.AsSpan(0, anchorInText)));
    }

    /// <summary><paramref name="s"/> was sent: a deletion the input method asks for next is counted against it.</summary>
    public void Sent(Surrounding s)
    {
        int cursor = Utf16At(s.Text, s.Cursor), anchor = Utf16At(s.Text, s.Anchor);
        (_sent, _sentLo, _sentHi) = (s.Text, Math.Min(cursor, anchor), Math.Max(cursor, anchor));
    }

    // ── The input method's events ────────────────────────────────────────────

    public void Preedit(string? text, int cursorBegin, int cursorEnd) => (_preedit, _preeditBegin, _preeditEnd) = (text, cursorBegin, cursorEnd);

    public void Commit(string? text) => _commit = text;

    public void DeleteSurrounding(uint before, uint after) => (_deleteBefore, _deleteAfter) = (before, after);

    /// <summary>
    /// A <c>done</c>: the pending events, applied in the protocol's order, as
    /// window events into <paramref name="emit"/> — a deletion around the
    /// caret, the committed text as typed characters (a line break as Enter),
    /// then the composition that is showing now (or its end). Pending starts over.
    /// </summary>
    public void Done(Action<WindowEvent> emit)
    {
        if (_deleteBefore > 0 || _deleteAfter > 0)
        {
            int before = BytesBack(_sent, _sentLo, _deleteBefore);
            int after = BytesForward(_sent, _sentHi, _deleteAfter);
            emit(WindowEvent.DeleteSurrounding(before, after));
        }
        if (!string.IsNullOrEmpty(_commit))
            foreach (var rune in _commit.EnumerateRunes())
            {
                if (rune.Value == '\n')
                {
                    emit(WindowEvent.KeyPress(Key.Enter));
                    emit(WindowEvent.KeyRelease(Key.Enter));
                }
                else emit(WindowEvent.Text(rune));
            }

        if (!string.IsNullOrEmpty(_preedit))
        {
            // Bytes into the preedit, -1 for no caret: then it is at the end.
            int begin = _preeditBegin < 0 ? _preedit.Length : Utf16At(_preedit, _preeditBegin);
            int end = _preeditEnd < 0 ? _preedit.Length : Utf16At(_preedit, _preeditEnd);
            emit(WindowEvent.Compose(_preedit, begin, Math.Max(begin, end)));
            _composing = true;
        }
        else if (_composing)
        {
            emit(WindowEvent.Compose("", 0, 0));
            _composing = false;
        }
        (_preedit, _commit, _deleteBefore, _deleteAfter) = (null, null, 0, 0);
    }

    /// <summary>
    /// The input method let go of the field (leave, a disable): a composition
    /// showing is ended, and pending events are dropped, as an enable drops them.
    /// </summary>
    public void Reset(Action<WindowEvent> emit)
    {
        if (_composing) emit(WindowEvent.Compose("", 0, 0));
        _composing = false;
        (_preedit, _commit, _deleteBefore, _deleteAfter) = (null, null, 0, 0);
    }

    // ── Bytes and UTF-16 ─────────────────────────────────────────────────────

    internal static int Utf8Length(ReadOnlySpan<char> s) => Encoding.UTF8.GetByteCount(s);

    // The UTF-16 offset in s of byte offset bytes; a byte inside a character counts as its end.
    internal static int Utf16At(string s, int bytes)
    {
        int at = 0, counted = 0;
        foreach (var rune in s.EnumerateRunes())
        {
            if (counted >= bytes) break;
            counted += rune.Utf8SequenceLength;
            at += rune.Utf16SequenceLength;
        }
        return at;
    }

    // UTF-16 units of the characters that are bytes bytes of s before from: whole characters, as far as s goes.
    internal static int BytesBack(string s, int from, uint bytes)
    {
        int at = from;
        long left = bytes;
        while (left > 0 && at > 0)
        {
            int step = at >= 2 && char.IsLowSurrogate(s[at - 1]) && char.IsHighSurrogate(s[at - 2]) ? 2 : 1;
            left -= Encoding.UTF8.GetByteCount(s.AsSpan(at - step, step));
            at -= step;
        }
        return from - at;
    }

    // The same, after from.
    internal static int BytesForward(string s, int from, uint bytes)
    {
        int at = from;
        long left = bytes;
        while (left > 0 && at < s.Length)
        {
            int step = at + 1 < s.Length && char.IsHighSurrogate(s[at]) && char.IsLowSurrogate(s[at + 1]) ? 2 : 1;
            left -= Encoding.UTF8.GetByteCount(s.AsSpan(at, step));
            at += step;
        }
        return at - from;
    }

    // Where to start, back from end, for at most max bytes; and where to end, forward from start.
    private static int Back(ReadOnlySpan<char> s, int end, int max)
    {
        int at = end, bytes = 0;
        while (at > 0)
        {
            int step = at >= 2 && char.IsLowSurrogate(s[at - 1]) && char.IsHighSurrogate(s[at - 2]) ? 2 : 1;
            int b = Encoding.UTF8.GetByteCount(s[(at - step)..at]);
            if (bytes + b > max) break;
            bytes += b; at -= step;
        }
        return at;
    }

    private static int Forward(ReadOnlySpan<char> s, int start, int max)
    {
        int at = start, bytes = 0;
        while (at < s.Length)
        {
            int step = at + 1 < s.Length && char.IsHighSurrogate(s[at]) && char.IsLowSurrogate(s[at + 1]) ? 2 : 1;
            int b = Encoding.UTF8.GetByteCount(s[at..(at + step)]);
            if (bytes + b > max) break;
            bytes += b; at += step;
        }
        return at;
    }
}
