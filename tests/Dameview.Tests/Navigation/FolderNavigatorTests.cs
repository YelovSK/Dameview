using Dameview.Navigation;

namespace Dameview.Tests.Navigation;

[TestClass]
public sealed class FolderNavigatorTests
{
    [TestMethod]
    public void MovesInNameOrderAndWrapsAround()
    {
        var directory = new FolderFiles();
        string first = directory.CreateFile("a.jpg", 1);
        string middle = directory.CreateFile("b.jpg", 1);
        string last = directory.CreateFile("c.jpg", 1);

        var navigator = new FolderNavigator();
        navigator.SetCurrent(middle);
        navigator.ReplaceFiles(directory.Files);

        Assert.AreEqual(middle, navigator.CurrentEntry!.FullName);
        Assert.AreEqual(last, navigator.GetRelativePaths([1]).Single());
        Assert.AreEqual(first, navigator.GetRelativePaths([-1]).Single());

        navigator.SetCurrent(last);
        Assert.AreEqual(first, navigator.GetRelativePaths([1]).Single());
    }

    [TestMethod]
    public void RelativePathsWrapAroundWithoutTheCurrentFileOrRepeats()
    {
        var directory = new FolderFiles();
        string first = directory.CreateFile("a.jpg", 1);
        string middle = directory.CreateFile("b.jpg", 1);
        string last = directory.CreateFile("c.jpg", 1);

        var navigator = new FolderNavigator();
        navigator.SetCurrent(middle);
        navigator.ReplaceFiles(directory.Files);

        CollectionAssert.AreEqual(
            new[] { last, first },
            navigator.GetRelativePaths([1, -1, 2, 3, 4]));
    }

    [TestMethod]
    public void NameFilterSkipsNonMatchesButKeepsTheCurrentFile()
    {
        var directory = new FolderFiles();
        string catA = directory.CreateFile("cat-a.jpg", 1);
        string dog = directory.CreateFile("dog.jpg", 1);
        string catB = directory.CreateFile("CAT-b.jpg", 1);

        var navigator = new FolderNavigator();
        navigator.SetCurrent(dog);
        navigator.ReplaceFiles(directory.Files);
        navigator.NameFilter = "cat";

        Assert.AreEqual(dog, navigator.CurrentEntry!.FullName);
        CollectionAssert.AreEqual(new[] { catA, catB }, navigator.GetFiles().Select(file => file.FullName).ToArray());
        CollectionAssert.AreEqual(new[] { catA, catB }, navigator.GetRelativePaths([1, -1, 2]));
        Assert.AreEqual(catA, navigator.MoveToNextPath());
        Assert.AreEqual(catB, navigator.MoveToNextPath());

        navigator.NameFilter = "bird";
        Assert.IsNull(navigator.MoveToNextPath());
        Assert.AreEqual(catB, navigator.CurrentEntry!.FullName);
    }

    [TestMethod]
    public void ChangingSortKeepsTheCurrentFileSelected()
    {
        var directory = new FolderFiles();
        string smaller = directory.CreateFile("a.jpg", 1);
        string larger = directory.CreateFile("b.jpg", 10);

        var navigator = new FolderNavigator();
        navigator.SetCurrent(smaller);
        navigator.ReplaceFiles(directory.Files);
        navigator.SetSort(FolderSort.SizeLargest);

        Assert.AreEqual(larger, navigator.GetRelativePaths([-1]).Single());
    }

    [TestMethod]
    public void LoadedFileIsNavigableEvenWhenItsExtensionWasNotPredicted()
    {
        var directory = new FolderFiles();
        string predicted = directory.CreateFile("a.jpg", 1);
        string loaded = directory.CreateFile("b.unknown", 1);

        var navigator = new FolderNavigator();
        navigator.SetCurrent(loaded);
        navigator.ReplaceFiles(directory.Files);

        Assert.IsNull(navigator.CurrentEntry);
        CollectionAssert.AreEqual(new[] { predicted }, navigator.GetFiles().Select(file => file.FullName).ToArray());
        Assert.AreEqual(predicted, navigator.MoveToNextPath());
        Assert.AreEqual(predicted, navigator.CurrentEntry!.FullName);
        Assert.AreEqual(loaded, navigator.MoveToNextPath());
        Assert.IsNull(navigator.CurrentEntry);
    }

