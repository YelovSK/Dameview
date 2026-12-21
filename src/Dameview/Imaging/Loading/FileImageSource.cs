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

    public IImageFormatDecoder CreateDecoder() => format.CreateDecoder();

    public LoadedImage? Load(IImageFormatDecoder decoder, string path, ImageLoadContext context) =>
        decoder.Load(path, context);
}
