# Splitter

The band between two panes that a drag moves, sharing the room between them: a
retained box 8 px across the split, as long as the panes, with a grip in its
middle. Drag it and the splitter reports the size of the pane before it, moved
by the pointer's travel and kept between two bounds. While it is under the
pointer or held, the pointer is the resize shape for its axis.

It has no fixture yet. The gallery's SplitPane page shows both axes.

## Build

```cs
public static SplitterWidget Splitter(
    this BibuiRuntime runtime,
    string id,
    float size,
    float min,
    float max,
    LayoutAxis axis,
    float? reset = null)

public readonly record struct SplitterWidget(UiNode Node, float Size, Interaction Interaction);

public const float Thickness = 8f;   // Splitter.Thickness, the band across the split
```

| Parameter | Meaning |
|---|---|
| `id` | The band's retained box. |
| `size` | The pane before the splitter, along `axis`: its width side by side, its height one above the other. |
| `min`, `max` | The bounds the size is kept between. A `max` below `min` is `min`. |
| `axis` | The axis the panes are laid along: `LayoutAxis.X` for panes side by side, with an upright band between them; `LayoutAxis.Y` for one above the other. |
| `reset` | The size a double press sets. None by default. |

Build it in a row (`X`) or a column (`Y`) between the two panes, a parent
whose size along the axis is known. The band is as long as its parent across
the axis. Build the first pane before the splitter and size it after, from
`Size`, so it is laid out at the size the drag made this frame; size the
second pane to fill what is left.

## Claims and reports

- The band claims `InteractionKinds.LeftPress`.
- It returns a `SplitterWidget`. While the band is held, `Size` is the size
  it was pressed at plus the pointer's travel since, along the axis, kept
  between the bounds: the band stays under the pointer wherever on it the press
  landed, and past a bound the size waits there until the pointer comes back.
  A press, its drag and its release in one frame move it as far as they
  travelled. At other times `Size` is the size you passed, kept between the
  bounds, so you can assign it every frame.
- While the band is under the pointer or held, it sets `runtime.Cursor` to
  `CursorShape.ResizeHorizontal` (`X`) or `ResizeVertical` (`Y`). A
  `BibuiApp` shows it on the window; a loop of its own calls
  `window.SetCursor(runtime.Cursor)` after the frame.

## State the caller owns

The `size`. What the drag started from is kept on the band, from the press to
the release.

## Theme tokens

- Grip: `Border`, `BorderHover` under the pointer or held. The band draws
  nothing else.

## Example

```csharp
using Bibui.Core;
using Bibui.Core.Runtime;

sealed class Workspace
{
    const string Files = "Files";
    const string Editor = "Editor";

    float _sidebar = 240f;   // the caller's state

    public UiNode Build(BibuiRuntime runtime)
    {
        var row = runtime.BeginParent(runtime.Row().Sized(Size.Fill, Size.Fill));
        var sidebar = runtime.BeginParent(runtime.Column());   // sized once the splitter has said how wide
        runtime.Text(Files);
        runtime.EndParent(sidebar);

        _sidebar = runtime.Splitter("workspace-split", _sidebar, min: 160f, max: 480f, LayoutAxis.X, reset: 240f).Size;
        sidebar.Sized(Size.Px(_sidebar), Size.Fill);

        var editor = runtime.BeginParent(runtime.Column().Sized(Size.Fill, Size.Fill));
        runtime.Text(Editor);
        runtime.EndParent(editor);
        runtime.EndParent(row);
        return row;
    }
}
```
