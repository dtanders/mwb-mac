using MwbMac.Protocol;

namespace MwbMac.Core;

/// <summary>A rectangle in global screen coordinates (points on macOS), Right/Bottom exclusive.</summary>
internal readonly record struct Bounds(double Left, double Top, double Right, double Bottom)
{
    public double Width => Right - Left;

    public double Height => Bottom - Top;

    public override string ToString() => $"({Left},{Top})-({Right},{Bottom})";
}

internal enum InputKind
{
    MouseMove,
    MouseButton,
    Wheel,
    Key,

    /// <summary>The "return to this machine" hotkey was pressed.</summary>
    ReturnHotkey,
}

/// <summary>
/// Locally captured input, already translated into what the Windows side expects:
/// WM_* messages for the mouse and VK codes plus LLKHF flags for the keyboard.
/// </summary>
internal readonly record struct CapturedInput(
    InputKind Kind,
    double X = 0,
    double Y = 0,
    int Dx = 0,
    int Dy = 0,
    int Message = 0,
    int WheelDelta = 0,
    int Vk = 0,
    LLKHF KeyFlags = LLKHF.None);

internal interface IScreens
{
    /// <summary>Union of all displays.</summary>
    Bounds Desktop { get; }

    /// <summary>The main display (the one at the origin).</summary>
    Bounds Primary { get; }

    (double X, double Y) GetCursor();
}

internal interface IInputInjector
{
    void MoveTo(double x, double y);

    void MoveBy(int dx, int dy);

    /// <summary>Mouse button or wheel, as a WM_* message plus MOUSEDATA.WheelDelta.</summary>
    void MouseMessage(int message, int wheelDelta);

    void Key(int vk, LLKHF flags);

    void ReleaseAll();

    /// <summary>Keep the display awake (PackageType.Awake).</summary>
    void DeclareUserActivity();
}

internal interface IInputCapture : IDisposable
{
    /// <summary>Starts delivering local input. The handler returns true to swallow the event.</summary>
    bool Start(Func<CapturedInput, bool> handler);

    /// <summary>
    /// Remote mode: the local cursor is parked (and hidden) and only movement deltas are reported.
    /// </summary>
    void SetRemote(bool remote, double warpX, double warpY);
}

internal interface IClipboard
{
    /// <summary>Returns the clipboard text if it changed since the last call or SetText.</summary>
    string? PollText();

    void SetText(string text);
}

internal interface IPlatform : IDisposable
{
    IScreens Screens { get; }

    IInputInjector Injector { get; }

    IInputCapture? Capture { get; }

    IClipboard? Clipboard { get; }
}
