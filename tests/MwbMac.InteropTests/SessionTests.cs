using System.Collections.Concurrent;
using System.IO.Compression;
using MwbMac.Core;
using MwbMac.Protocol;
using Xunit;
using Pt = MouseWithoutBorders.Core;

namespace MwbMac.InteropTests;

/// <summary>
/// End to end: the real <see cref="Session"/> with a recording platform, talking to a
/// simulated Windows machine built from the PowerToys sources.
/// </summary>
public sealed class SessionTests : IDisposable
{
    private const uint WinId = 4242;
    private const string WinName = "PTWIN-TEST";
    private const string MacName = "MAC-TEST";

    private readonly string configPath = Path.Combine(Path.GetTempPath(), $"mwb-mac-test-{Guid.NewGuid():N}.json");
    private readonly FakePlatform platform = new();
    private readonly Config config;
    private readonly Session session;
    private readonly Pt.PowerToysPeer win;

    public SessionTests()
    {
        TestKeys.UseKey(TestKeys.Key);
        config = Config.Load(configPath);
        config.SecurityKey = TestKeys.Key;
        config.MachineName = MacName;
        config.Port = TestKeys.FreePort() - 1;

        session = new Session(config, platform);
        session.Start();
        win = Pt.PowerToysPeer.Connect(config.Port + 1, TestKeys.Key, WinId, WinName);

        // What PowerToys sends after connecting, then its layout: Windows left of the Mac.
        win.Send(new Pt.DATA { Type = Pt.PackageType.Heartbeat, Des = Pt.ID.ALL, MachineName = WinName });
        string[] matrix = [WinName, MacName, string.Empty, string.Empty];
        for (int i = 0; i < matrix.Length; i++)
        {
            win.Send(new Pt.DATA { Type = Pt.PackageType.Matrix, Src = (Pt.ID)(i + 1), Des = Pt.ID.ALL, MachineName = matrix[i] });
        }

        WaitFor(() => config.Matrix?[0] == WinName);
    }

    [Fact]
    public void AnnouncesItselfWithHeartbeat()
    {
        Pt.DATA hb = win.Receive(Pt.PackageType.Heartbeat);
        Assert.Equal(MacName, hb.MachineName);
        Assert.Equal((Pt.ID)config.MachineId, hb.Src);
        Assert.Equal((Pt.ID)config.MachineId, win.Peer.Src);
    }

    [Fact]
    public void SavesLayoutFromWindows()
    {
        Assert.Equal([WinName, MacName, string.Empty, string.Empty], Config.Load(configPath).Matrix);
        Assert.True(config.MatrixOneRow);
    }

    [Fact]
    public void ReplaysMouseAndKeyboardFromWindows()
    {
        uint mac = config.MachineId;
        win.Send(new Pt.DATA { Type = Pt.PackageType.Mouse, Des = (Pt.ID)mac, Md = new Pt.MOUSEDATA { X = 32767, Y = 65535, dwFlags = WM.MOUSEMOVE } });
        win.Send(new Pt.DATA { Type = Pt.PackageType.Mouse, Des = (Pt.ID)mac, Md = new Pt.MOUSEDATA { dwFlags = WM.LBUTTONDOWN } });
        win.Send(new Pt.DATA { Type = Pt.PackageType.Mouse, Des = (Pt.ID)mac, Md = new Pt.MOUSEDATA { dwFlags = WM.MOUSEWHEEL, WheelDelta = -120 } });
        win.Send(new Pt.DATA { Type = Pt.PackageType.Keyboard, Des = (Pt.ID)mac, Kd = new Pt.KEYBDDATA { wVk = 0x41 } });

        // PowerToys sends each package on every connection; duplicates must be dropped.
        var dup = new Pt.DATA { Type = Pt.PackageType.Keyboard, Id = 999999, Des = (Pt.ID)mac, Kd = new Pt.KEYBDDATA { wVk = 0x41, dwFlags = 0x80 } };
        win.Send(dup, keepId: true);
        win.Send(dup, keepId: true);
        win.Send(new Pt.DATA { Type = Pt.PackageType.Heartbeat, Des = Pt.ID.ALL, MachineName = WinName });
        win.Receive(Pt.PackageType.Heartbeat);
        WaitFor(() => platform.Events.Count >= 5);
        Thread.Sleep(200);

        Assert.Equal(
            [
                "move 959.99,1080.00",
                $"mouse 0x{WM.LBUTTONDOWN:X} 0",
                $"mouse 0x{WM.MOUSEWHEEL:X} -120",
                "key 0x41 None",
                "key 0x41 UP",
            ],
            platform.Events.ToArray());
    }

