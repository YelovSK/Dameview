using Dameview.Imaging.Decoding;
using Vortice.WIC;

namespace Dameview.Tests.Imaging;

[TestClass]
public sealed class WicCommentsTests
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
                WicComments.Read(factory, path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void FileWicCannotReadHasNoComments()
    {
        string path = WriteFile(".svg", "<svg xmlns=\"http://www.w3.org/2000/svg\"/>"u8.ToArray());
        try
        {
            using var factory = new IWICImagingFactory2();

            Assert.IsEmpty(WicComments.Read(factory, path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static string WriteFile(string extension, byte[] contents)
    {
        string path = Path.Combine(Path.GetTempPath(), $"Dameview.Comments.{Guid.NewGuid():N}{extension}");
        File.WriteAllBytes(path, contents);
        return path;
    }
}
