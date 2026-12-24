using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using MwbMac.Core;
using MwbMac.Protocol;

namespace MwbMac.Platform.Mac;

/// <summary>
/// Captures local keyboard and mouse input with a Quartz event tap (needs the Accessibility /
/// Input Monitoring permission). While the cursor is on another machine the local cursor is
/// parked and hidden and all input is swallowed.
/// </summary>
[SupportedOSPlatform("macos")]
internal sealed unsafe class MacCapture : IInputCapture
{
    private const CGEventFlags HotkeyModifiers = CGEventFlags.Control | CGEventFlags.Alternate | CGEventFlags.Command;
    private const CGEventFlags DeviceModifierMask = (CGEventFlags)0x207F;

    private static MacCapture? instance;

    private readonly KeyMap keyMap;
    private readonly object gate = new();
    private Func<CapturedInput, bool>? handler;
    private IntPtr tap;
    private IntPtr runLoop;
    private volatile bool remote;
    private bool cursorHidden;
    private bool backgroundCursorEnabled;
    private CGPoint park;
    private double scrollRemainderV;
    private double scrollRemainderH;
    private CGEventFlags lastFlags;
    private bool returnHotkeyDown;

    public MacCapture(KeyMap keyMap, Config config)
    {
        this.keyMap = keyMap;
        HideCursor = config.HideCursorWhenRemote;
    }

    private bool HideCursor { get; }

    public bool Start(Func<CapturedInput, bool> handler)
    {
        this.handler = handler;
        instance = this;

        if (!Native.CGPreflightListenEventAccess())
        {
            Native.CGRequestListenEventAccess();
        }

        var ready = new ManualResetEventSlim();
        var thread = new Thread(() => Run(ready)) { IsBackground = true, Name = "mwb-event-tap" };
        thread.Start();
        ready.Wait();

        if (tap == IntPtr.Zero)
        {
            Log.Warn("Could not install the event tap, so this Mac can be controlled but cannot control others. " +
                "Grant Accessibility and Input Monitoring in System Settings > Privacy & Security to the app running mwb-mac " +
                "(your terminal, or the mwb-mac binary), then restart it.");
            return false;
        }

        return true;
    }

    private void Run(ManualResetEventSlim ready)
    {
        ulong mask = 0;
        foreach (uint t in new[]
        {
            CGEventType.LeftMouseDown, CGEventType.LeftMouseUp, CGEventType.RightMouseDown, CGEventType.RightMouseUp,
            CGEventType.MouseMoved, CGEventType.LeftMouseDragged, CGEventType.RightMouseDragged,
            CGEventType.KeyDown, CGEventType.KeyUp, CGEventType.FlagsChanged, CGEventType.ScrollWheel,
            CGEventType.OtherMouseDown, CGEventType.OtherMouseUp, CGEventType.OtherMouseDragged,
        })
        {
            mask |= 1UL << (int)t;
        }

        tap = Native.CGEventTapCreate(Native.SessionEventTap, Native.HeadInsertEventTap, Native.TapOptionDefault, mask, &TapCallback, IntPtr.Zero);
        if (tap == IntPtr.Zero)
        {
            ready.Set();
            return;
        }

        IntPtr source = Native.CFMachPortCreateRunLoopSource(IntPtr.Zero, tap, 0);
        runLoop = Native.CFRunLoopGetCurrent();
        Native.CFRunLoopAddSource(runLoop, source, Native.RunLoopCommonModes);
        Native.CGEventTapEnable(tap, true);
        ready.Set();
        Native.CFRunLoopRun();
    }

    [UnmanagedCallersOnly]
    private static IntPtr TapCallback(IntPtr proxy, uint type, IntPtr evt, IntPtr userInfo)
    {
        MacCapture? self = instance;
        if (self == null)
        {
            return evt;
        }

        try
        {
            return self.OnEvent(type, evt) ? IntPtr.Zero : evt;
        }
        catch (Exception e)
        {
            Log.Error("Event tap", e);
            return evt;
        }
    }

