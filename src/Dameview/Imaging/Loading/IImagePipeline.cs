namespace Dameview.Imaging.Loading;

internal enum ImageVariant
{
    Full,
    Thumbnail,
}

/// <summary>Higher priorities are loaded first.</summary>
internal enum ImagePriority
{
    /// <summary>
    /// Wanted only in case it is shown soon. It is skipped when it would not fit in the cache
    /// next to what is there, and never evicts anything.
    /// </summary>
    Preload,
    Gallery,
    Display,
}

internal readonly record struct ImageKey(string Path, ImageVariant Variant)
{
    public bool Equals(ImageKey other) =>
        Variant == other.Variant && string.Equals(Path, other.Path, StringComparison.OrdinalIgnoreCase);

    public override int GetHashCode() =>
        HashCode.Combine(Variant, StringComparer.OrdinalIgnoreCase.GetHashCode(Path));
}

/// <summary>
/// The one way to get an image. It loads each image once however many ask for it, in order of
/// the most urgent request, stops loading what nobody wants anymore, and caches the result.
/// </summary>
/// <remarks>Window thread only.</remarks>
internal interface IImagePipeline
{
    /// <summary>
    /// Asks for an image, and calls <paramref name="completed"/> once the request has its result.
    /// A cached image completes the request before this returns. Disposing the request means
    /// the image is no longer wanted, and it is not completed after that.
    /// </summary>
    /// <remarks>A preload may never complete, when there is no room to keep it.</remarks>
    public ImageRequest Request(ImageKey key, ImagePriority priority, Action<ImageRequest>? completed = null);
}

internal static class ImagePipelineExtensions
{
    internal static ImageRequest RequestThumbnail(
        this IImagePipeline pipeline,
        string path,
        ImagePriority priority,
        Action<ImageRequest>? completed = null) =>
        pipeline.Request(new ImageKey(path, ImageVariant.Thumbnail), priority, completed);
}
