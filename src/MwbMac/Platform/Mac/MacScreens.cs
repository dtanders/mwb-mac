using System.Runtime.Versioning;
using MwbMac.Core;

namespace MwbMac.Platform.Mac;

[SupportedOSPlatform("macos")]
internal sealed unsafe class MacScreens : IScreens
{
    private const long RefreshMs = 2000;

    private readonly object gate = new();
    private Bounds desktop;
    private Bounds primary;
    private Bounds[] displays = [];
    private long refreshedAt = long.MinValue;

    public Bounds Desktop
    {
        get
        {
            Refresh();
            return desktop;
        }
    }

    public Bounds Primary
    {
        get
        {
            Refresh();
            return primary;
        }
    }

    public IReadOnlyList<Bounds> Displays
    {
        get
        {
            Refresh();
            return displays;
        }
    }

    public (double X, double Y) GetCursor()
    {
        IntPtr e = Native.CGEventCreate(IntPtr.Zero);
        try
        {
            CGPoint p = Native.CGEventGetLocation(e);
            return (p.X, p.Y);
        }
        finally
        {
            Native.CFRelease(e);
        }
    }

    /// <summary>Clamps a point onto the nearest display so the cursor never lands in a gap.</summary>
    public (double X, double Y) ClampToDisplays(double x, double y)
    {
        double bestDistance = double.MaxValue;
        (double X, double Y) best = (x, y);
        foreach (Bounds d in Displays)
        {
            double cx = Math.Clamp(x, d.Left, d.Right - 1);
            double cy = Math.Clamp(y, d.Top, d.Bottom - 1);
            double distance = ((cx - x) * (cx - x)) + ((cy - y) * (cy - y));
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = (cx, cy);
            }
        }

        return best;
    }

    private void Refresh()
    {
        lock (gate)
        {
            long now = Environment.TickCount64;
            if (now - refreshedAt < RefreshMs)
            {
                return;
            }

            refreshedAt = now;
            uint* ids = stackalloc uint[16];
            if (Native.CGGetActiveDisplayList(16, ids, out uint count) != 0 || count == 0)
            {
                return;
            }

            uint main = Native.CGMainDisplayID();
            var list = new Bounds[count];
            for (int i = 0; i < count; i++)
            {
                CGRect r = Native.CGDisplayBounds(ids[i]);
                list[i] = new Bounds(r.Origin.X, r.Origin.Y, r.Origin.X + r.Size.Width, r.Origin.Y + r.Size.Height);
                if (ids[i] == main)
                {
                    primary = list[i];
                }
            }

            displays = list;
            desktop = new Bounds(list.Min(b => b.Left), list.Min(b => b.Top), list.Max(b => b.Right), list.Max(b => b.Bottom));
            if (primary.Width <= 0)
            {
                primary = list[0];
            }
        }
    }
}
