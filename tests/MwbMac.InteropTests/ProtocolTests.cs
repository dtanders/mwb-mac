using System.IO.Compression;
using MwbMac.Protocol;
using Xunit;
using Pt = MouseWithoutBorders.Core;

namespace MwbMac.InteropTests;

public class ProtocolTests
{
    [Theory]
    [InlineData("aB3~cD4!eF5@gH6#")]
    [InlineData("zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz")]
    [InlineData("Q9/xR8.wT7,vU6<")]
    public void MagicNumberMatchesPowerToys(string key)
    {
        Assert.Equal(Pt.Encryption.Get24BitHash(key), Framing.MagicNumber(key));
    }

    [Fact]
    public void MousePacketLayoutMatchesData()
    {
        var reference = new Pt.DATA
        {
            Type = Pt.PackageType.Mouse,
            Id = 77,
            Src = (Pt.ID)123456,
            Des = (Pt.ID)654321,
            Md = new Pt.MOUSEDATA { X = 1000, Y = -2000, WheelDelta = -120, dwFlags = 0x20A },
        };

        var mine = new Packet(PackageType.Mouse) { Id = 77, Src = 123456, Des = 654321, MouseX = 1000, MouseY = -2000, WheelDelta = -120, MouseFlags = 0x20A };

        Assert.False(mine.IsBig);
        Assert.Equal(reference.Bytes, mine.Buffer[..Packet.Size]);
    }

    [Fact]
    public void KeyboardPacketLayoutMatchesData()
    {
        var reference = new Pt.DATA
        {
            Type = Pt.PackageType.Keyboard,
            Id = 5,
            Src = (Pt.ID)42,
            Des = (Pt.ID)43,
            DateTime = 0x0102030405060708,
        };
        reference.Kd = new Pt.KEYBDDATA { wVk = 0xA2, dwFlags = 0x81 };

        var mine = new Packet(PackageType.Keyboard) { Id = 5, Src = 42, Des = 43, DateTime = 0x0102030405060708, Vk = 0xA2, KeyFlags = 0x81 };

        Assert.Equal(reference.Bytes, mine.Buffer[..Packet.Size]);
    }

    [Theory]
    [InlineData((int)Pt.PackageType.Heartbeat, "MY-MACBOOK")]
    [InlineData((int)Pt.PackageType.Handshake, "A-NAME-THAT-IS-EXACTLY-32-CHARS!")]
    [InlineData((int)(Pt.PackageType.Matrix | Pt.PackageType.MatrixSwapFlag), "DESKTOP-PC")]
    public void BigPacketLayoutMatchesData(int typeValue, string name)
    {
        var type = (Pt.PackageType)typeValue;
        var reference = new Pt.DATA { Type = type, Id = 9, Src = (Pt.ID)3, Des = Pt.ID.ALL, MachineName = name };
        var mine = new Packet((PackageType)(int)type) { Id = 9, Src = 3, Des = MachineIds.All, MachineName = name };

        Assert.True(mine.IsBig);
        Assert.Equal(reference.IsBigPackage, mine.IsBig);
        Assert.Equal(reference.Bytes, mine.Buffer);
        Assert.Equal(reference.MachineName, new Packet(reference.Bytes).MachineName);
    }

    [Fact]
    public void BigPackageClassificationMatches()
    {
        foreach (Pt.PackageType type in Enum.GetValues<Pt.PackageType>())
        {
            if (type is Pt.PackageType.MatrixSwapFlag or Pt.PackageType.MatrixTwoRowFlag)
            {
                continue;
            }

            Assert.Equal(new Pt.DATA { Type = type }.IsBigPackage, Packet.IsBigType((PackageType)(int)type));
        }
    }

    [Fact]
    public void ClipboardTextFromPowerToysDecodes()
    {
        // As Clipboard.CheckClipboardEx + FormHelper build it, including GetBuffer() slack.
        string text = "Hello from Windows é中 😀\r\nline 2";
        string st = "TXT" + text + ClipboardCodec.TextTypeSeparator + "HTM<b>x</b>" + ClipboardCodec.TextTypeSeparator;
        byte[] texts = Pt.Common.GetBytesU(st);
        using var ms = new MemoryStream();
        using (var s = new DeflateStream(ms, CompressionMode.Compress, true))
        {
            s.Write(texts, 0, texts.Length);
        }

        byte[] sent = ms.GetBuffer();

        // Every 48-byte chunk is received whole, so the tail is zero padded.
        int padded = (sent.Length + 47) / 48 * 48;
        byte[] received = new byte[padded];
        sent.CopyTo(received, 0);

        Assert.Equal(text, ClipboardCodec.Decode(received));
    }

    [Fact]
    public void ClipboardTextToPowerToysDecodes()
    {
        string text = new('x', 5000);
        byte[] received = ClipboardCodec.ToPackets(ClipboardCodec.Encode(text))
            .Where(p => p.Type == PackageType.ClipboardText)
            .SelectMany(p => p.Buffer[ClipboardCodec.ChunkOffset..])
            .ToArray();

        Assert.Equal(text, PowerToysDecode(received));
    }

    // Clipboard.SetClipboardData: decompress, decode UTF-16 and pick the "TXT" part.
    internal static string PowerToysDecode(byte[] data)
    {
        string st = string.Empty;
        using (var ms = new MemoryStream(data))
        {
            using var s = new DeflateStream(ms, CompressionMode.Decompress, true);
            const int BufferSize = 1024000;
            int rv;
            do
            {
                byte[] buffer = new byte[BufferSize];
                rv = Pt.ReferenceFraming.ReadEx(s, buffer, 0, BufferSize);
                if (rv > 0)
                {
                    st += Pt.Common.GetStringU(buffer);
                }
                else
                {
                    break;
                }
            }
            while (true);
        }

        foreach (string txt in st.Split([ClipboardCodec.TextTypeSeparator], StringSplitOptions.RemoveEmptyEntries))
        {
            if (string.IsNullOrEmpty(txt.Trim('\0')))
            {
                continue;
            }

            if (txt.StartsWith("TXT", StringComparison.CurrentCultureIgnoreCase))
            {
                return txt[3..];
            }
        }

        return null;
    }
}
