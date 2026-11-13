namespace Bibui.Core.TextEdit;

/// <summary>
/// Where the caret and the other end of the selection are in a text, and the
/// edits that got it there, to undo.
///
/// <para>Every offset in text editing — Cursor and Mark here, and
/// TextOp's Range, NewCursor and NewMark — counts UTF-16 code units: chars,
/// the index into a string or a Span&lt;char&gt;. Not code points (👨 is one
/// code point but two chars), and not what reads as one character (🧑‍🚀 is
/// one cluster but three code points and five chars). A cursor always sits
/// on a cluster boundary, as the text layer sets the text
/// (TextLayer.ScanCluster).</para>
///
/// <para>A field records each change it makes to the text as a step, which
/// <see cref="Undo"/> takes back and <see cref="Redo"/> makes again, the caret
/// and selection with it. Typing is one step until it pauses in kind: a space
/// after a word, a move of the caret, a delete. A run of Backspaces, or of
/// Deletes, is one step the same way. A new edit forgets what was undone.</para>
///
/// <para>Some runs of the text may be atoms (<see cref="Atoms"/>): a chip for
/// an attached file, say, that edits as one. The caret never stops inside one,
/// a selection that reaches into one grows to cover it, Backspace or Delete
/// beside one removes it whole, and nothing typed or pasted lands inside one.
/// An edit before an atom moves it with its text. Undo and redo put atoms back
/// with the text.</para>
///
/// <para>The text is the caller's, and the caller may change it between frames.
/// Such a change is noticed, by the text's length and a hash of it, the next
/// time the state is used with the text, and the history and the atoms are
/// forgotten: their offsets are into a text that is gone.</para>
/// </summary>
public sealed class TextEditState
{
    public int Cursor = 0;  // In chars, on a cluster boundary
    public int Mark = 0;    // In chars, on a cluster boundary

    /// <summary>How many steps are kept to undo; the oldest goes first.</summary>
    public const int HistoryLimit = 500;

    readonly List<Step> _undo = new(), _redo = new();
    readonly List<TextAtom> _atoms = new();   // in order, none overlapping
    bool _open;   // the last step may take the next edit into it
    long _length; int _hash;   // the text as the last step left it

    /// <summary>
    /// The atoms in the text, in order and never overlapping, at the offsets
    /// they have now: what to read back with the text when it is sent.
    /// </summary>
    public IReadOnlyList<TextAtom> Atoms => _atoms;

    internal List<TextAtom> AtomList => _atoms;

    /// <summary>
    /// Puts <paramref name="label"/> into <paramref name="text"/> at the caret, over
    /// the selection, as an atom drawn on <paramref name="color"/> and carrying
    /// <paramref name="tag"/>; the caret goes after it. One step to undo.
    /// </summary>
    public void InsertAtom(BibuiStr text, ReadOnlySpan<char> label, UiColor color, string? tag = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (label.IsEmpty) throw new ArgumentException("An atom holds at least one char.", nameof(label));
        Sync(text);
        KeepOffAtoms();
        int start = Math.Min(Cursor, Mark), end = Math.Max(Cursor, Mark);
        int after = start + label.Length;
        Apply(text, start, end, label, after, after, StepKind.Other, new TextAtom(start, label.Length, color, tag));
    }

    /// <summary>
    /// Makes the <paramref name="length"/> chars of <paramref name="text"/> at
    /// <paramref name="start"/>, already there, an atom: a draft read back with
    /// its chips, say. They must not reach into another atom. One step to undo.
    /// </summary>
    public void AddAtom(BibuiStr text, int start, int length, UiColor color, string? tag = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        Sync(text);
        if (length <= 0 || start < 0 || start + length > text.Length)
            throw new ArgumentOutOfRangeException(nameof(start), $"An atom of {length} at {start} is not in a text of {text.Length}.");
        foreach (var other in _atoms)
            if (start < other.End && other.Start < start + length)
                throw new ArgumentException($"An atom at {start}..{start + length} would overlap the one at {other.Start}..{other.End}.");
        Apply(text, start, start, default, Cursor, Mark, StepKind.Other, new TextAtom(start, length, color, tag));
        KeepOffAtoms();
    }

