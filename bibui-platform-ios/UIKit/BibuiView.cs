using System.Runtime.Versioning;
using Bibui.Core;
using Bibui.Core.Runtime.Platform;
using CoreGraphics;
using Foundation;
using ObjCRuntime;
using UIKit;

namespace Bibui.Platform.iOS;

/// <summary>
/// The view an <see cref="IosWindow"/> draws in and takes input on: its
/// layer shows each frame, its touches go to the window's
/// <see cref="TouchGesture"/>, and a hardware keyboard's presses to its
/// <see cref="KeyboardBridge"/>. It is the first responder while no field takes
/// typing, so keys arrive and no on-screen keyboard shows; while one does, its
/// <see cref="TextEntry"/> is, and the keyboard shows.
/// </summary>
[SupportedOSPlatform("ios15.0")]
[SupportedOSPlatform("maccatalyst15.0")]
public sealed class BibuiView : UIView
{
    private readonly IosWindow _host;
    private readonly TextEntry _entry;
    private CGSize _size;

    internal BibuiView(IosWindow host) : base(CGRect.Empty)
    {
        _host = host;
        MultipleTouchEnabled = false;   // one finger: TouchGesture's
        Opaque = true;
        ContentMode = UIViewContentMode.ScaleToFill;
        Layer.ContentsGravity = CoreAnimation.CALayer.GravityResize;
        _entry = new TextEntry(host) { Frame = new CGRect(0, 0, 1, 1), Hidden = false, Alpha = 0.01f };
        AddSubview(_entry);
        // Light or dark: told by registration from iOS 17, by TraitCollectionDidChange before it.
        if (OperatingSystem.IsIOSVersionAtLeast(17) || OperatingSystem.IsMacCatalystVersionAtLeast(17))
            RegisterForTraitChanges([typeof(UITraitUserInterfaceStyle)], (_, previous) =>
            {
                if (previous.UserInterfaceStyle != TraitCollection.UserInterfaceStyle) _host.AppearanceChanged();
            });
    }

    public override bool CanBecomeFirstResponder => true;

    /// <summary>Whether a field takes typing: the text entry is then the first responder, and the keyboard shows.</summary>
    internal void TakeText(bool takes)
    {
        if (takes == _host.Keys.TakesText) return;
        _host.Keys.TakesText = takes;
        if (takes) _entry.BecomeFirstResponder();
        else BecomeFirstResponder();
    }

    /// <summary>The frame: <paramref name="bgra"/>, BGRA premultiplied, <paramref name="width"/> × <paramref name="height"/> pixels, as the layer's contents.</summary>
    internal void Show(byte[] bgra, int width, int height)
    {
        if (width <= 0 || height <= 0 || bgra.Length < width * height * 4) return;
        using var data = NSData.FromArray(bgra);
        using var provider = new CGDataProvider(data);
        using var space = CGColorSpace.CreateSrgb();
        // BGRA premultiplied as bytes is a 32-bit little-endian pixel with alpha first, premultiplied.
        using var image = new CGImage(width, height, 8, 32, width * 4, space,
            CGBitmapFlags.ByteOrder32Little | CGBitmapFlags.PremultipliedFirst, provider, null, false, CGColorRenderingIntent.Default);
        Layer.Contents = image;
    }

    // ── What the frame is built on ──────────────────────────────────────────

    public override void LayoutSubviews()
    {
        base.LayoutSubviews();
        if (Bounds.Size == _size) return;
        _size = Bounds.Size;
        _host.Changed();
    }

    public override void SafeAreaInsetsDidChange()
    {
        base.SafeAreaInsetsDidChange();
        _host.Changed();
    }

#pragma warning disable CA1422 // obsolete from iOS 17, which registers instead (above); iOS 15 and 16 have only this
    public override void TraitCollectionDidChange(UITraitCollection? previousTraitCollection)
    {
        base.TraitCollectionDidChange(previousTraitCollection);
        if (OperatingSystem.IsIOSVersionAtLeast(17) || OperatingSystem.IsMacCatalystVersionAtLeast(17)) return;
        if (previousTraitCollection?.UserInterfaceStyle != TraitCollection.UserInterfaceStyle) _host.AppearanceChanged();
    }
#pragma warning restore CA1422

    // ── Touches ─────────────────────────────────────────────────────────────

    public override void TouchesBegan(NSSet touches, UIEvent? evt)
    {
        if (touches.AnyObject is not UITouch t) return;
        var p = t.LocationInView(this);
        _host.Touch.Began((float)p.X, (float)p.Y, t.Timestamp, t.Type == UITouchType.Stylus ? PointerKind.Pen : PointerKind.Touch);
    }

    public override void TouchesMoved(NSSet touches, UIEvent? evt)
    {
        if (touches.AnyObject is not UITouch t) return;
        var p = t.LocationInView(this);
        _host.Touch.Moved((float)p.X, (float)p.Y, t.Timestamp);
    }

