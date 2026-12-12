using Dameview.Imaging;
using Dameview.Imaging.Loading;

namespace Dameview.Tests.Imaging;

[TestClass]
public sealed class ImageFormatsTests
{
    [TestMethod]
    public void EachFileGoesToTheFirstFormatThatCanOpenIt()
    {
        var vector = new FakeFormat(".svg");
        var anything = new FakeFormat();
        var formats = new ImageFormats(vector, anything);

        using (IImageFormatDecoder decoder = formats.CreateDecoder())
        {
            decoder.Load("a.svg", new FakeLoadContext());
            decoder.Load("b.SVG", new FakeLoadContext());
            decoder.Load("c.png", new FakeLoadContext());
        }

        CollectionAssert.AreEqual(new[] { "a.svg", "b.SVG" }, vector.Loaded);
        CollectionAssert.AreEqual(new[] { "c.png" }, anything.Loaded);
        Assert.AreEqual(1, vector.CreatedDecoders);
        Assert.AreEqual(1, anything.DisposedDecoders);
    }

    [TestMethod]
    public void ThumbnailWorkersReuseTheMatchingDecoder()
    {
        var vector = new FakeFormat(".svg");
        var raster = new FakeFormat();
        var source = new ThumbnailSource(new ImageFormats(vector, raster));
        using (var worker = (IImageFormatDecoder)source.CreateWorkerState()!)
        {
            using LoadedImage? first = source.Load(worker, "a.SVG", new FakeLoadContext());
            using LoadedImage? second = source.Load(worker, "b.svg", new FakeLoadContext());
            using LoadedImage? third = source.Load(worker, "c.png", new FakeLoadContext());
            Assert.IsTrue(first is DecodedImageUpload { Width: 512 });
            Assert.IsTrue(second is DecodedImageUpload);
            Assert.IsTrue(third is DecodedImageUpload);
        }

        CollectionAssert.AreEqual(new[] { "a.SVG", "b.svg" }, vector.Loaded);
        CollectionAssert.AreEqual(new[] { "c.png" }, raster.Loaded);
        Assert.AreEqual(1, vector.CreatedDecoders);
        Assert.AreEqual(1, vector.DisposedDecoders);
        Assert.AreEqual(1, raster.DisposedDecoders);
    }

    [TestMethod]
    public void FormatsThatAreNeverNeededGetNoDecoder()
    {
        var vector = new FakeFormat(".svg");
        var formats = new ImageFormats(vector, new FakeFormat());

        using (IImageFormatDecoder decoder = formats.CreateDecoder())
        {
            decoder.Load("photo.jpg", new FakeLoadContext());
        }

        Assert.AreEqual(0, vector.CreatedDecoders);
    }

    [TestMethod]
    public void ExtensionsComeFromEveryFormat()
    {
        var formats = new ImageFormats(new FakeFormat(".svg"), new FakeFormat(".png", ".jpg"));

        CollectionAssert.AreEquivalent(new[] { ".svg", ".png", ".jpg" }, formats.GetExtensions().ToArray());
    }

    [TestMethod]
    public void FileNoFormatCanOpenIsRejected()
    {
        var formats = new ImageFormats(new FakeFormat(".svg"));
        using IImageFormatDecoder decoder = formats.CreateDecoder();

        Assert.IsFalse(formats.CanOpen("photo.jpg"));
        Assert.ThrowsExactly<NotSupportedException>(() => decoder.Load("photo.jpg", new FakeLoadContext()));
    }

    // Without extensions, it opens anything.
    private sealed class FakeFormat(params string[] extensions) : IImageFormat
    {
        private readonly List<string> _loaded = [];

        internal string[] Loaded => [.. _loaded];
        internal int CreatedDecoders { get; private set; }
        internal int DisposedDecoders { get; private set; }

        public bool CanOpen(string path) =>
            extensions.Length == 0 || extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

        public IEnumerable<string> GetExtensions() => extensions;

        public IImageFormatDecoder CreateDecoder()
        {
            CreatedDecoders++;
            return new Decoder(this);
        }

        private sealed class Decoder(FakeFormat format) : IImageFormatDecoder
        {
            public LoadedImage? Load(string path, ImageLoadContext context)
            {
                format._loaded.Add(path);
                return null;
            }

            public DecodedImageUpload DecodeThumbnail(string path, int maximumDimension, CancellationToken cancellationToken)
            {
                format._loaded.Add(path);
                return DecodedImageUpload.Allocate(maximumDimension, 1, DecodedImage.GetStride(maximumDimension));
            }

            public IImageExport OpenExport(string path, CancellationToken cancellationToken) =>
                throw new NotSupportedException();

            public void Dispose() => format.DisposedDecoders++;
        }
    }
}