    [Fact]
    public void ControlsWindowsAcrossTheLeftEdge()
    {
        // Mouse hits the left edge of the Mac; Windows is on the left.
        Assert.True(platform.Capture.Send(new CapturedInput(InputKind.MouseMove, X: 0, Y: 540)));
        Assert.True(platform.Capture.Remote);

        Assert.Equal((Pt.ID)WinId, win.Receive(Pt.PackageType.MachineSwitched).Des);
        Pt.DATA enter = win.Receive(Pt.PackageType.Mouse);
        Assert.Equal((Pt.ID)WinId, enter.Des);
        Assert.Equal(WM.MOUSEMOVE, enter.Md.dwFlags);
        Assert.Equal((1920 - 2) * 65535 / 1920, enter.Md.X);
        Assert.Equal(540 * 65535 / 1080, enter.Md.Y);

        // Input goes to Windows and is swallowed locally.
        Assert.True(platform.Capture.Send(new CapturedInput(InputKind.Key, Vk: 0x42, KeyFlags: LLKHF.None)));
        Pt.DATA key = win.Receive(Pt.PackageType.Keyboard);
        Assert.Equal((Pt.ID)WinId, key.Des);
        Assert.Equal(0x42, key.Kd.wVk);

        Assert.True(platform.Capture.Send(new CapturedInput(InputKind.MouseMove, Dx: -500, Dy: 0)));
        Pt.DATA moved = win.Receive(Pt.PackageType.Mouse);
        Assert.InRange(moved.Md.X, ((1918 - 500) * 65535 / 1920) - 40, ((1918 - 500) * 65535 / 1920) + 40);

        Assert.True(platform.Capture.Send(new CapturedInput(InputKind.MouseButton, Message: WM.RBUTTONDOWN)));
        Assert.Equal(WM.RBUTTONDOWN, win.Receive(Pt.PackageType.Mouse).Md.dwFlags);

        // Moving right past Windows' right edge comes back to the Mac.
        Thread.Sleep(150);
        platform.Capture.Send(new CapturedInput(InputKind.MouseMove, Dx: 600, Dy: 0));
        Assert.Equal((Pt.ID)WinId, win.Receive(Pt.PackageType.HideMouse).Des);
        Assert.False(platform.Capture.Remote);
        Assert.Equal(2, platform.Capture.LastWarpX, 0);

        // Local input passes through again.
        Assert.False(platform.Capture.Send(new CapturedInput(InputKind.Key, Vk: 0x42)));
    }

    [Fact]
    public void WindowsTakingOverEndsRemoteControl()
    {
        platform.Capture.Send(new CapturedInput(InputKind.MouseMove, X: 0, Y: 100));
        Assert.True(platform.Capture.Remote);

        win.Send(new Pt.DATA { Type = Pt.PackageType.Mouse, Des = (Pt.ID)config.MachineId, Md = new Pt.MOUSEDATA { X = 100, Y = 100, dwFlags = WM.MOUSEMOVE } });
        WaitFor(() => !platform.Capture.Remote);
    }

