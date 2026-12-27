using System.Text;
using Dameview.Imaging;
using Dameview.Imaging.Loading;
using Dameview.Rendering;

namespace Dameview.Tests.Imaging;

[TestClass]
public sealed class SvgImageFormatTests
{
    [TestMethod]
    [DataRow("viewBox='0 0 24 12'", 24, 12)]
    [DataRow("width='32px' viewBox='-2 -2 24 12'", 32, 16)]
    [DataRow("height='24' viewBox='0 0 16 8'", 48, 24)]
    [DataRow("width='100%' height='100%' viewBox='0,0,3,7'", 3, 7)]
    [DataRow("width='50' height='20'", 50, 20)]
    [DataRow("width='210mm' height='297mm' viewBox='0 0 210 297'", 794, 1123)]
    [DataRow("width='1in' height='2.54cm'", 96, 96)]
    [DataRow("width='72pt' height='6pc'", 96, 96)]
    [DataRow("width='25.4mm' viewBox='0 0 2 1'", 96, 48)]
    [DataRow("", 300, 150)]
    public void ResolvesCanvasSize(string attributes, int width, int height)
    {
        SvgImage image = SvgImageFormat.Parse(Encoding.UTF8.GetBytes($"<svg {attributes}/>"), CancellationToken.None);
        Assert.AreEqual(width, image.Width);
        Assert.AreEqual(height, image.Height);
    }

    [TestMethod]
    public void RejectsMalformedDocuments()
    {
        Assert.ThrowsExactly<InvalidDataException>(() => SvgImageFormat.Parse("<svg><path>"u8.ToArray(), CancellationToken.None));
        Assert.ThrowsExactly<InvalidDataException>(() => SvgImageFormat.Parse("<html/>"u8.ToArray(), CancellationToken.None));
        Assert.ThrowsExactly<InvalidDataException>(() => SvgImageFormat.Parse("<svg width='0'/>"u8.ToArray(), CancellationToken.None));
        Assert.ThrowsExactly<InvalidDataException>(() => SvgImageFormat.Parse("<svg viewBox='0 0 0 2'/>"u8.ToArray(), CancellationToken.None));
        Assert.ThrowsExactly<InvalidDataException>(() => SvgImageFormat.Parse("<svg xmlns='urn:other'/>"u8.ToArray(), CancellationToken.None));
    }

    [TestMethod]
    public void AdjacentTilesResolveSubpixelFeaturesInDocumentCoordinates()
    {
        SvgImage image = SvgImageFormat.Parse("""
            <svg xmlns="http://www.w3.org/2000/svg" width="1" height="1">
              <rect x="49.9755859375%" width="0.048828125%" height="100%" fill="red"/>
            </svg>
            """u8.ToArray(), CancellationToken.None);
        using var rasterizer = new SvgRasterizer();
        using var source = new SvgImageTileSource(image, rasterizer.RenderFitted(image, 16, CancellationToken.None));
        Assert.IsTrue(source.MinimumLevel <= -12);
        using IImageTileDecoder decoder = source.CreateTileDecoder();
        var left = new ImageTile(1024, 0, 1024, 1024, -12);
        ImageTile right = left with { X = 2048 };
        using DecodedImageUpload first = decoder.DecodeTile(left, CancellationToken.None);
        using DecodedImageUpload second = decoder.DecodeTile(right, CancellationToken.None);
        Assert.AreEqual(0, first.Span[first.Stride - 5]);
        Assert.AreEqual(255, first.Span[first.Stride - 1]);
        Assert.AreEqual(255, second.Span[3]);
        Assert.AreEqual(0, second.Span[7]);
        Assert.ThrowsExactly<OperationCanceledException>(() => decoder.DecodeTile(right, new CancellationToken(true)));
    }

