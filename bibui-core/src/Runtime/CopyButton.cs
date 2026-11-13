using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace Bibui.Core.Runtime;

/// <summary>
/// A ghost button that puts a text on the clipboard: it reads "Copy", and
/// "Copied" for <see cref="CopiedFor"/> after a press, so the press shows it
/// took. The text comes in by value every frame and is made a string only on
/// the press.
///
/// <para>What it remembers is when each id was last pressed, per runtime; a
/// timer asks for the frame that turns the label back, so a window that sleeps
/// between frames still wakes for it.</para>
/// </summary>
public static class CopyButtonExtensions
{
    /// <summary>How long the button reads "Copied" after a press.</summary>
    public static TimeSpan CopiedFor { get; set; } = TimeSpan.FromSeconds(1.5);

    private sealed class State
    {
        public readonly Dictionary<string, long> Pressed = [];
        public readonly Dictionary<string, Timer> Timers = [];
    }

    private static readonly ConditionalWeakTable<BibuiRuntime, State> States = new();

    /// <summary>
    /// Builds the button named <paramref name="id"/>, which copies
    /// <paramref name="text"/> when pressed, and reports what happened to it this frame.
    /// </summary>
    public static BibuiWidget CopyButton(this BibuiRuntime runtime, string id, ReadOnlySpan<char> text,
        ComponentSize size = ComponentSize.Sm)
    {
        var button = Build(runtime, id, size);
        if (button.Clicked) Copied(runtime, id, new string(text));
        return button;
    }

    /// <summary>
    /// The same, for a text that costs something to make: <paramref name="text"/> is
    /// asked only when the button is pressed.
    /// </summary>
    public static BibuiWidget CopyButton(this BibuiRuntime runtime, string id, Func<string> text,
        ComponentSize size = ComponentSize.Sm)
    {
        ArgumentNullException.ThrowIfNull(text);
        var button = Build(runtime, id, size);
        if (button.Clicked) Copied(runtime, id, text());
        return button;
    }

    private static BibuiWidget Build(BibuiRuntime runtime, string id, ComponentSize size)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(id);
        var state = States.GetValue(runtime, static _ => new State());
        bool copied = state.Pressed.TryGetValue(id, out long at) && Stopwatch.GetElapsedTime(at) < CopiedFor;
        return runtime.Button(id, copied ? "Copied" : "Copy", ghost: true, size: size);
    }

    private static void Copied(BibuiRuntime runtime, string id, string text)
    {
        var state = States.GetValue(runtime, static _ => new State());
        runtime.ClipboardSet(text);
        state.Pressed[id] = Stopwatch.GetTimestamp();
        if (state.Timers.Remove(id, out var old)) old.Dispose();
        // Kept until replaced, so it is not collected before it fires.
        state.Timers[id] = new Timer(static r => ((BibuiRuntime)r!).RequestFrame(), runtime,
            CopiedFor + TimeSpan.FromMilliseconds(20), Timeout.InfiniteTimeSpan);
        runtime.RequestFrame();
    }
}
