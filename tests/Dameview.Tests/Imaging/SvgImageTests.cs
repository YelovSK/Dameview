using Dameview.Imaging;
using Dameview.Imaging.Decoding;
using Dameview.Imaging.Loading;
using Dameview.Win32;
using SharpGen.Runtime;

namespace Dameview.Tests.Imaging;

[TestClass]
public sealed class SvgImageTests
{
    [TestMethod]
    public void OpensAnUppercaseExtensionAndPreservesTransparency()
    {
        using var sample = new SvgFile(
            "width=\"6\" height=\"4\"",
            """<rect width="3" height="4" fill="#ff0000" opacity="0.5"/>""");
        using var decoder = new ImageDecoder();
        Assert.IsTrue(decoder.GetProbablySupportedExtensions().Contains(".SVG"));

        using IOpenedImage opened = decoder.Open(sample.Path);
        Assert.AreEqual(new ImageInfo(6, 4, 1, CanTile: false), opened.Info);
        using DecodedImageUpload pixels = opened.DecodeUpload();
        Assert.AreEqual((byte)0, pixels.Span[0]);
        Assert.AreEqual((byte)0, pixels.Span[1]);
        Assert.IsInRange((byte)127, (byte)128, pixels.Span[2]);
        Assert.AreEqual(pixels.Span[2], pixels.Span[3]);
        Assert.AreEqual((byte)0, pixels.Span[(5 * 4) + 3]);

        using ClipboardBitmap clipboard = decoder.DecodeClipboardBitmap(sample.Path);
        Span<byte> row = clipboard.GetRow(0);
        Assert.AreEqual((byte)255, row[2]);
        Assert.IsInRange((byte)127, (byte)128, row[3]);
        Assert.AreEqual((byte)0, row[(5 * 4) + 3]);
    }

    [TestMethod]
    [DataRow("viewBox=\"10 20 60 40\"", 60, 40)]
    [DataRow("width=\"30\" viewBox=\"10 20 60 40\"", 30, 20)]
    [DataRow("width=\"100%\" height=\"100%\" viewBox=\"10 20 60 40\"", 60, 40)]
    [DataRow("width=\"90px\" height=\"60px\" viewBox=\"10 20 60 40\"", 90, 60)]
    public void ResolvesTheViewportFromDimensionsAndViewBox(string attributes, int width, int height)
    {
        using var sample = new SvgFile(attributes,
            """<rect x="10" y="20" width="60" height="40" fill="#ff0000"/>""");
        using var decoder = new ImageDecoder();
        using IOpenedImage opened = decoder.Open(sample.Path);
        Assert.AreEqual((width, height), (opened.Info.Width, opened.Info.Height));

        using DecodedImageUpload pixels = opened.DecodeUpload();
        Assert.AreEqual((byte)255, pixels.Span[3]);
        Assert.AreEqual((byte)255, pixels.Span[((height - 1) * pixels.Stride) + ((width - 1) * 4) + 3]);
    }

    [TestMethod]
    public void LargeSvgUsesBoundedBitmapsForTheViewerAndGallery()
    {
        using var sample = new SvgFile(
            "width=\"8192\" height=\"1024\"",
            """<rect width="8192" height="1024" fill="#ff0000"/>""");
        using var decoder = new ImageDecoder();
        using IOpenedImage opened = decoder.Open(sample.Path);
        var representationPolicy = new ImageRepresentationPolicy(maximumBitmapDimension: 16384);
        Assert.AreEqual(ImageRepresentationKind.Static, representationPolicy.Select(opened.Info, false, 1));
        using DecodedImageUpload pixels = opened.DecodeUpload();
        Assert.AreEqual((4096, 512), (pixels.Width, pixels.Height));
        Assert.AreEqual((byte)255, pixels.Span[(511 * pixels.Stride) + (4095 * 4) + 3]);

        using DecodedImageUpload thumbnail = decoder.DecodeThumbnail(sample.Path, CancellationToken.None)!;
        Assert.AreEqual((512, 64), (thumbnail.Width, thumbnail.Height));
        Assert.AreEqual((byte)255, thumbnail.Span[(63 * thumbnail.Stride) + (511 * 4) + 3]);
    }

    [TestMethod]
    public void MalformedSvgDoesNotPreventTheNextImageFromLoading()
    {
        using var sample = new SvgFile("", "<rect>");
        using var decoder = new ImageDecoder();
        Assert.ThrowsExactly<SharpGenException>(() => decoder.Open(sample.Path));

        File.WriteAllText(sample.Path, """<svg xmlns="http://www.w3.org/2000/svg" width="1" height="1"/>""");
        using IOpenedImage opened = decoder.Open(sample.Path);
        using DecodedImageUpload pixels = opened.DecodeUpload();
        Assert.AreEqual((byte)0, pixels.Span[3]);
    }

    private sealed class SvgFile : IDisposable
    {
        internal SvgFile(string attributes, string contents)
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"Dameview.{Guid.NewGuid():N}.SVG");
            File.WriteAllText(Path, $"""<svg xmlns="http://www.w3.org/2000/svg" {attributes}>{contents}</svg>""");
        }

        internal string Path { get; }

        public void Dispose() => File.Delete(Path);
    }
}
