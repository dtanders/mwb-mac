using System.Runtime.Versioning;
using MwbMac.Core;
using MwbMac.Protocol;

namespace MwbMac.Platform.Mac;

/// <summary>Replays keyboard and mouse input received from Windows as Quartz events.</summary>
[SupportedOSPlatform("macos")]
internal sealed class MacInjector : IInputInjector, IDisposable
{
    /// <summary>Marks events we post so our own event tap lets them through.</summary>
    public const long EventTag = 0x4D57424D; // "MWBM"

    private const double DoubleClickDistance = 4;

    private readonly MacScreens screens;
    private readonly KeyMap keyMap;
    private readonly Config config;
    private readonly IntPtr source;
    private readonly object gate = new();
    private readonly HashSet<ushort> keysDown = [];
    private readonly bool[] buttonsDown = new bool[5];
    private readonly double doubleClickSeconds;
    private bool capsLock;
    private double scrollRemainderV;
    private double scrollRemainderH;
    private int lastClickButton = -1;
    private long lastClickTicks;
    private CGPoint lastClickPoint;
    private int clickCount;
    private uint activityAssertion;

    public MacInjector(MacScreens screens, KeyMap keyMap, Config config)
    {
        this.screens = screens;
        this.keyMap = keyMap;
        this.config = config;
        source = Native.CGEventSourceCreate(Native.EventSourceStateHIDSystemState);
        Native.CGEventSourceSetLocalEventsSuppressionInterval(source, 0);
        doubleClickSeconds = ReadDoubleClickInterval();
    }

    public void MoveTo(double x, double y)
    {
        lock (gate)
        {
            (double cx, double cy) = screens.GetCursor();
            (x, y) = screens.ClampToDisplays(x, y);
            uint type;
            uint button = 0;
            if (buttonsDown[0])
            {
                type = CGEventType.LeftMouseDragged;
            }
            else if (buttonsDown[1])
            {
                type = CGEventType.RightMouseDragged;
                button = 1;
            }
            else if (buttonsDown[2] || buttonsDown[3] || buttonsDown[4])
            {
                type = CGEventType.OtherMouseDragged;
                button = (uint)Array.FindIndex(buttonsDown, 2, b => b);
            }
            else
            {
                type = CGEventType.MouseMoved;
            }

            IntPtr e = Native.CGEventCreateMouseEvent(source, type, new CGPoint(x, y), button);
            Native.CGEventSetIntegerValueField(e, CGEventField.MouseEventDeltaX, (long)Math.Round(x - cx));
            Native.CGEventSetIntegerValueField(e, CGEventField.MouseEventDeltaY, (long)Math.Round(y - cy));
            PostMouse(e);
        }
    }

    public void MoveBy(int dx, int dy)
    {
        (double x, double y) = screens.GetCursor();
        MoveTo(x + dx, y + dy);
    }

    public void MouseMessage(int message, int wheelDelta)
    {
        lock (gate)
        {
            switch (message)
            {
                case WM.LBUTTONDOWN: Button(0, true); break;
                case WM.LBUTTONUP: Button(0, false); break;
                case WM.RBUTTONDOWN: Button(1, true); break;
                case WM.RBUTTONUP: Button(1, false); break;
                case WM.MBUTTONDOWN: Button(2, true); break;
                case WM.MBUTTONUP: Button(2, false); break;

                // XBUTTON1 (back) / XBUTTON2 (forward) are buttons 3 and 4 on a Mac.
                case WM.XBUTTONDOWN: Button(wheelDelta == 2 ? 4 : 3, true); break;
                case WM.XBUTTONUP: Button(wheelDelta == 2 ? 4 : 3, false); break;
                case WM.MOUSEWHEEL: Scroll(wheelDelta, horizontal: false); break;
                case WM.MOUSEHWHEEL: Scroll(wheelDelta, horizontal: true); break;
                case WM.MOUSEMOVE: break;
                default:
                    Log.Debug($"Unhandled mouse message 0x{message:X}");
                    break;
            }
        }
    }

    private void Button(int button, bool down)
    {
        if (buttonsDown[button] == down)
        {
            // Avoid duplicate downs/ups confusing click counting.
            if (down)
            {
                Button(button, false);
            }
            else
            {
                return;
            }
        }

        (double x, double y) = screens.GetCursor();
        var point = new CGPoint(x, y);
        long now = Environment.TickCount64;

        if (down)
        {
            bool sameSpot = Math.Abs(point.X - lastClickPoint.X) <= DoubleClickDistance && Math.Abs(point.Y - lastClickPoint.Y) <= DoubleClickDistance;
            clickCount = button == lastClickButton && sameSpot && now - lastClickTicks <= doubleClickSeconds * 1000 ? clickCount + 1 : 1;
            lastClickButton = button;
            lastClickTicks = now;
            lastClickPoint = point;
        }

        uint type = (button, down) switch
        {
            (0, true) => CGEventType.LeftMouseDown,
            (0, false) => CGEventType.LeftMouseUp,
            (1, true) => CGEventType.RightMouseDown,
            (1, false) => CGEventType.RightMouseUp,
            (_, true) => CGEventType.OtherMouseDown,
            _ => CGEventType.OtherMouseUp,
        };

        buttonsDown[button] = down;
        IntPtr e = Native.CGEventCreateMouseEvent(source, type, point, (uint)button);
        Native.CGEventSetIntegerValueField(e, CGEventField.MouseEventClickState, Math.Max(clickCount, 1));
        PostMouse(e);
    }

