using Dameview.Diagnostics;
using Dameview.Imaging.Decoding;
using Dameview.Win32;
using Vortice.WIC;

namespace Dameview.Imaging;

/// <summary>What the info panel shows about an image file, each value formatted as Explorer shows it.</summary>
internal sealed record ImageDetails(
    string Folder,
    string? Type = null,
    string? BitDepth = null,
    string? Modified = null,
    string? Created = null,
    string? Taken = null,
    string? CameraMaker = null,
    string? CameraModel = null,
    string? Lens = null,
    string? FNumber = null,
    string? ExposureTime = null,
    string? Iso = null,
    string? FocalLength = null,
    string? Comment = null,
    string? ColorProfile = null);

/// <summary>Reads <see cref="ImageDetails"/> off the window thread.</summary>
internal sealed class ImageDetailsReader : IDisposable
{
    // Started on the first read, which only happens once the info panel is opened.
    private ComWorkerQueue<IWICImagingFactory2>? _worker;

    /// <remarks>A file whose properties cannot be read still gets its folder.</remarks>
    internal async Task<ImageDetails> ReadAsync(string path, CancellationToken cancellationToken)
    {
        _worker ??= new ComWorkerQueue<IWICImagingFactory2>("Dameview image details", 1, static () => new IWICImagingFactory2());
        string folder = Path.GetDirectoryName(path) ?? string.Empty;
        try
        {
            return await _worker.Enqueue(
                (factory, _) => ShellProperties.Read(path, properties =>
                {
                    var wic = WicDetails.Read(factory, path);
                    return new ImageDetails(
                        folder,
                        Type: properties.Get("System.ItemTypeText"),
                        BitDepth: properties.Get("System.Image.BitDepth"),
                        Modified: properties.Get("System.DateModified"),
                        Created: properties.Get("System.DateCreated"),
                        Taken: properties.Get("System.Photo.DateTaken"),
                        CameraMaker: properties.Get("System.Photo.CameraManufacturer"),
                        CameraModel: properties.Get("System.Photo.CameraModel"),
                        Lens: properties.Get("System.Photo.LensModel"),
                        FNumber: properties.Get("System.Photo.FNumber"),
                        ExposureTime: properties.Get("System.Photo.ExposureTime"),
                        Iso: properties.Get("System.Photo.ISOSpeed"),
                        FocalLength: properties.Get("System.Photo.FocalLength"),
                        Comment: JoinComments(properties.Get("System.Comment"), wic.Comments),
                        ColorProfile: wic.ColorProfile);
                }),
                cancellationToken: cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            Log.Error("Info", $"Could not read the properties of '{Path.GetFileName(path)}'.", exception);
            return new ImageDetails(folder);
        }
    }

    // The shell's comment is the one Explorer edits, kept in EXIF or XMP. Editors and image generators
    // write theirs into the format's own comment blocks, which only WIC reads.
    private static string? JoinComments(string? shellComment, List<string> wicComments)
    {
        string[] comments = [.. wicComments
            .Prepend(shellComment)
            .Select(comment => comment?.Trim())
            .OfType<string>()
            .Where(comment => comment.Length > 0)
            .Distinct()];
        return comments.Length == 0 ? null : string.Join("\n\n", comments);
    }

    public void Dispose() => _worker?.Dispose();
}
