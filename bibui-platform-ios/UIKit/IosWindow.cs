using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Bibui.Core;
using Bibui.Core.Draw;
using Bibui.Core.Runtime;
using Bibui.Core.Runtime.Platform;
using CoreAnimation;
using CoreFoundation;
using CoreGraphics;
using Foundation;
using UIKit;

namespace Bibui.Platform.iOS;

/// <summary>
/// A window on iOS and iPadOS: a <see cref="BibuiView"/> filling a UIWindow in
/// a scene, drawn on the CPU and shown as its layer's contents. What
/// <see cref="Open"/> makes, and <see cref="Run"/> draws. It knows no runtime:
/// the frame hands the runtime <see cref="Frame"/> and <see cref="Events"/>,
/// and the app wires <see cref="Wake"/> and the clipboard to it.
///
/// <para>UIKit owns the loop, as the browser does: <see cref="Run"/> returns
/// at once, and a CADisplayLink calls the frame on the main thread whenever
/// the window has one to draw. The frame is the same body a desktop loop has:</para>
/// <code>
/// var window = IosWindow.Open(scene);
/// runtime.WakeUp = window.Wake;
/// runtime.WindowClipboard = (window.GetClipboardText, window.SetClipboardText);
/// var managed = new ManagedRenderer(window.Cpu);
/// IosWindow.Run(window, () => runtime.FramesRequested > 0, () =>
/// {
///     runtime.ConsumeFrame();
///     runtime.BeginBuild(window.Frame, window.Events);
///     // ... build ...
///     runtime.EndBuild();
///     window.SetTextInput(runtime.TextInput);
///     IosWindow.BeginDraw(window);
///     managed.Draw(runtime.DrawList);
///     IosWindow.EndDraw(window);
/// });
/// </code>
///
/// <list type="bullet">
/// <item><b>Pacing</b>: the display link runs at the display's rate (up to
/// 120 Hz on ProMotion, with CADisableMinimumFrameDurationOnPhone in the app's
/// Info.plist) while the window owes a frame, a finger is held or a fling
/// scrolls, and pauses otherwise; input, a resize and <see cref="Wake"/> (from
/// any thread) start it again.</item>
/// <item><b>Size</b>: the view's bounds in points are the frame's logical
/// size, UIScreen.nativeScale its scale; the safe area and the on-screen
/// keyboard are in <see cref="WindowFrame.SafeArea"/> and
/// <see cref="WindowFrame.KeyboardHeight"/>, and the frame is laid out on the
/// whole view.</item>
/// <item><b>Input</b>: one finger by <see cref="TouchGesture"/> (tap, scroll
/// with momentum, drag across, hold for a right click); a pen as a mouse; a
/// hardware keyboard and the on-screen one by <see cref="KeyboardBridge"/>. The
/// on-screen keyboard shows while a field takes typing
/// (<see cref="SetTextInput"/>).</item>
/// <item><b>Drawing</b>: BGRA premultiplied, which is Core Graphics' own
/// little-endian premultiplied-first, so a frame is shown without swizzling,
/// as a CGImage in the view's layer.</item>
/// </list>
/// </summary>
[SupportedOSPlatform("ios15.0")]
[SupportedOSPlatform("maccatalyst15.0")]
public sealed class IosWindow : IDisposable
{
    private readonly BibuiView _view;
    private readonly UIWindow _window;
    private readonly TouchGesture _touch;
    private readonly KeyboardBridge _keys;
    private readonly NSObject[] _observers;
    private CADisplayLink? _link;
    private Func<bool>? _frameOwed;
    private Action? _frame;
    private bool _dirty = true, _visible = true, _closing, _failed;
    private double? _keyboardTop;

    // The frame's memory, pinned, at the view's size in pixels.
    private byte[] _bgra = [];
    private int _width, _height;

    static IosWindow()
    {
        // FreeType and HarfBuzz are linked into the app (native/build.sh, the package's targets):
        // bibui's text asks for them by their Linux names, which are the app itself here.
        NativeLibrary.SetDllImportResolver(typeof(Bibui.Text.TextLayer).Assembly, (name, _, _) =>
            name is "libfreetype.so.6" or "libharfbuzz.so.0" ? NativeLibrary.GetMainProgramHandle() : 0);
    }