    private void Scroll(int wheelDelta, bool horizontal)
    {
        // Windows: +120 per notch away from the user (up) or to the right.
        double lines = wheelDelta * config.ScrollLinesPerNotch / 120.0;
        if (config.InvertScroll)
        {
            lines = -lines;
        }

        ref double remainder = ref horizontal ? ref scrollRemainderH : ref scrollRemainderV;
        remainder += lines;
        int whole = (int)remainder;
        if (whole == 0)
        {
            return;
        }

        remainder -= whole;

        // Quartz: positive wheel1 scrolls up, positive wheel2 scrolls left.
        IntPtr e = horizontal
            ? Native.CGEventCreateScrollWheelEvent2(source, Native.ScrollEventUnitLine, 2, 0, -whole, 0)
            : Native.CGEventCreateScrollWheelEvent2(source, Native.ScrollEventUnitLine, 1, whole, 0, 0);
        PostMouse(e);
    }

    // Held modifiers apply to mouse events too (Cmd-click, Shift-scroll).
    private void PostMouse(IntPtr e)
    {
        if (e != IntPtr.Zero)
        {
            Native.CGEventSetFlags(e, (ulong)CurrentModifiers());
        }

        Post(e);
    }

    public void Key(int vk, LLKHF flags)
    {
        bool up = (flags & LLKHF.UP) != 0;
        bool extended = (flags & LLKHF.EXTENDED) != 0;
        if (keyMap.ToMac(vk, extended) is not ushort mac)
        {
            Log.Debug($"No Mac key for VK 0x{vk:X2}");
            return;
        }

        lock (gate)
        {
            if (mac == KeyMap.KeyCapsLock)
            {
                // Caps Lock toggles on press; there is no "held" state to replay.
                if (!up)
                {
                    capsLock = !capsLock;
                    PostKey(mac, true, false);
                    PostKey(mac, false, false);
                }

                return;
            }

            bool repeat = !up && keysDown.Contains(mac);
            if (up)
            {
                if (!keysDown.Remove(mac))
                {
                    return;
                }
            }
            else
            {
                keysDown.Add(mac);
            }

            PostKey(mac, !up, repeat);
        }
    }

    private void PostKey(ushort mac, bool down, bool repeat)
    {
        IntPtr e = Native.CGEventCreateKeyboardEvent(source, mac, down);
        if (KeyMap.IsModifier(mac))
        {
            Native.CGEventSetType(e, CGEventType.FlagsChanged);
        }
        else if (repeat)
        {
            Native.CGEventSetIntegerValueField(e, CGEventField.KeyboardEventAutorepeat, 1);
        }

        Native.CGEventSetFlags(e, (ulong)(CurrentModifiers() | KeyMap.KeyClassFlags(mac)));
        Post(e);
    }

    private CGEventFlags CurrentModifiers()
    {
        CGEventFlags flags = CGEventFlags.NonCoalesced;
        foreach (ushort k in keysDown)
        {
            flags |= KeyMap.ModifierFlags(k);
        }

        return capsLock ? flags | CGEventFlags.AlphaShift : flags;
    }

    private void Post(IntPtr e)
    {
        if (e == IntPtr.Zero)
        {
            return;
        }

        Native.CGEventSetIntegerValueField(e, CGEventField.EventSourceUserData, EventTag);
        Native.CGEventPost(Native.HIDEventTap, e);
        Native.CFRelease(e);
    }

    public void ReleaseAll()
    {
        lock (gate)
        {
            foreach (ushort k in keysDown.ToArray())
            {
                keysDown.Remove(k);
                PostKey(k, false, false);
            }

            for (int b = 0; b < buttonsDown.Length; b++)
            {
                if (buttonsDown[b])
                {
                    Button(b, false);
                }
            }
        }
    }

    public void DeclareUserActivity()
    {
        IntPtr name = Native.CFString("Mouse Without Borders peer activity");
        try
        {
            Native.IOPMAssertionDeclareUserActivity(name, 0, ref activityAssertion);
        }
        finally
        {
            Native.CFRelease(name);
        }
    }

    private static double ReadDoubleClickInterval()
    {
        try
        {
            IntPtr nsEvent = Native.objc_getClass("NSEvent");
            if (nsEvent != IntPtr.Zero)
            {
                double seconds = Native.SendDouble(nsEvent, Native.sel_registerName("doubleClickInterval"));
                if (seconds is > 0.1 and < 5)
                {
                    return seconds;
                }
            }
        }
        catch (Exception)
        {
            // AppKit not loaded; use the macOS default.
        }

        return 0.5;
    }

    public void Dispose()
    {
        ReleaseAll();
        if (source != IntPtr.Zero)
        {
            Native.CFRelease(source);
        }
    }
}
