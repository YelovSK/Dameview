namespace Dameview.Imaging.Loading;

internal sealed class ThumbnailSource(IImageFormat format) : IImageSource
{
    private const int MaximumDimension = 512;

    public string WorkerName => "Dameview thumbnails";
    public int WorkerCount => 4;

    public object? CreateWorkerState() => format.CreateDecoder();

    public LoadedImage? Load(object? workerState, string path, ImageLoadContext context) =>
        ((IImageFormatDecoder)workerState!).DecodeThumbnail(path, MaximumDimension, context.CancellationToken);
}
