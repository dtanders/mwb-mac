using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace MwbMac.Platform.Mac;

[StructLayout(LayoutKind.Sequential)]
internal struct CGPoint(double x, double y)
{
    public double X = x;
    public double Y = y;
}

[StructLayout(LayoutKind.Sequential)]
internal struct CGSize
{
    public double Width;
    public double Height;
}

[StructLayout(LayoutKind.Sequential)]
internal struct CGRect
{
    public CGPoint Origin;
    public CGSize Size;
}

internal static class CGEventType
{
    public const uint LeftMouseDown = 1;
    public const uint LeftMouseUp = 2;
    public const uint RightMouseDown = 3;
    public const uint RightMouseUp = 4;
    public const uint MouseMoved = 5;
    public const uint LeftMouseDragged = 6;
    public const uint RightMouseDragged = 7;
    public const uint KeyDown = 10;
    public const uint KeyUp = 11;
    public const uint FlagsChanged = 12;
    public const uint ScrollWheel = 22;
    public const uint OtherMouseDown = 25;
    public const uint OtherMouseUp = 26;
    public const uint OtherMouseDragged = 27;
    public const uint TapDisabledByTimeout = 0xFFFFFFFE;
    public const uint TapDisabledByUserInput = 0xFFFFFFFF;
}

internal static class CGEventField
{
    public const uint MouseEventClickState = 1;
    public const uint MouseEventButtonNumber = 3;
    public const uint MouseEventDeltaX = 4;
    public const uint MouseEventDeltaY = 5;
    public const uint KeyboardEventAutorepeat = 8;
    public const uint KeyboardEventKeycode = 9;
    public const uint ScrollWheelEventDeltaAxis1 = 11;
    public const uint ScrollWheelEventDeltaAxis2 = 12;
    public const uint EventSourceUserData = 42;
    public const uint ScrollWheelEventIsContinuous = 88;
    public const uint ScrollWheelEventPointDeltaAxis1 = 96;
    public const uint ScrollWheelEventPointDeltaAxis2 = 97;
}

[Flags]
internal enum CGEventFlags : ulong
{
    None = 0,

    // Device-dependent bits (NX_DEVICE*KEYMASK).
    DeviceLeftControl = 0x00000001,
    DeviceLeftShift = 0x00000002,
    DeviceRightShift = 0x00000004,
    DeviceLeftCommand = 0x00000008,
    DeviceRightCommand = 0x00000010,
    DeviceLeftAlternate = 0x00000020,
    DeviceRightAlternate = 0x00000040,
    DeviceRightControl = 0x00002000,

    NonCoalesced = 0x00000100,
    AlphaShift = 0x00010000,
    Shift = 0x00020000,
    Control = 0x00040000,
    Alternate = 0x00080000,
    Command = 0x00100000,
    NumericPad = 0x00200000,
    Help = 0x00400000,
    SecondaryFn = 0x00800000,
}

[SupportedOSPlatform("macos")]
internal static unsafe partial class Native
{
    private const string CoreGraphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const string IOKit = "/System/Library/Frameworks/IOKit.framework/IOKit";
    private const string ObjC = "/usr/lib/libobjc.A.dylib";

    public const uint HIDEventTap = 0;
    public const uint SessionEventTap = 1;
    public const uint HeadInsertEventTap = 0;
    public const uint TapOptionDefault = 0;
    public const int EventSourceStateHIDSystemState = 1;
    public const uint ScrollEventUnitPixel = 0;
    public const uint ScrollEventUnitLine = 1;
    public const uint KCFStringEncodingUTF8 = 0x08000100;

    // ---- CoreGraphics: displays

    [LibraryImport(CoreGraphics)]
    public static partial uint CGMainDisplayID();

    [LibraryImport(CoreGraphics)]
    public static partial int CGGetActiveDisplayList(uint maxDisplays, uint* activeDisplays, out uint displayCount);

    [LibraryImport(CoreGraphics)]
    public static partial CGRect CGDisplayBounds(uint display);

    [LibraryImport(CoreGraphics)]
    public static partial int CGDisplayHideCursor(uint display);

    [LibraryImport(CoreGraphics)]
    public static partial int CGDisplayShowCursor(uint display);

    [LibraryImport(CoreGraphics)]
    public static partial int CGWarpMouseCursorPosition(CGPoint newCursorPosition);

    [LibraryImport(CoreGraphics)]
    public static partial int CGAssociateMouseAndMouseCursorPosition(uint connected);

    // ---- CoreGraphics: events

    [LibraryImport(CoreGraphics)]
    public static partial IntPtr CGEventCreate(IntPtr source);

    [LibraryImport(CoreGraphics)]
    public static partial CGPoint CGEventGetLocation(IntPtr evt);

    [LibraryImport(CoreGraphics)]
    public static partial IntPtr CGEventSourceCreate(int stateId);

    [LibraryImport(CoreGraphics)]
    public static partial void CGEventSourceSetLocalEventsSuppressionInterval(IntPtr source, double seconds);

    [LibraryImport(CoreGraphics)]
    public static partial IntPtr CGEventCreateMouseEvent(IntPtr source, uint mouseType, CGPoint mouseCursorPosition, uint mouseButton);

    [LibraryImport(CoreGraphics)]
    public static partial IntPtr CGEventCreateKeyboardEvent(IntPtr source, ushort virtualKey, [MarshalAs(UnmanagedType.U1)] bool keyDown);

