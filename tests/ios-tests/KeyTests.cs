using Bibui.Core;
using Bibui.Core.Runtime.Platform;
using Bibui.Platform.iOS;

namespace Bibui.IosTests;

/// <summary>Hardware presses and the on-screen keyboard's text, as the runtime hears them: once each.</summary>
internal static class KeyTests
{
    // UIKeyboardHIDUsage values.
    private const int A = 0x04, Enter = 0x28, Backspace = 0x2A, Tab = 0x2B, Z = 0x1D, Left = 0x50;

    private sealed class Lab
    {
        public readonly List<WindowEvent> Events = [];
        public readonly KeyboardBridge Keys;
        public Lab(bool takesText) => Keys = new KeyboardBridge(Events.Add) { TakesText = takesText };

        public string Take()
        {
            var s = string.Join(" ", Events.Select(Describe));
            Events.Clear();
            return s;
        }
    }

    private static string Describe(WindowEvent e) => e.Kind switch
    {
        WindowEventKind.KeyDown => (e.Repeat ? "repeat:" : "down:") + e.Key + (e.Modifiers != KeyModifiers.None ? "+" + e.Modifiers : ""),
        WindowEventKind.KeyUp => "up:" + e.Key,
        WindowEventKind.KeyChar => "'" + e.CodePoint + "'",
        _ => e.Kind.ToString(),
    };

    public static void Register(Harness t)
    {
        t.Run("keys: HID usages are the keys at those places on a US layout", () =>
        {
            Assert.Eq(Key.A, HidKeys.ToKey(0x04));
            Assert.Eq(Key.Z, HidKeys.ToKey(0x1D));
            Assert.Eq(Key.Number1, HidKeys.ToKey(0x1E));
            Assert.Eq(Key.Number0, HidKeys.ToKey(0x27));
            Assert.Eq(Key.Enter, HidKeys.ToKey(0x28));
            Assert.Eq(Key.Escape, HidKeys.ToKey(0x29));
            Assert.Eq(Key.Slash, HidKeys.ToKey(0x38));
            Assert.Eq(Key.F1, HidKeys.ToKey(0x3A));
            Assert.Eq(Key.F12, HidKeys.ToKey(0x45));
            Assert.Eq(Key.F13, HidKeys.ToKey(0x68));
            Assert.Eq(Key.Left, HidKeys.ToKey(0x50));
            Assert.Eq(Key.Up, HidKeys.ToKey(0x52));
            Assert.Eq(Key.Keypad1, HidKeys.ToKey(0x59));
            Assert.Eq(Key.Keypad0, HidKeys.ToKey(0x62));
            Assert.Eq(Key.SuperLeft, HidKeys.ToKey(0xE3));
            Assert.Eq(Key.AltRight, HidKeys.ToKey(0xE6));
            Assert.Eq(Key.Unknown, HidKeys.ToKey(0x66));
        });

        t.Run("keys: UIKit's modifier flags, Command as Super", () =>
        {
            Assert.Eq(KeyModifiers.Shift | KeyModifiers.Super, HidKeys.ToModifiers(HidKeys.Shift | HidKeys.Command));
            Assert.Eq(KeyModifiers.Ctrl | KeyModifiers.Alt, HidKeys.ToModifiers(HidKeys.Control | HidKeys.Alternate));
            Assert.Eq(KeyModifiers.None, HidKeys.ToModifiers(HidKeys.AlphaShift), "Caps Lock modifies nothing the runtime reads");
        });

        t.Run("keys: typing into a field, a letter's press says its key and UIKit's text says the letter", () =>
        {
            var lab = new Lab(takesText: true);
            Assert.True(lab.Keys.Pressed(A, 0, "a", 0.0), "the press goes on to UIKit, which composes it");
            lab.Keys.InsertText("a");
            lab.Keys.Released(A, 0);
            Assert.Eq("down:A 'a' up:A", lab.Take());
        });

        t.Run("keys: typing into a field, Backspace and Enter are said once, by UIKit's text", () =>
        {
            var lab = new Lab(takesText: true);
            Assert.True(lab.Keys.Pressed(Backspace, 0, "\b", 0.0), "left to UIKit");
            lab.Keys.DeleteBackward();
            lab.Keys.Released(Backspace, 0);
            Assert.True(lab.Keys.Pressed(Enter, 0, "\r", 0.1), "left to UIKit");
            lab.Keys.InsertText("\n");
            lab.Keys.Released(Enter, 0);
            Assert.Eq("down:Backspace up:Backspace down:Enter up:Enter", lab.Take());
        });

        t.Run("keys: Shift+Tab is said by its press, and the tab UIKit types after it is dropped", () =>
        {
            var lab = new Lab(takesText: true);
            lab.Keys.Pressed(Tab, HidKeys.Shift, "\t", 0.0);
            lab.Keys.InsertText("\t");
            lab.Keys.Released(Tab, HidKeys.Shift);
            Assert.Eq("down:Tab+Shift up:Tab", lab.Take());
        });

        t.Run("keys: a shortcut is its press alone, and stays with the app", () =>
        {
            var lab = new Lab(takesText: true);
            Assert.True(!lab.Keys.Pressed(Z, HidKeys.Command, "z", 0.0), "not passed on to type a z");
            Assert.Eq("down:Z+Super", lab.Take());
        });

        t.Run("keys: with no field taking text, a press says its key and its characters", () =>
        {
            var lab = new Lab(takesText: false);
            Assert.True(!lab.Keys.Pressed(A, HidKeys.Shift, "A", 0.0), "nothing to pass on to");
            lab.Keys.Pressed(Enter, 0, "\r", 0.1);
            lab.Keys.Pressed(Z, HidKeys.Control, "\u001a", 0.2);
            Assert.Eq("down:A+Shift 'A' down:Enter down:Z+Ctrl", lab.Take());
        });

        t.Run("keys: the on-screen keyboard's text is typed, its return is Enter and its delete Backspace", () =>
        {
            var lab = new Lab(takesText: true);
            lab.Keys.InsertText("hé😀\n");
            lab.Keys.DeleteBackward();
            Assert.Eq("'h' 'é' '😀' down:Enter up:Enter down:Backspace up:Backspace", lab.Take());
        });

        t.Run("keys: a held arrow repeats after half a second, at the desktop's rate, until it is let go", () =>
        {
            var lab = new Lab(takesText: true);
            lab.Keys.Pressed(Left, 0, null, 10.0);
            lab.Keys.Tick(10.4);
            Assert.Eq("down:Left", lab.Take(), "no repeat yet");
            lab.Keys.Tick(10.5 + 2.5 * KeyboardBridge.RepeatInterval);
            Assert.Eq("repeat:Left repeat:Left repeat:Left", lab.Take(), "three by now");
            lab.Keys.Released(Left, 0);
            lab.Keys.Tick(12.0);
            Assert.Eq("up:Left", lab.Take());
            Assert.True(!lab.Keys.NeedsTicks, "nothing left to repeat");
        });

        t.Run("keys: keys taken away are let go", () =>
        {
            var lab = new Lab(takesText: false);
            lab.Keys.Pressed(Left, 0, null, 0.0);
            lab.Keys.Pressed(Z, HidKeys.Command, "z", 0.0);
            lab.Take();
            lab.Keys.ReleaseAll();
            Assert.Eq("up:Left up:Z", lab.Take());
            Assert.True(!lab.Keys.NeedsTicks, "and the repeat stops");
        });
    }
}
