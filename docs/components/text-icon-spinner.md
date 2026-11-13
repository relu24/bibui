# Text, RichText, Icon and Spinner

These are the runtime's own leaves, not component classes. They are
methods on `BibuiRuntime` that every component builds from. Each one links a
node under the parent in scope and returns it, so you can change it before the
frame is laid out.

| Text | Bold, large, accent | Wrapped (see [TextField](text-field.md)) |
|---|---|---|
| ![text-label](images/text-label.png) | ![text-centered-accent](images/text-centered-accent.png) | ![text-wrapped-autosize-mid](images/text-wrapped-autosize-mid.png) |

| Icon | Icon, secondary | Spinner |
|---|---|---|
| ![icon-default](images/icon-default.png) | ![icon-color-secondary](images/icon-color-secondary.png) | ![spinner-default](images/spinner-default.png) |

Fixtures: `text-label`, `text-align-right`, `text-centered-accent`,
`text-color-disabled`, `text-size-xl`, `text-size-xxl`, `text-tracked-eyebrow`,
`text-wrapped-autosize-short`, `label-default`, the `icon-*` fixtures and
`spinner-default`. [Fixtures by component](fixtures.md) lists them all.

## Text

```cs
public Text Text(ReadOnlySpan<char> text, FontSize? fontSize = null, UiColor? textColor = null, FontSlot? family = null, FontWeight? weight = null)
public Text TextFromId(string id, ReadOnlySpan<char> text, FontSize? fontSize = null, UiColor? textColor = null, FontSlot? family = null, FontWeight? weight = null)

public void BeginFontSize(FontSize size)
public void EndFontSize()
public void BeginFontFace(FontSlot? family = null, FontWeight? weight = null)
public void EndFontFace()
```

`FontSize` and `FontFace` are the same Begins, handing back a scope whose
`Dispose` is the End.

- `text` is copied into the node, so a `string`, a slice of a `BibuiStr` or
  text formatted into a stack buffer will all do, and may change as soon as the
  call returns.
- `fontSize` is a `ComponentSize` step (`Sm`, `Md`, `Lg`, `Xl`, `Xxl`) or
  `FontSize.Px(n)`. Without one, the text uses the size begun with
  `BeginFontSize`, or `Md`.
- `textColor` is a token (`UiColor.TextSecondary`, or a `TextColor` such as
  `TextColor.Secondary`). Without one, it is `TextPrimary`.
- The weight comes from `weight`, or `BeginFontFace(weight: FontWeight.Bold)`.
  The family comes from `family`, or the one begun, or the body family.
  `FontSlot.Mono` is set in the theme's `FontFamilyMono` when the app has
  registered it, else the system's monospace font (on Linux, fontconfig's),
  else the body family. A character the family lacks is drawn from a font
  that has it: see *Fonts, fallback and emoji* in [Concepts](../concepts.md).