    /// <summary>
    /// Puts <paramref name="insert"/> into <paramref name="text"/> at the caret, over the
    /// selection, the way a paste does: one step to undo, the caret after it, and the
    /// atoms around it kept and moved. For an app writing into a field it does not own
    /// the keyboard of (a message taken back into a prompt, a snippet), where changing
    /// the text directly would make the field forget its history and its atoms.
    /// </summary>
    public void Insert(BibuiStr text, ReadOnlySpan<char> insert)
    {
        ArgumentNullException.ThrowIfNull(text);
        Sync(text);
        KeepOffAtoms();
        int start = Math.Min(Cursor, Mark), end = Math.Max(Cursor, Mark);
        int after = start + insert.Length;
        Apply(text, start, end, insert, after, after, StepKind.Other);
    }

    /// <summary>There is an edit to take back.</summary>
    public bool CanUndo => _undo.Count > 0;

    /// <summary>There is an undone edit to make again.</summary>
    public bool CanRedo => _redo.Count > 0;

    /// <summary>
    /// Takes the last step back in <paramref name="text"/>, putting the caret
    /// and selection where they were before it. False when there is none.
    /// </summary>
    public bool Undo(BibuiStr text)
    {
        ArgumentNullException.ThrowIfNull(text);
        Sync(text);
        if (_undo.Count == 0) return false;
        Step step = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        text.ReplaceRange((step.Start, step.Start + step.Inserted.Length), step.Removed);
        (Cursor, Mark) = (step.CursorBefore, step.MarkBefore);
        Restore(step.AtomsBefore);
        _redo.Add(step);
        Remember(text);
        return true;
    }

    /// <summary>
    /// Makes the last undone step again in <paramref name="text"/>, putting the
    /// caret and selection where it left them. False when there is none.
    /// </summary>
    public bool Redo(BibuiStr text)
    {
        ArgumentNullException.ThrowIfNull(text);
        Sync(text);
        if (_redo.Count == 0) return false;
        Step step = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        text.ReplaceRange((step.Start, step.Start + step.Removed.Length), step.Inserted);
        (Cursor, Mark) = (step.CursorAfter, step.MarkAfter);
        Restore(step.AtomsAfter);
        _undo.Add(step);
        Remember(text);
        return true;
    }

    /// <summary>Forgets every step, to undo and to redo.</summary>
    public void ForgetHistory()
    {
        _undo.Clear();
        _redo.Clear();
        _open = false;
    }

    // What kind of edit a step is, which decides what may join it.
    internal enum StepKind { Other, Typing, DeleteBack, DeleteForward }

    // One change: Removed at Start replaced by Inserted, and the caret and
    // selection on either side of it.
    sealed class Step
    {
        public int Start;
        public string Removed = "", Inserted = "";
        public int CursorBefore, MarkBefore, CursorAfter, MarkAfter;
        public StepKind Kind;
        public TextAtom[] AtomsBefore = [], AtomsAfter = [];
    }

    // Ends the step being typed: the next edit starts one of its own.
    internal void Seal() => _open = false;

    // Notices a change to text made by someone else since the last step, and
    // forgets the history and the atoms, whose offsets were into the text before it.
    internal void Sync(BibuiStr text)
    {
        if (_undo.Count == 0 && _redo.Count == 0 && _atoms.Count == 0) return;
        if (text.Length == _length && string.GetHashCode(text.Str) == _hash) return;
        ForgetHistory();
        _atoms.Clear();
    }

    TextAtom[] Snapshot() => _atoms.Count == 0 ? [] : _atoms.ToArray();

    void Restore(TextAtom[] atoms)
    {
        _atoms.Clear();
        _atoms.AddRange(atoms);
    }

    // The atom at with at strictly inside it, or -1.
    internal int AtomAround(int at)
    {
        for (int i = 0; i < _atoms.Count; i++)
        {
            if (_atoms[i].Start >= at) break;
            if (at < _atoms[i].End) return i;
        }
        return -1;
    }

    // An offset moved out of the atom it is inside, if any: to its end going
    // forwards, its start going back, and its nearer edge going neither way.
    internal int OffAtom(int at, int direction)
    {
        int i = AtomAround(at);
        if (i < 0) return at;
        var atom = _atoms[i];
        if (direction > 0) return atom.End;
        if (direction < 0) return atom.Start;
        return at - atom.Start <= atom.End - at ? atom.Start : atom.End;
    }

