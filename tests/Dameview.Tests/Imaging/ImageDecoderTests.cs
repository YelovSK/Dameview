using Dameview.Imaging;
using Dameview.Imaging.Decoding;

namespace Dameview.Tests.Imaging;

[TestClass]
public sealed class ImageDecoderTests
{
    [TestMethod]
    public void ParsesWicFileExtensionLists()
    {
        HashSet<string> extensions = ImageDecoder.ParseFileExtensions("*.jpg, *.JPEG;*.png\0");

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
            using var decoder = new ImageDecoder();
            using var tooSmall = new ImageDecoder(maxInMemoryFileBytes: 0);
            using ImageDecoder.OpenedImage inMemory = decoder.Open(path);
            using ImageDecoder.OpenedImage fromFile = tooSmall.Open(path);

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
            using var decoder = new ImageDecoder();
            using ImageDecoder.OpenedImage opened = decoder.Open(path);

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
            using var decoder = new ImageDecoder();
            using ImageDecoder.OpenedImage opened = decoder.Open(path);

            Assert.IsTrue(opened.ReadIntoMemory(new CancellationToken(canceled: true)));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void OpeningMissingFileThrowsFileNotFound()
    {
        using var decoder = new ImageDecoder();
        string missing = Path.Combine(Path.GetTempPath(), $"Dameview.Missing.{Guid.NewGuid():N}.png");

        Assert.ThrowsExactly<FileNotFoundException>(() => decoder.Open(missing));
    }

    // Bytes after the end of a PNG are ignored, so padding pushes a file past the read-first size.
    private const int PastReadFirstSize = 5 * 1024 * 1024;

    private static async Task<string> WriteSamplePngAsync(int padding = 0)
    {
        string path = Path.Combine(Path.GetTempPath(), $"Dameview.Decoder.{Guid.NewGuid():N}.png");
        await using Stream source = typeof(ImageDecoder).Assembly.GetManifestResourceStream(
            "Dameview.Assets.dameview.png")!;
        await using FileStream destination = File.Create(path);
        await source.CopyToAsync(destination);
        await destination.WriteAsync(new byte[padding]);
        return path;
    }
}
