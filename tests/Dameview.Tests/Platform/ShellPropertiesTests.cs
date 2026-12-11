using Dameview.Win32;

namespace Dameview.Tests.Platform;

[TestClass]
public sealed class ShellPropertiesTests
{
    [TestMethod]
    public void PropertiesComeBackFormattedAndMissingOnesAsNull()
    {
        string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.txt");
        File.WriteAllText(path, "properties");
        try
        {
            using var queue = new ComWorkerQueue<object?>("test", 1, () => null);
            (string? modified, string? aperture) = queue.Enqueue((_, _) => ShellProperties.Read(path, properties => (
                properties.Get("System.DateModified"),
                properties.Get("System.Photo.FNumber")))).GetAwaiter().GetResult();

            Assert.IsFalse(string.IsNullOrEmpty(modified), "Every file has a modified date.");
            Assert.IsNull(aperture, "A text file has no aperture.");
        }
        finally
        {
            File.Delete(path);
        }
    }
}
