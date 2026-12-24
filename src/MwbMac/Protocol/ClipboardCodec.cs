using System.IO.Compression;
using System.Text;

namespace MwbMac.Protocol;

/// <summary>
/// In-band clipboard text format (Clipboard.cs / FormHelper.cs in PowerToys): a list of
/// "TXT" / "RTF" / "HTM" prefixed strings joined by a separator GUID, as UTF-16LE, raw
/// deflate compressed, then sent 48 bytes at a time in the tail of ClipboardText packages.
/// </summary>
internal static class ClipboardCodec
{
    public const int ChunkSize = 48;
    public const int ChunkOffset = Packet.SizeEx - ChunkSize;
    public const int MaxInlineBytes = 1024 * 1024;
    public const string TextTypeSeparator = "{4CFF57F7-BEDD-43d5-AE8F-27A61E886F2F}";

    public static byte[] Encode(string text)
    {
        byte[] unicode = Encoding.Unicode.GetBytes("TXT" + text + TextTypeSeparator);
        using var ms = new MemoryStream();
        using (var deflate = new DeflateStream(ms, CompressionLevel.Optimal, leaveOpen: true))
        {
            deflate.Write(unicode);
        }

        return ms.ToArray();
    }

    /// <summary>Returns the plain text part, or null if there is none.</summary>
    public static string? Decode(byte[] compressed)
    {
        using var output = new MemoryStream();
        using (var input = new DeflateStream(new MemoryStream(compressed), CompressionMode.Decompress))
        {
            try
            {
                input.CopyTo(output);
            }
            catch (InvalidDataException)
            {
                // Zero padding after the end of the deflate stream.
            }
        }

        string all = Encoding.Unicode.GetString(output.ToArray());
        foreach (string part in all.Split(TextTypeSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.StartsWith("TXT", StringComparison.OrdinalIgnoreCase))
            {
                return part[3..];
            }
        }

        return null;
    }

    public static IEnumerable<Packet> ToPackets(byte[] data, PackageType type = PackageType.ClipboardText)
    {
        for (int index = 0; index < data.Length; index += ChunkSize)
        {
            var chunk = new Packet(type) { Des = MachineIds.All };
            int length = Math.Min(ChunkSize, data.Length - index);
            data.AsSpan(index, length).CopyTo(chunk.Buffer.AsSpan(ChunkOffset));
            yield return chunk;
        }

        yield return new Packet(PackageType.ClipboardDataEnd) { Des = MachineIds.All };
    }
}