    [Fact]
    public void ClipboardTextBothWays()
    {
        // Windows -> Mac, exactly as Clipboard.SendClipboardDataUsingTCP chunks it.
        string fromWindows = "copied on Windows ☃";
        byte[] texts = Pt.Common.GetBytesU("TXT" + fromWindows + ClipboardCodec.TextTypeSeparator);
        using var ms = new MemoryStream();
        using (var s = new DeflateStream(ms, CompressionMode.Compress, true))
        {
            s.Write(texts, 0, texts.Length);
        }

        byte[] bytes = ms.GetBuffer();
        var package = new Pt.DATA();
        byte[] buf = new byte[Pt.Package.PACKAGE_SIZE_EX];
        for (int index = 0; index < bytes.Length; index += 48)
        {
            int len = Math.Min(48, bytes.Length - index);
            if (len < 48)
            {
                Array.Clear(buf);
            }

            Array.Copy(bytes, index, buf, 16, len);
            package.Bytes = buf;
            package.Type = Pt.PackageType.ClipboardText;
            package.Des = Pt.ID.ALL;
            win.Send(package);
        }

        package.Type = Pt.PackageType.ClipboardDataEnd;
        win.Send(package);
        WaitFor(() => platform.Clipboard.Set.Contains(fromWindows));

        // Mac -> Windows.
        platform.Clipboard.Next = "copied on the Mac";
        var collected = new MemoryStream();
        while (true)
        {
            Pt.DATA d = win.Receive(p => p.Type is Pt.PackageType.ClipboardText or Pt.PackageType.ClipboardDataEnd);
            if (d.Type == Pt.PackageType.ClipboardDataEnd)
            {
                break;
            }

            collected.Write(d.Bytes, 16, 48);
        }

        Assert.Equal("copied on the Mac", ProtocolTests.PowerToysDecode(collected.ToArray()));
    }

    private static void WaitFor(Func<bool> condition, int timeoutMs = 5000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("Condition not met.");
            }

            Thread.Sleep(20);
        }
    }

    public void Dispose()
    {
        win.Dispose();
        session.Dispose();
        File.Delete(configPath);
    }

    private sealed class FakePlatform : IPlatform, IScreens, IInputInjector
    {
        public ConcurrentQueue<string> Events { get; } = new();

        public FakeCapture Capture { get; } = new();

        public FakeClipboard Clipboard { get; } = new();

        public IScreens Screens => this;

        public IInputInjector Injector => this;

        IInputCapture IPlatform.Capture => Capture;

        IClipboard IPlatform.Clipboard => Clipboard;

        public Bounds Desktop => new(0, 0, 1920, 1080);

        public Bounds Primary => Desktop;

        public (double X, double Y) GetCursor() => (500, 500);

        public void MoveTo(double x, double y) => Events.Enqueue($"move {x:0.00},{y:0.00}");

        public void MoveBy(int dx, int dy) => Events.Enqueue($"moveby {dx},{dy}");

        public void MouseMessage(int message, int wheelDelta) => Events.Enqueue($"mouse 0x{message:X} {wheelDelta}");

        public void Key(int vk, LLKHF flags) => Events.Enqueue($"key 0x{vk:X2} {flags}");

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

    private sealed class FakeCapture : IInputCapture
    {
        private Func<CapturedInput, bool> handler;

        public bool Remote { get; private set; }

        public double LastWarpX { get; private set; }

        public bool Send(CapturedInput input) => handler(input);

        public bool Start(Func<CapturedInput, bool> handler)
        {
            this.handler = handler;
            return true;
        }

        public void SetRemote(bool remote, double warpX, double warpY)
        {
            Remote = remote;
            LastWarpX = warpX;
        }

        public void Dispose()
        {
        }
    }

    private sealed class FakeClipboard : IClipboard
    {
        public ConcurrentBag<string> Set { get; } = [];

        public string Next
        {
            set => nextField = value;
        }

        public string PollText() => Interlocked.Exchange(ref nextField, null);

        private string nextField;

        public void SetText(string text) => Set.Add(text);

    }
}
