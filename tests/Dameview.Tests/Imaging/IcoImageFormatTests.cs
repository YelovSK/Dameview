using System.Runtime.InteropServices;
using Dameview.Imaging;
using Dameview.Imaging.Decoding;
using Dameview.Imaging.Loading;
using Vortice.WIC;

namespace Dameview.Tests.Imaging;

[TestClass]
public sealed class IcoImageFormatTests
{
    private const uint Red = 0xFFFF0000;
    private const uint Green = 0xFF00FF00;

    [TestMethod]
    public void ShowsTheLargestImage()
    {
        byte[] icon = CreateIcon(
            (16, 32, CreateBitmap(16, Red)),
            (48, 32, CreateBitmap(48, Green)),
            (32, 32, CreateBitmap(32, Red)));

        AssertDecodes(icon, 48, Green);
    }

    [TestMethod]
    public void PrefersMoreColoursAmongEquallyLargeImages()
    {
        byte[] icon = CreateIcon(
            (16, 8, CreateBitmap(16, Red)),
            (16, 32, CreateBitmap(16, Green)),
            (16, 4, CreateBitmap(16, Red)));

        AssertDecodes(icon, 16, Green);
    }

    [TestMethod]
    public void ReadsPalettePngsLargerThanTheDirectoryCanExpress()
    {
        byte[] icon = CreateIcon(
            (256, 32, CreateBitmap(256, Red)),
            (256, 32, CreatePalettePng(600, Green)));

        AssertDecodes(icon, 600, Green, expectedThumbnailSize: 512);
    }

    [TestMethod]
    public void OpensAnotherFormatNamedAsAnIcon() => AssertDecodes(CreatePalettePng(20, Green), 20, Green);

    [TestMethod]
    public void RejectsIconsWithoutReadableImages()
    {
        byte[] truncated = CreateIcon((16, 32, CreateBitmap(16, Red)))[..100];

        Assert.ThrowsExactly<InvalidDataException>(() => IconFile.ExtractBestImage(CreateIcon()));
        Assert.ThrowsExactly<InvalidDataException>(() => IconFile.ExtractBestImage(truncated));
    }

    private static void AssertDecodes(byte[] file, int size, uint color, int? expectedThumbnailSize = null)
    {
        string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.ICO");
        File.WriteAllBytes(path, file);
        try
        {
            using IImageFormatDecoder decoder = ImageFormats.CreateDefault().CreateDecoder();
            using LoadedImage? loaded = decoder.Load(path, new FakeLoadContext());
            using DecodedImageUpload thumbnail = decoder.DecodeThumbnail(path, 512, CancellationToken.None);
            using IImageExport export = decoder.OpenExport(path, CancellationToken.None);

            if (loaded is not DecodedImageUpload image)
            {
                Assert.Fail("The icon was not loaded as a still image.");
                return;
            }

            Assert.AreEqual((size, size), (image.Width, image.Height));
            Assert.AreEqual(color, MemoryMarshal.Read<uint>(image.Span));
            Assert.AreEqual(expectedThumbnailSize ?? size, thumbnail.Width);
            Assert.AreEqual(color, MemoryMarshal.Read<uint>(thumbnail.Span));
            byte[] row = new byte[export.Width * 4];
            export.CopyRow(0, row);
            Assert.AreEqual(color, MemoryMarshal.Read<uint>(row));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static byte[] CreateIcon(params (int Size, ushort BitsPerPixel, byte[] Data)[] images)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write((ushort)0);
        writer.Write((ushort)1);
        writer.Write((ushort)images.Length);
        int offset = 6 + (16 * images.Length);
        foreach ((int size, ushort bitsPerPixel, byte[] data) in images)
        {
            writer.Write((byte)size);
            writer.Write((byte)size);
            writer.Write((ushort)0);
            writer.Write((ushort)1);
            writer.Write(bitsPerPixel);
            writer.Write(data.Length);
            writer.Write(offset);
            offset += data.Length;
        }

        foreach ((_, _, byte[] data) in images)
        {
            writer.Write(data);
        }

        return stream.ToArray();
    }

    private static byte[] CreateBitmap(int size, uint color)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(40);
        writer.Write(size);
        // The height covers the transparency mask as well.
        writer.Write(size * 2);
        writer.Write((ushort)1);
        writer.Write((ushort)32);
        writer.Write(new byte[24]);
        for (int pixel = 0; pixel < size * size; pixel++)
        {
            writer.Write(color);
        }

        writer.Write(new byte[(size + 31) / 32 * 4 * size]);
        return stream.ToArray();
    }

    private static byte[] CreatePalettePng(int size, uint color)
    {
        using var output = new MemoryStream();
        using var factory = new IWICImagingFactory2();
        using IWICPalette palette = factory.CreatePalette();
        palette.InitializeCustom([color], 1);
        using (IWICBitmapEncoder encoder = factory.CreateEncoder(ContainerFormat.Png, output))
        using (IWICBitmapFrameEncode frame = encoder.CreateNewFrame(out _))
        {
            frame.Initialize();
            frame.SetSize((uint)size, (uint)size);
            Guid format = PixelFormat.Format8bppIndexed;
            frame.SetPixelFormat(ref format);
            Assert.AreEqual(PixelFormat.Format8bppIndexed, format);
            frame.SetPalette(palette);
            frame.WritePixels((uint)size, (uint)size, new byte[size * size]);
            frame.Commit();
            encoder.Commit();
        }

        return output.ToArray();
    }
}
