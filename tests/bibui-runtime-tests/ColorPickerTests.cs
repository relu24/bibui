using Bibui.Core;
using Bibui.Core.Runtime;
using Bibui.Core.Runtime.Platform;
using Bibui.Core.TextEdit;

/// <summary>ColorPicker: what a click, a drag, a typed hex, a preset and Escape do to the colour it reports.</summary>
static class ColorPickerTests
{
    static void Eq<T>(T expected, T actual, string message)
    {
        if (!Equals(expected, actual)) throw new Exception($"{message}: expected {expected} but got {actual}");
    }

    static void IsTrue(bool value, string message)
    {
        if (!value) throw new Exception(message);
    }

    static readonly string[] Presets = ["#EF4444", "#22c55e", "#38f", "#8B5CF6"];

    /// <summary>A picker at the top left of a 600 × 500 window, its value applied every frame, as an app would.</summary>
    sealed class Lab
    {
        public readonly BibuiRuntime Runtime = BibuiRuntime.Create();
        public string Value;
        public ColorPickerWidget Last;
        public int Changes;

        public Lab(string start, string[]? swatches = null)
        {
            Value = start;
            Runtime.SetBuild(() => Runtime.Into(Runtime.Column(), () =>
            {
                Last = Runtime.ColorPicker("cp", Value, swatches ?? Presets, label: "Base");
                if (Last.Changed) Changes++;
                Value = Last.Value;
            }), TestBuild.Window(600, 500));
            Runtime.Step();
            Runtime.Step();
        }

        public void Open()
        {
            Runtime.Click("cp");
            Runtime.Step();   // laid out: the square and the strip have their rects
            IsTrue(Runtime.IsVisible("cp-sv"), "the popover is open");
        }

        public System.Drawing.RectangleF Bounds(string id) => Runtime.GetBounds(id);

        public void Down(float x, float y) { Runtime.ProcessEvent(new BibUiEvent { Kind = BibUiEventKind.MouseDown, Button = MouseButton.Left, X = x, Y = y }); Runtime.Step(); }
        public void Move(float x, float y) { Runtime.ProcessEvent(new BibUiEvent { Kind = BibUiEventKind.MouseMove, X = x, Y = y }); Runtime.Step(); }
        public void Up(float x, float y) { Runtime.ProcessEvent(new BibUiEvent { Kind = BibUiEventKind.MouseUp, Button = MouseButton.Left, X = x, Y = y }); Runtime.Step(); }
    }

    static string Hsv(double h, double s, double v)
    {
        var (r, g, b) = ColorPicker.HsvToRgb(h, s, v);
        return ColorPicker.ToHex(r, g, b);
    }