    private IosWindow(UIWindowScene scene)
    {
        _touch = new TouchGesture(Queue);
        _keys = new KeyboardBridge(Queue);
        _view = new BibuiView(this);
        _window = new UIWindow(scene) { RootViewController = new BibuiViewController(_view) };
        _window.MakeKeyAndVisible();
        _view.BecomeFirstResponder();   // a hardware keyboard's keys, with no on-screen keyboard
        var center = NSNotificationCenter.DefaultCenter;
        _observers =
        [
            center.AddObserver(UIKeyboard.WillChangeFrameNotification, KeyboardChanged),
            center.AddObserver(UIKeyboard.WillHideNotification, _ => { _keyboardTop = null; Changed(); }),
            center.AddObserver(UIApplication.DidEnterBackgroundNotification, _ =>
            {
                _visible = false;
                _keys.ReleaseAll();
                _touch.Cancelled();
                OnBackground?.Invoke();
            }),
            center.AddObserver(UIApplication.WillEnterForegroundNotification, _ => { _visible = true; Changed(); }),
        ];
    }

    /// <summary>
    /// Opens a window filling <paramref name="scene"/>: a UIWindow with a
    /// <see cref="BibuiView"/>, made key and visible. On the main thread, from
    /// the scene delegate's <c>WillConnect</c>.
    /// </summary>
    public static IosWindow Open(UIWindowScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        return new IosWindow(scene);
    }

    /// <summary>The view the window draws in, for an app that adds UIKit of its own around it.</summary>
    public UIView View => _view;

    /// <summary>The memory this frame is drawn into, from <see cref="BeginDraw"/> to <see cref="EndDraw"/>: BGRA premultiplied at the view's size in pixels.</summary>
    public CpuTarget Cpu { get; } = new();

    /// <summary>What the fingers and keys did since the last frame, in order: the frame hands it to the runtime, which empties it.</summary>
    public readonly List<WindowEvent> Events = [];

    /// <summary>This frame's window, for <c>runtime.BeginBuild(window.Frame, window.Events)</c>.</summary>
    public WindowFrame Frame
    {
        get
        {
            var b = _view.Bounds;
            var i = _view.SafeAreaInsets;
            var screen = _view.Window?.WindowScene?.Screen ?? UIScreen.MainScreen;
            return IosMetrics.Frame(b.Width, b.Height, screen.NativeScale, screen.MaximumFramesPerSecond,
                new EdgeInsets((float)i.Top, (float)i.Right, (float)i.Bottom, (float)i.Left), _keyboardTop);
        }
    }

    /// <summary>Whether the system shows the app in dark mode: for the theme the app picks.</summary>
    public bool Dark => _view.TraitCollection.UserInterfaceStyle == UIUserInterfaceStyle.Dark;

    /// <summary>Called on the main thread when the system's light or dark mode changes.</summary>
    public Action? OnAppearanceChanged { get; set; }

    /// <summary>
    /// Called on the main thread as the app goes to the background, where iOS
    /// may end it without a word: the moment to save.
    /// </summary>
    public Action? OnBackground { get; set; }

    /// <summary>
    /// Whether a finger first moving across at a point (logical px) is on
    /// something that scrolls across, which it then scrolls rather than drags:
    /// <c>window.ScrollsAcross = runtime.ScrollsAcrossAt</c>. None, a finger
    /// across always drags.
    /// </summary>
    public Func<float, float, bool>? ScrollsAcross { get => _touch.ScrollsAcross; set => _touch.ScrollsAcross = value; }

    /// <summary>Whether the app is in the foreground. A window in the background draws nothing.</summary>
    public bool IsVisible => _visible;

    /// <summary>Closed, or its frame threw: it draws no more frames.</summary>
    public bool IsClosing => _closing;

    /// <summary>The text on the system's pasteboard, or null.</summary>
    public string? GetClipboardText() => UIPasteboard.General.String;

    /// <summary>Puts <paramref name="text"/> on the system's pasteboard.</summary>
    public void SetClipboardText(string text) => UIPasteboard.General.String = text;

    /// <summary>The pointer's shape: nothing on a touch screen yet (a trackpad's pointer keeps its own).</summary>
    public void SetCursor(CursorShape shape) { }

