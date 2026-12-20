using System.Buffers.Binary;
using System.Text;
using Dameview.Imaging.Decoding;
using Vortice.WIC;

namespace Dameview.Tests.Imaging;

[TestClass]
public sealed class WicDetailsTests
{
    [TestMethod]
    public void ReadsPngCommentsFromPlainAndInternationalTextChunks()
    {
        string path = WriteFile(".png", TestPng.Create(
            [0, 0, 0],
            ("tEXt", [.. "Comment\0"u8, .. "plain"u8]),
            ("tEXt", [.. "Software\0"u8, .. "ignored"u8]),
            ("tEXt", [.. "prompt\0"u8, .. "{\"1\": {}}"u8]),
            ("iTXt", [.. "Comment\0"u8, 0, 0, .. "en\0"u8, .. "Kommentar\0"u8, .. "ünïcode"u8])));
        try
        {
            using var factory = new IWICImagingFactory2();

            CollectionAssert.AreEqual(
                new[] { "plain", "ünïcode" },
                WicDetails.Read(factory, path).Comments);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void FileWicCannotReadHasNoDetails()
    {
        string path = WriteFile(".svg", "<svg xmlns=\"http://www.w3.org/2000/svg\"/>"u8.ToArray());
        try
        {
            using var factory = new IWICImagingFactory2();

            var details = WicDetails.Read(factory, path);

            Assert.IsEmpty(details.Comments);
            Assert.IsNull(details.ColorProfile);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void ColorProfileIsNamedByTheEmbeddedProfile()
    {
        string path = WriteFile(".png", TestPng.Create(
            [0, 0, 0],
            ("iCCP", [.. "icc\0"u8, 0, .. TestPng.Compress(Profile(TextDescription("Display P3")))])));
        try
        {
            using var factory = new IWICImagingFactory2();

            Assert.AreEqual("Display P3", WicDetails.Read(factory, path).ColorProfile);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void ProfileNameIsReadFromEitherVersionOfTheDescription()
    {
        Assert.AreEqual("Display P3", IccProfile.ReadDescription(Profile(TextDescription("Display P3"))));
        Assert.AreEqual("Adobe RGB (1998)", IccProfile.ReadDescription(Profile(LocalizedDescription("Adobe RGB (1998)"))));
        Assert.IsNull(IccProfile.ReadDescription(new byte[64]));
    }

    // A display profile header followed by a tag table holding only the description.
    private static byte[] Profile(byte[] description)
    {
        const int TagOffset = 128 + 4 + 12;
        byte[] profile = new byte[TagOffset + description.Length];
        BinaryPrimitives.WriteInt32BigEndian(profile, profile.Length);
        BinaryPrimitives.WriteInt32BigEndian(profile.AsSpan(8), 0x02100000);
        "mntrRGB XYZ "u8.CopyTo(profile.AsSpan(12));
        "acsp"u8.CopyTo(profile.AsSpan(36));
        BinaryPrimitives.WriteInt32BigEndian(profile.AsSpan(128), 1);
        "desc"u8.CopyTo(profile.AsSpan(132));
        BinaryPrimitives.WriteInt32BigEndian(profile.AsSpan(136), TagOffset);
        BinaryPrimitives.WriteInt32BigEndian(profile.AsSpan(140), description.Length);
        description.CopyTo(profile, TagOffset);
        return profile;
    }

    private static byte[] TextDescription(string name)
    {
        byte[] tag = [.. "desc"u8, 0, 0, 0, 0, 0, 0, 0, 0, .. Encoding.ASCII.GetBytes(name + "\0")];
        BinaryPrimitives.WriteInt32BigEndian(tag.AsSpan(8), name.Length + 1);
        return tag;
    }

    private static byte[] LocalizedDescription(string name)
    {
        byte[] text = Encoding.BigEndianUnicode.GetBytes(name);
        byte[] tag = [.. "mluc"u8, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 12, .. "enUS"u8, 0, 0, 0, 0, 0, 0, 0, 28, .. text];
        BinaryPrimitives.WriteInt32BigEndian(tag.AsSpan(20), text.Length);
        return tag;
    }

    private static string WriteFile(string extension, byte[] contents)
    {
        string path = Path.Combine(Path.GetTempPath(), $"Dameview.Comments.{Guid.NewGuid():N}{extension}");
        File.WriteAllBytes(path, contents);
        return path;
    }
}
