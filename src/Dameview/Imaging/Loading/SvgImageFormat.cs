using System.Globalization;
using Dameview.Rendering;
using Dameview.Win32;

namespace Dameview.Imaging.Loading;

internal sealed class SvgImageFormat : IImageFormat
{
    public bool CanOpen(string path) => Path.GetExtension(path).Equals(".svg", StringComparison.OrdinalIgnoreCase);

    public IEnumerable<string> GetExtensions() => [".svg"];

    public IImageFormatDecoder CreateDecoder() => new Decoder();

    private sealed class Decoder : IImageFormatDecoder
    {
        private SvgRasterizer? _rasterizer;

        private SvgRasterizer Rasterizer => _rasterizer ??= new SvgRasterizer();

        public LoadedImage? Load(string path, ImageLoadContext context)
        {
            if (!context.ShouldLoad(null))
            {
                return null;
            }

            context.BeginFileRead();
            byte[] data = File.ReadAllBytes(path);
            context.EndFileRead();
            return Parse(data, context.CancellationToken);
        }

        public DecodedImageUpload DecodeThumbnail(string path, int maximumDimension, CancellationToken cancellationToken)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumDimension);
            using SvgImageRepresentation image = Read(path, cancellationToken);
            double scale = (double)maximumDimension / Math.Max(image.Width, image.Height);
            int width = Math.Max(1, (int)Math.Round(image.Width * scale));
            int height = Math.Max(1, (int)Math.Round(image.Height * scale));
            return Rasterizer.Render(image, width, height, cancellationToken);
        }

        public IImageExport OpenExport(string path, CancellationToken cancellationToken)
        {
            using SvgImageRepresentation image = Read(path, cancellationToken);
            return new SvgExport(Rasterizer.Render(image, image.Width, image.Height, cancellationToken));
        }

        private static SvgImageRepresentation Read(string path, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return Parse(File.ReadAllBytes(path), token);
        }

        public void Dispose() => _rasterizer?.Dispose();
    }

    internal static SvgImageRepresentation Parse(byte[] data, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        (int width, int height) = XmlRoot.Read(data, ReadSize, token);
        return new SvgImageRepresentation(data, width, height);
    }

    private static (int Width, int Height) ReadSize(XmlRoot reader)
    {
        if (!reader.Is("svg", "http://www.w3.org/2000/svg"))
        {
            throw new InvalidDataException("Expected an SVG document.");
        }

        double? width = Length(reader.GetAttribute("width"));
        double? height = Length(reader.GetAttribute("height"));
        if (reader.GetAttribute("viewBox") is { } viewBox)
        {
            string[] parts = viewBox.Split([' ', ',', '\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 4 || !TryCoordinate(parts[0], out _) || !TryCoordinate(parts[1], out _)
                || !TryCoordinate(parts[2], out double w) || !TryCoordinate(parts[3], out double h)
                || w <= 0 || h <= 0)
            {
                throw new InvalidDataException("Invalid SVG viewBox.");
            }

            (width, height) = (width ?? height * w / h ?? w, height ?? width * h / w ?? h);
        }

        return (Dimension(width ?? 300), Dimension(height ?? 150));
    }

    private static bool TryCoordinate(string value, out double coordinate) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out coordinate) && double.IsFinite(coordinate);

    private static double? Length(string? value)
    {
        if (value is null)
        {
            return null;
        }

        ReadOnlySpan<char> length = value.AsSpan().Trim();
        if (double.TryParse(length, NumberStyles.Float, CultureInfo.InvariantCulture, out double pixels))
        {
            return pixels;
        }

        if (length.Length < 3 || !double.TryParse(length[..^2], NumberStyles.Float, CultureInfo.InvariantCulture, out double number))
        {
            return null;
        }

        // Absolute SVG lengths use CSS pixels, independent of the monitor DPI.
        return length[^2..].ToString().ToLowerInvariant() switch
        {
            "px" => number,
            "in" => number * 96,
            "cm" => number / 2.54 * 96,
            "mm" => number / 25.4 * 96,
            "pt" => number / 72 * 96,
            "pc" => number * 16,
            _ => null,
        };
    }

    private static int Dimension(double size) => size is > 0 and <= int.MaxValue
        ? (int)Math.Ceiling(size)
        : throw new InvalidDataException("Invalid SVG dimensions.");
}
