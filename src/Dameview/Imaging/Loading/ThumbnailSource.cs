namespace Dameview.Imaging.Loading;

internal sealed class ThumbnailSource(IImageFormat format) : IImageSource
{
    private const int MaximumDimension = 512;

    public string WorkerName => "Dameview thumbnails";
    public int WorkerCount => 4;

    public IImageFormatDecoder CreateDecoder() => format.CreateDecoder();

    public LoadedImage? Load(IImageFormatDecoder decoder, string path, ImageLoadContext context) =>
        decoder.DecodeThumbnail(path, MaximumDimension, context.CancellationToken);
}
