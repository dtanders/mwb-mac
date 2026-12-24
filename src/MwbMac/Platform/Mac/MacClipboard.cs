using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using MwbMac.Core;

namespace MwbMac.Platform.Mac;

/// <summary>Plain-text access to the general NSPasteboard through the Objective-C runtime.</summary>
[SupportedOSPlatform("macos")]
internal sealed class MacClipboard : IClipboard
{
    private readonly object gate = new();
    private readonly IntPtr pasteboard;
    private readonly IntPtr stringType;
    private readonly IntPtr selChangeCount = Native.sel_registerName("changeCount");
    private readonly IntPtr selStringForType = Native.sel_registerName("stringForType:");
    private readonly IntPtr selUtf8String = Native.sel_registerName("UTF8String");
    private readonly IntPtr selClearContents = Native.sel_registerName("clearContents");
    private readonly IntPtr selSetStringForType = Native.sel_registerName("setString:forType:");
    private nint lastChangeCount;

    public MacClipboard()
    {
        IntPtr cls = Native.objc_getClass("NSPasteboard");
        pasteboard = Native.Send(cls, Native.sel_registerName("generalPasteboard"));

        // NSPasteboardTypeString; CFString and NSString are toll-free bridged.
        stringType = Native.CFString("public.utf8-plain-text");
        lastChangeCount = Native.SendNInt(pasteboard, selChangeCount);
    }

    public string? PollText()
    {
        lock (gate)
        {
            IntPtr pool = Native.objc_autoreleasePoolPush();
            try
            {
                nint count = Native.SendNInt(pasteboard, selChangeCount);
                if (count == lastChangeCount)
                {
                    return null;
                }

                lastChangeCount = count;
                IntPtr str = Native.Send(pasteboard, selStringForType, stringType);
                if (str == IntPtr.Zero)
                {
                    return null;
                }

                return Marshal.PtrToStringUTF8(Native.Send(str, selUtf8String));
            }
            finally
            {
                Native.objc_autoreleasePoolPop(pool);
            }
        }
    }

    public void SetText(string text)
    {
        lock (gate)
        {
            IntPtr pool = Native.objc_autoreleasePoolPush();
            IntPtr str = Native.CFString(text);
            try
            {
                Native.Send(pasteboard, selClearContents);
                Native.SendBool(pasteboard, selSetStringForType, str, stringType);

                // Our own write is not a local change to share.
                lastChangeCount = Native.SendNInt(pasteboard, selChangeCount);
            }
            finally
            {
                Native.CFRelease(str);
                Native.objc_autoreleasePoolPop(pool);
            }
        }
    }
}
