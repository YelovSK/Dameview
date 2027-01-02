using Dameview.Diagnostics;
using Dameview.Imaging.Animation;
using Dameview.Imaging.Decoding;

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

    private LoadedImage? Load(IRasterDecoder decoder, string path, ImageLoadContext context)
    {
        CancellationToken cancellationToken = context.CancellationToken;
        cancellationToken.ThrowIfCancellationRequested();
        context.BeginFileRead();
        using IOpenedImage opened = decoder.Open(path);
        ImageInfo info = opened.Info;
        ImageRepresentationKind kind = representationPolicy.Select(
            info,
            canAnimate: opened.AnimationDecoder is not null,
            context.CacheCapacityBytes);
        long? cachedBytes = kind == ImageRepresentationKind.Static
            ? info.CachedBytes
            : null;
        if (!context.ShouldLoad(cachedBytes))
        {
            return null;
        }

        cancellationToken.ThrowIfCancellationRequested();
        switch (kind)
        {
            case ImageRepresentationKind.Animated:
                // The same share of the cache that a still image may take before it is tiled.
                return OpenAnimation(opened.AnimationDecoder!, path, context.CacheCapacityBytes / 2);
            case ImageRepresentationKind.Tiled:
                Log.Debug("Image", $"Selected tiled representation for '{path}'.");
                return new TiledImageRepresentation(codec.OpenTiledImage(path));
            default:
                if (opened.ReadIntoMemory(cancellationToken))
                {
                    context.EndFileRead();
                }

                Log.Debug("Image", $"Selected static representation for '{path}'.");
                return opened.DecodeUpload(cancellationToken);
        }
    }

    private static LoadedImage OpenAnimation(IAnimatedImageDecoder decoder, string path, long frameCacheCapacityBytes)
    {
        IAnimationSession? animation = decoder.Open(path, frameCacheCapacityBytes);
        try
        {
            if (animation.FrameCount == 1)
            {
                Log.Debug("Image", $"Selected static representation for '{path}'.");
                return DecodedImageUpload.CopyOf(animation.FirstFrame.Image);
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
        public LoadedImage? Load(string path, ImageLoadContext context) =>
            format.Load(decoder, path, context);

        public DecodedImageUpload DecodeThumbnail(string path, int maximumDimension, CancellationToken cancellationToken) =>
            decoder.DecodeThumbnail(path, maximumDimension, cancellationToken);

        public IImageExport OpenExport(string path, CancellationToken cancellationToken) =>
            decoder.OpenExport(path, cancellationToken);

        public void Dispose() => decoder.Dispose();
    }
}
