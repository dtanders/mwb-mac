using MwbMac.Network;
using MwbMac.Protocol;

namespace MwbMac.Core;

/// <summary>
/// The Mouse Without Borders state machine for this Mac: reacts to packages from other
/// machines, decides when the cursor crosses to a neighbour, and forwards captured input.
/// </summary>
internal sealed class Session : IDisposable
{
    // Event.MOVE_MOUSE_RELATIVE: coordinates at or beyond this are relative deltas.
    private const int MoveMouseRelative = 100000;
    private const int SkipPixels = 1;
    private const int JumpPixels = 2;
    private const int DedupQueueSize = 50;
    private const int HeartbeatIntervalMs = 60000;
    private const int ClipboardPollMs = 500;

    private readonly Config config;
    private readonly IPlatform platform;
    private readonly ConnectionManager network;
    private readonly MachinePool pool = new();
    private readonly Layout layout;
    private readonly uint myId;
    private readonly string myName;
    private readonly long[] recentIds = new long[DedupQueueSize];
    private readonly object stateLock = new();
    private readonly CancellationTokenSource cts = new();
    private bool layoutFromPeer;
    private int recentIndex;

    // Machine that receives our local input; myId while the cursor is on this Mac.
    private uint desId;

    // Virtual cursor position, in main-display coordinates, while controlling another machine.
    private double vx;
    private double vy;
    private long lastJump;
    private long lastNextMachine;
    private string? lastClipboardText;

    public Session(Config config, IPlatform platform)
    {
        this.config = config;
        this.platform = platform;
        myId = config.MachineId;
        myName = config.MachineName;
        desId = myId;

        layoutFromPeer = config.Matrix != null;
        layout = new Layout(config.Matrix, config.MatrixOneRow, config.MatrixCircle);
        pool.Learn(myName, myId);
        pool.Changed += OnPoolChanged;
        OnPoolChanged();

        string key = config.NormalizedKey;
        Log.Info("Deriving key fingerprint...");
        uint magic = Framing.MagicNumber(key);
        network = new ConnectionManager(key, magic, myId, myName, config.Port, ConnectTargets);
        network.Connected += OnConnected;
        network.Disconnected += OnDisconnected;
        network.PacketReceived += OnPacket;
    }

    public void Start()
    {
        Log.Info($"This machine: {myName} (id {myId}). Layout: {layout}");
        network.Start();

        if (config.EnableControl && platform.Capture != null)
        {
            if (platform.Capture.Start(OnCapturedInput))
            {
                Log.Info("Capturing local keyboard and mouse: move the cursor off a screen edge to control a neighbour.");
            }
        }

        new Thread(BackgroundLoop) { IsBackground = true, Name = "mwb-background" }.Start();
    }

    private IEnumerable<string> ConnectTargets() =>
        config.Peers.Concat(layout.Machines.Where(m => m.Length > 0 && !m.Equals(myName, StringComparison.OrdinalIgnoreCase)));

    private void BackgroundLoop()
    {
        long nextHeartbeat = Environment.TickCount64 + HeartbeatIntervalMs;
        while (!cts.Token.WaitHandle.WaitOne(ClipboardPollMs))
        {
            try
            {
                if (Environment.TickCount64 >= nextHeartbeat)
                {
                    nextHeartbeat = Environment.TickCount64 + HeartbeatIntervalMs;
                    SendToAll(PackageType.Heartbeat);
                }

                if (config.ShareClipboard && platform.Clipboard?.PollText() is { } text && text != lastClipboardText)
                {
                    lastClipboardText = text;
                    SendClipboardText(text);
                }
            }
            catch (Exception e)
            {
                Log.Error("Background loop", e);
            }
        }
    }

    // ---------------------------------------------------------------- network events

    private void OnConnected(Connection c)
    {
        pool.Learn(c.PeerName, c.PeerId);
        SendToAll(PackageType.Heartbeat);
    }

