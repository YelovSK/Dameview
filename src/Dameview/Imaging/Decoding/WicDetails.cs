using SharpGen.Runtime;
using SharpGen.Runtime.Win32;
using Vortice.WIC;

namespace Dameview.Imaging.Decoding;

/// <summary>What WIC reads from an image file for the info panel.</summary>
/// <param name="Comments">The text comments that editors and image generators leave, in file order and untrimmed.</param>
/// <param name="ColorProfile">The embedded colour profile's name, or else the colour space EXIF names.</param>
internal sealed record WicDetails(List<string> Comments, string? ColorProfile)
{
    private const uint SrgbExifColorSpace = 1;
    private const uint AdobeRgbExifColorSpace = 2;

    // PNG text chunks also hold the software name, raw EXIF and so on. The format names its comment "Comment".
    private const string PngCommentKeyword = "Comment";

    /// <returns>Nothing when WIC cannot read the file, such as an SVG.</returns>
    internal static WicDetails Read(IWICImagingFactory2 factory, string path)
    {
        try
        {
            using IWICBitmapDecoder decoder = factory.CreateDecoderFromFileName(
                path, null, FileAccess.Read, DecodeOptions.CacheOnDemand);
            var comments = new List<string>();
            // GIF keeps its comments on the container, JPEG and PNG on the frame.
            AddComments(() => decoder.MetadataQueryReader, comments);
            using IWICBitmapFrameDecode frame = decoder.GetFrame(0);
            AddComments(() => frame.MetadataQueryReader, comments);
            return new WicDetails(comments, ReadColorProfile(factory, frame));
        }
        catch (SharpGenException)
        {
            return new WicDetails([], null);
        }
    }

    private static string? ReadColorProfile(IWICImagingFactory factory, IWICBitmapFrameDecode frame)
    {
        if (frame.TryGetColorContexts(factory, out IWICColorContext[]? contexts).Failure || contexts is null)
        {
            return null;
        }

        try
        {
            string? exifName = null;
            foreach (IWICColorContext context in contexts)
            {
                if (context.Type == ColorContextType.Profile
                    && IccProfile.ReadDescription(WicColorConversion.GetProfileBytes(context)) is { } name)
                {
                    return name;
                }

                if (context.Type == ColorContextType.ExifColorSpace)
                {
                    exifName = context.ExifColorSpace switch
                    {
                        SrgbExifColorSpace => "sRGB",
                        AdobeRgbExifColorSpace => "Adobe RGB",
                        _ => null,
                    };
                }
            }

            return exifName;
        }
        finally
        {
            foreach (IWICColorContext context in contexts)
            {
                context.Dispose();
            }
        }
    }

    private static void AddComments(Func<IWICMetadataQueryReader> getReader, List<string> comments)
    {
        IWICMetadataQueryReader reader;
        try
        {
            reader = getReader();
        }
        catch (SharpGenException)
        {
            return;
        }

        using (reader)
        {
            foreach (string name in GetNames(reader))
            {
                Func<IWICMetadataQueryReader, string?>? read = GetBlockKind(name) switch
                {
                    "com" or "commentext" => static block => GetString(block, "/TextEntry"),
                    "tEXt" => static block => GetString(block, "/{str=" + PngCommentKeyword + "}"),
                    "iTXt" => static block => GetString(block, "/Keyword") == PngCommentKeyword ? GetString(block, "/TextEntry") : null,
                    _ => null,
                };
                if (read is null)
                {
                    continue;
                }

                using IWICMetadataQueryReader? block = GetBlock(reader, name);
                if (block is not null && read(block) is { } comment)
                {
                    comments.Add(comment);
                }
            }
        }
    }

    // "/[1]tEXt" is the second tEXt block.
    private static string GetBlockKind(string name) => name[(name.IndexOf(']', StringComparison.Ordinal) + 1)..].TrimStart('/');

    private static IWICMetadataQueryReader? GetBlock(IWICMetadataQueryReader reader, string name)
    {
        if (GetValue(reader, name) is not ComObject value)
        {
            return null;
        }

        using (value)
        {
            return value.QueryInterfaceOrNull<IWICMetadataQueryReader>();
        }
    }

    private static string? GetString(IWICMetadataQueryReader reader, string query) => GetValue(reader, query) as string;

    private static object? GetValue(IWICMetadataQueryReader reader, string query)
    {
        try
        {
            return reader.GetMetadataByName(query).Value;
        }
        catch (SharpGenException)
        {
            return null;
        }
    }

    // The enumerator's own IEnumerable never ends, so this asks for one name at a time.
    private static List<string> GetNames(IWICMetadataQueryReader reader)
    {
        var names = new List<string>();
        using IEnumString enumerator = reader.Enumerator;
        string[] next = new string[1];
        while (enumerator.Next(next) == 1)
        {
            names.Add(next[0]);
        }

        return names;
    }
}
