# Bibui.Platform.iOS

A window host for iPhone and iPad: a `UIView` filling a `UIWindowScene`, drawn on the CPU by
`ManagedRenderer` and shown as its layer's contents, paced by a `CADisplayLink`. Not published
yet: it is written and checked as far as Linux can check it, and has not run on a device.

```csharp
var window = IosWindow.Open(scene);                 // in the scene delegate's WillConnect
runtime.WakeUp = window.Wake;
runtime.WindowClipboard = (window.GetClipboardText, window.SetClipboardText);
var managed = new ManagedRenderer(window.Cpu);
IosWindow.Run(window, () => runtime.FramesRequested > 0, () =>
{
    runtime.ConsumeFrame();
    runtime.BeginBuild(window.Frame, window.Events);
    // ... build, inside runtime.Insets: the notch, the home indicator, the keyboard ...
    runtime.EndBuild();
    window.SetTextInput(runtime.TextInput);         // the on-screen keyboard while a field takes typing
    IosWindow.BeginDraw(window);
    managed.Draw(runtime.DrawList);
    IosWindow.EndDraw(window);
});
```

`samples/counter-ios` is the whole app around it: `AppDelegate`, `SceneDelegate`, `Info.plist`.

## What it does

| | |
|---|---|
| Frame | The view's bounds in points, at `UIScreen.nativeScale`; the display's rate (120 Hz on ProMotion with `CADisableMinimumFrameDurationOnPhone`). `WindowFrame.SafeArea` and `KeyboardHeight` from the safe area and the keyboard's frame. |
| Pacing | The display link runs while a frame is owed, a finger is held, a fling scrolls or a key repeats, and pauses otherwise. `Wake` is safe from any thread. |
| Touch | One finger (`TouchGesture`): a tap clicks; a drag up or down scrolls the page under it and flings on, slowing as UIScrollView does; a drag across presses and drags what it started on (sliders, selections); a finger held for half a second is a right click. A pen presses at once, as a mouse. Events carry `PointerKind.Touch` or `Pen`. |
| Keys | `KeyboardBridge`: a hardware key's press says its `Key` and modifiers (Command is Super, which the runtime reads as Ctrl); typing goes through UIKit (`insertText`), so dead keys and the system's input methods compose. The on-screen keyboard's return is Enter, its delete Backspace. Arrows and Delete repeat while held. |
| Keyboard on screen | Shown while a field takes typing (`SetTextInput(runtime.TextInput)`), through a one-point `UIKeyInput` view; hidden when none does, while the view itself stays first responder for a hardware keyboard. |
| Clipboard, mode, life | `UIPasteboard`; `Dark` and `OnAppearanceChanged`; `OnBackground` as the app leaves the foreground (save then: iOS may end it), and nothing drawn while away. |
| Text | FreeType and HarfBuzz linked into the app (`native/build.sh`, `buildTransitive/Bibui.Platform.iOS.targets`), found under their Linux names by a resolver (Mono) or at link time (`DirectPInvoke`, NativeAOT). |

## What is checked where

| | Linux | Mac |
|---|---|---|
| Touch, keys, frame logic | `dotnet run --project tests/ios-tests -c Release` (23 tests, one through the runtime) | the same |
| UIKit layer and the sample | `dotnet build tools/ios-typecheck -c Release`: compiled against `Microsoft.iOS.dll` from the published reference pack, with the platform analyzers, warnings as errors | `dotnet build bibui-platform-ios` (adds `net10.0-ios` on macOS) |
| FreeType and HarfBuzz | — | `bibui-platform-ios/native/build.sh` (Xcode) |
| Linking, the registrar, running | — | `dotnet build samples/counter-ios -t:Run` (the simulator), or with a device and a signing identity |

On Linux the project builds `net10.0` only (the logic); `-p:BibuiIos=true` adds `net10.0-ios`
anywhere the iOS workload is installed.

## On a Mac, first

1. Xcode 26 and `dotnet workload install ios` (with the .NET 10 SDK this repository uses).
2. `bibui-platform-ios/native/build.sh`
3. `dotnet build samples/counter-ios -t:Run` and check, in the simulator:
   - text draws (FreeType and HarfBuzz found: Debug runs on Mono and finds them through the
     resolver in `IosWindow`; if it does not, the symbols were not kept by the link — the
     targets force-load the libraries for this);
   - the colours are right (a frame is BGRA premultiplied, shown as little-endian
     premultiplied-first: red and blue swapped would mean the flags are wrong);
   - a tap on the button counts, a drag up does not;
   - rotating redraws at the new size, and the counter clears the notch.
4. `dotnet publish samples/counter-ios -c Release` (NativeAOT, `DirectPInvoke`) on a device.

## Not yet

- `UITextInput`: marked text (an input method's composition, shown at the caret through the
  runtime's `Composition`), autocorrection and dictation's replacements (`DeleteSurrounding`),
  the selection loupe. Typing is plain until then: autocorrection and smart punctuation are off.
- Two fingers: pinch, and scrolling across. A drag across drags; a box that scrolls across is
  scrolled from a trackpad.
- Presenting through an `IOSurface` with only the damaged rows copied; each frame is a new
  `CGImage` now.
- Emoji and fallback faces: `Fontconfig` is Linux's. iOS's own (Apple Color Emoji, the CJK
  faces) through Core Text is to come.
- The pointer's shape on a trackpad (`UIPointerInteraction`); more than one scene.
