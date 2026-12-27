using Dameview.Imaging.Decoding;
using Vortice.WIC;

namespace Dameview.Imaging.Loading;

/// <summary>Icons, which hold the same picture in several sizes. Only the best one is shown.</summary>
internal sealed class IcoImageFormat : IImageFormat
{
    public bool CanOpen(string path) => Path.GetExtension(path).Equals(".ico", StringComparison.OrdinalIgnoreCase);

    public IEnumerable<string> GetExtensions() => [".ico"];

    public IImageFormatDecoder CreateDecoder() => new Decoder();

    private sealed class Decoder : IImageFormatDecoder
    {
        private readonly IWICImagingFactory2 _factory = new();

        public LoadedImage? Load(string path, ImageLoadContext context)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            context.BeginFileRead();
            byte[] file = File.ReadAllBytes(path);
            context.EndFileRead();
            return Decode(file, context.CancellationToken);
        }

        public DecodedImageUpload DecodeThumbnail(string path, int maximumDimension, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Decode(File.ReadAllBytes(path), cancellationToken, maximumDimension);
        }

        public IImageExport OpenExport(string path, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new PremultipliedExport(Decode(File.ReadAllBytes(path), cancellationToken));
        }

        private DecodedImageUpload Decode(byte[] file, CancellationToken cancellationToken, int maximumDimension = int.MaxValue)
        {
            using var data = new MemoryStream(IconFile.ExtractBestImage(file));
            using IWICStream stream = _factory.CreateStream(data);
            using IWICBitmapDecoder decoder = _factory.CreateDecoderFromStream(stream, DecodeOptions.CacheOnDemand);
            using IWICBitmapFrameDecode frame = decoder.GetFrame(0);
            var color = WicColorConversion.ForFrame(_factory, frame);
            int longestSide = Math.Max(frame.Size.Width, frame.Size.Height);
            if (longestSide <= maximumDimension)
            {
                return color.DecodeUpload(_factory, frame, cancellationToken);
            }

            double scale = (double)maximumDimension / longestSide;
            using IWICBitmapScaler scaler = _factory.CreateBitmapScaler();
            scaler.Initialize(
                frame,
                (uint)Math.Max(1, (int)(frame.Size.Width * scale)),
                (uint)Math.Max(1, (int)(frame.Size.Height * scale)),
                BitmapInterpolationMode.Fant);
            return color.DecodeUpload(_factory, scaler, cancellationToken);
        }

        public void Dispose() => _factory.Dispose();
    }
}