    private void OnDisconnected(Connection c)
    {
        c.ClipboardAccumulator?.Dispose();
        if (!network.IsConnectedTo(c.PeerId) && desId == c.PeerId)
        {
            Log.Info($"Lost connection to {c.PeerName} while controlling it; returning to this Mac.");
            ReturnHome();
        }
    }

    private void OnPacket(Connection c, Packet p)
    {
        try
        {
            if (c.ClipboardAccumulator != null && HandleClipboardChunk(c, p))
            {
                return;
            }

            if (!IsFresh(c, p))
            {
                return;
            }

            if (p.Type is not PackageType.Mouse and not PackageType.Keyboard)
            {
                Log.Debug($"<- {c.PeerName}: {p}");
            }

            Dispatch(c, p);
        }
        catch (Exception e)
        {
            Log.Error($"Handling {p.Type} from {c.PeerName}", e);
        }
    }

    private bool IsFresh(Connection c, Packet p)
    {
        if (p.Type is PackageType.ClipboardText or PackageType.ClipboardImage)
        {
            return true;
        }

        // The same package arrives once per connection to that machine.
        long key = ((long)c.PeerId << 32) | (uint)p.Id;
        lock (recentIds)
        {
            if (Array.IndexOf(recentIds, key) >= 0)
            {
                return false;
            }

            recentIndex = (recentIndex + 1) % DedupQueueSize;
            recentIds[recentIndex] = key;
        }

        return true;
    }

    private void Dispatch(Connection c, Packet p)
    {
        switch (p.Type)
        {
            case PackageType.Mouse:
                if (p.Des == myId || p.Des == MachineIds.All)
                {
                    OnRemoteMouse(p);
                }

                break;

            case PackageType.Keyboard:
                if (p.Des == myId || p.Des == MachineIds.All)
                {
                    platform.Injector.Key(p.Vk, (LLKHF)p.KeyFlags);
                }

                break;

            case PackageType.NextMachine:
                // A machine we control (in relative mode) reached its edge.
                if (p.Des == myId || p.Des == MachineIds.All)
                {
                    SwitchTo((uint)p.WheelDelta, p.MouseX, p.MouseY);
                }

                break;

            case PackageType.HideMouse:
                // Our controller moved on to another machine.
                platform.Injector.ReleaseAll();
                break;

            case PackageType.Heartbeat:
            case PackageType.Heartbeat_ex:
                pool.Learn(p.MachineName, p.Src);
                if (p.Type == PackageType.Heartbeat_ex)
                {
                    SendToAll(PackageType.Heartbeat_ex_l2);
                }

                break;

            case PackageType.Heartbeat_ex_l2:
                SendToAll(PackageType.Heartbeat_ex_l3);
                break;

            case PackageType.Awake:
                pool.Learn(p.MachineName, p.Src);
                platform.Injector.DeclareUserActivity();
                break;

            case PackageType.Hello:
                pool.Learn(p.MachineName, p.Src);
                SendToAll(PackageType.Heartbeat);
                break;

            case PackageType.ByeBye:
                if (p.Src == desId)
                {
                    ReturnHome();
                }

                break;

            case PackageType.ClipboardText:
            case PackageType.ClipboardImage:
                c.ClipboardIsImage = p.Type == PackageType.ClipboardImage;
                c.ClipboardAccumulator = new MemoryStream();
                c.ClipboardAccumulator.Write(p.Buffer, ClipboardCodec.ChunkOffset, ClipboardCodec.ChunkSize);
                break;

            case PackageType.Clipboard:
                Log.Info($"{p.MachineName} copied data that is too large for inline transfer (files, images or >1MB); not supported by this client.");
                break;

            default:
                if (p.IsMatrix)
                {
                    OnMatrixPackage(p);
                }

                break;
        }
    }

    // ---------------------------------------------------------------- being controlled

