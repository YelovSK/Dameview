using Dameview.Rendering;
using Dameview.Win32;

namespace Dameview.Imaging.Loading;

/// <summary>Several formats as one. Each file goes to the first format that can open it.</summary>
internal sealed class ImageFormats(params IImageFormat[] formats) : IImageFormat
{
    internal static ImageFormats CreateDefault() => new(
        new RasterImageFormat(
            new WicRasterCodec(),
            new ImageRepresentationPolicy(D2DBitmapFactory.MaximumTextureDimension)));

    public bool CanOpen(string path) => formats.Any(format => format.CanOpen(path));

    public IEnumerable<string> GetExtensions() =>
        formats.SelectMany(format => format.GetExtensions()).ToHashSet(StringComparer.OrdinalIgnoreCase);

    public IImageFormatDecoder CreateDecoder() => new Decoder(formats);

    // Each format's decoder is made the first time its worker meets one of its files.
    private sealed class Decoder(IImageFormat[] formats) : IImageFormatDecoder
    {
        private readonly IImageFormatDecoder?[] _decoders = new IImageFormatDecoder?[formats.Length];

        public ImageRepresentation? Load(string path, ImageLoadContext context) =>
            GetDecoder(path).Load(path, context);

        public ClipboardBitmap DecodeClipboardBitmap(string path, CancellationToken cancellationToken) =>
            GetDecoder(path).DecodeClipboardBitmap(path, cancellationToken);

        private IImageFormatDecoder GetDecoder(string path)
        {
            for (int index = 0; index < formats.Length; index++)
            {
                if (formats[index].CanOpen(path))
                {
                    return _decoders[index] ??= formats[index].CreateDecoder();
                }
            }

            throw new NotSupportedException($"No image format can open '{Path.GetFileName(path)}'.");
        }

        public void Dispose()
        {
            foreach (IImageFormatDecoder? decoder in _decoders)
            {
                decoder?.Dispose();
            }
        }
    }
}