    [TestMethod]
    public void MovingRepeatedlyAdvancesTheSelectionImmediately()
    {
        var directory = new FolderFiles();
        string first = directory.CreateFile("a.jpg", 1);
        string middle = directory.CreateFile("b.jpg", 1);
        string last = directory.CreateFile("c.jpg", 1);
        var navigator = new FolderNavigator();
        navigator.SetCurrent(first);
        navigator.ReplaceFiles(directory.Files);

        Assert.AreEqual(middle, navigator.MoveToNextPath());
        Assert.AreEqual(last, navigator.MoveToNextPath());
        Assert.AreEqual(first, navigator.MoveToNextPath());
        Assert.AreEqual(last, navigator.MoveToPreviousPath());
    }

    [TestMethod]
    public void BatchesMergeIntoSortOrderAndReplaceTheStandInForTheCurrentFile()
    {
        const string first = @"C:\images\a.jpg";
        const string current = @"C:\images\sub\b.jpg";
        const string nested = @"C:\images\z\c.jpg";
        const string last = @"C:\images\d.jpg";
        var navigator = new FolderNavigator();
        navigator.SetCurrent(current);

        navigator.AddFiles([Entry(nested), Entry(first)]);
        Assert.IsNull(navigator.CurrentEntry);
        navigator.AddFiles([Entry(last), Entry(current)]);

        CollectionAssert.AreEqual(
            new[] { first, current, nested, last },
            navigator.GetFiles().Select(file => file.FullName).ToArray());
        Assert.AreEqual(current, navigator.CurrentEntry!.FullName);
        Assert.AreEqual(nested, navigator.GetRelativePaths([1]).Single());
        Assert.AreEqual(first, navigator.GetRelativePaths([-1]).Single());
    }

    [TestMethod]
    public void ReplacingFilesMovesPastRemovedFilesInTheOldOrder()
    {
        const string first = @"C:\images\a.jpg";
        const string current = @"C:\images\b.jpg";
        const string removed = @"C:\images\c.jpg";
        const string last = @"C:\images\d.jpg";
        var navigator = new FolderNavigator();
        navigator.SetCurrent(current);
        navigator.ReplaceFiles([Entry(first), Entry(current), Entry(removed), Entry(last)]);

        Assert.AreEqual(last, navigator.ReplaceFiles([Entry(first), Entry(last)]));
        Assert.AreEqual(last, navigator.CurrentEntry!.FullName);
        Assert.IsNull(navigator.ReplaceFiles([Entry(first), Entry(last)]));
    }

    [TestMethod]
    public void ReplacingFilesKeepsACurrentFileTheyNeverListed()
    {
        const string listed = @"C:\images\a.jpg";
        const string unlisted = @"C:\images\b.unknown";
        var navigator = new FolderNavigator();
        navigator.SetCurrent(unlisted);

        Assert.IsNull(navigator.ReplaceFiles([Entry(listed)]));
        Assert.AreEqual(listed, navigator.MoveToNextPath());
        Assert.AreEqual(unlisted, navigator.MoveToNextPath());
    }

    private static FolderEntry Entry(string path) => new(path, 1, default, default);

    private sealed class FolderFiles
    {
        internal const string Path = @"C:\virtual-images";
        internal List<FolderEntry> Files { get; } = [];

        internal string CreateFile(string name, int size)
        {
            string path = System.IO.Path.Combine(Path, name);
            if (name.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase))
            {
                Files.Add(new FolderEntry(path, size, default, default));
            }

            return path;
        }

    }
}
