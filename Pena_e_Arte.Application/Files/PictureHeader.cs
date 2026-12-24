using System.Buffers.Binary;

namespace Pena_e_Arte.Application.Files;

/// <summary>What a picture's own first bytes say: its kind and its size in pixels.</summary>
public sealed record PictureHeader(string MediaType, int Width, int Height)
{
    /// <summary>Enough of a file to find its size in. A JPEG names it after its tables, and after any notes in the file.</summary>
    public const int BytesNeeded = 64 * 1024;

    private static ReadOnlySpan<byte> PngStart => [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Null for anything that isn't a PNG, JPEG or WebP picture, whatever its name or stated type says.</summary>
    public static PictureHeader? Read(ReadOnlySpan<byte> file)
    {
        PictureHeader? header = ReadPng(file) ?? ReadWebP(file) ?? ReadJpeg(file);
        return header is { Width: > 0, Height: > 0 } ? header : null;
    }

    private static PictureHeader? ReadPng(ReadOnlySpan<byte> file)
    {
        if (file.Length < 24 || !file.StartsWith(PngStart) || !file[12..16].SequenceEqual("IHDR"u8)) return null;
        uint width = BinaryPrimitives.ReadUInt32BigEndian(file[16..]);
        uint height = BinaryPrimitives.ReadUInt32BigEndian(file[20..]);
        return width > int.MaxValue || height > int.MaxValue ? null : new PictureHeader("image/png", (int)width, (int)height);
    }

    private static PictureHeader? ReadWebP(ReadOnlySpan<byte> file)
    {
        if (file.Length < 30 || !file.StartsWith("RIFF"u8) || !file[8..12].SequenceEqual("WEBP"u8)) return null;
        ReadOnlySpan<byte> kind = file[12..16];
        if (kind.SequenceEqual("VP8 "u8))
        {
            if (file[23] != 0x9D || file[24] != 0x01 || file[25] != 0x2A) return null;
            return WebP(BinaryPrimitives.ReadUInt16LittleEndian(file[26..]) & 0x3FFF, BinaryPrimitives.ReadUInt16LittleEndian(file[28..]) & 0x3FFF);
        }
        if (kind.SequenceEqual("VP8L"u8))
        {
            if (file[20] != 0x2F) return null;
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(file[21..]);
            return WebP((int)(size & 0x3FFF) + 1, (int)((size >> 14) & 0x3FFF) + 1);
        }
        return kind.SequenceEqual("VP8X"u8) ? WebP(ThreeBytes(file[24..]) + 1, ThreeBytes(file[27..]) + 1) : null;

        static PictureHeader WebP(int width, int height) => new("image/webp", width, height);
        static int ThreeBytes(ReadOnlySpan<byte> at) => at[0] | (at[1] << 8) | (at[2] << 16);
    }

    private static PictureHeader? ReadJpeg(ReadOnlySpan<byte> file)
    {
        if (file.Length < 4 || file[0] != 0xFF || file[1] != 0xD8) return null;
        int at = 2;
        while (at + 9 <= file.Length)
        {
            if (file[at] != 0xFF) return null;
            byte marker = file[at + 1];
            if (marker == 0xFF) { at++; continue; } // a filler byte
            // C0 to CF start a frame, which has the size; C4, C8 and CC among them mean something else.
            if (marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC))
                return new PictureHeader("image/jpeg",
                    BinaryPrimitives.ReadUInt16BigEndian(file[(at + 7)..]), BinaryPrimitives.ReadUInt16BigEndian(file[(at + 5)..]));
            if (marker is 0xDA or 0xD9) return null; // the picture began, or ended, without one
            int length = BinaryPrimitives.ReadUInt16BigEndian(file[(at + 2)..]);
            if (length < 2) return null;
            at += 2 + length;
        }
        return null;
    }
}
