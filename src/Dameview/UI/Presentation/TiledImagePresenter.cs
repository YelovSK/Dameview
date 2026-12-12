using System.Drawing;
using System.Numerics;
using Dameview.Imaging;
using Dameview.Imaging.Loading;
using Dameview.Rendering;
using Dameview.UI.Foundation;
using Vortice.Direct2D1;
using Vortice.Mathematics;

namespace Dameview.UI.Presentation;

// UI-thread owned. The source is borrowed from ImageLoaded; this class owns the
// overview and tile GPU resources but never disposes the source itself.
internal sealed class TiledImagePresenter : IImagePresenter
{
    private const long MaximumTileBytes = 128L * 1024L * 1024L;

    private readonly IImageTileSource _source;
    private readonly Action _invalidate;
    private readonly ID2D1Bitmap1 _overview;
    private readonly TileDecodeScheduler _scheduler;
    private readonly Dictionary<ImageTile, TileEntry> _tiles = [];
    private readonly HashSet<ImageTile> _desiredTiles = [];
    private readonly HashSet<ImageTile> _nextDesiredTiles = [];
    private readonly HashSet<ImageTile> _failedTiles = [];
    // The visible tiles, nearest the middle of the view first once sorted.
    private readonly List<TileCandidate> _candidates = [];
    private readonly List<ImageTile> _requests = [];
    private readonly List<ImageTile> _otherLevelTiles = [];
    private readonly List<RectangleF> _gaps = [];
    private long _tileBytes;
    private bool _disposed;

    internal TiledImagePresenter(
        ID2D1DeviceContext deviceContext,
        IImageTileSource source,
        IBitmapUploader uploader,
        Action invalidate)
    {
        _source = source;
        _invalidate = invalidate;
        if (source.TileSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(source), "Tile size must be positive.");
        }

