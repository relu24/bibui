using Bibui.Core;
using Bibui.Core.Runtime;
using Bibui.Core.Runtime.Platform;
using Bibui.Core.TextEdit;
using Bibui.Core.Theming;

/// <summary>The pointer's shape over the components that ask for one: the hand over a button, the text cursor over a field.</summary>
static class PointerShapeTests
{
    static void Eq<T>(T expected, T actual, string message)
    {
        if (!Equals(expected, actual)) throw new Exception($"{message}: expected {expected} but got {actual}");
    }

    /// <summary>A button, a disabled button and a text field, one under the other, in a 400×300 surface.</summary>
    sealed class Lab
    {
        public readonly BibuiRuntime Runtime = BibuiRuntime.Create();
        readonly BibuiStr _text = new(16);
        readonly TextEditState _edit = new();

        public Lab()
        {
            Runtime.SetBuild(() =>
            {
                var column = Runtime.BeginParent(Runtime.Column());
                Runtime.Button("go", "Go");
                Runtime.Gap(20f);
                Runtime.Button("off", "Off", disabled: true);
                Runtime.Gap(20f);
                var field = Runtime.BeginParent(Runtime.Column().Sized(Bibui.Core.Size.Px(200f)));
                Runtime.TextField("name", _text, _edit);
                Runtime.EndParent(field);
                Runtime.EndParent(column);
                return column;
            }, ThemeRegistry.Load("bibui-dark"), TestBuild.Window(400, 300, 1f));
            Frame();
            Frame();   // laid out
        }

        public void Frame(params WindowEvent[] events) => Runtime.Step([.. events]);

        // The middle of a laid-out box, and the pointer moved there.
        public void Over(string id)
        {
            var box = Runtime.FindById(id)!;
            Frame(WindowEvent.Mouse(WindowEventKind.MouseMove, box.Rect.X + box.Extent.X / 2f, box.Rect.Y + box.Extent.Y / 2f, MouseButton.Unknown));
        }
    }

    public static void Register(Action<string, Action> run)
    {
        run("Pointer shape: the hand over a button that can be pressed, the text cursor over a field, the arrow elsewhere", () =>
        {
            var lab = new Lab();
            Eq(CursorShape.Default, lab.Runtime.Cursor, "nothing under the pointer yet");
            lab.Over("go");
            Eq(CursorShape.Pointer, lab.Runtime.Cursor, "over the button");
            lab.Over("off");
            Eq(CursorShape.Default, lab.Runtime.Cursor, "over the disabled button");
            lab.Over("name");
            Eq(CursorShape.Text, lab.Runtime.Cursor, "over the text field");
            lab.Frame(WindowEvent.Mouse(WindowEventKind.MouseMove, 390f, 290f, MouseButton.Unknown));
            Eq(CursorShape.Default, lab.Runtime.Cursor, "away from them all");
        });
    }
}
