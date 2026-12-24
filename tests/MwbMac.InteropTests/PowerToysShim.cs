// Minimal stand-ins for the parts of the PowerToys app that the linked reference files need,
// plus the message framing from Class/SocketStuff.cs (which is too entangled to link).
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

[assembly: Xunit.CollectionBehavior(DisableTestParallelization = true)]

namespace MouseWithoutBorders.Core
{
    internal static class Common
    {
        internal static byte[] GetBytes(string st) => ASCIIEncoding.ASCII.GetBytes(st);

        internal static string GetString(byte[] bytes) => ASCIIEncoding.ASCII.GetString(bytes);

        internal static string GetStringU(byte[] bytes) => ASCIIEncoding.Unicode.GetString(bytes);

        internal static byte[] GetBytesU(string st) => ASCIIEncoding.Unicode.GetBytes(st);
    }

    internal static class Logger
    {
        internal static void LogDebug(string message)
        {
        }
    }

    /// <summary>Copied from SocketStuff.WriteMessageFrame / ProcessReceivedDataEx / ReadMessageFrame.</summary>
    internal static class ReferenceFraming
    {
        internal static void WriteMessageFrame(Stream stream, byte[] bytes)
        {
            if (bytes.Length != Package.PACKAGE_SIZE && bytes.Length != Package.PACKAGE_SIZE_EX)
            {
                throw new InvalidDataException("A complete message frame is required.");
            }

            bytes[3] = (byte)((Encryption.MagicNumber >> 24) & 0xFF);
            bytes[2] = (byte)((Encryption.MagicNumber >> 16) & 0xFF);
            bytes[1] = 0;
            for (int i = 2; i < Package.PACKAGE_SIZE; i++)
            {
                bytes[1] = (byte)(bytes[1] + bytes[i]);
            }

            stream.Write(bytes, 0, bytes.Length);
        }

        private static void ProcessReceivedDataEx(byte[] buf)
        {
            int magic;
            byte checksum = 0;

            magic = (buf[3] << 24) + (buf[2] << 16);

            if (magic != (Encryption.MagicNumber & 0xFFFF0000))
            {
                buf[0] = (byte)PackageType.Invalid;
            }

            for (int i = 2; i < Package.PACKAGE_SIZE; i++)
            {
                checksum = (byte)(checksum + buf[i]);
            }

            if (buf[1] != checksum)
            {
                buf[0] = (byte)PackageType.Invalid;
            }

            buf[3] = buf[2] = buf[1] = 0;
        }

        internal static DATA ReadMessageFrame(Stream stream, out int bytesReceived)
        {
            byte[] buffer = new byte[Package.PACKAGE_SIZE_EX];
            bytesReceived = ReadEx(stream, buffer, 0, Package.PACKAGE_SIZE);
            if (bytesReceived != Package.PACKAGE_SIZE)
            {
                throw new EndOfStreamException("The connection ended before a complete message header.");
            }

            ProcessReceivedDataEx(buffer);
            var package = new DATA(buffer);
            if (package.Type is 0 or PackageType.Invalid or PackageType.Error)
            {
                throw new InvalidDataException("The authenticated message frame is invalid.");
            }

            if (package.IsBigPackage)
            {
                bytesReceived = ReadEx(stream, buffer, Package.PACKAGE_SIZE, Package.PACKAGE_SIZE);
                if (bytesReceived != Package.PACKAGE_SIZE)
                {
                    throw new EndOfStreamException("The connection ended before a complete extended message.");
                }

                package.Bytes = buffer;
            }

            return package;
        }

        // Class/Extensions.cs
        internal static int ReadEx(Stream st, byte[] buf, int bufIndex, int length)
        {
            int bytesReceived = st.Read(buf, bufIndex, length);
            int receivedCount = bytesReceived;
            while (receivedCount != 0 && bytesReceived < length)
            {
                bytesReceived += receivedCount = st.Read(buf, bufIndex + bytesReceived, length - bytesReceived);
            }

            return bytesReceived;
        }
    }