    [TestMethod]
    public void PhysicalCanvasScalesTheViewBoxForExport()
    {
        SvgImage image = SvgImageFormat.Parse("""
            <svg xmlns="http://www.w3.org/2000/svg" width="25.4mm" height="25.4mm" viewBox="0 0 10 10">
                <rect x="5" y="5" width="5" height="5" fill="red"/>
            </svg>
            """u8.ToArray(), CancellationToken.None);
        using var rasterizer = new SvgRasterizer();
        using var export = new PremultipliedExport(rasterizer.Render(image, image.Width, image.Height, CancellationToken.None));
        Assert.AreEqual(96, export.Width);
        byte[] row = new byte[96 * 4];
        export.CopyRow(80, row);
        Assert.AreEqual(0, row[3]);
        Assert.AreEqual(255, row[(80 * 4) + 2]);
    }

    [TestMethod]
    [DataRow(100000, 50000, 512, 256)]
    [DataRow(8, 16, 256, 512)]
    [DataRow(1, 100000, 1, 512)]
    public void ThumbnailFitsTheRequestedBoxEvenWhenTheCanvasExceedsTextureLimits(
        int width, int height, int expectedWidth, int expectedHeight)
    {
        using IImageFormatDecoder decoder = ImageFormats.CreateDefault().CreateDecoder();
        string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.svg");
        try
        {
            File.WriteAllText(path, $"""
                <svg xmlns="http://www.w3.org/2000/svg" width="{width}" height="{height}">
                  <rect width="100%" height="50%" fill="red"/>
                </svg>
                """);
            using DecodedImageUpload pixels = decoder.DecodeThumbnail(path, 512, CancellationToken.None);
            Assert.AreEqual(expectedWidth, pixels.Width);
            Assert.AreEqual(expectedHeight, pixels.Height);
            Assert.AreEqual(255, pixels.Span[2]);
            Assert.AreEqual(0, pixels.Span[((pixels.Height - 1) * pixels.Stride) + 3]);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void CancelledThumbnailDoesNotOpenTheFile()
    {
        using IImageFormatDecoder decoder = ImageFormats.CreateDefault().CreateDecoder();
        var cancelled = new CancellationToken(canceled: true);
        Assert.ThrowsExactly<OperationCanceledException>(() => decoder.DecodeThumbnail("missing.svg", 512, cancelled));
        Assert.ThrowsExactly<OperationCanceledException>(() => decoder.DecodeThumbnail("missing.png", 512, cancelled));
    }

    [TestMethod]
    public void LoadsAndExportsUsingTheDefaultRegistry()
    {
        using IImageFormatDecoder decoder = ImageFormats.CreateDefault().CreateDecoder();
        string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.SVG");
        Assert.IsNull(decoder.Load(path, new FakeLoadContext(_ => false)));
        try
        {
            File.WriteAllText(path, """
                <svg xmlns="http://www.w3.org/2000/svg" width="2px" height="1px">
                  <rect width="1" height="1" fill="#ff0000" fill-opacity="0.5"/>
                </svg>
                """);
            using LoadedImage? loaded = decoder.Load(path, new FakeLoadContext());
            Assert.IsTrue(loaded is TiledImageRepresentation { Source: SvgImageTileSource });
            using DecodedImageUpload thumbnail = decoder.DecodeThumbnail(path, 64, CancellationToken.None);
            Assert.AreEqual(64, thumbnail.Width);
            Assert.AreEqual(32, thumbnail.Height);
            Assert.IsTrue(thumbnail.Span[3] is 127 or 128);
            Assert.AreEqual(thumbnail.Span[3], thumbnail.Span[2]);
            Assert.AreEqual(0, thumbnail.Span[(63 * 4) + 3]);

            using IImageExport export = decoder.OpenExport(path, CancellationToken.None);
            Assert.AreEqual(2, export.Width);
            Assert.AreEqual(1, export.Height);
            byte[] row = new byte[8];
            export.CopyRow(0, row);
            Assert.AreEqual(255, row[2]);
            Assert.IsTrue(row[3] is 127 or 128);
            Assert.AreEqual(0, row[7]);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