    public static void Register(Action<string, Action> run)
    {
        run("ColorPicker: every hex comes back from HSV as the bytes it was", () =>
        {
            for (int r = 0; r < 256; r += 3)
            for (int g = 0; g < 256; g += 5)
            for (int b = 0; b < 256; b += 1)
            {
                var (h, s, v) = ColorPicker.RgbToHsv((byte)r, (byte)g, (byte)b);
                var back = ColorPicker.HsvToRgb(h, s, v);
                if (back != ((byte)r, (byte)g, (byte)b))
                    throw new Exception($"{ColorPicker.ToHex((byte)r, (byte)g, (byte)b)} came back as {ColorPicker.ToHex(back.R, back.G, back.B)}");
            }
            Eq("#2f6fd0", ColorPicker.NormalizeHex("#2F6FD0"), "upper case is read and written lower");
            Eq("#3388ff", ColorPicker.NormalizeHex("#38f"), "#rgb is each digit twice");
            Eq("#00aa00", ColorPicker.NormalizeHex("0a0"), "the # may be left out");
            Eq(null, ColorPicker.NormalizeHex("#12"), "two digits are not a colour");
            Eq(null, ColorPicker.NormalizeHex("#12345g"), "nor is a digit that is not hex");
        });

        run("ColorPicker: the trigger shows the hex, a click opens the popover and another closes it", () =>
        {
            var lab = new Lab("#2F6FD0");
            Eq("#2f6fd0", lab.Runtime.GetText("cp"), "the trigger shows the colour as #rrggbb");
            Eq("#2F6FD0", lab.Value, "untouched, the value is handed back as it was given");
            IsTrue(!lab.Runtime.IsVisible("cp-sv"), "closed to start with");
            lab.Open();
            IsTrue(lab.Last.Open, "the widget says it is open");
            Eq("#2f6fd0", lab.Runtime.GetText("cp-hex"), "the field shows the hex");
            Eq(0, lab.Changes, "opening picks nothing");
            lab.Runtime.Click("cp");
            lab.Runtime.Step();
            IsTrue(!lab.Runtime.IsVisible("cp-sv"), "a second click on the trigger closes it");
        });

        run("ColorPicker: a press and a drag in the square set saturation across and value down", () =>
        {
            var lab = new Lab("#2f6fd0");
            var (hue, _, _) = ColorPicker.RgbToHsv(0x2f, 0x6f, 0xd0);
            lab.Open();
            var sq = lab.Bounds("cp-sv");
            IsTrue(sq.Width > 100f && sq.Height > 100f, $"the square is drawn, got {sq.Width}×{sq.Height}");

            lab.Down(sq.Right - 0.01f, sq.Top);
            Eq(Hsv(hue, 1.0, 1.0), lab.Value, "the top right is the hue at its fullest");
            lab.Move(sq.Left + sq.Width / 2f, sq.Top + sq.Height / 4f);
            Eq(Hsv(hue, 0.5, 0.75), lab.Value, "dragged to half across, a quarter down");
            lab.Move(sq.Left - 50f, sq.Bottom + 50f);
            Eq("#000000", lab.Value, "past the corner is the corner: black");
            lab.Move(sq.Left - 50f, sq.Top - 50f);
            Eq("#ffffff", lab.Value, "the top left is white");
            lab.Move(sq.Right + 50f, sq.Top - 50f);
            Eq(Hsv(hue, 1.0, 1.0), lab.Value, "and through black and white the hue is kept");
            lab.Up(sq.Right + 50f, sq.Top - 50f);
            IsTrue(lab.Runtime.IsVisible("cp-sv"), "a drag that ends outside the popover leaves it open");
            Eq(lab.Value, lab.Runtime.GetText("cp-hex"), "the field follows the square");
        });

        run("ColorPicker: the hue strip turns the colour round the wheel, keeping saturation and value", () =>
        {
            var lab = new Lab("#ff0000");
            lab.Open();
            var strip = lab.Bounds("cp-hue");
            lab.Down(strip.Left + strip.Width / 2f, strip.Top + strip.Height / 2f);
            Eq("#00ffff", lab.Value, "half way round from red is cyan");
            lab.Move(strip.Left + strip.Width / 3f, strip.Top + 40f);
            Eq("#00ff00", lab.Value, "a third of the way is green, the pointer off the strip");
            lab.Up(strip.Left + strip.Width / 3f, strip.Top + 40f);
        });

        run("ColorPicker: typing a hex picks it, #rgb as well, and what is not a colour picks nothing", () =>
        {
            var lab = new Lab("#2f6fd0");
            lab.Open();
            lab.Runtime.Fill("cp-hex", "#0a0");
            Eq("#00aa00", lab.Value, "#rgb picks its colour");
            lab.Runtime.Fill("cp-hex", "#C0FFEE");
            Eq("#c0ffee", lab.Value, "#rrggbb, in either case");
            lab.Runtime.Fill("cp-hex", "#12");
            Eq("#c0ffee", lab.Value, "half a hex changes nothing");
            Eq("#12", lab.Runtime.GetText("cp-hex"), "and stays in the field while it is typed");
            lab.Runtime.Press(Key.Enter);
            lab.Runtime.Step();   // the edit ended in the frame of the key; the next shows the colour
            Eq("#c0ffee", lab.Runtime.GetText("cp-hex"), "Enter ends the edit, and the field shows the colour again");
            Eq("#c0ffee", lab.Runtime.GetText("cp"), "as the trigger does");
        });

        run("ColorPicker: a preset picks its colour, which reads the same when opened again", () =>
        {
            var lab = new Lab("#2f6fd0");
            lab.Open();
            lab.Runtime.Click("cp-swatch-2");
            Eq("#3388ff", lab.Value, "the third preset, #38f, as #rrggbb");
            Eq(1, lab.Changes, "one change, on the frame of the click");
            lab.Runtime.Press(Key.Escape);
            IsTrue(!lab.Runtime.IsVisible("cp-sv"), "closed");
            Eq("#3388ff", lab.Runtime.GetText("cp"), "the trigger shows it");
            lab.Open();
            Eq("#3388ff", lab.Runtime.GetText("cp-hex"), "opened again, the field shows the same hex");
            Eq("#3388ff", lab.Value, "and nothing moved it");
            Eq(1, lab.Changes, "opening again changes nothing");
        });

        run("ColorPicker: a grey typed keeps the hue it had, so the square goes back to it", () =>
        {
            var lab = new Lab("#2f6fd0");
            var (hue, _, _) = ColorPicker.RgbToHsv(0x2f, 0x6f, 0xd0);
            lab.Open();
            lab.Runtime.Fill("cp-hex", "#808080");
            Eq("#808080", lab.Value, "the grey is picked");
            var sq = lab.Bounds("cp-sv");
            lab.Down(sq.Right - 0.01f, sq.Top);
            lab.Up(sq.Right - 0.01f, sq.Top);
            Eq(Hsv(hue, 1.0, 1.0), lab.Value, "the top right is still the blue's hue, not red");
        });

        run("ColorPicker: Escape closes the popover, from the field as well", () =>
        {
            var lab = new Lab("#2f6fd0");
            lab.Open();
            lab.Runtime.Press(Key.Escape);
            IsTrue(!lab.Runtime.IsVisible("cp-sv"), "Escape closes it");
            lab.Open();
            lab.Runtime.Click("cp-hex");
            IsTrue(lab.Runtime.IsFocused("cp-hex"), "a click puts the keyboard in the field");
            lab.Runtime.Press(Key.Escape);
            IsTrue(!lab.Runtime.IsVisible("cp-sv"), "Escape in the field closes it too");
            Eq("#2f6fd0", lab.Value, "and picks nothing");
        });

        run("ColorPicker: the square is drawn white to the hue across and to black down, the strip round the wheel", () =>
        {
            var lab = new Lab("#00ff00");
            lab.Open();
            var px = lab.Runtime.Frame();
            if (Environment.GetEnvironmentVariable("COLORPICKER_PNG") is { Length: > 0 } path) File.WriteAllBytes(path, px.PngBytes);
            var sq = lab.Bounds("cp-sv");
            var strip = lab.Bounds("cp-hue");
            (int R, int G, int B) At(float x, float y)
            {
                int i = ((int)y * px.Width + (int)x) * 4;
                return (px.RawBgraBytes[i + 2], px.RawBgraBytes[i + 1], px.RawBgraBytes[i]);
            }
            static bool Near((int R, int G, int B) a, (int R, int G, int B) b) =>
                Math.Abs(a.R - b.R) <= 12 && Math.Abs(a.G - b.G) <= 12 && Math.Abs(a.B - b.B) <= 12;
            IsTrue(Near(At(sq.Left + 3f, sq.Top + 3f), (255, 255, 255)), $"top left is white, got {At(sq.Left + 3f, sq.Top + 3f)}");
            IsTrue(Near(At(sq.Right - 30f, sq.Top + 3f), (24, 255, 24)), $"top right is the hue, green, got {At(sq.Right - 30f, sq.Top + 3f)}");
            IsTrue(Near(At(sq.Left + 3f, sq.Bottom - 2f), (0, 0, 0)), $"the bottom is black, got {At(sq.Left + 3f, sq.Bottom - 2f)}");
            IsTrue(Near(At(strip.Left + strip.Width * 4f / 6f, strip.Top + strip.Height / 2f), (0, 0, 255)),
                $"two thirds along the strip is blue, got {At(strip.Left + strip.Width * 4f / 6f, strip.Top + strip.Height / 2f)}");
        });

        run("ColorPicker: with no room under the trigger the popover opens over it, inside the window", () =>
        {
            var runtime = BibuiRuntime.Create();
            runtime.SetBuild(() => runtime.Into(runtime.Column(), () =>
            {
                runtime.Gap(300f);
                runtime.ColorPicker("cp", "#2f6fd0", Presets);
            }), TestBuild.Window(600, 360));
            runtime.Step();
            runtime.Step();
            runtime.Click("cp");
            runtime.Step();
            runtime.Step();
            var trigger = runtime.GetBounds("cp");
            var panel = runtime.GetBounds("cp-popover");
            IsTrue(panel.Bottom <= trigger.Top, $"over the trigger: the panel ends at {panel.Bottom}, the trigger starts at {trigger.Top}");
            IsTrue(panel.Top >= 0f, $"and inside the window, from {panel.Top}");
        });

        run("ColorPicker: a press outside closes it, and a disabled picker does not open", () =>
        {
            var lab = new Lab("#2f6fd0");
            lab.Open();
            lab.Down(580f, 480f);
            lab.Up(580f, 480f);
            IsTrue(!lab.Runtime.IsVisible("cp-sv"), "a press outside dismisses it");

            var off = BibuiRuntime.Create();
            off.SetBuild(() => off.Into(off.Column(), () => off.ColorPicker("cp", "#2f6fd0", disabled: true)),
                TestBuild.Window(600, 500));
            off.Step();
            off.Step();
            off.Click("cp");
            off.Step();
            IsTrue(!off.IsVisible("cp-sv"), "disabled, a click opens nothing");
        });
    }
}