    public override void TouchesEnded(NSSet touches, UIEvent? evt)
    {
        if (touches.AnyObject is not UITouch t) return;
        var p = t.LocationInView(this);
        _host.Touch.Ended((float)p.X, (float)p.Y, t.Timestamp);
    }

    public override void TouchesCancelled(NSSet touches, UIEvent? evt) => _host.Touch.Cancelled();

    // ── A hardware keyboard, while no field takes typing ────────────────────

    public override void PressesBegan(NSSet<UIPress> presses, UIPressesEvent evt)
    {
        if (Presses.Began(_host, presses, evt)) base.PressesBegan(presses, evt);
    }

    public override void PressesEnded(NSSet<UIPress> presses, UIPressesEvent evt)
    {
        Presses.Ended(_host, presses);
        base.PressesEnded(presses, evt);
    }

    public override void PressesCancelled(NSSet<UIPress> presses, UIPressesEvent evt)
    {
        Presses.Ended(_host, presses);
        base.PressesCancelled(presses, evt);
    }
}

/// <summary>
/// The text responder while a field takes typing: a view of a point, not
/// seen, that UIKit gives the on-screen keyboard's text and a hardware key's
/// composed characters (UIKeyInput). Corrections and marked text, which take
/// UITextInput, are not offered yet: autocorrection and the system's spelling
/// are off, so the keyboard types plainly.
/// </summary>
[SupportedOSPlatform("ios15.0")]
[SupportedOSPlatform("maccatalyst15.0")]
public sealed class TextEntry : UIView, IUIKeyInput
{
    private readonly IosWindow _host;

    internal TextEntry(IosWindow host) : base(CGRect.Empty) => _host = host;

    public override bool CanBecomeFirstResponder => true;

    public bool HasText => true;   // so Backspace on an empty field still reaches it

    public void InsertText(string text) => _host.Keys.InsertText(text);

    public void DeleteBackward() => _host.Keys.DeleteBackward();

    // UITextInputTraits: plain typing, with nothing the view cannot take back.
    [Export("autocorrectionType")]
    public UITextAutocorrectionType AutocorrectionType { get; set; } = UITextAutocorrectionType.No;

    [Export("autocapitalizationType")]
    public UITextAutocapitalizationType AutocapitalizationType { get; set; } = UITextAutocapitalizationType.None;

    [Export("spellCheckingType")]
    public UITextSpellCheckingType SpellCheckingType { get; set; } = UITextSpellCheckingType.No;

    [Export("smartQuotesType")]
    public UITextSmartQuotesType SmartQuotesType { get; set; } = UITextSmartQuotesType.No;

    [Export("smartDashesType")]
    public UITextSmartDashesType SmartDashesType { get; set; } = UITextSmartDashesType.No;

    public override void PressesBegan(NSSet<UIPress> presses, UIPressesEvent evt)
    {
        // Typing keys go on to UIKit, which composes them and calls InsertText.
        if (Presses.Began(_host, presses, evt)) base.PressesBegan(presses, evt);
    }

    public override void PressesEnded(NSSet<UIPress> presses, UIPressesEvent evt)
    {
        Presses.Ended(_host, presses);
        base.PressesEnded(presses, evt);
    }

    public override void PressesCancelled(NSSet<UIPress> presses, UIPressesEvent evt)
    {
        Presses.Ended(_host, presses);
        base.PressesCancelled(presses, evt);
    }
}

/// <summary>UIPress to <see cref="KeyboardBridge"/>, for both responders.</summary>
[SupportedOSPlatform("ios15.0")]
[SupportedOSPlatform("maccatalyst15.0")]
internal static class Presses
{
    /// <summary>Hands each hardware press to the bridge; answers whether one of them should go on to UIKit.</summary>
    public static bool Began(IosWindow host, NSSet<UIPress> presses, UIPressesEvent evt)
    {
        bool passOn = false;
        foreach (var press in presses)
            if (press.Key is { } key)
                passOn |= host.Keys.Pressed((int)key.KeyCode, (long)key.ModifierFlags, key.Characters, press.Timestamp);
        return passOn;
    }

    public static void Ended(IosWindow host, NSSet<UIPress> presses)
    {
        foreach (var press in presses)
            if (press.Key is { } key) host.Keys.Released((int)key.KeyCode, (long)key.ModifierFlags);
    }
}

/// <summary>The window's view controller: the view fills it, and the status bar follows the system's mode.</summary>
[SupportedOSPlatform("ios15.0")]
[SupportedOSPlatform("maccatalyst15.0")]
internal sealed class BibuiViewController(BibuiView view) : UIViewController
{
    public override void LoadView() => View = view;

    public override bool PrefersHomeIndicatorAutoHidden => false;
}