    /// <summary>Returns true to swallow the event.</summary>
    private bool OnEvent(uint type, IntPtr evt)
    {
        if (type is CGEventType.TapDisabledByTimeout or CGEventType.TapDisabledByUserInput)
        {
            Log.Debug("Event tap was disabled; re-enabling.");
            Native.CGEventTapEnable(tap, true);
            return false;
        }

        if (Native.CGEventGetIntegerValueField(evt, CGEventField.EventSourceUserData) == MacInjector.EventTag || handler == null)
        {
            return false;
        }

        switch (type)
        {
            case CGEventType.MouseMoved:
            case CGEventType.LeftMouseDragged:
            case CGEventType.RightMouseDragged:
            case CGEventType.OtherMouseDragged:
            {
                CGPoint p = Native.CGEventGetLocation(evt);
                int dx = (int)Native.CGEventGetIntegerValueField(evt, CGEventField.MouseEventDeltaX);
                int dy = (int)Native.CGEventGetIntegerValueField(evt, CGEventField.MouseEventDeltaY);
                bool swallow = handler(new CapturedInput(InputKind.MouseMove, p.X, p.Y, dx, dy, WM.MOUSEMOVE));
                if (remote)
                {
                    KeepParked(p);
                }

                return swallow;
            }

            case CGEventType.LeftMouseDown: return Button(WM.LBUTTONDOWN, 0);
            case CGEventType.LeftMouseUp: return Button(WM.LBUTTONUP, 0);
            case CGEventType.RightMouseDown: return Button(WM.RBUTTONDOWN, 0);
            case CGEventType.RightMouseUp: return Button(WM.RBUTTONUP, 0);
            case CGEventType.OtherMouseDown:
            case CGEventType.OtherMouseUp:
            {
                bool down = type == CGEventType.OtherMouseDown;
                long button = Native.CGEventGetIntegerValueField(evt, CGEventField.MouseEventButtonNumber);
                return button switch
                {
                    2 => Button(down ? WM.MBUTTONDOWN : WM.MBUTTONUP, 0),
                    3 => Button(down ? WM.XBUTTONDOWN : WM.XBUTTONUP, 1),
                    4 => Button(down ? WM.XBUTTONDOWN : WM.XBUTTONUP, 2),
                    _ => remote,
                };
            }

            case CGEventType.ScrollWheel:
                return Scroll(evt);

            case CGEventType.KeyDown:
            case CGEventType.KeyUp:
                return Key(evt, type == CGEventType.KeyDown);

            case CGEventType.FlagsChanged:
                return FlagsChanged(evt);

            default:
                return false;
        }
    }

    private bool Button(int message, int data) =>
        handler!(new CapturedInput(InputKind.MouseButton, Message: message, WheelDelta: data));

    private bool Scroll(IntPtr evt)
    {
        if (!remote)
        {
            return false;
        }

        bool continuous = Native.CGEventGetIntegerValueField(evt, CGEventField.ScrollWheelEventIsContinuous) != 0;
        double vertical;
        double horizontal;
        if (continuous)
        {
            // Trackpads and Magic Mouse: about 30 points per Windows wheel notch.
            vertical = Native.CGEventGetIntegerValueField(evt, CGEventField.ScrollWheelEventPointDeltaAxis1) * 4.0;
            horizontal = Native.CGEventGetIntegerValueField(evt, CGEventField.ScrollWheelEventPointDeltaAxis2) * 4.0;
        }
        else
        {
            vertical = Native.CGEventGetIntegerValueField(evt, CGEventField.ScrollWheelEventDeltaAxis1) * 120.0;
            horizontal = Native.CGEventGetIntegerValueField(evt, CGEventField.ScrollWheelEventDeltaAxis2) * 120.0;
        }

        scrollRemainderV += vertical;
        scrollRemainderH -= horizontal; // Quartz: positive is left; Windows: positive is right.
        int v = (int)scrollRemainderV;
        int h = (int)scrollRemainderH;
        scrollRemainderV -= v;
        scrollRemainderH -= h;

        bool swallow = true;
        if (v != 0)
        {
            swallow &= handler!(new CapturedInput(InputKind.Wheel, Message: WM.MOUSEWHEEL, WheelDelta: v));
        }

        if (h != 0)
        {
            swallow &= handler!(new CapturedInput(InputKind.Wheel, Message: WM.MOUSEHWHEEL, WheelDelta: h));
        }

        return swallow;
    }

