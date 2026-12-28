namespace Dameview.Imaging.Loading;

/// <summary>Full images, decoded from their files.</summary>
/// <param name="isOnlineOnly">Whether reading a file would download it. Called on the workers.</param>
internal sealed class FileImageSource(IImageFormat format, Func<string, bool> isOnlineOnly) : IImageSource
{
    // Set on the window thread and read by the workers.
    private volatile bool _preloadOnlineOnlyFiles;

    /// <summary>Whether preloads may read files that are only in the cloud, which downloads them.</summary>
    internal bool PreloadOnlineOnlyFiles
    {
        get => _preloadOnlineOnlyFiles;
        set => _preloadOnlineOnlyFiles = value;
    }

    public string WorkerName => "Dameview image loader";

    // So that two images shown side by side load side by side.
    public int WorkerCount => 2;

    // Decoding is CPU work, so several preloads decode at once. Their file reads are limited
    // separately.
    public int PreloadWorkerCount => 6;

    public IImageFormatDecoder CreateDecoder() => format.CreateDecoder();

    public LoadedImage? Load(IImageFormatDecoder decoder, string path, ImageLoadContext context) =>
        context.IsPreload && !PreloadOnlineOnlyFiles && isOnlineOnly(path)
            ? null
            : decoder.Load(path, context);
}