    /// <summary>
    /// The field that takes typing after each frame (<c>runtime.TextInput</c>):
    /// while one does, the view that takes text is the first responder and the
    /// on-screen keyboard shows; once none does, it goes away and a hardware
    /// keyboard's keys still arrive.
    /// </summary>
    public void SetTextInput(TextInput? input) => _view.TakeText(input is not null);

    /// <summary>Makes the display link run, so a frame asked for is drawn. Safe from any thread.</summary>
    public void Wake() => DispatchQueue.MainQueue.DispatchAsync(Resume);

    /// <summary>
    /// Draws the window with <paramref name="frame"/> on the main thread
    /// whenever it owes a frame: input came, the view changed size, or
    /// <paramref name="frameOwed"/> says the app owes one. Returns at once.
    /// </summary>
    public static void Run(IosWindow window, Func<bool> frameOwed, Action frame)
    {
        ArgumentNullException.ThrowIfNull(window);
        (window._frameOwed, window._frame) = (frameOwed, frame);
        window._link ??= CADisplayLink.Create(window.Tick);
        window._link.PreferredFrameRateRange = CAFrameRateRange.Create(30f, 120f, 120f);
        window._link.AddToRunLoop(NSRunLoop.Main, NSRunLoopMode.Common);
    }

    /// <summary>Points <see cref="Cpu"/> at the frame's memory, at the view's size in pixels: after the build, before the renderer draws.</summary>
    public static void BeginDraw(IosWindow window)
    {
        var f = window.Frame;
        int w = f.Width, h = f.Height;
        if (w != window._width || h != window._height || window._bgra.Length == 0)
        {
            window._bgra = GC.AllocateArray<byte>(w * h * 4, pinned: true);
            (window._width, window._height) = (w, h);
        }
        window.Cpu.Pixels = new RasterPixels(Marshal.UnsafeAddrOfPinnedArrayElement(window._bgra, 0), w, h, w * 4);
    }

    /// <summary>Shows what was drawn into <see cref="Cpu"/>: the frame becomes the view's layer's contents.</summary>
    public static void EndDraw(IosWindow window) => window._view.Show(window._bgra, window._width, window._height);

    /// <summary>Stops drawing, and lets go of the window's observers. The UIWindow stays the scene's.</summary>
    public void Dispose()
    {
        if (_closing) return;
        _closing = true;
        _link?.Invalidate();
        _link = null;
        foreach (var o in _observers) NSNotificationCenter.DefaultCenter.RemoveObserver(o);
    }

    // ── From the view, on the main thread ───────────────────────────────────

    internal TouchGesture Touch => _touch;
    internal KeyboardBridge Keys => _keys;

    internal void Queue(WindowEvent e)
    {
        Events.Add(e);
        Resume();
    }

    /// <summary>Something the frame is built on changed: the view's size, its safe area, the keyboard, the mode.</summary>
    internal void Changed()
    {
        _dirty = true;
        Resume();
    }

    internal void AppearanceChanged()
    {
        OnAppearanceChanged?.Invoke();
        Changed();
    }

    private void Resume()
    {
        if (_link is { Paused: true } link && !_closing && !_failed) link.Paused = false;
    }

    private void KeyboardChanged(NSNotification note)
    {
        var end = UIKeyboard.FrameEndFromNotification(note);
        var screen = _view.Window?.WindowScene?.Screen ?? UIScreen.MainScreen;
        var inView = _view.ConvertRectFromCoordinateSpace(end, screen.CoordinateSpace);
        // A keyboard below the view, or floating off it (iPad), covers none of it.
        _keyboardTop = inView.Y < _view.Bounds.Height && inView.GetMaxY() >= _view.Bounds.Height - 1 ? inView.Y : null;
        Changed();
    }

    private void Tick()
    {
        if (_link is not { } link || _frame is null) return;
        double now = link.Timestamp;
        _touch.Tick(now);
        _keys.Tick(now);
        bool owed = _visible && (_dirty || Events.Count > 0 || _frameOwed?.Invoke() == true);
        if (owed)
        {
            _dirty = false;
            try { _frame(); }
            catch
            {
                _failed = true;
                link.Paused = true;
                throw;
            }
        }
        else if (!_touch.NeedsTicks && !_keys.NeedsTicks) link.Paused = true;
    }
}
