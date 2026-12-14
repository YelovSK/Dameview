using Dameview.Navigation;
using Dameview.Settings;

namespace Dameview.Tests.Settings;

[TestClass]
public sealed class FolderSortsFileTests
{
    private const string Parent = @"C:\Photos";
    private const string Child = @"C:\Photos\Trip";
    private const string Other = @"C:\Other";
    private readonly string _path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());

    [TestCleanup]
    public void Cleanup() => File.Delete(_path);

    [TestMethod]
    public void AnEditRefreshesOtherFoldersBeforeNotifyingSubscribersOnce()
    {
        var first = new FolderSortsFile(_path);
        var second = new FolderSortsFile(_path);
        first.Set(Parent, FolderSort.SizeLargest, includesSubfolders: true);
        int changes = 0;
        second.Changed += () =>
        {
            changes++;
            Assert.AreEqual(FolderSort.SizeLargest, second.Resolve(Child).Inherited?.Sort);
            Assert.AreEqual(FolderSort.NameDescending, second.Resolve(Other).Own);
        };

        second.Set(Other, FolderSort.NameDescending, includesSubfolders: false);

        Assert.AreEqual(1, changes);
        var reopened = new FolderSortsFile(_path);
        Assert.AreEqual(FolderSort.SizeLargest, reopened.Resolve(Child).Inherited?.Sort);
        Assert.AreEqual(FolderSort.NameDescending, reopened.Resolve(Other).Own);
    }

    [TestMethod]
    public void LastEditWinsAndAStaleInstanceCannotResurrectAForgottenSort()
    {
        var first = new FolderSortsFile(_path);
        first.Set(Parent, FolderSort.SizeLargest, includesSubfolders: true);
        var second = new FolderSortsFile(_path);
        first.Set(Parent, FolderSort.NameDescending, includesSubfolders: true);
        second.Set(Parent, FolderSort.TypeAscending, includesSubfolders: false);

        var reopened = new FolderSortsFile(_path);
        Assert.AreEqual(FolderSort.TypeAscending, reopened.Resolve(Parent).Own);
        Assert.IsNull(reopened.Resolve(Child).Inherited);

        first.Set(Parent, null, includesSubfolders: false);
        second.Set(Other, FolderSort.SizeSmallest, includesSubfolders: false);
        Assert.IsNull(second.Resolve(Parent).Own);
        Assert.IsNull(new FolderSortsFile(_path).Resolve(Parent).Own);
    }

    [TestMethod]
    public void ForgettingUsesTheLatestFileEvenIfTheInstanceHasNoLocalEntry()
    {
        var first = new FolderSortsFile(_path);
        var second = new FolderSortsFile(_path);
        first.Set(Child, FolderSort.SizeLargest, includesSubfolders: false);
        second.Set(Child, null, includesSubfolders: false);

        Assert.IsNull(new FolderSortsFile(_path).Resolve(Child).Own);
    }

    [TestMethod]
    public void ConcurrentEditsToDifferentFoldersSurvive()
    {
        Parallel.For(0, 16, index =>
        {
            var sorts = new FolderSortsFile(_path);
            sorts.Set($@"C:\{index}", FolderSort.SizeLargest, includesSubfolders: false);
        });

        var reopened = new FolderSortsFile(_path);
        for (int index = 0; index < 16; index++)
        {
            Assert.AreEqual(FolderSort.SizeLargest, reopened.Resolve($@"C:\{index}").Own);
        }
    }

    [TestMethod]
    public void FailedReadKeepsTheLocalEditWithoutReplacingTheFile()
    {
        var first = new FolderSortsFile(_path);
        var second = new FolderSortsFile(_path);
        first.Set(Parent, FolderSort.SizeLargest, includesSubfolders: true);

        using (var locked = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Delete))
        {
            second.Set(Other, FolderSort.NameAscending, includesSubfolders: false);
        }

        Assert.AreEqual(FolderSort.NameAscending, second.Resolve(Other).Own);
        var reopened = new FolderSortsFile(_path);
        Assert.AreEqual(FolderSort.SizeLargest, reopened.Resolve(Parent).Own);
        Assert.IsNull(reopened.Resolve(Other).Own);
    }
}
