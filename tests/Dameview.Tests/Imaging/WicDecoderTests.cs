using Dameview.Imaging;
using Dameview.Imaging.Decoding;
using Dameview.Imaging.Loading;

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
    public void OpeningMissingFileThrowsFileNotFound()
    {
        using var decoder = new WicDecoder();
        string missing = Path.Combine(Path.GetTempPath(), $"Dameview.Missing.{Guid.NewGuid():N}.png");

        Assert.ThrowsExactly<FileNotFoundException>(() => decoder.Open(missing));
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
