namespace Dameview.Imaging.Loading;

internal readonly record struct ImageInfo(int Width, int Height, int FrameCount)
{
    /// <summary>What the image takes up in the cache when it is shown whole.</summary>
    internal long CachedBytes { get; init; } = DecodedImage.GetByteCount(Width, Height);
}

internal enum ImageRepresentationKind
{
    Static,
    Animated,
    Tiled,
}

internal readonly record struct ImageRepresentationPolicy
{
    internal ImageRepresentationPolicy(int maximumBitmapDimension)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumBitmapDimension);
        MaximumBitmapDimension = maximumBitmapDimension;
    }

    internal int MaximumBitmapDimension { get; }

    /// <param name="canAnimate">Whether an animation decoder handles the image's format.</param>
    internal ImageRepresentationKind Select(ImageInfo image, bool canAnimate, long cacheCapacityBytes)
    {
        if (image.FrameCount > 1 && canAnimate)
        {
            return ImageRepresentationKind.Animated;
        }

        if (RequiresTiling(image, cacheCapacityBytes))
        {
            return ImageRepresentationKind.Tiled;
        }

        return ImageRepresentationKind.Static;
    }

    // An image that takes more than half the cache would leave no room to preload a neighbour
    // of its size, and would evict everything else for nothing. Tiled, it stays out of the cache.
    private bool RequiresTiling(ImageInfo image, long cacheCapacityBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(image.Width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(image.Height);

        return image.Width > MaximumBitmapDimension
            || image.Height > MaximumBitmapDimension
            || image.CachedBytes > cacheCapacityBytes / 2;
    }
}
