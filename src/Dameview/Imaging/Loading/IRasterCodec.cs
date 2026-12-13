using Dameview.Imaging.Animation;
using Dameview.Imaging.Decoding;

namespace Dameview.Imaging.Loading;

/// <summary>The decoders of a pixel-based format, which <see cref="RasterImageFormat"/> builds on.</summary>
internal interface IRasterCodec
{
    public bool CanOpen(string path);

    public IEnumerable<string> GetExtensions();

    /// <summary>Creates a decoder whose lifetime is owned by the caller.</summary>
    public IRasterDecoder CreateDecoder();

    /// <summary>Opens a self-contained tiled source. The caller owns the returned source.</summary>
    public IImageTileSource OpenTiledImage(string path);

    /// <summary>Determines whether an animation decoder is available for the path.</summary>
    /// <returns><see langword="true"/> when <see cref="OpenAnimation"/> can be used.</returns>
    public bool SupportsAnimation(string path);

    /// <summary>Opens an animation session. The caller owns the returned session.</summary>
    public IAnimationSession OpenAnimation(string path, long frameCacheCapacityBytes);
}