    private void OnRemoteMouse(Packet p)
    {
        if (desId != myId)
        {
            // Another machine took over; stop forwarding our input.
            ReturnHome(warp: false, notify: false);
        }

        int x = p.MouseX;
        int y = p.MouseY;
        if (Math.Abs(x) >= MoveMouseRelative && Math.Abs(y) >= MoveMouseRelative)
        {
            if (p.MouseFlags != WM.MOUSEMOVE)
            {
                platform.Injector.MouseMessage(p.MouseFlags, p.WheelDelta);
                return;
            }

            platform.Injector.MoveBy(
                x < 0 ? x + MoveMouseRelative : x - MoveMouseRelative,
                y < 0 ? y + MoveMouseRelative : y - MoveMouseRelative);

            // In relative mode the controlled machine detects its own edges.
            (double cx, double cy) = platform.Screens.GetCursor();
            if (FindNeighbour(cx, cy, myId, relative: true) is { } next && Environment.TickCount64 - lastNextMachine >= 100)
            {
                lastNextMachine = Environment.TickCount64;
                network.Send(new Packet(PackageType.NextMachine)
                {
                    Des = p.Src,
                    MouseX = next.X,
                    MouseY = next.Y,
                    WheelDelta = (int)next.Id,
                });
            }

            return;
        }

        if (p.MouseFlags == WM.MOUSEMOVE)
        {
            Bounds d = platform.Screens.Desktop;
            platform.Injector.MoveTo(d.Left + (x * d.Width / 65535.0), d.Top + (y * d.Height / 65535.0));
        }
        else
        {
            platform.Injector.MouseMessage(p.MouseFlags, p.WheelDelta);
        }
    }

    // ---------------------------------------------------------------- controlling

    private bool OnCapturedInput(CapturedInput input)
    {
        lock (stateLock)
        {
            if (input.Kind == InputKind.ReturnHotkey)
            {
                if (desId != myId)
                {
                    Log.Info("Hotkey: returning to this Mac.");
                    ReturnHome();
                }

                return true;
            }

            if (desId == myId)
            {
                if (input.Kind == InputKind.MouseMove && FindNeighbour(input.X, input.Y, myId, relative: false) is { } next)
                {
                    SwitchTo(next.Id, next.X, next.Y);
                    return desId != myId;
                }

                return false;
            }

            uint des = desId;
            switch (input.Kind)
            {
                case InputKind.MouseMove:
                    Bounds primary = platform.Screens.Primary;
                    vx = Math.Clamp(vx + input.Dx, primary.Left - 1, primary.Right + 1);
                    vy = Math.Clamp(vy + input.Dy, primary.Top - 1, primary.Bottom + 1);
                    if (FindNeighbour(vx, vy, des, relative: false) is { } next)
                    {
                        SwitchTo(next.Id, next.X, next.Y);
                    }
                    else
                    {
                        SendMouse(des, WM.MOUSEMOVE, 0);
                    }

                    break;

                case InputKind.MouseButton:
                case InputKind.Wheel:
                    SendMouse(des, input.Message, input.WheelDelta);
                    break;

                case InputKind.Key:
                    network.Send(new Packet(PackageType.Keyboard)
                    {
                        Des = des,
                        DateTime = Environment.TickCount64,
                        Vk = input.Vk,
                        KeyFlags = (int)input.KeyFlags,
                    });
                    break;
            }

            return true;
        }
    }

    private void SendMouse(uint des, int message, int wheelDelta)
    {
        Bounds primary = platform.Screens.Primary;
        network.Send(new Packet(PackageType.Mouse)
        {
            Des = des,
            MouseFlags = message,
            WheelDelta = wheelDelta,
            MouseX = (int)Math.Round((vx - primary.Left) * 65535 / primary.Width),
            MouseY = (int)Math.Round((vy - primary.Top) * 65535 / primary.Height),
        });
    }

