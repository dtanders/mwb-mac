using MwbMac.Core;
using MwbMac.Protocol;

namespace MwbMac.Platform;

/// <summary>
/// Used on operating systems other than macOS: speaks the protocol and logs the input it
/// would inject. Handy for checking connectivity and the security key from any machine.
/// </summary>
internal sealed class HeadlessPlatform : IPlatform, IScreens, IInputInjector
{
    private double x = 960;
    private double y = 540;

    public IScreens Screens => this;

    public IInputInjector Injector => this;

    public IInputCapture? Capture => null;

    public IClipboard? Clipboard => null;

    public Bounds Desktop { get; } = new(0, 0, 1920, 1080);

    public Bounds Primary => Desktop;

    public (double X, double Y) GetCursor() => (x, y);

    public void MoveTo(double x, double y)
    {
        this.x = Math.Clamp(x, Desktop.Left, Desktop.Right - 1);
        this.y = Math.Clamp(y, Desktop.Top, Desktop.Bottom - 1);
        Log.Debug($"[headless] move to {this.x:0},{this.y:0}");
    }

    public void MoveBy(int dx, int dy) => MoveTo(x + dx, y + dy);

    public void MouseMessage(int message, int wheelDelta) =>
        Log.Info($"[headless] mouse 0x{message:X} data={wheelDelta} at {x:0},{y:0}");

    public void Key(int vk, LLKHF flags) =>
        Log.Info($"[headless] key VK 0x{vk:X2} {((flags & LLKHF.UP) != 0 ? "up" : "down")}{((flags & LLKHF.EXTENDED) != 0 ? " (extended)" : string.Empty)}");

    public void ReleaseAll()
    {
    }

    public void DeclareUserActivity()
    {
    }

    public void Dispose()
    {
    }
}