- `FontWeight` is the face: `Regular`, `Bold`, `Italic` or `BoldItalic`. A
  weight begun replaces the one in scope, slant included, so `Bold` inside an
  `Italic` scope is upright bold. The built-in Inter has an italic at both
  weights. A family an app registers is set in its file nearest the theme's
  weight in that slant (`FontRegistry.Register(family, files)` reads each
  file's weight and slant from the file), and in its nearest upright when it
  has no italic.
- Text has grayscale edges, or subpixel ones, which keep thin stems solid on
  an RGB-striped panel: `runtime.Fonts.UseTextAntialias(TextAntialias.Subpixel)`.
  Keep grayscale for any other display (BGR, OLED, or not known). Layout is
  the same either way; subpixel text costs about twice as much to draw on the
  CPU renderers.
- A text is as large as what it holds, unless a size is begun with
  `BeginSizeX` or `BeginSizeY`. One line, no wrapping: for wrapped text use
  `runtime.RichText` (below), with no runs if it is all one style, or
  `runtime.MultilineTextField` with `events: 0` for text that can be selected.
- `Text` is keyless and pooled. Use `TextFromId` when the text must be found
  again, by a test or an animation.

## RichText

```cs
public RichText RichText(ReadOnlySpan<char> text, ReadOnlySpan<TextStyleRun> runs, FontSize? fontSize = null,
    UiColor? textColor = null, FontSlot? family = null, FontWeight? weight = null, TextWrap wrap = TextWrap.Words)
public RichText RichTextFromId(string id, ReadOnlySpan<char> text, ReadOnlySpan<TextStyleRun> runs, ...)

public readonly record struct TextStyleRun(int Start, int Length)
{
    public UiColor? Color { get; init; }
    public FontWeight? Weight { get; init; }
    public FontSlot? Family { get; init; }
    public UiColor? Background { get; init; }
}
```

One text whose stretches are set differently: a line of highlighted code, a
diff line with its changed words, a paragraph with a **bold** word, an inline
`code` span and an @mention. It is measured, broken into lines and drawn as one
text, so a run that goes on past the end of a line keeps its style on the next.

```csharp
const string line = "if (count > 0) return count;";
ReadOnlySpan<TextStyleRun> runs =
[
    new(0, 2)   { Color = UiColor.Accent, Weight = FontWeight.Bold },        // if
    new(4, 5)   { Background = UiColor.SurfaceRaised },                      // count
    new(15, 6)  { Color = UiColor.Accent, Weight = FontWeight.Bold },        // return
];
runtime.RichText(line, runs, family: FontSlot.Mono).Sized(Size.Fill);
```

- `text` and `runs` are copied into the node, as `Text` copies its text.
- The text's own arguments are `Text`'s: its size, colour, family and weight,
  or those in scope. A char no run covers is set in them.
- A run is the `Length` chars from `Start`, and says only how they differ: a
  `Color` token, a `Weight`, a `Family`, and a `Background` tint. What it
  leaves null is the text's own, so a run that colours keeps the text's
  weight. Every run is the text's size.
- Runs are in order and do not overlap, and stay inside the text. One that
  does not throws `ArgumentException` where the text is built. A run of no
  chars is allowed and does nothing.
- **Sizing.** As `Text`: on an axis with nothing begun, it is as large as its
  text. With no width of its own it is as wide as its widest line and breaks
  only at line breaks (`\n`, `\r`, `\r\n`). Give it a width, a share of its
  parent (`.Sized(Size.Fill)`, inside a parent with a width) or pixels, and it
  breaks at that width and is as tall as its lines.
- **Breaking.** `TextWrap.Words` breaks at spaces, as a text field does: as
  many words on a line as fit, and a word wider than the line is a line of its
  own, not cut. A word with a run inside it (`foo**bar**`) is one word,
  measured in both faces. `TextWrap.Characters` breaks between any two
  characters, for code, paths and logs; a run boundary is always a place it
  may break. With no runs, it breaks exactly where `Text`'s text layer breaks
  the same chars.
- **Lines.** Every line is as tall as the tallest face the text uses, from its
  highest ascent to its lowest descent, and the lines are a text field's
  advance apart (1.4 × the size, or the line's height if that is more). Every
  run on a line stands on the line's one baseline, whatever its face.
- **Tints.** A run's `Background` is drawn behind its chars on each line it
  is on, as tall as the line and rounded by the theme's small radius
  (`Radii.Sm`). It takes no room, so a tinted run measures as it would
  without one; pad the chars themselves (a space either side) for more air.
- `RichText` is keyless and pooled. Use `RichTextFromId` for one that must be
  found again.

`Markdown` still lays a paragraph out as a row of `Text`s per line: its links
are boxes that take a press, and its code spans take padding, neither of which
a run carries. A `RichText` is the leaf for text that only needs to look
different in places.

## Icon

```cs
public Icon Icon(string name, float? size = null)
```

- `name` is a Lucide-style glyph name, such as `"search"`, `"check"` or
  `"chevron-down"`, or the name of an icon the app registered (below). Names
  ignore case. An unknown name throws in a debug build and draws its first
  letter in a release build; check a name that comes from data with
  `Icon.IsKnown`.
- `size` is the side in pixels. Without one, the icon uses the font size in
  scope, so an icon beside a label matches the label.
- Set `Color` on the returned `Icon`. Without it, the icon is `TextPrimary`.

### Icons of the app's own

```cs
public static void Icons.Register(string name, string svgPathData)
public static bool Icons.IsBuiltIn(string? name)
public static IReadOnlyList<string> Icons.Names
```

An app that needs an icon bibui does not have registers it once, at start-up,
before the first frame:

```csharp
Icons.Register("moon", "M12 3a6 6 0 009 9 9 9 0 11-9-9z");   // Lucide, ISC
// ...
runtime.Icon("moon", 16f);
```

- `svgPathData` is the `d` attribute of an SVG path, drawn by the same rules
  as the built-in set: a **24×24 viewBox**, **stroked 2 units wide** with
  **round caps and joins**, never filled, scaled to the icon's size. Draw it
  for that grid; Lucide's and Feather's icons already are.
- An icon of several elements is one path: join their path data, starting each
  part with an absolute `M` (a lone element's leading `m` is relative to the
  origin), and write a `<circle cx cy r>` as two arcs,
  `M{cx+r} {cy}a{r} {r} 0 1 1-{2r} 0 {r} {r} 0 0 1 {2r} 0z`. Commands M L H V C
  S Q T A Z are supported, absolute and relative.
- The path is checked when it is registered, so bad data fails at start-up,
  not when a frame is painted: a parse error, a path that does not begin with
  a move, a number that is not finite, or a path with nothing to stroke throws
  `FormatException`, naming the icon.
- A built-in name throws `ArgumentException`: an app icon cannot replace one of
  bibui's. Registering the same name with the same path again does nothing,
  so a start-up routine may run twice; with other path data it throws, since
  two parts of the app disagree about what the name draws.
- Registration is plain strings: no discovery, no reflection, safe under Native
  AOT. It is meant to finish before the first frame; reads while it happens
  are safe, but there is no unregistering.
- `Icon.IsKnown` and the fixture verifier's unknown-icon check see registered
  icons. `Icons.Names` lists every name, built-in then registered, for a
  gallery or a picker.
- Ship the icon's licence with the app. The showcase's `AppIcons.cs` registers
  five Lucide icons and credits them in `NOTICE`.

## Spinner

```cs
public Spinner Spinner(float diameter = 24f)
```

- A ring that turns by itself: it asks for the next frame, so it needs no clock
  from you.
- The arc is `TextPrimary` and the track ring is `Border`, unless you set
  `Color` or `TrackColor` on the returned `Spinner`.

## Claims and reports

None of them claims or reports anything.

## Example

```csharp
using Bibui.Core;
using Bibui.Core.Runtime;

sealed class SearchStatus
{
    const string Heading = "OVERVIEW";
    const string Searching = "Searching…";

    public bool Busy { get; set; }   // the caller's state, shown

    public UiNode Build(BibuiRuntime runtime)
    {
        var column = runtime.BeginParent(runtime.Column());
        runtime.BeginFontFace(weight: FontWeight.Bold);
        runtime.Text(Heading, ComponentSize.Sm, TextColor.Secondary);
        runtime.EndFontFace();
        runtime.Gap(8f);

        var row = runtime.BeginParent(runtime.Row());
        if (Busy) runtime.Spinner(16f);
        else runtime.Icon("search", 16f).Color = UiColor.Accent;
        runtime.Gap(8f);
        runtime.Text(Searching, ComponentSize.Sm);
        runtime.EndParent(row);
        runtime.EndParent(column);
        return column;
    }
}
```
