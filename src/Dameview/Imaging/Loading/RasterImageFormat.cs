using Dameview.Diagnostics;
using Dameview.Imaging.Animation;
using Dameview.Imaging.Decoding;
using Dameview.Win32;

namespace Dameview.Imaging.Loading;

/// <summary>
/// Pixel-based formats. The header decides whether an image is shown whole, animated or in tiles.
/// </summary>
internal sealed class RasterImageFormat(
    IRasterCodec codec,
    ImageRepresentationPolicy representationPolicy) : IImageFormat
{
    public bool CanOpen(string path) => codec.CanOpen(path);

    public IEnumerable<string> GetExtensions() => codec.GetExtensions();

    public IImageFormatDecoder CreateDecoder() => new Decoder(this, codec.CreateDecoder());

    private ImageRepresentation? Load(IRasterDecoder decoder, string path, ImageLoadContext context)
    {
        CancellationToken cancellationToken = context.CancellationToken;
        cancellationToken.ThrowIfCancellationRequested();
        context.BeginFileRead();
        using IOpenedImage opened = decoder.Open(path);
        ImageInfo info = opened.Info;
        ImageRepresentationKind kind = representationPolicy.Select(
            info,
            codec.SupportsAnimation(path),
            context.CacheCapacityBytes);
        long? cachedBytes = kind == ImageRepresentationKind.Static
            ? DecodedImage.GetByteCount(info.Width, info.Height)
            : null;
        if (!context.ShouldLoad(cachedBytes))
        {
            return null;
        }

        cancellationToken.ThrowIfCancellationRequested();
        switch (kind)
        {
            case ImageRepresentationKind.Animated:
                return OpenAnimation(path);
            case ImageRepresentationKind.Tiled:
                Log.Debug("Image", $"Selected tiled representation for '{path}'.");
                return new TiledImageRepresentation(codec.OpenTiledImage(path));
            default:
                if (opened.ReadIntoMemory(cancellationToken))
                {
                    context.EndFileRead();
                }

                Log.Debug("Image", $"Selected static representation for '{path}'.");
                return new UploadImageRepresentation(opened.DecodeUpload(cancellationToken));
        }
    }

    private ImageRepresentation OpenAnimation(string path)
    {
        IAnimationSession? animation = codec.OpenAnimation(path);
        try
        {
            if (!animation.IsAnimated)
            {
                Log.Debug("Image", $"Selected static representation for '{path}'.");
                return new DecodedImageRepresentation(animation.FirstFrame.Image);
            }

            var representation = new AnimatedImageRepresentation(animation);
            Log.Debug("Image", $"Selected animated representation for '{path}'.");
            animation = null;
            return representation;
        }
        finally
        {
            animation?.Dispose();
        }
    }

    private sealed class Decoder(RasterImageFormat format, IRasterDecoder decoder) : IImageFormatDecoder
    {
        public ImageRepresentation? Load(string path, ImageLoadContext context) =>
            format.Load(decoder, path, context);

        public ClipboardBitmap DecodeClipboardBitmap(string path, CancellationToken cancellationToken) =>
            decoder.DecodeClipboardBitmap(path, cancellationToken);

        public void Dispose() => decoder.Dispose();
    }
}
