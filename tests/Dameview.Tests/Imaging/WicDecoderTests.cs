using System.Numerics;
using Dameview.Imaging;
using Dameview.Imaging.Decoding;
using Dameview.Imaging.Loading;
using Dameview.Rendering;
using Dameview.Tests.Rendering;
using Vortice.Direct2D1;
using Vortice.WIC;

namespace Dameview.Tests.Imaging;

[TestClass]
public sealed class WicDecoderTests
{
    [TestMethod]
    public void ParsesWicFileExtensionLists()
    {
        HashSet<string> extensions = WicDecoder.ParseFileExtensions("*.jpg, *.JPEG;*.png\0");

        CollectionAssert.AreEquivalent(
            new[] { ".jpg", ".jpeg", ".png" },
            extensions.ToArray());
    }

    [TestMethod]
    public async Task DecodingFromMemoryMatchesDecodingFromFile()
    {
        string path = await WriteSamplePngAsync(PastReadFirstSize);
        try
        {
            using var decoder = new WicDecoder();
            using var tooSmall = new WicDecoder(maxInMemoryFileBytes: 0);
            using WicDecoder.OpenedImage inMemory = decoder.Open(path);
            using WicDecoder.OpenedImage fromFile = tooSmall.Open(path);

            Assert.IsTrue(inMemory.ReadIntoMemory());
            Assert.IsFalse(fromFile.ReadIntoMemory());
            Assert.AreEqual(fromFile.Info, inMemory.Info);
            using DecodedImageUpload inMemoryUpload = inMemory.DecodeUpload();
            using DecodedImageUpload fromFileUpload = fromFile.DecodeUpload();
            CollectionAssert.AreEqual(fromFileUpload.Span.ToArray(), inMemoryUpload.Span.ToArray());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public async Task ReadingIntoMemoryStopsWhenCancelled()
    {
        string path = await WriteSamplePngAsync(PastReadFirstSize);
        try
        {
            using var decoder = new WicDecoder();
            using WicDecoder.OpenedImage opened = decoder.Open(path);

            Assert.ThrowsExactly<OperationCanceledException>(
                () => opened.ReadIntoMemory(new CancellationToken(canceled: true)));
            using DecodedImageUpload upload = opened.DecodeUpload();
            Assert.AreEqual(opened.Info.Width, upload.Width);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public async Task SmallFileIsInMemoryOnceOpened()
    {
        string path = await WriteSamplePngAsync();
        try
        {
            using var decoder = new WicDecoder();
            using WicDecoder.OpenedImage opened = decoder.Open(path);

            Assert.IsTrue(opened.ReadIntoMemory(new CancellationToken(canceled: true)));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public async Task ExportHasStraightAlpha()
    {
        string path = await WriteSamplePngAsync();
        try
        {
            using var decoder = new WicDecoder();
            using WicDecoder.OpenedImage opened = decoder.Open(path);
            using DecodedImageUpload premultiplied = opened.DecodeUpload();
            using IImageExport export = decoder.OpenExport(path);

            Assert.AreEqual(premultiplied.Width, export.Width);
            Assert.AreEqual(premultiplied.Height, export.Height);
            byte[] row = new byte[export.Width * 4];
            bool sawTranslucentColor = false;
            for (int y = 0; y < export.Height; y++)
            {
                export.CopyRow(y, row);
                Span<byte> drawn = premultiplied.Span.Slice(y * premultiplied.Stride, row.Length);
                for (int index = 0; index < row.Length; index += 4)
                {
                    byte alpha = row[index + 3];
                    Assert.AreEqual(drawn[index + 3], alpha);
                    for (int channel = 0; channel < 3; channel++)
                    {
                        int expected = (row[index + channel] * alpha) + 127;
                        Assert.AreEqual(expected / 255, drawn[index + channel], 1.0);
                        sawTranslucentColor |= alpha is > 0 and < 255 && row[index + channel] > drawn[index + channel];
                    }
                }
            }

            Assert.IsTrue(sawTranslucentColor, "The sample has no translucent colored pixels to tell the alpha apart.");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void JpegIsDecodedToPlanesThatLookLikeItsBgraPixels()
    {
        string path = Path.Combine(Path.GetTempPath(), $"Dameview.Decoder.{Guid.NewGuid():N}.jpg");
        WriteGradientJpeg(path, 61, 43);
        try
        {
            using var decoder = new WicDecoder();
            using WicDecoder.OpenedImage opened = decoder.Open(path);
            using DecodedImageUpload upload = opened.DecodeUpload();
            using FileStream stream = File.OpenRead(path);
            DecodedImage expected = decoder.Decode(stream);

            Assert.AreEqual(2, upload.Planes.Length);
            Assert.AreEqual(upload.Length, opened.Info.CachedBytes);
            Assert.IsLessThan(DecodedImage.GetByteCount(61, 43) / 2, upload.Length);

            using var device = new TestDevice();
            using GpuImage image = D2DBitmapFactory.Create(device.Context, upload);
            using ID2D1Bitmap1 drawn = D2DBitmapFactory.CreateScaled(
                device.Context, image, image.PixelSize, 96.0f, Matrix3x2.Identity, 0.5f);
            using DecodedImageUpload actual = D2DBitmapFactory.ReadBack(device.Context, drawn);
            for (int index = 0; index < actual.Length; index++)
            {
                // Smoothing the colour back to full size is done differently by WIC and Direct2D.
                Assert.AreEqual(expected.Pixels[index], actual.Span[index], 8.0, $"byte {index}");
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static void WriteGradientJpeg(string path, int width, int height)
    {
        byte[] pixels = new byte[width * height * 3];
        for (int index = 0; index < pixels.Length; index += 3)
        {
            pixels[index] = (byte)(index / 3 % width * 3);
            pixels[index + 1] = 90;
            pixels[index + 2] = (byte)(index / 3 / width * 4);
        }

        using var factory = new IWICImagingFactory();
        using FileStream file = File.Create(path);
        using IWICBitmapEncoder encoder = factory.CreateEncoder(ContainerFormat.Jpeg, file);
        using IWICBitmapFrameEncode frame = encoder.CreateNewFrame(out _);
        frame.Initialize();
        frame.SetSize((uint)width, (uint)height);
        Guid format = PixelFormat.Format24bppBGR;
        frame.SetPixelFormat(ref format);
        frame.WritePixels((uint)height, (uint)(width * 3), pixels);
        frame.Commit();
        encoder.Commit();
    }

    // Bytes after the end of a PNG are ignored, so padding pushes a file past the read-first size.
    private const int PastReadFirstSize = 5 * 1024 * 1024;

    private static async Task<string> WriteSamplePngAsync(int padding = 0)
    {
        string path = Path.Combine(Path.GetTempPath(), $"Dameview.Decoder.{Guid.NewGuid():N}.png");
        await using Stream source = typeof(WicDecoder).Assembly.GetManifestResourceStream(
            "Dameview.Assets.dameview.png")!;
        await using FileStream destination = File.Create(path);
        await source.CopyToAsync(destination);
        await destination.WriteAsync(new byte[padding]);
        return path;
    }
}
