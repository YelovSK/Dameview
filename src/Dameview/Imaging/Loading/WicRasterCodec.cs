using Dameview.Imaging.Animation;
using Dameview.Imaging.Decoding;

namespace Dameview.Imaging.Loading;

internal sealed class WicRasterCodec : IRasterCodec
{
    private static readonly IAnimatedImageDecoder[] AnimatedDecoders =
    [
        new WicGifAnimationDecoder(),
        new WicWebpAnimationDecoder(),
        new WicJxlAnimationDecoder(),
    ];

    // WIC recognizes files by their contents, so it is offered anything, whatever its extension.
    public bool CanOpen(string path) => true;

    public IEnumerable<string> GetExtensions()
    {
        using var decoder = new WicDecoder();
        return decoder.GetProbablySupportedExtensions();
    }

    public IRasterDecoder CreateDecoder() => new WicDecoder();

    public IImageTileSource OpenTiledImage(string path) => WicImageTileSource.Open(path);

    public bool SupportsAnimation(string path) => FindAnimationDecoder(path) is not null;

    public IAnimationSession OpenAnimation(string path, long frameCacheCapacityBytes)
    {
        IAnimatedImageDecoder decoder = FindAnimationDecoder(path)
            ?? throw new NotSupportedException("The image format does not support animation.");
        return decoder.Open(path, frameCacheCapacityBytes);
    }

    private static IAnimatedImageDecoder? FindAnimationDecoder(string path)
    {
        foreach (IAnimatedImageDecoder decoder in AnimatedDecoders)
        {
            if (decoder.CanDecode(path))
            {
                return decoder;
            }
        }

        return null;
    }
}
