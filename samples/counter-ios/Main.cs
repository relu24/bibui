// The counter on iPhone and iPad: the same build as samples/counter, in a
// UIWindowScene through Bibui.Platform.iOS, drawn by the managed rasterizer.
// UIKit owns the loop, so the frame's body is handed to IosWindow.Run, which
// draws it on the display link whenever there is a frame to draw: a touch, a
// key, a rotation, or one the runtime owes.
using Bibui.Core.Runtime;
using Bibui.Platform.iOS;
using Bibui.Raster.Managed.Backend;
using Foundation;
using UIKit;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("ios15.0")]
[assembly: System.Runtime.Versioning.SupportedOSPlatform("maccatalyst15.0")]

namespace Counter;

public static class Program
{
    public static void Main(string[] args) => UIApplication.Main(args, null, typeof(AppDelegate));
}

[Register("AppDelegate")]
public sealed class AppDelegate : UIApplicationDelegate
{
    public override bool FinishedLaunching(UIApplication application, NSDictionary? launchOptions) => true;
}

[Register("SceneDelegate")]
public sealed class SceneDelegate : UIResponder, IUIWindowSceneDelegate
{
    private IosWindow? _window;
    private int _count;

    [Export("window")]
    public UIWindow? Window { get; set; }

    [Export("scene:willConnectToSession:options:")]
    public void WillConnect(UIScene scene, UISceneSession session, UISceneConnectionOptions connectionOptions)
    {
        if (scene is not UIWindowScene windowScene) return;
        var runtime = BibuiRuntime.Create();
        var window = _window = IosWindow.Open(windowScene);
        Window = window.View.Window;
        runtime.WakeUp = window.Wake;
        runtime.WindowClipboard = (window.GetClipboardText, window.SetClipboardText);
        var managed = new ManagedRenderer(window.Cpu);

        IosWindow.Run(window, () => runtime.FramesRequested > 0, () =>
        {
            // Taken before the frame is built, so what the build asks for is still owed after it.
            runtime.ConsumeFrame();
            runtime.BeginBuild(window.Frame, window.Events);
            var column = runtime.BeginParent(runtime.Column());
            // Below the notch and the status bar: the frame is laid out on the whole screen.
            runtime.Gap(runtime.SafeArea.Top + 16f);
            runtime.Text($"Clicked {_count} times");
            if (runtime.Button("add", "Add one").Clicked) _count++;
            runtime.EndParent(column);
            runtime.EndBuild();
            window.SetTextInput(runtime.TextInput);
            IosWindow.BeginDraw(window);
            managed.Draw(runtime.DrawList);
            IosWindow.EndDraw(window);
        });
    }
}