        _overview = D2DBitmapFactory.Create(deviceContext, source.Overview);
        _scheduler = new TileDecodeScheduler(source, uploader, CompleteTile);
    }

    public void Draw(in UiDrawContext context, in ImageDrawState state)
    {
        Matrix3x2 toViewport = state.GetPlacement(new SizeF(_source.Width, _source.Height));
        System.Drawing.Size viewportPixelSize = state.ViewportPixelSize;
        BitmapInterpolationMode tileInterpolation = state.Interpolation;
        // Everything below is drawn in stored image pixels.
        using TransformScope scope = context.PushTransform(
            toViewport * Matrix3x2.CreateScale(context.PixelsToDips(1.0f)));
        RequestVisibleTiles(toViewport, viewportPixelSize);
        if (_candidates.Count == 0)
        {
            context.DrawBitmap(_overview, new Rect(0, 0, _source.Width, _source.Height));
            return;
        }

        _gaps.Clear();
        foreach (TileCandidate candidate in _candidates)
        {
            RectangleF bounds = Bounds(candidate.Tile);
            if (_tiles.TryGetValue(candidate.Tile, out TileEntry? entry))
            {
                entry.LastUsed = Environment.TickCount64;
                context.DrawBitmap(entry.Bitmap, new Rect(bounds.X, bounds.Y, bounds.Width, bounds.Height), interpolationMode: tileInterpolation);
            }
            else
            {
                _gaps.Add(bounds);
            }
        }

        if (_gaps.Count > 0)
        {
            FillGaps(context, _candidates[0].Tile.Level, tileInterpolation);
        }
    }

    internal static int SelectMipLevel(float viewportScale)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(viewportScale);
        int level = (int)Math.Floor(Math.Log2(1.0 / viewportScale));
        return Math.Clamp(level, 0, 30);
    }

    // Leaves no candidates when the overview is already sharp enough or nothing is in view.
    private void CollectVisibleTiles(Matrix3x2 toViewport, float viewportWidthPixels, float viewportHeightPixels)
    {
        _candidates.Clear();
        float scale = new Vector2(toViewport.M11, toViewport.M12).Length();
        float overviewScale = MathF.Min(
            (float)_overview.PixelSize.Width / _source.Width,
            (float)_overview.PixelSize.Height / _source.Height);
        if (scale <= overviewScale)
        {
            return;
        }

        // All four corners, since the image can be partway through a turn.
        Matrix3x2.Invert(toViewport, out Matrix3x2 toImage);
        var topLeft = Vector2.Transform(Vector2.Zero, toImage);
        var topRight = Vector2.Transform(new Vector2(viewportWidthPixels, 0.0f), toImage);
        var bottomLeft = Vector2.Transform(new Vector2(0.0f, viewportHeightPixels), toImage);
        var bottomRight = Vector2.Transform(new Vector2(viewportWidthPixels, viewportHeightPixels), toImage);
        var visibleMin = Vector2.Min(Vector2.Min(topLeft, topRight), Vector2.Min(bottomLeft, bottomRight));
        var visibleMax = Vector2.Max(Vector2.Max(topLeft, topRight), Vector2.Max(bottomLeft, bottomRight));
        int left = Math.Clamp((int)MathF.Floor(visibleMin.X), 0, _source.Width - 1);
        int top = Math.Clamp((int)MathF.Floor(visibleMin.Y), 0, _source.Height - 1);
        int right = Math.Clamp((int)MathF.Ceiling(visibleMax.X), 0, _source.Width);
        int bottom = Math.Clamp((int)MathF.Ceiling(visibleMax.Y), 0, _source.Height);
        if (right <= left || bottom <= top)
        {
            return;
        }

        int level = SelectMipLevel(scale);
        int sourceScale = ImageTile.GetSourceScale(level);
        int levelWidth = ImageTile.GetLevelDimension(_source.Width, level);
        int levelHeight = ImageTile.GetLevelDimension(_source.Height, level);
        int levelLeft = left / sourceScale;
        int levelTop = top / sourceScale;
        int levelRight = Math.Min(
            levelWidth,
            (int)(((long)right + sourceScale - 1) / sourceScale));
        int levelBottom = Math.Min(
            levelHeight,
            (int)(((long)bottom + sourceScale - 1) / sourceScale));
        int tileSize = _source.TileSize;

        int firstTileX = levelLeft / tileSize;
        int firstTileY = levelTop / tileSize;
        int lastTileX = Math.Max(firstTileX, (levelRight - 1) / tileSize);
        int lastTileY = Math.Max(firstTileY, (levelBottom - 1) / tileSize);
        double centerX = (levelLeft + levelRight) / 2.0;
        double centerY = (levelTop + levelBottom) / 2.0;

        for (int tileY = firstTileY; tileY <= lastTileY; tileY++)
        {
            for (int tileX = firstTileX; tileX <= lastTileX; tileX++)
            {
                int x = tileX * tileSize;
                int y = tileY * tileSize;
                int width = Math.Min(tileSize, levelWidth - x);
                int height = Math.Min(tileSize, levelHeight - y);
                double deltaX = x + width / 2.0 - centerX;
                double deltaY = y + height / 2.0 - centerY;
                _candidates.Add(new TileCandidate(
                    new ImageTile(x, y, width, height, level),
                    deltaX * deltaX + deltaY * deltaY));
            }
        }
    }

    private RectangleF Bounds(ImageTile tile)
    {
        (int x, int y, int width, int height) = tile.GetSourceBounds(_source.Width, _source.Height);
        return new RectangleF(x, y, width, height);
    }

    // Each pixel must come from just one level, even when the artwork is translucent.
    private void FillGaps(in UiDrawContext context, int level, BitmapInterpolationMode interpolation)
    {
        _otherLevelTiles.Clear();
        foreach (ImageTile tile in _tiles.Keys)
        {
            if (tile.Level != level)
            {
                _otherLevelTiles.Add(tile);
            }
        }

        _otherLevelTiles.Sort(static (left, right) => left.Level.CompareTo(right.Level));
        foreach (ImageTile tile in _otherLevelTiles)
        {
            RectangleF bounds = Bounds(tile);
            for (int i = _gaps.Count - 1; i >= 0; i--)
            {
                RectangleF gap = _gaps[i];
                if (!gap.IntersectsWith(bounds))
                {
                    continue;
                }

                var part = RectangleF.Intersect(gap, bounds);
                DrawPart(context, _tiles[tile].Bitmap, bounds, part, interpolation);
                _gaps.RemoveAt(i);
                if (part.Top > gap.Top)
                {
                    _gaps.Add(RectangleF.FromLTRB(gap.Left, gap.Top, gap.Right, part.Top));
                }

                if (part.Bottom < gap.Bottom)
                {
                    _gaps.Add(RectangleF.FromLTRB(gap.Left, part.Bottom, gap.Right, gap.Bottom));
                }

                if (part.Left > gap.Left)
                {
                    _gaps.Add(RectangleF.FromLTRB(gap.Left, part.Top, part.Left, part.Bottom));
                }

                if (part.Right < gap.Right)
                {
                    _gaps.Add(RectangleF.FromLTRB(part.Right, part.Top, gap.Right, part.Bottom));
                }
            }

            if (_gaps.Count == 0)
            {
                return;
            }
        }

        var image = new RectangleF(0, 0, _source.Width, _source.Height);
        foreach (RectangleF gap in _gaps)
        {
            DrawPart(context, _overview, image, gap, BitmapInterpolationMode.Linear);
        }
    }

    private static void DrawPart(in UiDrawContext context, ID2D1Bitmap1 bitmap,
        RectangleF bounds, RectangleF part, BitmapInterpolationMode interpolation)
    {
        float x = bitmap.PixelSize.Width / bounds.Width;
        float y = bitmap.PixelSize.Height / bounds.Height;
        var source = new Rect((part.Left - bounds.Left) * x, (part.Top - bounds.Top) * y, part.Width * x, part.Height * y);
        context.DrawBitmap(bitmap, new Rect(part.X, part.Y, part.Width, part.Height), source, interpolation);
    }

    internal void RequestVisibleTiles(Matrix3x2 toViewport, System.Drawing.Size viewportPixelSize)
    {
        CollectVisibleTiles(toViewport, viewportPixelSize.Width, viewportPixelSize.Height);
        int previouslyMissing = _requests.Count;
        _candidates.Sort(static (left, right) => left.Priority.CompareTo(right.Priority));
        _nextDesiredTiles.Clear();
        _requests.Clear();
        long selectedBytes = 0;
        // Tiles outside the budget use the same fallback as pending tiles.
        foreach (TileCandidate candidate in _candidates)
        {
            ImageTile tile = candidate.Tile;
            if (_failedTiles.Contains(tile))
            {
                continue;
            }

            long bytes = DecodedImage.GetByteCount(tile.Width, tile.Height);
            if (selectedBytes + bytes > MaximumTileBytes)
            {
                continue;
            }

            selectedBytes += bytes;
            _nextDesiredTiles.Add(tile);
            if (!_tiles.ContainsKey(tile))
            {
                _requests.Add(tile);
            }
        }

        // The scheduler takes only the first batch. Even with the same viewport, each completed
        // tile makes room for another request until the entire missing set fits.
        bool refill = previouslyMissing > TileDecodeScheduler.MaximumPendingTiles && _requests.Count < previouslyMissing;
        if (!refill && _desiredTiles.SetEquals(_nextDesiredTiles))
        {
            return;
        }

        _desiredTiles.Clear();
        _desiredTiles.UnionWith(_nextDesiredTiles);
        _scheduler.ReplaceRequests(_requests);
    }

    // A decode that is no longer wanted is kept anyway: eviction drops unwanted tiles first,
    // and panning back would otherwise pay for the same decode again.
    private void CompleteTile(ImageTile tile, IUploadedBitmap? uploaded)
    {
        if (_disposed)
        {
            return;
        }

        if (uploaded is null || !uploaded.TryCreateBitmap(out ID2D1Bitmap1? bitmap))
        {
            FailTile(tile);
            return;
        }

        if (_tiles.Remove(tile, out TileEntry? previous))
        {
            _tileBytes -= DecodedImage.GetByteCount(tile.Width, tile.Height);
            previous.Bitmap.Dispose();
        }

        _tiles.Add(tile, new TileEntry(bitmap));
        _tileBytes += DecodedImage.GetByteCount(tile.Width, tile.Height);
        EvictTiles();
        _invalidate();
    }

    private void FailTile(ImageTile tile)
    {
        if (_desiredTiles.Remove(tile))
        {
            _failedTiles.Add(tile);
            _invalidate();
        }
    }

    private void EvictTiles()
    {
        // The wanted tiles fit the budget on their own, so going over it always leaves an
        // unwanted tile to evict.
        while (_tileBytes > MaximumTileBytes)
        {
            ImageTile oldestKey = default;
            TileEntry? oldest = null;
            foreach ((ImageTile key, TileEntry candidate) in _tiles)
            {
                if (!_desiredTiles.Contains(key)
                    && (oldest is null || candidate.LastUsed < oldest.LastUsed))
                {
                    oldestKey = key;
                    oldest = candidate;
                }
            }

            if (oldest is null)
            {
                return;
            }

            _tiles.Remove(oldestKey);
            _tileBytes -= DecodedImage.GetByteCount(oldestKey.Width, oldestKey.Height);
            oldest.Bitmap.Dispose();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _scheduler.Dispose();
        _overview.Dispose();
        foreach (TileEntry entry in _tiles.Values)
        {
            entry.Bitmap.Dispose();
        }
    }

    private readonly record struct TileCandidate(ImageTile Tile, double Priority);

    private sealed class TileEntry(ID2D1Bitmap1 bitmap)
    {
        internal ID2D1Bitmap1 Bitmap { get; } = bitmap;
        internal long LastUsed { get; set; } = Environment.TickCount64;
    }
}
