using System.Numerics;

namespace Bibui.Core.Runtime;

public sealed partial class BibuiRuntime
{
    // ── Layout motion, tweens and cues ───────────────────────────────────────
    // Three more ways to say where something is and let the runtime ease it,
    // for a caller that describes its whole frame each time (an immediate-mode
    // document) and never sees the values in between:
    //
    //   AnimateLayout  a box laid out somewhere else than last frame is painted
    //                  where it was and slides to where it is now;
    //   Animate(span)  a row of numbers (a chart's bars) eases to new values as one;
    //   Cue            a value that changed starts a one-shot run from 0 to 1
    //                  (a card turning, a field shaking), at rest otherwise.
    //
    // All three keep Motion's rules: at rest when first asked, stepped once at
    // the end of the frame on its Dt, evicted when nobody asks, and arrived in
    // one step under ReducedMotion.

    private readonly List<(Box Box, AnimKey Key, Transition Transition, UiNode? Within)> _layoutMotion = new();

    /// <summary>
    /// Paints <paramref name="box"/> where it was laid out last frame and slides
    /// it, by <paramref name="transition"/>, to where it is laid out in this
    /// one: a card moving to another column, a row moving up when the one
    /// above it goes. Its layout slot moves at once; only the painting (and the
    /// pointer test, which follows the painting) travels. Ask every frame the
    /// box is built; <paramref name="id"/> is what makes it the same box across
    /// frames, wherever in the tree it is built.
    ///
    /// <para>Where is measured in the content of the views that scroll: a page
    /// that scrolls does not make what is on it slide. A box whose ancestors
    /// slide too slides by its own move only. Asked for the first time, it is
    /// where it is laid out.</para>
    ///
    /// <para>With <paramref name="within"/>, a box around it, where is measured
    /// from that box: what moves the whole of it (a page laid out again at
    /// another width, a paragraph added above it) moves the box at once, and
    /// only a move inside it slides.</para>
    /// </summary>
    public void AnimateLayout(string id, Box box, Transition transition, UiNode? within = null)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(box);
        _layoutMotion.Add((box, AnimKey.For(id, "layout"), transition, within));
    }

    /// <summary>
    /// After layout: each box asked for in <see cref="AnimateLayout"/> is moved
    /// (by <see cref="Style.Translate"/>) from where it is laid out to where its
    /// position has eased to. Outer boxes first, so an inner one subtracts what
    /// the boxes around it were moved by.
    /// </summary>
    private void ApplyLayoutMotion()
    {
        if (_layoutMotion.Count == 0) return;
        // Outer first: a stable sort by depth keeps the build's order among equals.
        var order = _layoutMotion.Select((m, i) => (m, i, Depth(m.Box))).OrderBy(t => t.Item3).ThenBy(t => t.i).Select(t => t.m).ToList();
        foreach (var (box, key, transition, within) in order)
        {
            if (box.Parent is null) continue;   // built and not pushed: not in this frame's tree
            // Up to the box it is measured within (which moves it and all), or to the root.
            Vector2 scrolled = Vector2.Zero, moved = Vector2.Zero;
            for (UiNode? a = box.Parent; a is not null && a != within; a = a.Parent)
            {
                scrolled += a.ViewOffset;
                moved += a.Style.Translate;
            }
            if (within is not null) scrolled += within.ViewOffset;
            // Where it is, in the content of every view that scrolls.
            Vector2 at = box.Rect + scrolled - (within?.Rect ?? Vector2.Zero);
            var target = new Vector4(at, 0f, 0f);
            var cell = Drive(key, target, target, transition, 0.05f);
            // Less motion: in its new place in the frame it moved, not a frame later.
            if (Instant) Arrive(cell);
            Vector2 drawn = new(cell.Current.X, cell.Current.Y);
            // At rest it is not moved at all, not by a rounding's worth: a box with no transform is the common case.
            Vector2 by = drawn - at - moved;
            if (MathF.Abs(by.X) > 0.001f || MathF.Abs(by.Y) > 0.001f) box.Style.Translate += by;
        }
        _layoutMotion.Clear();

        static int Depth(UiNode n)
        {
            int d = 0;
            for (UiNode? a = n.Parent; a is not null; a = a.Parent) d++;
            return d;
        }
    }

    // ── A row of numbers ──────────────────────────────────────────────────────

    private sealed class TweenCell
    {
        public float[] From = [];
        public float[] To = [];
        public float[] Current = [];
        public int Leg;
        public bool Seeded;
    }

    private readonly ResourceCache<AnimKey, TweenCell> _tweens = new(keepFrames: 2);

    /// <summary>
    /// <paramref name="target"/>, a row of numbers, on its way there from the
    /// last row asked for under (<paramref name="id"/>, <paramref name="property"/>):
    /// every number on one leg of <paramref name="transition"/>, so the bars of
    /// a chart or the points of a line arrive together. A row of another length
    /// is at its target at once (there is nothing to ease from). Retargeted
    /// mid-flight, the new leg starts from where the numbers are.
    ///
    /// <para>The span handed back is the runtime's: read it in this frame's
    /// build (or copy it), don't keep it.</para>
    /// </summary>
    public ReadOnlySpan<float> Animate(string id, string property, ReadOnlySpan<float> target, Transition transition)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(property);
        var key = AnimKey.For(id, property);
        var cell = _tweens.FromKey(key, 0, static _ => new TweenCell());
        AnimKey LegKey(int leg) => AnimKey.For(id, property + "#" + leg);

        if (!cell.Seeded || cell.To.Length != target.Length)
        {
            cell.From = target.ToArray();
            cell.To = target.ToArray();
            cell.Current = target.ToArray();
            cell.Seeded = true;
            cell.Leg++;
            Drive(LegKey(cell.Leg), Vector4.UnitX, Vector4.UnitX, transition, 0.0005f);
            return cell.Current;
        }

        float p = Drive(LegKey(cell.Leg), Vector4.UnitX, Vector4.UnitX, transition, 0.0005f).Current.X;
        if (!target.SequenceEqual(cell.To))
        {
            // A new leg from wherever the numbers have got to.
            for (int i = 0; i < target.Length; i++) cell.From[i] = cell.From[i] + (cell.To[i] - cell.From[i]) * p;
            target.CopyTo(cell.To);
            cell.Leg++;
            p = Drive(LegKey(cell.Leg), Vector4.UnitX, Vector4.Zero, transition, 0.0005f).Current.X;
        }
        if (Instant) p = 1f;   // less motion: the new numbers in the frame they changed
        for (int i = 0; i < target.Length; i++) cell.Current[i] = cell.From[i] + (cell.To[i] - cell.From[i]) * p;
        return cell.Current;
    }

    // ── Cues ──────────────────────────────────────────────────────────────────

    private sealed class CueCell
    {
        public string Value = "";
        public string? From;
        public int Run;
    }

    private readonly ResourceCache<string, CueCell> _cues = new(keepFrames: 2);
    private static readonly Transition DefaultCue = Transition.Timed(0.4f, Easing.EaseInOut);

    /// <summary>
    /// A one-shot run, from 0 to 1 by <paramref name="transition"/>, each time
    /// <paramref name="value"/> differs from what it was last asked with: a card
    /// that turns when the side it shows changes, a field that shakes when the
    /// count of wrong answers goes up. At rest (1) when first asked and when
    /// nothing changed; a change mid-run starts it again from 0.
    /// <see cref="Bibui.Core.Cue.From"/> is the value it changed from, while it runs.
    /// <see cref="Cues"/> turns the progress into a flip, a shake or a pulse.
    /// </summary>
    public Cue Cue(string id, string value, Transition? transition = null)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(value);
        var cell = _cues.FromKey(id, value, static v => new CueCell { Value = v });
        if (cell.Value != value)
        {
            cell.From = cell.Value;
            cell.Value = value;
            cell.Run++;
        }
        // Less motion: nothing runs, not even for the frame it changed.
        if (cell.Run == 0 || Instant) return new Cue(1f, null);
        var motion = Drive(AnimKey.For(id, "cue#" + cell.Run), Vector4.UnitX, Vector4.Zero, transition ?? DefaultCue, 0.001f);
        bool running = motion.Current != motion.Target || motion.Velocity != Vector4.Zero;
        return running ? new Cue(motion.Current.X, cell.From) : new Cue(1f, null);
    }
}
