using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using MwbMac.Protocol;

namespace MwbMac.Network;

/// <summary>
/// Accepts connections from, and dials out to, the other machines. Like PowerToys, there may be
/// more than one live connection to the same machine (one in each direction); packages are sent
/// on all of them and the receiver drops duplicates by package id.
/// </summary>
internal sealed class ConnectionManager : IDisposable
{
    private const int ReconnectIntervalMs = 5000;
    private const int ConnectTimeoutMs = 5000;

    private readonly string key;
    private readonly uint magic;
    private readonly uint localId;
    private readonly string localName;
    private readonly int messagePort;
    private readonly Func<IEnumerable<string>> targets;
    private readonly List<Connection> connections = [];
    private readonly ConcurrentDictionary<string, byte> dialing = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, long> lastKeyMismatchLog = new(StringComparer.OrdinalIgnoreCase);
    private readonly BlockingCollection<(Packet Packet, uint? Except)> outgoing = new(new ConcurrentQueue<(Packet, uint?)>(), 10000);
    private readonly CancellationTokenSource cts = new();
    private TcpListener? listener;
    private int packageId = RandomNumberGenerator.GetInt32(1, int.MaxValue / 2);

    public ConnectionManager(string key, uint magic, uint localId, string localName, int basePort, Func<IEnumerable<string>> targets)
    {
        this.key = key;
        this.magic = magic;
        this.localId = localId;
        this.localName = localName;
        messagePort = basePort + 1;
        this.targets = targets;
    }

    public event Action<Connection>? Connected;

    public event Action<Connection>? Disconnected;

    public event Action<Connection, Packet>? PacketReceived;

    public void Start()
    {
        StartListener();
        StartThread("mwb-dialer", DialLoop);
        StartThread("mwb-sender", SendLoop);
    }

    public IReadOnlyList<Connection> Snapshot()
    {
        lock (connections)
        {
            return connections.ToArray();
        }
    }

    public bool IsConnectedTo(uint machineId)
    {
        if (machineId == localId)
        {
            return true;
        }

        lock (connections)
        {
            return connections.Any(c => c.IsOpen && c.PeerId == machineId);
        }
    }

    /// <summary>
    /// Queues a package (Common.SkSend in PowerToys). A fresh package id is assigned here;
    /// <paramref name="exceptId"/> excludes one machine from a broadcast.
    /// </summary>
    public void Send(Packet packet, uint? exceptId = null)
    {
        packet = packet.Clone();
        packet.Id = Interlocked.Increment(ref packageId);
        if (packet.Src == MachineIds.None)
        {
            packet.Src = localId;
        }

        if (!outgoing.TryAdd((packet, exceptId)))
        {
            Log.Warn("Send queue is full; dropping package.");
        }
    }

    private void SendLoop()
    {
        try
        {
            SendPending();
        }
        catch (OperationCanceledException)
        {
            // Shutting down.
        }
    }

    private void SendPending()
    {
        foreach ((Packet packet, uint? except) in outgoing.GetConsumingEnumerable(cts.Token))
        {
            foreach (Connection c in Snapshot())
            {
                if (!c.IsOpen)
                {
                    continue;
                }

                bool match = c.PeerId == packet.Des || (packet.Des == MachineIds.All && c.PeerId != except);
                if (!match)
                {
                    continue;
                }

                try
                {
                    c.Send(packet);
                    if (packet.Type is not PackageType.Mouse and not PackageType.Keyboard)
                    {
                        Log.Debug($"-> {c.PeerName}: {packet}");
                    }
                }
                catch (Exception ex)
                {
                    Log.Debug($"Send to {c} failed: {ex.Message}");
                    Close(c);
                }
            }
        }
    }

