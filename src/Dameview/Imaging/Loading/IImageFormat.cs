
namespace Dameview.Imaging.Loading;

/// <summary>A kind of image file and how to load it.</summary>
internal interface IImageFormat
{
    public bool CanOpen(string path);

    /// <summary>The extensions to look for when scanning folders and registering with Windows.</summary>
    public IEnumerable<string> GetExtensions();

    /// <summary>Creates a decoder for one worker thread. The caller owns it.</summary>
    public IImageFormatDecoder CreateDecoder();
}

internal interface IImageFormatDecoder : IDisposable
{
    /// <returns>
    /// The full image, or <see langword="null"/> when <see cref="ImageLoadContext.ShouldLoad"/>
    /// said to skip it.
    /// </returns>
    public LoadedImage? Load(string path, ImageLoadContext context);

    /// <summary>Returns upright, premultiplied BGRA pixels fitting within a square of the requested size.</summary>
    public DecodedImageUpload DecodeThumbnail(string path, int maximumDimension, CancellationToken cancellationToken);

    public IImageExport OpenExport(string path, CancellationToken cancellationToken);
}
