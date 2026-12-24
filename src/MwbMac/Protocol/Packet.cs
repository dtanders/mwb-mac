using System.Buffers.Binary;
using System.Text;

namespace MwbMac.Protocol;

/// <summary>
/// A Mouse Without Borders package. Byte-for-byte equivalent of the explicit-layout
/// DATA class in PowerToys (little endian, 32 or 64 bytes on the wire).
/// </summary>
/// <remarks>
/// Layout:
///  0  Type (byte 0 = type, byte 1 = checksum, bytes 2-3 = magic; only on the wire)
///  4  Id
///  8  Src
/// 12  Des
/// 16  DateTime (long) | Md.X | Machine1 | PostAction
/// 20  Md.Y | Machine2
/// 24  Kd.wVk | Md.WheelDelta | Machine3
/// 28  Kd.dwFlags | Md.dwFlags | Machine4
/// 32  MachineName (32 ASCII bytes, space padded; big packages only)
/// </remarks>
internal sealed class Packet
{
    public const int Size = 32;
    public const int SizeEx = 64;
    public const int MachineNameOffset = 32;
    public const int MachineNameLength = 32;

    public byte[] Buffer { get; } = new byte[SizeEx];

    public Packet()
    {
    }

    public Packet(PackageType type)
    {
        Type = type;
    }

    public Packet(ReadOnlySpan<byte> bytes)
    {
        bytes[..Math.Min(bytes.Length, SizeEx)].CopyTo(Buffer);
    }

    public PackageType Type
    {
        get => (PackageType)ReadInt(0);
        set => WriteInt(0, (int)value);
    }

    public int Id
    {
        get => ReadInt(4);
        set => WriteInt(4, value);
    }

    public uint Src
    {
        get => (uint)ReadInt(8);
        set => WriteInt(8, (int)value);
    }

    public uint Des
    {
        get => (uint)ReadInt(12);
        set => WriteInt(12, (int)value);
    }

    public long DateTime
    {
        get => BinaryPrimitives.ReadInt64LittleEndian(Buffer.AsSpan(16));
        set => BinaryPrimitives.WriteInt64LittleEndian(Buffer.AsSpan(16), value);
    }

    // MOUSEDATA
    public int MouseX
    {
        get => ReadInt(16);
        set => WriteInt(16, value);
    }

    public int MouseY
    {
        get => ReadInt(20);
        set => WriteInt(20, value);
    }

    public int WheelDelta
    {
        get => ReadInt(24);
        set => WriteInt(24, value);
    }

    public int MouseFlags
    {
        get => ReadInt(28);
        set => WriteInt(28, value);
    }

    // KEYBDDATA
    public int Vk
    {
        get => ReadInt(24);
        set => WriteInt(24, value);
    }

    public int KeyFlags
    {
        get => ReadInt(28);
        set => WriteInt(28, value);
    }

    public string MachineName
    {
        get => Encoding.ASCII.GetString(Buffer, MachineNameOffset, MachineNameLength).Trim().Trim('\0');
        set
        {
            byte[] name = Encoding.ASCII.GetBytes(value.PadRight(MachineNameLength, ' '));
            name.AsSpan(0, MachineNameLength).CopyTo(Buffer.AsSpan(MachineNameOffset));
        }
    }

    public bool IsBig => IsBigType(Type);

    public int Length => IsBig ? SizeEx : Size;

    public static bool IsBigType(PackageType type) => type switch
    {
        PackageType.Hello or PackageType.Awake or PackageType.Heartbeat or PackageType.Heartbeat_ex
            or PackageType.Handshake or PackageType.HandshakeAck or PackageType.ClipboardPush
            or PackageType.Clipboard or PackageType.ClipboardAsk or PackageType.ClipboardImage
            or PackageType.ClipboardText or PackageType.ClipboardDataEnd => true,
        _ => ((int)type & (int)PackageType.Matrix) == (int)PackageType.Matrix,
    };

    public bool IsMatrix => ((int)Type & (int)PackageType.Matrix) == (int)PackageType.Matrix
        && Type is not PackageType.Invalid and not PackageType.Error;

    public Packet Clone() => new(Buffer);

    private int ReadInt(int offset) => BinaryPrimitives.ReadInt32LittleEndian(Buffer.AsSpan(offset));

    private void WriteInt(int offset, int value) => BinaryPrimitives.WriteInt32LittleEndian(Buffer.AsSpan(offset), value);

    public override string ToString() => Type switch
    {
        PackageType.Mouse => $"Mouse id={Id} src={Src} des={Des} x={MouseX} y={MouseY} wheel={WheelDelta} msg=0x{MouseFlags:X}",
        PackageType.Keyboard => $"Keyboard id={Id} src={Src} des={Des} vk=0x{Vk:X2} flags=0x{KeyFlags:X2}",
        _ when IsBig => $"{Type} id={Id} src={Src} des={Des} name={MachineName}",
        _ => $"{Type} id={Id} src={Src} des={Des}",
    };
}
