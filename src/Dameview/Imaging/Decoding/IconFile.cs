using System.Buffers.Binary;

namespace Dameview.Imaging.Decoding;

/// <summary>Reads the list of images inside an ICO file.</summary>
internal static class IconFile
{
    private const int HeaderSize = 6;
    private const int EntrySize = 16;

    private static ReadOnlySpan<byte> IconSignature => [0, 0, 1, 0];
    private static ReadOnlySpan<byte> PngSignature => [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>
    /// Returns the largest image, the one with the most colours if several are as large, as a file
    /// of its own. A file that isn't really an icon is returned whole.
    /// </summary>
    internal static byte[] ExtractBestImage(byte[] file)
    {
        // Favicons are often another format under an .ico name.
        if (file.Length < HeaderSize || !file.AsSpan().StartsWith(IconSignature))
        {
            return file;
        }

        int count = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(4));
        ReadOnlySpan<byte> bestEntry = default;
        ReadOnlySpan<byte> bestImage = default;
        (long Area, int BitsPerPixel) best = default;
        for (int index = 0; index < count; index++)
        {
            int entryStart = HeaderSize + (index * EntrySize);
            if (entryStart + EntrySize > file.Length)
            {
                break;
            }

            ReadOnlySpan<byte> entry = file.AsSpan(entryStart, EntrySize);
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(entry[8..]);
            uint offset = BinaryPrimitives.ReadUInt32LittleEndian(entry[12..]);
            if ((ulong)offset + length > (ulong)file.Length)
            {
                continue;
            }

            ReadOnlySpan<byte> image = file.AsSpan((int)offset, (int)length);
            (long Area, int BitsPerPixel) quality = (GetArea(entry, image), BinaryPrimitives.ReadUInt16LittleEndian(entry[6..]));
            if (quality.CompareTo(best) > 0)
            {
                best = quality;
                bestEntry = entry;
                bestImage = image;
            }
        }

        if (bestImage.IsEmpty)
        {
            throw new InvalidDataException("The icon contains no images.");
        }

        // WIC's icon decoder rejects PNGs that aren't 32-bit RGBA, which its PNG decoder reads fine.
        return bestImage.StartsWith(PngSignature) ? bestImage.ToArray() : WrapBitmap(bestEntry, bestImage);
    }

    private static long GetArea(ReadOnlySpan<byte> entry, ReadOnlySpan<byte> image)
    {
        // The entry can't express sizes above 256, but a PNG can be larger.
        if (image.Length >= 24 && image.StartsWith(PngSignature))
        {
            return (long)BinaryPrimitives.ReadUInt32BigEndian(image[16..]) * BinaryPrimitives.ReadUInt32BigEndian(image[20..]);
        }

        return GetDimension(entry[0]) * GetDimension(entry[1]);
    }

    private static int GetDimension(byte stored) => stored == 0 ? 256 : stored;

    // An icon's bitmap has no file header and is followed by a transparency mask, so only an icon decoder can read it.
    private static byte[] WrapBitmap(ReadOnlySpan<byte> entry, ReadOnlySpan<byte> image)
    {
        const int imageStart = HeaderSize + EntrySize;
        byte[] icon = new byte[imageStart + image.Length];
        IconSignature.CopyTo(icon);
        BinaryPrimitives.WriteUInt16LittleEndian(icon.AsSpan(4), 1);
        entry.CopyTo(icon.AsSpan(HeaderSize));
        BinaryPrimitives.WriteUInt32LittleEndian(icon.AsSpan(HeaderSize + 12), imageStart);
        image.CopyTo(icon.AsSpan(imageStart));
        return icon;
    }
}
