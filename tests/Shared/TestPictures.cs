using System.Buffers.Binary;

namespace Pena_e_Arte.Tests.Shared;

/// <summary>The start of real picture files, written by hand: enough for whatever only looks at a picture's kind and size.</summary>
public static class TestPictures
{
    public static byte[] Png(int width, int height)
    {
        byte[] file = [0x89, .. "PNG\r\n"u8, 0x1A, 0x0A, 0, 0, 0, 13, .. "IHDR"u8, 0, 0, 0, 0, 0, 0, 0, 0, 8, 6, 0, 0, 0];
        BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(16), width);
        BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(20), height);
        return file;
    }

    /// <param name="note">Bytes of a comment that stands before the size, as a camera's details do.</param>
    public static byte[] Jpeg(int width, int height, int note = 0)
    {
        byte[] comment = new byte[note == 0 ? 0 : note + 4];
        if (note > 0)
        {
            (comment[0], comment[1]) = (0xFF, 0xFE);
            BinaryPrimitives.WriteUInt16BigEndian(comment.AsSpan(2), (ushort)(note + 2));
        }
        byte[] frame = [0xFF, 0xC0, 0, 11, 8, 0, 0, 0, 0, 1, 1, 0x11, 0];
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(5), (ushort)height);
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(7), (ushort)width);
        // A table (C4) looks like a frame's marker and isn't one.
        return [0xFF, 0xD8, .. comment, 0xFF, 0xC4, 0, 4, 9, 9, .. frame, 0xFF, 0xDA, 0, 2];
    }

    /// <param name="kind">"VP8 ", "VP8L" or "VP8X".</param>
    public static byte[] WebP(int width, int height, string kind = "VP8 ")
    {
        byte[] file = [.. "RIFF"u8, 0, 0, 0, 0, .. "WEBP"u8, .. System.Text.Encoding.ASCII.GetBytes(kind), .. new byte[14]];
        Span<byte> data = file.AsSpan(20);
        switch (kind)
        {
            case "VP8 ":
                (data[3], data[4], data[5]) = (0x9D, 0x01, 0x2A);
                BinaryPrimitives.WriteUInt16LittleEndian(data[6..], (ushort)width);
                BinaryPrimitives.WriteUInt16LittleEndian(data[8..], (ushort)height);
                break;
            case "VP8L":
                data[0] = 0x2F;
                BinaryPrimitives.WriteUInt32LittleEndian(data[1..], (uint)(width - 1) | ((uint)(height - 1) << 14));
                break;
            default:
                BinaryPrimitives.WriteUInt32LittleEndian(data[4..], (uint)(width - 1));
                BinaryPrimitives.WriteUInt16LittleEndian(data[7..], (ushort)(height - 1));
                break;
        }
        return file;
    }
}
