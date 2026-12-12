namespace Dameview.Imaging.Loading;

/// <summary>Full images, decoded from their files.</summary>
internal sealed class FileImageSource(IImageFormat format) : IImageSource
{
    public string WorkerName => "Dameview image loader";

    // So that two images shown side by side load side by side.
    public int WorkerCount => 2;

    // Decoding is CPU work, so several preloads decode at once. Their file reads are limited
    // separately.
    public int PreloadWorkerCount => 6;

    public object? CreateWorkerState() => format.CreateDecoder();

    public ImageRepresentation? Load(object? workerState, string path, ImageLoadContext context) =>
        ((IImageFormatDecoder)workerState!).Load(path, context);
}