    // The caret and the mark kept out of atoms: a selection grows to cover the
    // atoms it reaches into, and a caret alone goes to the nearer edge.
    internal void KeepOffAtoms()
    {
        if (_atoms.Count == 0) return;
        if (Cursor == Mark) { Cursor = Mark = OffAtom(Cursor, 0); return; }
        int direction = Math.Sign(Cursor - Mark);
        Cursor = OffAtom(Cursor, direction);
        Mark = OffAtom(Mark, -direction);
    }

    // [start, end) grown to cover the atoms it reaches into.
    internal (int Start, int End) Cover(int start, int end) => (OffAtom(start, -1), OffAtom(end, +1));

    // The atoms after an edit replacing [start, end) with inserted chars: those
    // before it stay, those after it move, and those in it are gone.
    void ShiftAtoms(int start, int end, int inserted)
    {
        int by = inserted - (end - start);
        for (int i = _atoms.Count - 1; i >= 0; i--)
        {
            var atom = _atoms[i];
            if (atom.End <= start) continue;
            if (atom.Start >= end) _atoms[i] = atom with { Start = atom.Start + by };
            else _atoms.RemoveAt(i);
        }
    }

    void Remember(BibuiStr text)
    {
        _length = text.Length;
        _hash = string.GetHashCode(text.Str);
        _open = false;
    }

    // Replaces [start, end) of text with insert, leaving the caret and the
    // mark at the offsets given, and records it: as a step of its own, or
    // into the last when it carries on what that one was doing.
    // An atom given is added once the others have moved.
    internal void Apply(BibuiStr text, int start, int end, ReadOnlySpan<char> insert,
        int cursor, int mark, StepKind kind, TextAtom? atom = null)
    {
        Sync(text);
        string removed = new(text.Str[start..end]);
        int cursorBefore = Cursor, markBefore = Mark;
        TextAtom[] atomsBefore = Snapshot();
        text.ReplaceRange((start, end), insert);
        ShiftAtoms(start, end, insert.Length);
        if (atom is { } added)
        {
            int at = 0;
            while (at < _atoms.Count && _atoms[at].Start < added.Start) at++;
            _atoms.Insert(at, added);
        }
        (Cursor, Mark) = (cursor, mark);
        if (removed.Length == 0 && insert.IsEmpty && atom is null) return;

        _redo.Clear();
        Step? last = _open && _undo.Count > 0 ? _undo[^1] : null;
        bool joins = last is not null && last.Kind == kind && cursorBefore == last.CursorAfter
            && markBefore == last.MarkAfter && kind switch
        {
            // On from where the typing got to; a space after a word starts the next step.
            StepKind.Typing => removed.Length == 0 && start == last.Start + last.Inserted.Length
                && !(char.IsWhiteSpace(insert[0]) && !char.IsWhiteSpace(last.Inserted[^1])),
            StepKind.DeleteBack => insert.IsEmpty && end == last.Start,
            StepKind.DeleteForward => insert.IsEmpty && start == last.Start,
            _ => false,
        };
        if (joins)
        {
            if (kind == StepKind.Typing) last!.Inserted += new string(insert);
            else if (kind == StepKind.DeleteBack) { last!.Removed = removed + last.Removed; last.Start = start; }
            else last!.Removed += removed;
            (last.CursorAfter, last.MarkAfter) = (cursor, mark);
            last.AtomsAfter = Snapshot();
        }
        else
        {
            _undo.Add(new Step
            {
                Start = start, Removed = removed, Inserted = new string(insert),
                CursorBefore = cursorBefore, MarkBefore = markBefore, CursorAfter = cursor, MarkAfter = mark,
                Kind = kind, AtomsBefore = atomsBefore, AtomsAfter = Snapshot(),
            });
            if (_undo.Count > HistoryLimit) _undo.RemoveAt(0);
        }
        Remember(text);
        _open = kind != StepKind.Other;
    }
}

/// <summary>
/// A run of a text that edits as one (<see cref="TextEditState.Atoms"/>): the
/// <paramref name="Length"/> chars at <paramref name="Start"/>, drawn as a pill
/// on <paramref name="Color"/>, with the caller's <paramref name="Tag"/> — the
/// path of the file a chip stands for, say.
/// </summary>
public readonly record struct TextAtom(int Start, int Length, UiColor Color, string? Tag = null)
{
    /// <summary>Where it ends: the offset after its last char.</summary>
    public int End => Start + Length;
}
