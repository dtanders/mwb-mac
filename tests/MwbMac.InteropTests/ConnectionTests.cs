using System.Net;
using System.Net.Sockets;
using MwbMac.Network;
using MwbMac.Protocol;
using Xunit;
using Pt = MouseWithoutBorders.Core;

namespace MwbMac.InteropTests;

public class ConnectionTests
{
    private const uint MacId = 31337;
    private const uint WinId = 4242;

    public ConnectionTests() => TestKeys.UseKey(TestKeys.Key);

    [Fact]
    public async Task MacClientTalksToPowerToysServer()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        uint magic = Framing.MagicNumber(TestKeys.Key);

        var accept = Task.Run(() => Pt.PowerToysPeer.Accept(listener, TestKeys.Key, WinId, "WINBOX"));
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
        socket.Connect(IPAddress.Loopback, port);
        using Connection mac = Connection.Establish(socket, isClient: true, "WINBOX", TestKeys.Key, magic, MacId, "MACBOOK");
        using Pt.PowerToysPeer win = await accept;

        Assert.Equal(WinId, mac.PeerId);
        Assert.Equal("WINBOX", mac.PeerName);
        Assert.Equal((Pt.ID)MacId, win.Peer.Src);
        Assert.Equal("MACBOOK", win.Peer.MachineName);

        mac.Send(new Packet(PackageType.Mouse) { Id = 1, Src = MacId, Des = WinId, MouseX = 65535, MouseY = 12, MouseFlags = WM.MOUSEMOVE });
        Pt.DATA mouse = win.Receive(Pt.PackageType.Mouse);
        Assert.Equal((Pt.ID)WinId, mouse.Des);
        Assert.Equal(65535, mouse.Md.X);
        Assert.Equal(12, mouse.Md.Y);
        Assert.Equal(WM.MOUSEMOVE, mouse.Md.dwFlags);

        mac.Send(new Packet(PackageType.Heartbeat) { Id = 2, Src = MacId, Des = MachineIds.All, MachineName = "MACBOOK" });
        Assert.Equal("MACBOOK", win.Receive(Pt.PackageType.Heartbeat).MachineName);

        win.Send(new Pt.DATA { Type = Pt.PackageType.Keyboard, Des = (Pt.ID)MacId, Kd = new Pt.KEYBDDATA { wVk = 0x41, dwFlags = 0x80 } });
        Packet key = mac.Receive();
        Assert.Equal(PackageType.Keyboard, key.Type);
        Assert.Equal(WinId, key.Src);
        Assert.Equal(0x41, key.Vk);
        Assert.Equal(0x80, key.KeyFlags);

        listener.Stop();
    }

    [Fact]
    public async Task PowerToysClientTalksToMacServer()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        uint magic = Framing.MagicNumber(TestKeys.Key);

        var connect = Task.Run(() => Pt.PowerToysPeer.Connect(port, TestKeys.Key, WinId, "WINBOX"));
        using Connection mac = Connection.Establish(listener.AcceptSocket(), isClient: false, "127.0.0.1", TestKeys.Key, magic, MacId, "MACBOOK");
        using Pt.PowerToysPeer win = await connect;

        Assert.Equal("WINBOX", mac.PeerName);
        win.Send(new Pt.DATA { Type = Pt.PackageType.Heartbeat, Des = Pt.ID.ALL, MachineName = "WINBOX" });
        Packet hb = mac.Receive();
        Assert.Equal(PackageType.Heartbeat, hb.Type);
        Assert.Equal("WINBOX", hb.MachineName);

        // Big payloads (> one 16KB record) still frame correctly.
        for (int i = 0; i < 1000; i++)
        {
            mac.Send(new Packet(PackageType.ClipboardText) { Id = i, Src = MacId, Des = MachineIds.All });
        }

        for (int i = 0; i < 1000; i++)
        {
            Assert.Equal(i, win.Receive(Pt.PackageType.ClipboardText).Id);
        }

        listener.Stop();
    }

    [Fact]
    public async Task WrongKeyIsReportedAsKeyMismatch()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var accept = Task.Run(() =>
        {
            try
            {
                return Pt.PowerToysPeer.Accept(listener, "a-different-key-123456", WinId, "WINBOX");
            }
            catch (Exception)
            {
                return null;
            }
        });

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
        socket.Connect(IPAddress.Loopback, port);
        var error = Assert.ThrowsAny<Exception>(() =>
            Connection.Establish(socket, isClient: true, "WINBOX", TestKeys.Key, Framing.MagicNumber(TestKeys.Key), MacId, "MACBOOK"));
        Assert.True(Connection.IsKeyMismatch(error), error.ToString());
        Assert.Null(await accept);
        listener.Stop();
    }
}
