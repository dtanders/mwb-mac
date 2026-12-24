using System.Security.Cryptography;

namespace MwbMac.Protocol;

/// <summary>
/// Message framing on top of <see cref="AuthenticatedStream"/>: each package carries a
/// 16-bit "magic" derived from the security key and an 8-bit checksum in its header.
/// Mirrors SocketStuff.WriteMessageFrame / ReadMessageFrame in PowerToys.
/// </summary>
internal static class Framing
{
    /// <summary>Encryption.Get24BitHash from PowerToys.</summary>
    public static uint MagicNumber(string key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return 0;
        }

        byte[] bytes = new byte[Packet.Size];
        for (int i = 0; i < Packet.Size && i < key.Length; i++)
        {
            bytes[i] = (byte)key[i];
        }

        byte[] hash = SHA512.HashData(bytes);
        for (int i = 0; i < 50000; i++)
        {
            hash = SHA512.HashData(hash);
        }

        return (uint)((hash[0] << 23) + (hash[1] << 16) + (hash[^1] << 8) + hash[2]);
    }

    public static void Write(Stream stream, Packet packet, uint magic)
    {
        byte[] bytes = new byte[packet.Length];
        packet.Buffer.AsSpan(0, bytes.Length).CopyTo(bytes);
        bytes[3] = (byte)((magic >> 24) & 0xFF);
        bytes[2] = (byte)((magic >> 16) & 0xFF);
        bytes[1] = 0;
        for (int i = 2; i < Packet.Size; i++)
        {
            bytes[1] = (byte)(bytes[1] + bytes[i]);
        }

        stream.Write(bytes, 0, bytes.Length);
    }

    public static Packet Read(Stream stream, uint magic)
    {
        byte[] buffer = new byte[Packet.SizeEx];
        stream.ReadExactly(buffer, 0, Packet.Size);

        if (buffer[3] != (byte)((magic >> 24) & 0xFF) || buffer[2] != (byte)((magic >> 16) & 0xFF))
        {
            throw new InvalidDataException("Magic number invalid. Do both machines use the same security key?");
        }

        byte checksum = 0;
        for (int i = 2; i < Packet.Size; i++)
        {
            checksum = (byte)(checksum + buffer[i]);
        }

        if (buffer[1] != checksum)
        {
            throw new InvalidDataException("Checksum invalid.");
        }

        buffer[3] = buffer[2] = buffer[1] = 0;
        var packet = new Packet(buffer);
        if (packet.Type is 0 or PackageType.Invalid or PackageType.Error)
        {
            throw new InvalidDataException($"Invalid package type {(int)packet.Type}.");
        }

        if (packet.IsBig)
        {
            stream.ReadExactly(packet.Buffer, Packet.Size, Packet.Size);
        }

        return packet;
    }
}
