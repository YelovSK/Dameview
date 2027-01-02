using Vortice.WIC;

namespace Dameview.Imaging.Animation;

internal static class WicAnimationDecoders
{
    private static readonly WicGifAnimationDecoder Gif = new();
    private static readonly WicWebpAnimationDecoder Webp = new();
    private static readonly WicJxlAnimationDecoder Jxl = new();

    /// <returns>Null if images in the container can't be animated, even if it holds several.</returns>
    internal static IAnimatedImageDecoder? ForContainer(Guid containerFormat)
    {
        if (containerFormat == ContainerFormatGuids.Gif)
        {
            return Gif;
        }

        if (containerFormat == ContainerFormatGuids.Webp)
        {
            return Webp;
        }

        return containerFormat == ContainerFormatGuids.JpegXL ? Jxl : null;
    }
}
