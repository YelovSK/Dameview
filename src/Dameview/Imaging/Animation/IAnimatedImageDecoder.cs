namespace Dameview.Imaging.Animation;

/// <summary>Decodes image formats that may contain animated frames.</summary>
internal interface IAnimatedImageDecoder
{
    /// <summary>Determines whether this decoder recognizes the file.</summary>
    /// <returns><see langword="true"/> when the decoder can open the path.</returns>
    public bool CanDecode(string path);

    /// <summary>Opens a progressive animation session; the caller owns the returned session.</summary>
    /// <param name="frameCacheCapacityBytes">The most memory the session may use to keep a whole loop.</param>
    public IAnimationSession Open(string path, long frameCacheCapacityBytes);
}
