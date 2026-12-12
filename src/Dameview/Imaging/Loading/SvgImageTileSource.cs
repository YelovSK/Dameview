using System.Numerics;
using Dameview.Rendering;
using Vortice.Direct2D1;

namespace Dameview.Imaging.Loading;

internal sealed class SvgImageTileSource(SvgImage image, DecodedImageUpload overview) : IImageTileSource
{
    public int Width => image.Width;
    public int Height => image.Height;
    public ImageOrientation Orientation => default;
    public int TileSize => 1024;
    // Each decoder owns a software rendering device and a parsed copy of the document.
    public int MaximumDecoders => 2;
    public DecodedImageUpload Overview => overview;

    // Even the finest level must fit the tile grid's integer coordinates.
    public int MinimumLevel { get; } = -BitOperations.Log2((uint)(int.MaxValue / Math.Max(image.Width, image.Height)));

    public IImageTileDecoder CreateTileDecoder() => new Decoder(image);

    public void Dispose() => overview.Dispose();

    private sealed class Decoder(SvgImage image) : IImageTileDecoder
    {
        private readonly SvgRasterizer _rasterizer = new();
        private ID2D1SvgDocument? _document;

        public DecodedImageUpload DecodeTile(ImageTile tile, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _document ??= _rasterizer.Open(image);
            Matrix3x2 transform = Matrix3x2.CreateScale((float)(1 / tile.SourceScale))
                * Matrix3x2.CreateTranslation(-tile.X, -tile.Y);
            return _rasterizer.Render(_document, tile.Width, tile.Height, transform, cancellationToken);
        }

        public void Dispose()
        {
            _document?.Dispose();
            _rasterizer.Dispose();
        }
    }
}