    /// <summary>
    /// A stand-in for a Windows machine running PowerToys: the PowerToys authenticated stream,
    /// DATA packages and framing, plus the identification exchange from OpenMessageConnection.
    /// </summary>
    internal sealed class PowerToysPeer : IDisposable
    {
        private readonly AuthenticatedStream stream;
        private readonly BlockingCollection<DATA> received = new();
        private int packageId = 1000;

        private PowerToysPeer(AuthenticatedStream stream, uint id, string name, DATA peer)
        {
            this.stream = stream;
            Id = (ID)id;
            Name = name;
            Peer = peer;
            new Thread(ReadLoop) { IsBackground = true }.Start();
        }

        public ID Id { get; }

        public string Name { get; }

        public DATA Peer { get; }

        public static PowerToysPeer Connect(int port, string key, uint id, string name)
        {
            var client = new TcpClient();
            client.Connect(IPAddress.Loopback, port);
            return Setup(client.Client, isClient: true, key, id, name);
        }

        public static PowerToysPeer Accept(TcpListener listener, string key, uint id, string name) =>
            Setup(listener.AcceptSocket(), isClient: false, key, id, name);

        private static PowerToysPeer Setup(Socket socket, bool isClient, string key, uint id, string name)
        {
            socket.NoDelay = true;
            var stream = AuthenticatedStream.Open(new NetworkStream(socket, ownsSocket: true), isClient, isClipboard: false, key);
            var hello = new DATA { Type = PackageType.Handshake, Src = (ID)id, MachineName = name };
            ReferenceFraming.WriteMessageFrame(stream, hello.Bytes);
            DATA peer = ReferenceFraming.ReadMessageFrame(stream, out int count);
            if (count != Package.PACKAGE_SIZE || peer.Type != PackageType.Handshake || peer.Src is ID.NONE or ID.ALL || string.IsNullOrWhiteSpace(peer.MachineName))
            {
                throw new InvalidDataException("The authenticated peer did not provide a valid machine identification.");
            }

            return new PowerToysPeer(stream, id, name, peer);
        }

        /// <summary>Like Common.SkSend + SocketStuff.TcpSend.</summary>
        public void Send(DATA data, bool keepId = false)
        {
            if (!keepId)
            {
                data.Id = Interlocked.Increment(ref packageId);
            }

            if (data.Src == ID.NONE)
            {
                data.Src = Id;
            }

            ReferenceFraming.WriteMessageFrame(stream, data.Bytes);
        }

        public DATA Receive(Func<DATA, bool> predicate, int timeoutMs = 5000)
        {
            var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (true)
            {
                int remaining = (int)(deadline - DateTime.UtcNow).TotalMilliseconds;
                if (remaining <= 0 || !received.TryTake(out DATA d, remaining))
                {
                    throw new TimeoutException("Expected package was not received.");
                }

                if (predicate(d))
                {
                    return d;
                }
            }
        }

        public DATA Receive(PackageType type, int timeoutMs = 5000) => Receive(d => d.Type == type, timeoutMs);

        private void ReadLoop()
        {
            try
            {
                while (true)
                {
                    received.Add(ReferenceFraming.ReadMessageFrame(stream, out _));
                }
            }
            catch (Exception)
            {
                received.CompleteAdding();
            }
        }

        public void Dispose() => stream.Dispose();
    }
}

namespace MwbMac.InteropTests
{
    using MouseWithoutBorders.Core;

    internal static class TestKeys
    {
        // Same alphabet as Encryption.CreateRandomKey.
        public const string Key = "aB3~cD4!eF5@gH6#";

        public static void UseKey(string key)
        {
            Encryption.MyKey = key;
            Encryption.MagicNumber = Encryption.Get24BitHash(key);
        }

        public static int FreePort()
        {
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            int port = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return port;
        }
    }
}
