namespace Dameview.Imaging.Loading;

public interface IImageTileSource : IDisposable
{
    public int Width { get; }
    public int Height { get; }
    /// <summary>Tiles and the overview are in stored order; this says how to show them.</summary>
    public ImageOrientation Orientation { get; }
    // Level zero is one pixel per source unit. Negative levels add detail when zoomed in.
    public int MinimumLevel => 0;
    public int TileSize { get; }
    public int MaximumDecoders => int.MaxValue;
    public DecodedImageUpload Overview { get; }

    public IImageTileDecoder CreateTileDecoder();
}

public interface IImageTileDecoder : IDisposable
{
    public DecodedImageUpload DecodeTile(ImageTile tile, CancellationToken cancellationToken);
}

public readonly record struct ImageTile(
    int X,
    int Y,
    int Width,
    int Height,
    int Level = 0)
{
    public double SourceScale => GetSourceScale(Level);

    public (double X, double Y, double Width, double Height) GetSourceBounds(int sourceWidth, int sourceHeight)
    {
        double scale = SourceScale;
        double left = X * scale;
        double top = Y * scale;
        return (left, top, Math.Min(sourceWidth - left, Width * scale), Math.Min(sourceHeight - top, Height * scale));
    }

    public static int GetLevelDimension(int sourceDimension, int level) =>
        checked((int)Math.Ceiling(sourceDimension / GetSourceScale(level)));

    public static double GetSourceScale(int level)
    {
        if (level is < -30 or > 30)
        {
            throw new ArgumentOutOfRangeException(nameof(level));
        }

        return Math.ScaleB(1, level);
    }
}
