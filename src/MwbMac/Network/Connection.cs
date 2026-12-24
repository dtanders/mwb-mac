using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using MwbMac.Protocol;

namespace MwbMac.Network;

/// <summary>One authenticated message connection (TCP port base+1) to another machine.</summary>
internal sealed class Connection : IDisposable
{
    private const int SetupTimeoutMs = 10000;
    private const int HandshakeTimeoutMs = 60000;

    private readonly Socket socket;
    private readonly AuthenticatedStream stream;
    private readonly uint magic;
    private readonly object sendLock = new();
    private int disposed;

    private Connection(Socket socket, AuthenticatedStream stream, uint magic, bool isClient, string target)
    {
        this.socket = socket;
        this.stream = stream;
        this.magic = magic;
        IsClient = isClient;
        Target = target;
        RemoteEndPoint = socket.RemoteEndPoint as IPEndPoint;
    }

    public bool IsClient { get; }

    /// <summary>For client connections, the configured host we dialed; otherwise the remote address.</summary>
    public string Target { get; }

    public IPEndPoint? RemoteEndPoint { get; }

    public uint PeerId { get; private set; }

    public string PeerName { get; private set; } = string.Empty;

    public bool IsOpen => Volatile.Read(ref disposed) == 0;

    /// <summary>In-band clipboard data being received on this connection, if any.</summary>
    public MemoryStream? ClipboardAccumulator { get; set; }

    public bool ClipboardIsImage { get; set; }

    /// <summary>
    /// Runs the authenticated stream setup and the Handshake package exchange
    /// (SocketStuff.OpenMessageConnection in PowerToys).
    /// </summary>
    public static Connection Establish(Socket socket, bool isClient, string target, string key, uint magic, uint localId, string localName)
    {
        AuthenticatedStream? stream = null;
        try
        {
            socket.NoDelay = true;
            socket.SendBufferSize = Packet.Size * 10000;
            socket.ReceiveBufferSize = Packet.Size * 10000;
            socket.ReceiveTimeout = SetupTimeoutMs;
            socket.SendTimeout = SetupTimeoutMs;

            stream = AuthenticatedStream.Open(new NetworkStream(socket, ownsSocket: true), isClient, isClipboard: false, key);
            var connection = new Connection(socket, stream, magic, isClient, target);

            socket.ReceiveTimeout = HandshakeTimeoutMs;
            var hello = new Packet(PackageType.Handshake) { Src = localId, MachineName = localName };
            connection.Send(hello);

            Packet peer = connection.Receive();
            if (peer.Type != PackageType.Handshake || !MachineIds.IsReal(peer.Src) || string.IsNullOrWhiteSpace(peer.MachineName))
            {
                throw new InvalidDataException("The peer did not provide a valid machine identification.");
            }

            connection.PeerId = peer.Src;
            connection.PeerName = peer.MachineName;

            socket.ReceiveTimeout = 0;
            socket.SendTimeout = 2000;
            return connection;
        }
        catch
        {
            if (stream != null)
            {
                stream.Dispose();
            }
            else
            {
                socket.Dispose();
            }

            throw;
        }
    }

    public void Send(Packet packet)
    {
        lock (sendLock)
        {
            Framing.Write(stream, packet, magic);
        }
    }

    public Packet Receive() => Framing.Read(stream, magic);

    public static bool IsKeyMismatch(Exception e) =>
        e is AuthenticationTagMismatchException || e.InnerException is AuthenticationTagMismatchException;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) == 0)
        {
            try
            {
                socket.Shutdown(SocketShutdown.Both);
            }
            catch (Exception)
            {
                // Already closed by the peer.
            }

            stream.Dispose();
        }
    }

    public override string ToString() =>
        $"{(string.IsNullOrEmpty(PeerName) ? Target : PeerName)} ({RemoteEndPoint?.Address}, {(IsClient ? "outgoing" : "incoming")})";
}