    private void StartListener()
    {
        try
        {
            listener = new TcpListener(IPAddress.IPv6Any, messagePort);
            listener.Server.DualMode = true;
            listener.Start();
        }
        catch (Exception e) when (e is SocketException or NotSupportedException)
        {
            listener = new TcpListener(IPAddress.Any, messagePort);
            listener.Start();
        }

        Log.Info($"Listening on TCP port {messagePort}.");
        StartThread("mwb-listener", () =>
        {
            while (!cts.IsCancellationRequested)
            {
                Socket s;
                try
                {
                    s = listener.AcceptSocket();
                }
                catch (Exception) when (cts.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception e)
                {
                    Log.Error("Accept failed", e);
                    Thread.Sleep(1000);
                    continue;
                }

                string label = (s.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "unknown";
                Task.Run(() => Setup(s, isClient: false, label));
            }
        });
    }

    private void DialLoop()
    {
        while (!cts.IsCancellationRequested)
        {
            try
            {
                foreach (string target in targets().Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (string.IsNullOrWhiteSpace(target) || target.Equals(localName, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (HasClientConnectionTo(target) || !dialing.TryAdd(target, 0))
                    {
                        continue;
                    }

                    Task.Run(async () =>
                    {
                        try
                        {
                            await DialAsync(target);
                        }
                        finally
                        {
                            dialing.TryRemove(target, out _);
                        }
                    });
                }
            }
            catch (Exception e)
            {
                Log.Error("Dial loop", e);
            }

            cts.Token.WaitHandle.WaitOne(ReconnectIntervalMs);
        }
    }

    private bool HasClientConnectionTo(string target)
    {
        lock (connections)
        {
            return connections.Any(c => c.IsOpen && c.IsClient &&
                (c.Target.Equals(target, StringComparison.OrdinalIgnoreCase) || c.PeerName.Equals(target, StringComparison.OrdinalIgnoreCase)));
        }
    }

    private async Task DialAsync(string target)
    {
        (string host, int port) = ParseTarget(target);
        IPAddress[] addresses;
        try
        {
            addresses = IPAddress.TryParse(host, out IPAddress? ip) ? [ip] : await Dns.GetHostAddressesAsync(host, cts.Token);
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException)
        {
            Log.Debug($"Cannot resolve {host}: {e.Message}");
            return;
        }

        // Prefer IPv4, like most MWB setups on a LAN.
        foreach (IPAddress address in addresses.OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1))
        {
            if (address.AddressFamily is not (AddressFamily.InterNetwork or AddressFamily.InterNetworkV6))
            {
                continue;
            }

            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
                timeout.CancelAfter(ConnectTimeoutMs);
                await socket.ConnectAsync(new IPEndPoint(address, port), timeout.Token);
            }
            catch (Exception e) when (e is SocketException or OperationCanceledException)
            {
                Log.Debug($"Connect to {target} ({address}:{port}) failed: {e.Message}");
                socket.Dispose();
                continue;
            }

            await Task.Run(() => Setup(socket, isClient: true, target));
            return;
        }
    }

    private (string Host, int Port) ParseTarget(string target)
    {
        // "host", "host:port", "1.2.3.4:port", "[v6]:port" or a bare IPv6 address.
        if (IPAddress.TryParse(target, out _))
        {
            return (target, messagePort);
        }

        if (IPEndPoint.TryParse(target, out IPEndPoint? ep) && ep.Port != 0)
        {
            return (ep.Address.ToString(), ep.Port);
        }

        int colon = target.LastIndexOf(':');
        if (colon > 0 && int.TryParse(target[(colon + 1)..], out int port))
        {
            return (target[..colon], port);
        }

        return (target, messagePort);
    }

    private void Setup(Socket socket, bool isClient, string target)
    {
        Connection connection;
        try
        {
            connection = Connection.Establish(socket, isClient, target, key, magic, localId, localName);
        }
        catch (UnsupportedProtocolVersionException)
        {
            Log.Warn($"{target} uses an older Mouse Without Borders protocol. Update PowerToys on that machine.");
            return;
        }
        catch (Exception e) when (Connection.IsKeyMismatch(e))
        {
            long now = Environment.TickCount64;
            if (now - lastKeyMismatchLog.GetValueOrDefault(target, long.MinValue / 2) > 60000)
            {
                lastKeyMismatchLog[target] = now;
                Log.Warn($"Security key mismatch with {target}. Copy the key from PowerToys > Mouse Without Borders.");
            }

            return;
        }
        catch (Exception e)
        {
            Log.Debug($"Connection setup with {target} failed: {e.GetType().Name}: {e.Message}");
            return;
        }

        if (connection.PeerName.Equals(localName, StringComparison.OrdinalIgnoreCase) || connection.PeerId == localId)
        {
            Log.Debug($"Dropping connection to ourselves via {target}.");
            connection.Dispose();
            return;
        }

        lock (connections)
        {
            connections.Add(connection);
        }

        Log.Info($"Connected to {connection}.");
        Connected?.Invoke(connection);
        StartThread($"mwb-recv-{connection.PeerName}", () => ReceiveLoop(connection));
    }

    private void ReceiveLoop(Connection connection)
    {
        try
        {
            while (connection.IsOpen && !cts.IsCancellationRequested)
            {
                Packet packet = connection.Receive();
                if (packet.Type is PackageType.Handshake or PackageType.HandshakeAck)
                {
                    throw new InvalidDataException("Unexpected handshake on an established connection.");
                }

                PacketReceived?.Invoke(connection, packet);
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or EndOfStreamException or SocketException)
        {
            Log.Debug($"Connection {connection} ended: {e.Message}");
        }
        catch (Exception e)
        {
            Log.Error($"Connection {connection} failed", e);
        }
        finally
        {
            Close(connection);
        }
    }

    private void Close(Connection connection)
    {
        bool removed;
        lock (connections)
        {
            removed = connections.Remove(connection);
        }

        connection.Dispose();
        if (removed)
        {
            Log.Info($"Disconnected from {connection}.");
            Disconnected?.Invoke(connection);
        }
    }

    private static void StartThread(string name, Action body)
    {
        new Thread(() => body()) { IsBackground = true, Name = name }.Start();
    }

    /// <summary>Sends immediately on the calling thread, bypassing the queue (used at shutdown).</summary>
    public void SendNow(Packet packet)
    {
        packet = packet.Clone();
        packet.Id = Interlocked.Increment(ref packageId);
        packet.Src = packet.Src == MachineIds.None ? localId : packet.Src;
        foreach (Connection c in Snapshot())
        {
            try
            {
                c.Send(packet);
            }
            catch (Exception)
            {
                // Shutting down.
            }
        }
    }

    public void Dispose()
    {
        cts.Cancel();
        listener?.Stop();
        foreach (Connection c in Snapshot())
        {
            c.Dispose();
        }
    }
}
