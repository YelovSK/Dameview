using Dameview.Viewing;

namespace Dameview.Tests.Viewing;

[TestClass]
public sealed class ViewerPaneTests
{
    [TestMethod]
    public void TabReportsDisposalOnce()
    {
        ViewerTab tab = TestTabs.Create();
        int disposalCount = 0;
        tab.Disposed += _ => disposalCount++;

        tab.Dispose();
        tab.Dispose();

        Assert.AreEqual(1, disposalCount);
    }

    [TestMethod]
    public void AddedTabDoesNotReplaceTheActiveTab()
    {
        ViewerTab first = TestTabs.Create();
        using var pane = new ViewerPane(first);
        ViewerTab second = TestTabs.Create();

        pane.AddTab(second);

        Assert.AreEqual(2, pane.Count);
        Assert.AreSame(first, pane.ActiveTab);

        pane.SelectRelativeTab(1);

        Assert.AreSame(second, pane.ActiveTab);
        pane.SelectRelativeTab(1);
        Assert.AreSame(first, pane.ActiveTab);
    }

    [TestMethod]
    public void ClosingAnEarlierTabKeepsTheActiveTabAndDisposesTheClosedTab()
    {
        ViewerTab first = TestTabs.Create();
        using var pane = new ViewerPane(first);
        ViewerTab second = TestTabs.Create();
        pane.AddTab(second);
        pane.SelectTab(1);

        Assert.IsTrue(pane.CloseTab(0));

        Assert.AreEqual(1, pane.Count);
        Assert.AreEqual(0, pane.ActiveIndex);
        Assert.AreSame(second, pane.ActiveTab);
        Assert.ThrowsExactly<ObjectDisposedException>(() => first.Session.OpenImage(@"C:\first\other.png"));
        Assert.IsFalse(pane.CloseTab(pane.ActiveIndex));
    }

    [TestMethod]
    public void OnlyTheActiveSessionForwardsStateChanges()
    {
        ViewerTab first = TestTabs.Create();
        using var pane = new ViewerPane(first);
        ViewerTab second = TestTabs.Create();
        pane.AddTab(second);
        pane.SelectTab(1);
        int changes = 0;
        pane.ActiveSessionStateChanged += () => changes++;

        first.Session.OpenImage(@"C:\first\other.png");
        Assert.AreEqual(0, changes);

        second.Session.OpenImage(@"C:\second\other.png");
        Assert.AreEqual(1, changes);
    }

    [TestMethod]
    public void TabsChangeOnlyWhenATabsPathDoes()
    {
        ViewerTab tab = TestTabs.Create();
        using var pane = new ViewerPane(tab);
        int stateChanges = 0;
        int tabChanges = 0;
        pane.ActiveSessionStateChanged += () => stateChanges++;
        pane.TabPathChanged += () => tabChanges++;

        tab.Session.OpenImage(@"C:\first\image.png");
        Assert.AreEqual(1, tabChanges);

        int stateChangesBefore = stateChanges;
        tab.Session.OpenImage(@"C:\first\image.png");
        Assert.IsTrue(stateChanges > stateChangesBefore, "Reopening the same image still changes the session's state.");
        Assert.AreEqual(1, tabChanges);
    }
}