    // The non-variadic variant (macOS 10.13+); variadic functions cannot be P/Invoked on arm64.
    [LibraryImport(CoreGraphics)]
    public static partial IntPtr CGEventCreateScrollWheelEvent2(IntPtr source, uint units, uint wheelCount, int wheel1, int wheel2, int wheel3);

    [LibraryImport(CoreGraphics)]
    public static partial void CGEventPost(uint tap, IntPtr evt);

    [LibraryImport(CoreGraphics)]
    public static partial void CGEventSetType(IntPtr evt, uint type);

    [LibraryImport(CoreGraphics)]
    public static partial ulong CGEventGetFlags(IntPtr evt);

    [LibraryImport(CoreGraphics)]
    public static partial void CGEventSetFlags(IntPtr evt, ulong flags);

    [LibraryImport(CoreGraphics)]
    public static partial long CGEventGetIntegerValueField(IntPtr evt, uint field);

    [LibraryImport(CoreGraphics)]
    public static partial void CGEventSetIntegerValueField(IntPtr evt, uint field, long value);

    [LibraryImport(CoreGraphics)]
    public static partial double CGEventGetDoubleValueField(IntPtr evt, uint field);

    [LibraryImport(CoreGraphics)]
    public static partial IntPtr CGEventTapCreate(
        uint tap,
        uint place,
        uint options,
        ulong eventsOfInterest,
        delegate* unmanaged<IntPtr, uint, IntPtr, IntPtr, IntPtr> callback,
        IntPtr userInfo);

    [LibraryImport(CoreGraphics)]
    public static partial void CGEventTapEnable(IntPtr tap, [MarshalAs(UnmanagedType.U1)] bool enable);

    // ---- CoreGraphics: permissions (macOS 10.15+)

    [LibraryImport(CoreGraphics)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static partial bool CGPreflightListenEventAccess();

    [LibraryImport(CoreGraphics)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static partial bool CGRequestListenEventAccess();

    [LibraryImport(CoreGraphics)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static partial bool CGPreflightPostEventAccess();

    [LibraryImport(CoreGraphics)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static partial bool CGRequestPostEventAccess();

    // ---- Private CoreGraphics (lets a background process hide the cursor)

    [LibraryImport(CoreGraphics, EntryPoint = "_CGSDefaultConnection")]
    public static partial int CGSDefaultConnection();

    [LibraryImport(CoreGraphics)]
    public static partial int CGSSetConnectionProperty(int cid, int targetCid, IntPtr key, IntPtr value);

    // ---- CoreFoundation

    [LibraryImport(CoreFoundation)]
    public static partial void CFRelease(IntPtr cf);

    [LibraryImport(CoreFoundation)]
    public static partial IntPtr CFMachPortCreateRunLoopSource(IntPtr allocator, IntPtr port, nint order);

    [LibraryImport(CoreFoundation)]
    public static partial IntPtr CFRunLoopGetCurrent();

    [LibraryImport(CoreFoundation)]
    public static partial void CFRunLoopAddSource(IntPtr rl, IntPtr source, IntPtr mode);

    [LibraryImport(CoreFoundation)]
    public static partial void CFRunLoopRun();

    [LibraryImport(CoreFoundation)]
    public static partial void CFRunLoopStop(IntPtr rl);

    [LibraryImport(CoreFoundation)]
    public static partial IntPtr CFStringCreateWithBytes(IntPtr alloc, byte* bytes, nint numBytes, uint encoding, [MarshalAs(UnmanagedType.U1)] bool isExternalRepresentation);

    public static IntPtr CFString(string value)
    {
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(value);
        fixed (byte* p = bytes)
        {
            return CFStringCreateWithBytes(IntPtr.Zero, p, bytes.Length, KCFStringEncodingUTF8, false);
        }
    }

    /// <summary>Reads an exported global such as kCFRunLoopCommonModes (a pointer variable).</summary>
    public static IntPtr ReadGlobalPointer(string library, string symbol)
    {
        IntPtr handle = NativeLibrary.Load(library);
        return Marshal.ReadIntPtr(NativeLibrary.GetExport(handle, symbol));
    }

    public static IntPtr RunLoopCommonModes => ReadGlobalPointer(CoreFoundation, "kCFRunLoopCommonModes");

    public static IntPtr CFBooleanTrue => ReadGlobalPointer(CoreFoundation, "kCFBooleanTrue");

    // ---- IOKit

    [LibraryImport(IOKit)]
    public static partial int IOPMAssertionDeclareUserActivity(IntPtr assertionName, int userType, ref uint assertionId);

    // ---- Objective-C runtime

    [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)]
    public static partial IntPtr objc_getClass(string name);

    [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)]
    public static partial IntPtr sel_registerName(string name);

    [LibraryImport(ObjC)]
    public static partial IntPtr objc_autoreleasePoolPush();

    [LibraryImport(ObjC)]
    public static partial void objc_autoreleasePoolPop(IntPtr pool);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    public static partial IntPtr Send(IntPtr receiver, IntPtr selector);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    public static partial IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr arg1);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.U1)]
    public static partial bool SendBool(IntPtr receiver, IntPtr selector, IntPtr arg1, IntPtr arg2);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    public static partial nint SendNInt(IntPtr receiver, IntPtr selector);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    public static partial double SendDouble(IntPtr receiver, IntPtr selector);
}
