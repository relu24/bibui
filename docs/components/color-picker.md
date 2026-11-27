# ColorPicker

A colour as a trigger: a small swatch of it and its hex in mono, with an
optional label above. A click opens a popover under it holding a saturation and
value square (saturation across, value down, over the hue's pure colour), a hue
strip, preset swatches if you give some, and a hex field. Drag in the square or
along the strip, click a preset, or type a hex, and the picker reports the
colour picked.

No fixture shows it yet.

## Build

```cs
public static ColorPickerWidget ColorPicker(
    this BibuiRuntime runtime,
    string id,
    string value,
    IReadOnlyList<string>? swatches = null,
    ReadOnlySpan<char> label = default,
    bool disabled = false,
    ComponentSize size = ComponentSize.Md)

public readonly record struct ColorPickerWidget(UiNode Node, string Value, bool Changed, bool Open, Interaction Interaction);
```

| Parameter | Meaning |
|---|---|
| `id` | The trigger's retained box. The popover is the dropdown `id + "-popover"`; in it, the square is `id + "-sv"`, the strip `id + "-hue"`, the field `id + "-hex"` and the presets `id + "-swatch-0"`, `-1` and on. |
| `value` | The colour to show: `#rrggbb` or `#rgb`, either case, the `#` optional. A value that is neither is shown as it is, on an empty swatch. |
| `swatches` | Presets, in the same forms, eight to a row. The one that is the colour is ringed. |
| `label` | A small secondary caption above the trigger. |
| `disabled` | Draws the trigger on the raised surface with disabled text. Swallows the press and never opens. |
| `size` | The trigger's text size and swatch: 14 px at `Sm`, 16 at `Md`, 20 larger. |

The trigger is as large as its swatch and hex. The popover is
`ColorPicker.PopoverWidth` (232 px) wide and opens 8 px under the trigger, its
left edge on the trigger's. When there is no room under it, it opens above the
trigger, and it is kept inside the window.

## Claims and reports

- The trigger claims `InteractionKinds.LeftPress`, or `Disabled`. A click opens
  the popover and another closes it. A press outside it closes it too, as for
  every dropdown.
- The square, the strip and the presets claim `LeftPress`. A press in the square
  or on the strip picks the colour under the pointer, and a drag keeps picking
  wherever the pointer goes, held to the edges.
- The field is a `TextField`. Whenever its text is a colour, that colour is
  picked; while it is half typed, nothing is. When the field is not focused it
  shows the colour.
- Escape closes the open popover, and is eaten. Escape in the field closes it too.
- It returns a `ColorPickerWidget`. On the frame a colour is picked, `Value` is
  that colour as `#rrggbb` in lower case and `Changed` is true. At other times
  `Value` is the string you passed, unchanged, so you can assign it every frame.
  `Open` says whether the popover is open, and `Interaction` is the trigger's.

## Colour maths

The picker works in HSV over RGB bytes. `ColorPicker.RgbToHsv` and
`ColorPicker.HsvToRgb` round to the nearest byte, so every hex goes to HSV and
back to the same bytes. The hex shown is always the value's own, so a colour
picked or typed reads the same when the picker is opened again.
`ColorPicker.TryParseHex`, `NormalizeHex` and `ToHex` read and write the hex.

## State the caller owns

The `value`. The picker keeps, per runtime and id, what a hex cannot say: the
hue of a grey and the saturation of black, so dragging through white or black
and back returns to the hue you had, and the field's text while you type. A
colour you set from outside replaces it.

## Theme tokens

- Trigger: `Surface` (or `SurfaceRaised` disabled), a `Border` edge
  (`BorderHover` hovered), `runtime.Theme.Borders.Width` wide; hex in
  `TextColor.Primary` (or `Disabled`), mono.
- Popover: `SurfaceRaised`, a `Border` edge, the theme's overlay elevation.
- Swatches: a `Border` edge, `TextPrimary` two pixels wide on the chosen preset,
  `BorderHover` hovered.
- Field: the input look, `TextField.InputStyle`.
- The square, the strip and the thumbs are drawn in the colours they show, not
  in theme colours. The thumbs are white with a dark ring so they show on any colour.

## Example

```csharp
using Bibui.Core;
using Bibui.Core.Runtime;

sealed class ThemeColour
{
    static readonly string[] Presets = ["#ef4444", "#22c55e", "#3b82f6", "#8b5cf6"];

    string _base = "#2f6fd0";   // the caller's state

    public UiNode Build(BibuiRuntime runtime)
    {
        var picker = runtime.ColorPicker("base", _base, Presets, label: "Base");
        _base = picker.Value;   // unchanged unless a colour was picked this frame
        return picker.Node;
    }
}
```
