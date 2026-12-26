using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace HubWarden.Modules.Disk.Tidy;

/// <summary>
/// Reads the date a JPEG photo was taken (EXIF). The file is not trusted: only its first bytes are read,
/// every offset is checked, the picture itself is never decoded, and the GPS position is ignored.
/// </summary>
public static class PhotoDate
{
    private const int MaxBytes = 128 * 1024;
    private const ushort ExifFolderTag = 0x8769;
    private const ushort DateTakenTag = 0x9003;

    public static DateTime? Read(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096);
            var buffer = new byte[(int)Math.Min(MaxBytes, file.Length)];
            var read = file.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            return Parse(buffer.AsSpan(0, read));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static DateTime? Parse(ReadOnlySpan<byte> jpeg)
    {
        if (jpeg.Length < 4 || jpeg[0] != 0xFF || jpeg[1] != 0xD8)
        {
            return null;
        }

        var at = 2;
        while (at + 4 <= jpeg.Length && jpeg[at] == 0xFF && jpeg[at + 1] != 0xDA)
        {
            var length = BinaryPrimitives.ReadUInt16BigEndian(jpeg[(at + 2)..]);
            if (length < 2 || at + 2 + length > jpeg.Length)
            {
                return null;
            }

            var segment = jpeg.Slice(at + 4, length - 2);
            if (jpeg[at + 1] == 0xE1 && segment.StartsWith("Exif\0\0"u8))
            {
                return ReadTiff(segment[6..]);
            }

            at += 2 + length;
        }

        return null;
    }

    private static DateTime? ReadTiff(ReadOnlySpan<byte> tiff)
    {
        if (tiff.Length < 8 || !(tiff.StartsWith("II"u8) || tiff.StartsWith("MM"u8)))
        {
            return null;
        }

        var little = tiff[0] == (byte)'I';
        if (FindValue(tiff, U32(tiff[4..], little), ExifFolderTag, little) is not { } exif
            || FindValue(tiff, exif, DateTakenTag, little) is not { } text
            || text > tiff.Length - 19)
        {
            return null;
        }

        return DateTime.TryParseExact(
            Encoding.ASCII.GetString(tiff.Slice((int)text, 19)), "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : null;
    }

    /// <summary>The 4-byte value of a tag in the table at <paramref name="table"/>, or null.</summary>
    private static uint? FindValue(ReadOnlySpan<byte> tiff, uint table, ushort tag, bool little)
    {
        if (table > tiff.Length - 2)
        {
            return null;
        }

        var entries = tiff[((int)table + 2)..];
        var count = Math.Min(U16(tiff[(int)table..], little), entries.Length / 12);
        for (var i = 0; i < count; i++)
        {
            var entry = entries.Slice(i * 12, 12);
            if (U16(entry, little) == tag)
            {
                return U32(entry[8..], little);
            }
        }

        return null;
    }

    private static ushort U16(ReadOnlySpan<byte> b, bool little) => little ? BinaryPrimitives.ReadUInt16LittleEndian(b) : BinaryPrimitives.ReadUInt16BigEndian(b);

    private static uint U32(ReadOnlySpan<byte> b, bool little) => little ? BinaryPrimitives.ReadUInt32LittleEndian(b) : BinaryPrimitives.ReadUInt32BigEndian(b);
}