    /// <summary>Event.PrepareToSwitchToMachine plus the helper thread's cursor placement.</summary>
    private void SwitchTo(uint target, int universalX, int universalY)
    {
        lock (stateLock)
        {
            long now = Environment.TickCount64;
            if (now - lastJump < 100 || target == desId || !MachineIds.IsReal(target))
            {
                return;
            }

            if (!network.IsConnectedTo(target))
            {
                Log.Debug($"Not switching to {target}: not connected.");
                return;
            }

            lastJump = now;
            uint previous = desId;
            if (previous != myId)
            {
                network.Send(new Packet(PackageType.HideMouse) { Des = previous, MachineName = myName });
            }

            desId = target;
            string name = pool.NameFromId(target) ?? target.ToString();

            if (target == myId)
            {
                Bounds d = platform.Screens.Desktop;
                double x = d.Left + (universalX * d.Width / 65535.0);
                double y = d.Top + (universalY * d.Height / 65535.0);
                platform.Capture?.SetRemote(false, x, y);
                Log.Info("Switched back to this Mac.");
                return;
            }

            Bounds primary = platform.Screens.Primary;
            vx = primary.Left + (universalX * primary.Width / 65535.0);
            vy = primary.Top + (universalY * primary.Height / 65535.0);
            if (previous == myId)
            {
                platform.Capture?.SetRemote(true, primary.Left + (primary.Width / 2), primary.Top + (primary.Height / 2));
            }

            network.Send(new Packet(PackageType.MachineSwitched) { Des = target, MachineName = myName });
            SendMouse(target, WM.MOUSEMOVE, 0);
            Log.Info($"Switched to {name}.");
        }
    }

    private void ReturnHome(bool warp = true, bool notify = true)
    {
        lock (stateLock)
        {
            if (desId == myId)
            {
                return;
            }

            uint previous = desId;
            desId = myId;
            if (notify && network.IsConnectedTo(previous))
            {
                network.Send(new Packet(PackageType.HideMouse) { Des = previous, MachineName = myName });
            }

            Bounds primary = platform.Screens.Primary;
            (double x, double y) = warp
                ? (primary.Left + (primary.Width / 2), primary.Top + (primary.Height / 2))
                : platform.Screens.GetCursor();
            platform.Capture?.SetRemote(false, x, y);
        }
    }

    /// <summary>
    /// MachineStuff.MoveToMyNeighbourIfNeeded: if (x, y) is at an edge of the machine
    /// <paramref name="current"/> and a neighbour exists there, returns it together with the
    /// entry point in universal (0..65535) coordinates.
    /// </summary>
    private (uint Id, int X, int Y)? FindNeighbour(double x, double y, uint current, bool relative)
    {
        if (Environment.TickCount64 - lastJump < 100)
        {
            return null;
        }

        // The controller tracks a remote cursor within its own main display.
        Bounds r = current == myId || relative ? platform.Screens.Desktop : platform.Screens.Primary;

        Direction direction;
        if (x < r.Left + SkipPixels)
        {
            direction = Direction.Left;
        }
        else if (x >= r.Right - SkipPixels)
        {
            direction = Direction.Right;
        }
        else if (y < r.Top + SkipPixels)
        {
            direction = Direction.Up;
        }
        else if (y >= r.Bottom - SkipPixels)
        {
            direction = Direction.Down;
        }
        else
        {
            return null;
        }

        string? currentName = current == myId ? myName : pool.NameFromId(current);
        if (currentName == null)
        {
            return null;
        }

        string? neighbour = layout.Neighbour(currentName, direction, IsUsable);
        if (neighbour == null)
        {
            return null;
        }

        uint id = neighbour.Equals(myName, StringComparison.OrdinalIgnoreCase) ? myId : pool.IdFromName(neighbour);
        if (id == current)
        {
            return null;
        }

        (double ex, double ey) = direction switch
        {
            Direction.Right => (r.Left + JumpPixels, y),
            Direction.Left => (r.Right - JumpPixels, y),
            Direction.Up => (x, r.Bottom - JumpPixels),
            _ => (x, r.Top + JumpPixels),
        };

        int ux = (int)((ex - r.Left) * 65535 / r.Width);
        int uy = (int)((ey - r.Top) * 65535 / r.Height);
        return (id, Math.Clamp(ux, 0, 65535), Math.Clamp(uy, 0, 65535));
    }