    private bool Key(IntPtr evt, bool down)
    {
        ushort mac = (ushort)Native.CGEventGetIntegerValueField(evt, CGEventField.KeyboardEventKeycode);
        var flags = (CGEventFlags)Native.CGEventGetFlags(evt);

        // Control+Option+Command+M always brings the cursor back to this Mac.
        if (mac == KeyMap.KeyM && (down ? (flags & HotkeyModifiers) == HotkeyModifiers : returnHotkeyDown))
        {
            returnHotkeyDown = down;
            if (down)
            {
                handler!(new CapturedInput(InputKind.ReturnHotkey));
            }

            return true;
        }

        if (!remote)
        {
            return false;
        }

        if (keyMap.ToWindows(mac) is not (int vk, bool extended))
        {
            return true;
        }

        return SendKey(vk, extended, down);
    }

    private bool FlagsChanged(IntPtr evt)
    {
        ushort mac = (ushort)Native.CGEventGetIntegerValueField(evt, CGEventField.KeyboardEventKeycode);
        var flags = (CGEventFlags)Native.CGEventGetFlags(evt);
        CGEventFlags previous = lastFlags;
        lastFlags = flags;
        if (!remote)
        {
            return false;
        }

        if (mac == KeyMap.KeyCapsLock)
        {
            // Mac reports the lock state; Windows expects a press that toggles it.
            SendKey(KeyMap.VK_CAPITAL, false, true);
            return SendKey(KeyMap.VK_CAPITAL, false, false);
        }

        if (!KeyMap.IsModifier(mac) || keyMap.ToWindows(mac) is not (int vk, bool extended))
        {
            return true;
        }

        // Hardware events carry left/right device bits; fall back to the class bit if they don't.
        CGEventFlags bits = KeyMap.ModifierFlags(mac);
        bool hasDeviceBits = ((flags | previous) & DeviceModifierMask) != 0;
        bool down = hasDeviceBits
            ? (flags & bits & DeviceModifierMask) != 0
            : (flags & bits & ~DeviceModifierMask) != 0;
        return SendKey(vk, extended, down);
    }

    private bool SendKey(int vk, bool extended, bool down)
    {
        LLKHF flags = (down ? LLKHF.None : LLKHF.UP) | (extended ? LLKHF.EXTENDED : LLKHF.None);
        return handler!(new CapturedInput(InputKind.Key, Vk: vk, KeyFlags: flags));
    }

    public void SetRemote(bool remote, double warpX, double warpY)
    {
        lock (gate)
        {
            this.remote = remote;
            scrollRemainderV = scrollRemainderH = 0;
            var point = new CGPoint(warpX, warpY);
            if (remote)
            {
                park = point;
                Native.CGWarpMouseCursorPosition(point);
                Native.CGAssociateMouseAndMouseCursorPosition(0);
                SetCursorVisible(false);
            }
            else
            {
                Native.CGWarpMouseCursorPosition(point);

                // Re-associating right after a warp also cancels the post-warp input freeze.
                Native.CGAssociateMouseAndMouseCursorPosition(1);
                SetCursorVisible(true);
            }
        }
    }

    private void KeepParked(CGPoint p)
    {
        if (Math.Abs(p.X - park.X) > 50 || Math.Abs(p.Y - park.Y) > 50)
        {
            Native.CGWarpMouseCursorPosition(park);
            Native.CGAssociateMouseAndMouseCursorPosition(0);
        }
    }

    private void SetCursorVisible(bool visible)
    {
        if (!HideCursor || cursorHidden == !visible)
        {
            return;
        }

        if (!visible && !backgroundCursorEnabled)
        {
            // A process without a window may only hide the cursor with this connection property.
            try
            {
                int cid = Native.CGSDefaultConnection();
                IntPtr key = Native.CFString("SetsCursorInBackground");
                Native.CGSSetConnectionProperty(cid, cid, key, Native.CFBooleanTrue);
                Native.CFRelease(key);
                backgroundCursorEnabled = true;
            }
            catch (Exception e) when (e is EntryPointNotFoundException or DllNotFoundException)
            {
                Log.Debug("Cannot hide the cursor from the background: " + e.Message);
            }
        }

        uint display = Native.CGMainDisplayID();
        if (visible)
        {
            Native.CGDisplayShowCursor(display);
        }
        else
        {
            Native.CGDisplayHideCursor(display);
        }

        cursorHidden = !visible;
    }

    public void Dispose()
    {
        if (remote)
        {
            SetRemote(false, park.X, park.Y);
        }

        if (tap != IntPtr.Zero)
        {
            Native.CGEventTapEnable(tap, false);
        }

        if (runLoop != IntPtr.Zero)
        {
            Native.CFRunLoopStop(runLoop);
        }

        instance = null;
    }
}
