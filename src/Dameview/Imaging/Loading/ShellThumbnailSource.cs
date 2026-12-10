using Dameview.Imaging.Decoding;

namespace Dameview.Imaging.Loading;

/// <summary>Thumbnails from the Windows shell or Dameview's SVG renderer.</summary>
internal sealed class ShellThumbnailSource : IImageSource
{
    public string WorkerName => "Dameview thumbnails";
    public int WorkerCount => 4;

    public object? CreateWorkerState() => new ImageDecoder();

    public ImageRepresentation? Load(object? workerState, string path, ImageLoadContext context)
    {
        DecodedImageUpload thumbnail = ((ImageDecoder)workerState!).DecodeThumbnail(path, context.CancellationToken)
            ?? throw new InvalidDataException("Windows has no thumbnail for this file.");
        return new UploadImageRepresentation(thumbnail);
    }
}