    private bool IsUsable(string name)
    {
        if (name.Equals(myName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        uint id = pool.IdFromName(name);
        return MachineIds.IsReal(id) && network.IsConnectedTo(id);
    }

    // ---------------------------------------------------------------- layout

    private void OnMatrixPackage(Packet p)
    {
        uint slot = p.Src;
        if (slot is < 1 or > Layout.Slots)
        {
            return;
        }

        layout.SetSlot((int)slot - 1, p.MachineName);
        if (slot == Layout.Slots)
        {
            bool circle = ((int)p.Type & (int)PackageType.MatrixSwapFlag) != 0;
            bool oneRow = ((int)p.Type & (int)PackageType.MatrixTwoRowFlag) == 0;
            layout.Set(layout.Machines, oneRow, circle);
            layoutFromPeer = true;
            SaveLayout();
            Log.Info($"Layout received: {layout}");
        }
    }

    private void OnPoolChanged()
    {
        if (layoutFromPeer)
        {
            if (layout.EnsureContains(myName))
            {
                SaveLayout();
            }

            return;
        }

        // Until a layout is configured or received, put known machines left to right with this
        // Mac last, the same order a Windows machine picks when it first learns about us.
        string[] auto = pool.Names
            .Where(n => !n.Equals(myName, StringComparison.OrdinalIgnoreCase))
            .Take(Layout.Slots - 1)
            .Append(myName)
            .ToArray();
        layout.Set(auto, oneRow: true, circle: config.MatrixCircle);
        Log.Debug($"Automatic layout: {layout}");
    }

    private void SaveLayout()
    {
        config.Matrix = layout.Machines;
        config.MatrixOneRow = layout.OneRow;
        config.MatrixCircle = layout.Circle;
        try
        {
            config.Save();
        }
        catch (Exception e)
        {
            Log.Error("Saving configuration", e);
        }
    }

    // ---------------------------------------------------------------- clipboard

    private bool HandleClipboardChunk(Connection c, Packet p)
    {
        MemoryStream m = c.ClipboardAccumulator!;
        switch (p.Type)
        {
            case PackageType.ClipboardText:
            case PackageType.ClipboardImage:
                if (m.Length > 64 * 1024 * 1024)
                {
                    c.ClipboardAccumulator = null;
                    return true;
                }

                m.Write(p.Buffer, ClipboardCodec.ChunkOffset, ClipboardCodec.ChunkSize);
                return true;

            case PackageType.ClipboardDataEnd:
                c.ClipboardAccumulator = null;
                if (c.ClipboardIsImage)
                {
                    Log.Info($"Received an image clipboard from {c.PeerName}; images are not supported by this client.");
                }
                else if (config.ShareClipboard && platform.Clipboard != null)
                {
                    ApplyClipboardText(m.ToArray(), c.PeerName);
                }

                return true;

            default:
                return false;
        }
    }

    private void ApplyClipboardText(byte[] compressed, string from)
    {
        string? text = ClipboardCodec.Decode(compressed);
        if (text == null || text == lastClipboardText)
        {
            return;
        }

        lastClipboardText = text;
        platform.Clipboard!.SetText(text);
        Log.Info($"Clipboard text received from {from} ({text.Length} chars).");
    }

    private void SendClipboardText(string text)
    {
        byte[] data = ClipboardCodec.Encode(text);
        if (data.Length > ClipboardCodec.MaxInlineBytes)
        {
            Log.Info("Clipboard text is too large to share (over 1MB compressed).");
            return;
        }

        if (network.Snapshot().Count == 0)
        {
            return;
        }

        foreach (Packet packet in ClipboardCodec.ToPackets(data))
        {
            network.Send(packet, exceptId: myId);
        }

        Log.Info($"Clipboard text shared ({text.Length} chars).");
    }

    // ---------------------------------------------------------------- misc

    private void SendToAll(PackageType type) =>
        network.Send(new Packet(type) { Des = MachineIds.All, MachineName = myName });

    public void Dispose()
    {
        cts.Cancel();
        ReturnHome();
        network.SendNow(new Packet(PackageType.ByeBye) { Des = MachineIds.All, MachineName = myName });
        network.Dispose();
    }
}
