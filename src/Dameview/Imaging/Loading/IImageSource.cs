namespace Dameview.Imaging.Loading;

/// <summary>
/// Knows how to load one <see cref="ImageVariant"/>. The pipeline decides when, and runs it on
/// the source's own workers, so a slow source never holds up a fast one.
/// </summary>
internal interface IImageSource
{
    public string WorkerName { get; }

    /// <summary>Workers for wanted images.</summary>
    public int WorkerCount { get; }

    /// <summary>Workers for preloads, started lazily on the first preload.</summary>
    public int PreloadWorkerCount => 2;

    /// <summary>Called once on each worker, which disposes the decoder when it ends.</summary>
    public IImageFormatDecoder CreateDecoder();

    /// <summary>Runs on one of the source's workers.</summary>
    /// <returns>
    /// The image, or <see langword="null"/> for a skipped preload.
    /// </returns>
    public LoadedImage? Load(IImageFormatDecoder decoder, string path, ImageLoadContext context);
}

internal abstract class ImageLoadContext
{
    internal abstract CancellationToken CancellationToken { get; }

    internal abstract long CacheCapacityBytes { get; }

    /// <summary>Whether nobody is waiting to see the image yet. Can change while it loads.</summary>
    internal abstract bool IsPreload { get; }

    /// <summary>
    /// Sources that learn an image's size before decoding it ask this, so a preload that
    /// would not be kept is dropped before its pixels are decoded.
    /// </summary>
    /// <param name="cachedBytes">
    /// What the image will take in the cache, or <see langword="null"/> when it is not a static
    /// image and won't be cached at all.
    /// </param>
    internal abstract bool ShouldLoad(long? cachedBytes);

    /// <summary>
    /// Called before the source reads the image's file, which may wait for other reads to
    /// finish first. Throws if the load is cancelled while waiting.
    /// </summary>
    internal virtual void BeginFileRead()
    {
    }

    /// <summary>
    /// Called once the file is read, so other loads can read theirs while this one decodes.
    /// Loads that never call it end their read when they finish.
    /// </summary>
    internal virtual void EndFileRead()
    {
    }
}
