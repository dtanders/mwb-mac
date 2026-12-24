using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using MwbMac.Core;

namespace MwbMac.Platform.Mac;

[SupportedOSPlatform("macos")]
internal sealed class MacPlatform : IPlatform
{
    private readonly MacScreens screens = new();
    private readonly MacInjector injector;
    private readonly MacCapture? capture;
    private readonly MacClipboard? clipboard;

    public MacPlatform(Config config)
    {
        // NSEvent and NSPasteboard live in AppKit, which a console process does not load by itself.
        NativeLibrary.TryLoad("/System/Library/Frameworks/AppKit.framework/AppKit", out _);

        if (!Native.CGPreflightPostEventAccess())
        {
            Native.CGRequestPostEventAccess();
            Log.Warn("macOS has not allowed this process to control the computer yet. " +
                "Enable it in System Settings > Privacy & Security > Accessibility for the app running mwb-mac " +
                "(your terminal, or the mwb-mac binary), then restart mwb-mac.");
        }

        var keyMap = new KeyMap(config.SwapControlAndCommand);
        injector = new MacInjector(screens, keyMap, config);
        capture = config.EnableControl ? new MacCapture(keyMap, config) : null;

        try
        {
            clipboard = config.ShareClipboard ? new MacClipboard() : null;
        }
        catch (Exception e)
        {
            Log.Error("Clipboard sharing unavailable", e);
        }

        Bounds d = screens.Desktop;
        Log.Info($"Displays: {screens.Displays.Count}, main {screens.Primary}, desktop {d}.");
    }

    public IScreens Screens => screens;

    public IInputInjector Injector => injector;

    public IInputCapture? Capture => capture;

    public IClipboard? Clipboard => clipboard;

    public void Dispose()
    {
        capture?.Dispose();
        injector.Dispose();
    }
}
