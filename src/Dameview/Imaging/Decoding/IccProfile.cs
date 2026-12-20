using System.Buffers.Binary;
using System.Text;

namespace Dameview.Imaging.Decoding;

/// <summary>Finds tags in an ICC colour profile.</summary>
internal static class IccProfile
{
    internal const int HeaderSize = 128;
    // Every tag starts with its type's name and four reserved bytes.
    internal const int TagDataStart = 8;
    // The tag list follows the header: a count, then a signature, offset and size for each tag.
    private const int TagEntriesOffset = HeaderSize + 4;
    private const int TagEntrySize = 12;

    internal static bool TryFindTag(ReadOnlySpan<byte> profile, ReadOnlySpan<byte> signature, out ReadOnlySpan<byte> data)
    {
        data = default;
        if (profile.Length < TagEntriesOffset)
        {
            return false;
        }

        uint count = BinaryPrimitives.ReadUInt32BigEndian(profile[HeaderSize..]);
        for (uint index = 0; index < count; index++)
        {
            long entry = TagEntriesOffset + (index * (long)TagEntrySize);
            if (entry + TagEntrySize > profile.Length)
            {
                return false;
            }

            ReadOnlySpan<byte> tag = profile.Slice((int)entry, TagEntrySize);
            if (!tag[..4].SequenceEqual(signature))
            {
                continue;
            }

            uint offset = BinaryPrimitives.ReadUInt32BigEndian(tag[4..]);
            uint size = BinaryPrimitives.ReadUInt32BigEndian(tag[8..]);
            if ((ulong)offset + size > (ulong)profile.Length)
            {
                return false;
            }

            data = profile.Slice((int)offset, (int)size);
            return true;
        }

        return false;
    }

    /// <summary>The profile's name, such as "sRGB IEC61966-2.1" or "Display P3".</summary>
    internal static string? ReadDescription(ReadOnlySpan<byte> profile)
    {
        if (!TryFindTag(profile, "desc"u8, out ReadOnlySpan<byte> tag) || tag.Length < TagDataStart + 4)
        {
            return null;
        }

        ReadOnlySpan<byte> body = tag[TagDataStart..];
        string? text = tag[..4] switch
        {
            // Version 2: a length, then ASCII ending in a null.
            var type when type.SequenceEqual("desc"u8) => ReadAscii(body),
            // Version 4: the name in several languages, of which the first will do.
            var type when type.SequenceEqual("mluc"u8) => ReadFirstLocalized(tag),
            _ => null,
        };
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    private static string? ReadAscii(ReadOnlySpan<byte> body)
    {
        uint length = BinaryPrimitives.ReadUInt32BigEndian(body);
        if (length > (uint)(body.Length - 4))
        {
            return null;
        }

        ReadOnlySpan<byte> text = body.Slice(4, (int)length);
        int end = text.IndexOf((byte)0);
        return Encoding.ASCII.GetString(end < 0 ? text : text[..end]);
    }

    // A record count and size, then a language, country, length and offset per record, the offset counted from the tag's start.
    private static string? ReadFirstLocalized(ReadOnlySpan<byte> tag)
    {
        const int FirstRecord = TagDataStart + 8;
        if (tag.Length < FirstRecord + 12 || BinaryPrimitives.ReadUInt32BigEndian(tag[TagDataStart..]) == 0)
        {
            return null;
        }

        uint length = BinaryPrimitives.ReadUInt32BigEndian(tag[(FirstRecord + 4)..]);
        uint offset = BinaryPrimitives.ReadUInt32BigEndian(tag[(FirstRecord + 8)..]);
        return (ulong)offset + length > (ulong)tag.Length
            ? null
            : Encoding.BigEndianUnicode.GetString(tag.Slice((int)offset, (int)length)).TrimEnd('\0');
    }
}
