using Dameview.Viewing;

namespace Dameview.Tests.Viewing;

[TestClass]
public sealed class ViewerPaneTests
{
    [TestMethod]
    public void TabReportsDisposalOnce()
    {
        ViewerSession tab = TestTabs.Create();
        int disposalCount = 0;
        tab.Disposed += _ => disposalCount++;

        tab.Dispose();
        tab.Dispose();

        Assert.AreEqual(1, disposalCount);
    }

    [TestMethod]
    public void ClosingAnEarlierTabKeepsTheActiveTabAndDisposesTheClosedTab()
    {
        ViewerSession first = TestTabs.Create();
        using var pane = new ViewerPane(first);
        ViewerSession second = TestTabs.Create();
        pane.AddTab(second);
        pane.SelectTab(1);

        Assert.IsTrue(pane.CloseTab(0));

        Assert.AreEqual(1, pane.Count);
        Assert.AreEqual(0, pane.ActiveIndex);
        Assert.AreSame(second, pane.ActiveTab);
        Assert.ThrowsExactly<ObjectDisposedException>(() => first.OpenImage(@"C:\first\other.png"));
        Assert.IsFalse(pane.CloseTab(pane.ActiveIndex));
    }

    [TestMethod]
    public void OnlyTheActiveSessionForwardsStateChanges()
    {
        ViewerSession first = TestTabs.Create();
        using var pane = new ViewerPane(first);
        ViewerSession second = TestTabs.Create();
        pane.AddTab(second);
        pane.SelectTab(1);
        int changes = 0;
        pane.ActiveTabStateChanged += () => changes++;

        first.OpenImage(@"C:\first\other.png");
        Assert.AreEqual(0, changes);

        second.OpenImage(@"C:\second\other.png");
        Assert.AreEqual(1, changes);
    }

    [TestMethod]
    public void TabsChangeOnlyWhenATabsPathDoes()
    {
        ViewerSession tab = TestTabs.Create();
        using var pane = new ViewerPane(tab);
        int stateChanges = 0;
        int tabChanges = 0;
        pane.ActiveTabStateChanged += () => stateChanges++;
        pane.TabPathChanged += () => tabChanges++;

        tab.OpenImage(@"C:\first\image.png");
        Assert.AreEqual(1, tabChanges);

        int stateChangesBefore = stateChanges;
        tab.OpenImage(@"C:\first\image.png");
        Assert.IsTrue(stateChanges > stateChangesBefore, "Reopening the same image still changes the session's state.");
        Assert.AreEqual(1, tabChanges);
    }
}
