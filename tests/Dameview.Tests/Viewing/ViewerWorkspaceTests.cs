using System.Drawing;
using Dameview.Imaging.Loading;
using Dameview.Navigation;
using Dameview.Viewing;

namespace Dameview.Tests.Viewing;

[TestClass]
public sealed class ViewerWorkspaceTests
{
    [TestMethod]
    public void NewTabKeepsTheExistingSessionActive()
    {
        using var workspace = new ViewerWorkspace(CreateTab);
        ViewerSession first = workspace.ActiveSession;
        first.Viewport.SetViewportSize(new Size(800, 600));
        first.Viewport.SetImageSize(new Size(1600, 1200));
        first.Viewport.SetActualSizeAt(new PointF(400, 300), first.Viewport.ImageCenter);

        workspace.OpenImageInNewTab(@"C:\second\image.png");

        Assert.AreEqual(2, workspace.ActivePane.Count);
        Assert.AreSame(first, workspace.ActiveSession);
        Assert.AreEqual(@"C:\second\image.png", workspace.ActivePane.Tabs[1].Session.State.RequestedPath);

        workspace.ActivePane.SelectRelativeTab(1);

        Assert.AreSame(workspace.ActivePane.Tabs[1].Session, workspace.ActiveSession);
        workspace.ActivePane.SelectRelativeTab(-1);
        Assert.AreEqual(ViewportMode.ActualSize, first.Viewport.Mode);
    }

    [TestMethod]
    public void ZoomStepReachesOpenTabsAndTabsOpenedLater()
    {
        using var workspace = new ViewerWorkspace(CreateTab);

        workspace.SetZoomStep(1.35);
        workspace.OpenImageInNewTab(@"C:\second\image.png");

        Assert.AreEqual(1.35, workspace.ActivePane.Tabs[0].Session.Viewport.ZoomStep);
        Assert.AreEqual(1.35, workspace.ActivePane.Tabs[1].Session.Viewport.ZoomStep);
    }

    [TestMethod]
    public void DuplicatingABackgroundTabCopiesItsImageRatherThanTheActiveOne()
    {
        using var workspace = new ViewerWorkspace(CreateTab);
        ViewerPane pane = workspace.ActivePane;
        ViewerTab background = pane.ActiveTab;
        background.Session.OpenImage(@"C:\first\image.png");
        workspace.OpenImageInNewTab(@"C:\second\image.png");
        workspace.SelectTab(pane, 1);

        workspace.DuplicateTab(background);

        Assert.AreEqual(3, pane.Count);
        Assert.AreEqual(2, pane.ActiveIndex);
        Assert.AreNotSame(background.Session, pane.ActiveSession);
        Assert.AreEqual(@"C:\first\image.png", pane.ActiveSession.State.RequestedPath);
    }

    [TestMethod]
    public void ClosingTheActiveTabSelectsTheRemainingTab()
    {
        using var workspace = new ViewerWorkspace(CreateTab);
        ViewerSession first = workspace.ActiveSession;
        workspace.OpenImageInNewTab(@"C:\second\image.png");
        workspace.ActivePane.SelectTab(1);

        Assert.IsTrue(workspace.CloseTab(workspace.ActivePane, workspace.ActivePane.ActiveIndex));
        Assert.AreEqual(1, workspace.ActivePane.Count);
        Assert.AreSame(first, workspace.ActiveSession);
        Assert.IsFalse(workspace.CloseTab(workspace.ActivePane, workspace.ActivePane.ActiveIndex));
    }

    [TestMethod]
    public void SplittingAPaneBuildsTheTreeAndCopiesTheCurrentImage()
    {
        using var workspace = new ViewerWorkspace(CreateTab);
        ViewerPane first = workspace.ActivePane;
        first.ActiveSession.OpenImage(@"C:\first\image.png");

        ViewerPane second = workspace.SplitPane(first, WorkspaceSplitOrientation.Horizontal);

        WorkspaceSplit split = Assert.IsInstanceOfType<WorkspaceSplit>(workspace.Root);
        Assert.AreEqual(WorkspaceSplitOrientation.Horizontal, split.Orientation);
        Assert.AreEqual(0.5f, split.Ratio);
        Assert.AreSame(first, split.First);
        Assert.AreSame(second, split.Second);
        Assert.AreSame(first, workspace.ActivePane);
        Assert.AreNotSame(first.ActiveSession, second.ActiveSession);
        Assert.AreEqual(first.ActiveSession.State.RequestedPath, second.ActiveSession.State.RequestedPath);
    }

    [TestMethod]
    public void SplittingANestedPaneCreatesARecursiveLayout()
    {
        using var workspace = new ViewerWorkspace(CreateTab);
        ViewerPane first = workspace.ActivePane;
        ViewerPane second = workspace.SplitPane(first, WorkspaceSplitOrientation.Horizontal);

        ViewerPane third = workspace.SplitPane(second, WorkspaceSplitOrientation.Vertical);

        WorkspaceSplit root = Assert.IsInstanceOfType<WorkspaceSplit>(workspace.Root);
        WorkspaceSplit nested = Assert.IsInstanceOfType<WorkspaceSplit>(root.Second);
        Assert.AreSame(first, root.First);
        Assert.AreSame(second, nested.First);
        Assert.AreSame(third, nested.Second);
        Assert.AreEqual(WorkspaceSplitOrientation.Vertical, nested.Orientation);
    }

    [TestMethod]
    public void LayoutChangesIdentifyOnlyANewlyOpeningSplit()
    {
        using var workspace = new ViewerWorkspace(CreateTab);
        var changes = new List<WorkspaceChange>();
        workspace.Changed += changes.Add;

        ViewerPane second = workspace.SplitPane(
            workspace.ActivePane,
            WorkspaceSplitOrientation.Horizontal);

        Assert.HasCount(1, changes);
        Assert.IsTrue(changes[0].LayoutChanged);
        Assert.AreSame(workspace.Root, changes[0].OpeningSplit);

        Assert.IsTrue(workspace.RemovePane(second));
        Assert.HasCount(2, changes);
        Assert.IsTrue(changes[1].LayoutChanged);
        Assert.IsNull(changes[1].OpeningSplit);
    }

    [TestMethod]
    public void BalancingPanesWeightsEverySplitByItsDescendantPaneCount()
    {
        using var workspace = new ViewerWorkspace(CreateTab);
        ViewerPane first = workspace.ActivePane;
        ViewerPane second = workspace.SplitPane(first, WorkspaceSplitOrientation.Horizontal);
        ViewerPane third = workspace.SplitPane(first, WorkspaceSplitOrientation.Vertical);
        workspace.SplitPane(first, WorkspaceSplitOrientation.Vertical);
        int ratioChanges = 0;
        workspace.Changed += change => ratioChanges += change.RatiosChanged ? 1 : 0;

        workspace.BalancePanes();

        WorkspaceSplit root = Assert.IsInstanceOfType<WorkspaceSplit>(workspace.Root);
        WorkspaceSplit left = Assert.IsInstanceOfType<WorkspaceSplit>(root.First);
        WorkspaceSplit nestedLeft = Assert.IsInstanceOfType<WorkspaceSplit>(left.First);
        Assert.AreSame(second, root.Second);
        Assert.AreSame(third, left.Second);
        Assert.AreEqual(0.75f, root.Ratio);
        Assert.AreEqual(2.0f / 3.0f, left.Ratio);
        Assert.AreEqual(0.5f, nestedLeft.Ratio);
        Assert.AreEqual(1, ratioChanges);
    }

    // Without balancing every new split halves its own parent; with it, three panes in a
    // right-leaning chain each take a third of the width.
    [TestMethod]
    [DataRow(false, 0.5f)]
    [DataRow(true, 2.0f / 3.0f)]
    public void SplittingTwiceDividesTheWidthAccordingToAutoBalance(bool autoBalance, float expectedRoot)
    {
        using var workspace = new ViewerWorkspace(CreateTab) { AutoBalancePanes = autoBalance };
        ViewerPane first = workspace.ActivePane;
        int ratioChanges = 0;
        workspace.Changed += change => ratioChanges += change.RatiosChanged ? 1 : 0;
        workspace.SplitPane(first, WorkspaceSplitOrientation.Horizontal);
        workspace.SplitPane(first, WorkspaceSplitOrientation.Horizontal);

        WorkspaceSplit root = Assert.IsInstanceOfType<WorkspaceSplit>(workspace.Root);
        WorkspaceSplit nested = Assert.IsInstanceOfType<WorkspaceSplit>(root.First);
        Assert.AreEqual(expectedRoot, root.Ratio);
        Assert.AreEqual(0.5f, nested.Ratio);

        // LayoutChanged already rebuilds from the root, so the split does not
        // additionally announce the ratios it just rewrote.
        Assert.AreEqual(0, ratioChanges);
    }

    [TestMethod]
    public void ClosingAPaneRebalancesTheRestWhenAutoBalanceIsEnabled()
    {
        using var workspace = new ViewerWorkspace(CreateTab) { AutoBalancePanes = true };
        ViewerPane first = workspace.ActivePane;
        workspace.SplitPane(first, WorkspaceSplitOrientation.Horizontal);
        ViewerPane third = workspace.SplitPane(first, WorkspaceSplitOrientation.Horizontal);

        Assert.IsTrue(workspace.RemovePane(third));

        // The two survivors split the width evenly again.
        WorkspaceSplit root = Assert.IsInstanceOfType<WorkspaceSplit>(workspace.Root);
        Assert.AreEqual(0.5f, root.Ratio);
    }

    [TestMethod]
    public void ClosingAPaneKeepsTheRatiosWhenAutoBalanceIsDisabled()
    {
        using var workspace = new ViewerWorkspace(CreateTab);
        ViewerPane first = workspace.ActivePane;
        workspace.SplitPane(first, WorkspaceSplitOrientation.Horizontal);
        ViewerPane third = workspace.SplitPane(first, WorkspaceSplitOrientation.Horizontal);
        WorkspaceSplit outer = Assert.IsInstanceOfType<WorkspaceSplit>(workspace.Root);
        outer.SetRatio(0.8f);

        Assert.IsTrue(workspace.RemovePane(third));

        WorkspaceSplit root = Assert.IsInstanceOfType<WorkspaceSplit>(workspace.Root);
        Assert.AreEqual(0.8f, root.Ratio, "The chosen ratio outlives the pane that was closed.");
    }

    [TestMethod]
    public void OptimizingPaneLayoutCanChangeTheSplitOrientation()
    {
        using var workspace = new ViewerWorkspace(CreateTab);
        workspace.SplitPane(workspace.ActivePane, WorkspaceSplitOrientation.Vertical);
        var changes = new List<WorkspaceChange>();
        workspace.Changed += changes.Add;

        workspace.OptimizePaneLayout(LayoutArea(2000.0f, 1000.0f));

        WorkspaceSplit root = Assert.IsInstanceOfType<WorkspaceSplit>(workspace.Root);
        Assert.AreEqual(WorkspaceSplitOrientation.Horizontal, root.Orientation);
        Assert.AreEqual(0.5f, root.Ratio);
        Assert.HasCount(1, changes);
        Assert.IsTrue(changes[0].LayoutChanged);
        Assert.IsNull(changes[0].OpeningSplit);
    }

    [TestMethod]
    public void OptimizedHorizontalLayoutGivesTheWiderImageMoreWidth()
    {
        using var workspace = new ViewerWorkspace(CreateTab);
        ViewerPane tall = workspace.ActivePane;
        ViewerPane wide = workspace.SplitPane(tall, WorkspaceSplitOrientation.Vertical);

        WorkspaceNode optimized = PaneLayoutOptimizer.Optimize(
            workspace.Root,
            LayoutArea(2500.0f, 1000.0f),
            pane => ReferenceEquals(pane, tall)
                ? new SizeF(500.0f, 1000.0f)
                : new SizeF(2000.0f, 1000.0f));

        WorkspaceSplit root = Assert.IsInstanceOfType<WorkspaceSplit>(optimized);
        Assert.AreEqual(WorkspaceSplitOrientation.Horizontal, root.Orientation);
        Assert.AreSame(tall, root.First);
        Assert.AreSame(wide, root.Second);
        Assert.AreEqual(0.2f, root.Ratio, 0.0001f);
    }

    [TestMethod]
    public void OptimizerDoesNotSacrificeOneImageForBetterSpaceUtilization()
    {
        using var workspace = new ViewerWorkspace(CreateTab);
        ViewerPane tall = workspace.ActivePane;
        ViewerPane wide = workspace.SplitPane(tall, WorkspaceSplitOrientation.Horizontal);

        WorkspaceNode optimized = PaneLayoutOptimizer.Optimize(
            workspace.Root,
            LayoutArea(1000.0f, 1000.0f),
            pane => ReferenceEquals(pane, tall)
                ? new SizeF(5000.0f, 10000.0f)
                : new SizeF(10000.0f, 5000.0f));

        WorkspaceSplit root = Assert.IsInstanceOfType<WorkspaceSplit>(optimized);
        Assert.AreEqual(WorkspaceSplitOrientation.Horizontal, root.Orientation);
        Assert.AreEqual(0.5f, root.Ratio, 0.01f);
    }

    [TestMethod]
    [DataRow(10)]
    [DataRow(11)]
    public void OptimizingManyPanesPreservesEveryPaneExactlyOnce(int paneCount)
    {
        using var workspace = new ViewerWorkspace(CreateTab);
        var panes = new List<ViewerPane> { workspace.ActivePane };
        for (int index = 1; index < paneCount; index++)
        {
            panes.Add(workspace.SplitPane(
                panes[^1],
                index % 2 == 0
                    ? WorkspaceSplitOrientation.Horizontal
                    : WorkspaceSplitOrientation.Vertical));
        }

        WorkspaceNode optimized = PaneLayoutOptimizer.Optimize(
            workspace.Root,
            LayoutArea(1600.0f, 900.0f),
            pane => new SizeF(400.0f + panes.IndexOf(pane) * 350.0f, 1000.0f));

        CollectionAssert.AreEquivalent(panes, optimized.Panes.ToArray());
    }

    [TestMethod]
    public void RemovingAnInactivePaneCollapsesItsParentAndPreservesFocus()
    {
        using var workspace = new ViewerWorkspace(CreateTab);
        ViewerPane first = workspace.ActivePane;
        ViewerPane second = workspace.SplitPane(first, WorkspaceSplitOrientation.Horizontal);
        ViewerSession secondSession = second.ActiveSession;

        Assert.IsTrue(workspace.RemovePane(second));

        Assert.AreSame(first, workspace.Root);
        Assert.AreSame(first, workspace.ActivePane);
        Assert.ThrowsExactly<ObjectDisposedException>(() => secondSession.OpenImage(@"C:\second\other.png"));
        Assert.IsFalse(workspace.RemovePane(first));
    }

    [TestMethod]
    public void SessionStateChangesIdentifyTheirPane()
    {
        using var workspace = new ViewerWorkspace(CreateTab);
        ViewerPane first = workspace.ActivePane;
        ViewerPane second = workspace.SplitPane(first, WorkspaceSplitOrientation.Horizontal);
        var changedPanes = new List<ViewerPane>();
        workspace.PaneSessionStateChanged += changedPanes.Add;

        second.ActiveSession.OpenImage(@"C:\second\other.png");
        first.ActiveSession.OpenImage(@"C:\first\other.png");

        CollectionAssert.AreEqual(new[] { second, first }, changedPanes);
    }

    [TestMethod]
    public void TabChangesIdentifyTheirPane()
    {
        using var workspace = new ViewerWorkspace(CreateTab);
        ViewerPane second = workspace.SplitPane(workspace.ActivePane, WorkspaceSplitOrientation.Horizontal);
        workspace.SelectPane(second);
        var changes = new List<WorkspaceChange>();
        workspace.Changed += changes.Add;

        workspace.OpenImageInNewTab(@"C:\second\other.png");
        workspace.SelectTab(second, 1);

        Assert.HasCount(2, changes);
        CollectionAssert.AreEqual(new[] { second }, changes[0].TabsChanged.ToArray());
        Assert.IsEmpty(changes[0].ActiveTabChanged);
        CollectionAssert.AreEqual(new[] { second }, changes[1].TabsChanged.ToArray());
        CollectionAssert.AreEqual(new[] { second }, changes[1].ActiveTabChanged.ToArray());
    }

    [TestMethod]
    public void RemovingTheActivePaneFocusesItsSibling()
    {
        using var workspace = new ViewerWorkspace(CreateTab);
        ViewerPane first = workspace.ActivePane;
        ViewerPane second = workspace.SplitPane(first, WorkspaceSplitOrientation.Horizontal);
        workspace.SelectPane(second);
        int focusChanges = 0;
        workspace.Changed += change => focusChanges += change.ActivePaneChanged ? 1 : 0;

        Assert.IsTrue(workspace.RemovePane(second));

        Assert.AreSame(first, workspace.Root);
        Assert.AreSame(first, workspace.ActivePane);
        Assert.AreEqual(1, focusChanges);
    }

    [TestMethod]
    public void ARemovedPaneStaysReadableUntilLayoutListenersReturn()
    {
        using var workspace = new ViewerWorkspace(CreateTab);
        ViewerPane first = workspace.ActivePane;
        ViewerPane second = workspace.SplitPane(first, WorkspaceSplitOrientation.Horizontal);
        ViewerSession secondSession = second.ActiveSession;
        bool readableDuringLayoutChange = false;
        workspace.Changed += _ =>
        {
            secondSession.OpenImage(@"C:\second\during.png");
            readableDuringLayoutChange = true;
        };

        Assert.IsTrue(workspace.RemovePane(second));

        Assert.IsTrue(readableDuringLayoutChange);
        Assert.ThrowsExactly<ObjectDisposedException>(() => secondSession.OpenImage(@"C:\second\after.png"));
    }

    [TestMethod]
    public void ClosingTheOnlyTabInTheActivePaneCollapsesThatPane()
    {
        using var workspace = new ViewerWorkspace(CreateTab);
        ViewerPane first = workspace.ActivePane;
        ViewerPane second = workspace.SplitPane(first, WorkspaceSplitOrientation.Horizontal);
        workspace.SelectPane(second);

        Assert.IsTrue(workspace.CloseTab(workspace.ActivePane, workspace.ActivePane.ActiveIndex));

        Assert.AreSame(first, workspace.Root);
        Assert.AreSame(first, workspace.ActivePane);
        Assert.IsFalse(workspace.CloseTab(workspace.ActivePane, workspace.ActivePane.ActiveIndex));
    }

    [TestMethod]
    public void DisposingTheWorkspaceDisposesEveryPaneRecursively()
    {
        var workspace = new ViewerWorkspace(CreateTab);
        ViewerPane first = workspace.ActivePane;
        ViewerPane second = workspace.SplitPane(first, WorkspaceSplitOrientation.Horizontal);
        ViewerPane third = workspace.SplitPane(second, WorkspaceSplitOrientation.Vertical);
        ViewerSession firstSession = first.ActiveSession;
        ViewerSession secondSession = second.ActiveSession;
        ViewerSession thirdSession = third.ActiveSession;

        workspace.Dispose();

        Assert.ThrowsExactly<ObjectDisposedException>(() => firstSession.OpenImage(@"C:\first\other.png"));
        Assert.ThrowsExactly<ObjectDisposedException>(() => secondSession.OpenImage(@"C:\second\other.png"));
        Assert.ThrowsExactly<ObjectDisposedException>(() => thirdSession.OpenImage(@"C:\third\other.png"));
    }

    [TestMethod]
    public void ReorderingMovesTheExistingTabAndPreservesTheActiveSession()
    {
        using var workspace = new ViewerWorkspace(CreateTab);
        ViewerPane pane = workspace.ActivePane;
        ViewerTab first = pane.ActiveTab;
        workspace.OpenImageInNewTab(@"C:\second\image.png");
        ViewerTab second = pane.Tabs[1];
        workspace.SelectTab(pane, 1);

        Assert.IsTrue(workspace.MoveTab(
            pane,
            second,
            new WorkspaceTabDropTarget(pane, 0)));

        Assert.AreSame(second, pane.Tabs[0]);
        Assert.AreSame(first, pane.Tabs[1]);
        Assert.AreSame(second.Session, pane.ActiveSession);
    }

    [TestMethod]
    public void MovingATabBetweenPanesTransfersItsSessionWithoutDisposingIt()
    {
        using var workspace = new ViewerWorkspace(CreateTab);
        ViewerPane source = workspace.ActivePane;
        workspace.OpenImageInNewTab(@"C:\moved\image.png");
        ViewerTab moved = source.Tabs[1];
        ViewerPane target = workspace.SplitPane(source, WorkspaceSplitOrientation.Horizontal);
        target.ActiveSession.OpenImage(@"C:\target\image.png");

        Assert.IsTrue(workspace.MoveTab(
            source,
            moved,
            new WorkspaceTabDropTarget(target, 1)));

        Assert.AreEqual(1, source.Count);
        Assert.AreEqual(2, target.Count);
        Assert.AreSame(moved, target.ActiveTab);
        Assert.AreEqual(@"C:\moved\image.png", moved.Session.State.RequestedPath);
        int sourceChanges = 0;
        int targetChanges = 0;
        workspace.Changed += change =>
        {
            sourceChanges += change.TabsChanged.Count(pane => ReferenceEquals(pane, source));
            targetChanges += change.TabsChanged.Count(pane => ReferenceEquals(pane, target));
        };
        moved.Session.OpenImage(@"C:\moved\other.png");
        Assert.AreEqual(@"C:\moved\other.png", target.ActiveSession.State.RequestedPath);
        Assert.AreEqual(0, sourceChanges);
        Assert.AreEqual(1, targetChanges);
    }

    [TestMethod]
    public void MovingTheLastTabToAnotherPaneCollapsesItsSourcePane()
    {
        using var workspace = new ViewerWorkspace(CreateTab);
        ViewerPane source = workspace.ActivePane;
        ViewerTab moved = source.ActiveTab;
        ViewerPane target = workspace.SplitPane(source, WorkspaceSplitOrientation.Horizontal);

        Assert.IsTrue(workspace.MoveTab(
            source,
            moved,
            new WorkspaceTabDropTarget(target, 1)));

        Assert.AreSame(target, workspace.Root);
        Assert.AreSame(target, workspace.ActivePane);
        Assert.AreSame(moved, target.ActiveTab);
    }

    [TestMethod]
    public void MovingTheLastTabReportsOneChangeOnlyOnceTheSourcePaneIsGone()
    {
        using var workspace = new ViewerWorkspace(CreateTab);
        ViewerPane source = workspace.ActivePane;
        ViewerPane target = workspace.SplitPane(source, WorkspaceSplitOrientation.Horizontal);
        var changes = new List<WorkspaceChange>();
        workspace.Changed += change =>
        {
            Assert.IsTrue(workspace.Root.Panes.All(pane => pane.Count > 0));
            Assert.IsTrue(workspace.Root.Panes.Contains(workspace.ActivePane));
            changes.Add(change);
        };

        Assert.IsTrue(workspace.MoveTab(source, source.ActiveTab, new WorkspaceTabDropTarget(target, 1)));

        Assert.HasCount(1, changes);
        Assert.IsTrue(changes[0].LayoutChanged);
        Assert.IsTrue(changes[0].ActivePaneChanged);
        CollectionAssert.AreEqual(new[] { target }, changes[0].ActiveTabChanged.ToArray());
    }

    [TestMethod]
    public void MovingATabToAnIndexPastTheTargetsTabsMovesNothing()
    {
        using var workspace = new ViewerWorkspace(CreateTab);
        ViewerPane source = workspace.ActivePane;
        ViewerTab moved = source.ActiveTab;
        ViewerPane target = workspace.SplitPane(source, WorkspaceSplitOrientation.Horizontal);

        Assert.ThrowsExactly<ArgumentOutOfRangeException>(
            () => workspace.MoveTab(source, moved, new WorkspaceTabDropTarget(target, 5)));

        Assert.AreSame(moved, source.ActiveTab);
        Assert.IsTrue(workspace.Root.Panes.Contains(source));
    }

    [TestMethod]
    public void MovingATabOntoAPaneCreatesASplitWithThatSameTab()
    {
        using var workspace = new ViewerWorkspace(CreateTab);
        ViewerPane source = workspace.ActivePane;
        workspace.OpenImageInNewTab(@"C:\moved\image.png");
        ViewerTab moved = source.Tabs[1];

        Assert.IsTrue(workspace.MoveTab(
            source,
            moved,
            new WorkspacePaneDropTarget(source, WorkspacePaneDropSide.Bottom)));

        WorkspaceSplit split = Assert.IsInstanceOfType<WorkspaceSplit>(workspace.Root);
        ViewerPane target = Assert.IsInstanceOfType<ViewerPane>(split.Second);
        Assert.AreEqual(1, source.Count);
        Assert.AreSame(moved, target.ActiveTab);
        Assert.AreSame(target, workspace.ActivePane);
    }

    [TestMethod]
    public void SplittingAnotherPaneWithTheLastSourceTabClosesTheSourceInOneLayoutChange()
    {
        using var workspace = new ViewerWorkspace(CreateTab);
        ViewerPane source = workspace.ActivePane;
        ViewerTab moved = source.ActiveTab;
        ViewerPane target = workspace.SplitPane(source, WorkspaceSplitOrientation.Horizontal);
        int layoutChanges = 0;
        workspace.Changed += change => layoutChanges += change.LayoutChanged ? 1 : 0;

        Assert.IsTrue(workspace.MoveTab(
            source,
            moved,
            new WorkspacePaneDropTarget(target, WorkspacePaneDropSide.Bottom)));

        WorkspaceSplit split = Assert.IsInstanceOfType<WorkspaceSplit>(workspace.Root);
        ViewerPane newPane = Assert.IsInstanceOfType<ViewerPane>(split.Second);
        Assert.AreSame(target, split.First);
        Assert.AreSame(moved, newPane.ActiveTab);
        Assert.AreSame(newPane, workspace.ActivePane);
        Assert.AreEqual(1, layoutChanges);
    }

    [TestMethod]
    public void SoleTabCannotSplitItsOwnPaneByMovingItself()
    {
        using var workspace = new ViewerWorkspace(CreateTab);
        ViewerPane pane = workspace.ActivePane;

        Assert.IsFalse(workspace.MoveTab(
            pane,
            pane.ActiveTab,
            new WorkspacePaneDropTarget(pane, WorkspacePaneDropSide.Right)));

        Assert.AreSame(pane, workspace.Root);
        Assert.AreEqual(1, pane.Count);
    }

    [TestMethod]
    public void GalleryDropCreatesANewTabInTheRequestedPane()
    {
        using var workspace = new ViewerWorkspace(CreateTab);
        ViewerPane first = workspace.ActivePane;
        ViewerPane second = workspace.SplitPane(first, WorkspaceSplitOrientation.Horizontal);
        second.ActiveSession.OpenImage(@"C:\second\image.png");

        workspace.OpenImageInNewTab(
            @"C:\gallery\image.png",
            new WorkspaceTabDropTarget(second, 0));

        Assert.AreEqual(2, second.Count);
        Assert.AreEqual(0, second.ActiveIndex);
        Assert.AreEqual(@"C:\gallery\image.png", second.ActiveSession.State.RequestedPath);
        Assert.AreSame(second, workspace.ActivePane);
    }

    [TestMethod]
    public void AnImageDroppedIntoAnEmptyPaneReplacesItsBlankTab()
    {
        using var workspace = new ViewerWorkspace(CreateTab);
        ViewerPane pane = workspace.ActivePane;
        ViewerTab blank = pane.ActiveTab;

        workspace.OpenImageInNewTab(@"C:\dropped\image.png", new WorkspaceTabDropTarget(pane, 1));

        Assert.AreEqual(1, pane.Count);
        Assert.AreNotSame(blank, pane.ActiveTab);
        Assert.AreEqual(@"C:\dropped\image.png", pane.ActiveSession.State.RequestedPath);
        Assert.ThrowsExactly<ObjectDisposedException>(() => blank.Session.OpenImage(@"C:\blank\image.png"));
    }

    [TestMethod]
    public void ATabMovedIntoAnEmptyPaneReplacesItsBlankTab()
    {
        using var workspace = new ViewerWorkspace(CreateTab);
        ViewerPane source = workspace.ActivePane;
        workspace.OpenImageInNewTab(@"C:\moved\image.png");
        ViewerTab moved = source.Tabs[1];
        // The source's active tab is blank, so the split copies nothing into the new pane.
        ViewerPane target = workspace.SplitPane(source, WorkspaceSplitOrientation.Horizontal);
        Assert.IsTrue(target.IsEmpty);

        Assert.IsTrue(workspace.MoveTab(source, moved, new WorkspaceTabDropTarget(target, 1)));

        Assert.AreEqual(1, target.Count);
        Assert.AreSame(moved, target.ActiveTab);
    }

    // Left and Top put the dropped pane before the target, Right and Bottom after it.
    [TestMethod]
    // The enums are internal, so the rows carry their underlying values.
    [DataRow((int)WorkspacePaneDropSide.Left, (int)WorkspaceSplitOrientation.Horizontal, true)]
    [DataRow((int)WorkspacePaneDropSide.Right, (int)WorkspaceSplitOrientation.Horizontal, false)]
    [DataRow((int)WorkspacePaneDropSide.Top, (int)WorkspaceSplitOrientation.Vertical, true)]
    [DataRow((int)WorkspacePaneDropSide.Bottom, (int)WorkspaceSplitOrientation.Vertical, false)]
    public void ADroppedSideDecidesTheOrientationAndWhichPaneComesFirst(
        int rawSide,
        int rawOrientation,
        bool newPaneFirst)
    {
        using var workspace = new ViewerWorkspace(CreateTab);
        ViewerPane target = workspace.ActivePane;

        workspace.OpenImageInNewTab(
            @"C:\gallery\image.png",
            new WorkspacePaneDropTarget(target, (WorkspacePaneDropSide)rawSide));

        WorkspaceSplit split = Assert.IsInstanceOfType<WorkspaceSplit>(workspace.Root);
        Assert.AreEqual((WorkspaceSplitOrientation)rawOrientation, split.Orientation);
        WorkspaceNode expectedNew = newPaneFirst ? split.First : split.Second;
        WorkspaceNode expectedTarget = newPaneFirst ? split.Second : split.First;
        ViewerPane newPane = Assert.IsInstanceOfType<ViewerPane>(expectedNew);
        Assert.AreEqual(@"C:\gallery\image.png", newPane.ActiveSession.State.RequestedPath);
        Assert.AreSame(expectedTarget, target);
    }

    [TestMethod]
    public void MovingATabToASideCarriesTheTabIntoTheNewPane()
    {
        using var workspace = new ViewerWorkspace(CreateTab);
        ViewerPane source = workspace.ActivePane;
        workspace.OpenImageInNewTab(@"C:\moved\image.png");
        ViewerTab moved = source.Tabs[1];

        Assert.IsTrue(workspace.MoveTab(
            source,
            moved,
            new WorkspacePaneDropTarget(source, WorkspacePaneDropSide.Left)));

        WorkspaceSplit split = Assert.IsInstanceOfType<WorkspaceSplit>(workspace.Root);
        ViewerPane newPane = Assert.IsInstanceOfType<ViewerPane>(split.First);
        Assert.AreSame(moved, newPane.ActiveTab);
        Assert.AreSame(source, split.Second);
    }

    [TestMethod]
    public void ReopeningRestoresTheLastClosedTabWhereItWas()
    {
        using var workspace = new ViewerWorkspace(CreateTab);
        ViewerPane pane = workspace.ActivePane;
        pane.ActiveSession.OpenImage(@"C:\folder\first.png");
        workspace.OpenImageInNewTab(@"C:\folder\second.png");
        workspace.OpenImageInNewTab(@"C:\folder\third.png");

        Assert.IsTrue(workspace.CloseTab(pane, 1));
        Assert.IsTrue(workspace.ReopenClosedTab());

        Assert.AreEqual(3, pane.Count);
        Assert.AreEqual(@"C:\folder\second.png", pane.Tabs[1].Session.State.RequestedPath);
        Assert.AreEqual(1, pane.ActiveIndex, "The reopened tab is the one you are now looking at.");
    }

    [TestMethod]
    public void ReopeningWorksBackwardsAndRunsOut()
    {
        using var workspace = new ViewerWorkspace(CreateTab);
        ViewerPane pane = workspace.ActivePane;
        pane.ActiveSession.OpenImage(@"C:\folder\first.png");
        workspace.OpenImageInNewTab(@"C:\folder\second.png");
        workspace.OpenImageInNewTab(@"C:\folder\third.png");

        Assert.IsTrue(workspace.CloseTab(pane, 2));
        Assert.IsTrue(workspace.CloseTab(pane, 1));

        Assert.IsTrue(workspace.ReopenClosedTab());
        Assert.AreEqual(@"C:\folder\second.png", pane.ActiveSession.State.RequestedPath);
        Assert.IsTrue(workspace.ReopenClosedTab());
        Assert.AreEqual(@"C:\folder\third.png", pane.ActiveSession.State.RequestedPath);

        Assert.IsFalse(workspace.ReopenClosedTab(), "Nothing is left to reopen.");
    }

    [TestMethod]
    public void OnlyTheMostRecentClosedTabsAreRemembered()
    {
        using var workspace = new ViewerWorkspace(CreateTab);
        ViewerPane pane = workspace.ActivePane;
        pane.ActiveSession.OpenImage(@"C:\folder\keep.png");
        for (int index = 0; index < 12; index++)
        {
            workspace.OpenImageInNewTab($@"C:\folder\{index}.png");
            Assert.IsTrue(workspace.CloseTab(pane, 1));
        }

        var reopened = new List<string?>();
        while (workspace.ReopenClosedTab())
        {
            reopened.Add(workspace.ActiveSession.State.RequestedPath);
        }

        Assert.HasCount(10, reopened);
        Assert.AreEqual(@"C:\folder\11.png", reopened[0], "Newest first.");
        Assert.AreEqual(@"C:\folder\2.png", reopened[^1], "The two oldest fell off the end.");
    }

    [TestMethod]
    public void AClosedTabWhosePaneIsGoneReopensInTheActivePane()
    {
        using var workspace = new ViewerWorkspace(CreateTab);
        ViewerPane first = workspace.ActivePane;
        first.ActiveSession.OpenImage(@"C:\folder\first.png");
        ViewerPane second = workspace.SplitPane(first, WorkspaceSplitOrientation.Horizontal);
        second.ActiveSession.OpenImage(@"C:\second\only.png");

        // Closing its last tab takes the pane with it.
        Assert.IsTrue(workspace.CloseTab(second, 0));
        Assert.IsInstanceOfType<ViewerPane>(workspace.Root);

        Assert.IsTrue(workspace.ReopenClosedTab());
        Assert.AreSame(first, workspace.ActivePane);
        Assert.AreEqual(@"C:\second\only.png", first.ActiveSession.State.RequestedPath);
    }

    [TestMethod]
    public void ATabThatNeverHeldAnImageIsNotWorthReopening()
    {
        using var workspace = new ViewerWorkspace(CreateTab);
        ViewerPane pane = workspace.ActivePane;
        pane.ActiveSession.OpenImage(@"C:\folder\first.png");
        pane.AddTab(CreateTab());

        Assert.IsTrue(workspace.CloseTab(pane, 1));

        Assert.IsFalse(workspace.ReopenClosedTab());
    }

    [TestMethod]
    public void TogglingMaximizesTheActivePaneAndTogglingAgainRestoresIt()
    {
        using var workspace = new ViewerWorkspace(CreateTab);
        ViewerPane first = workspace.ActivePane;
        workspace.SplitPane(first, WorkspaceSplitOrientation.Horizontal);
        int changes = 0;
        workspace.Changed += change => changes += change.MaximizedPaneChanged ? 1 : 0;

        workspace.ToggleMaximizedPane();
        Assert.AreSame(first, workspace.MaximizedPane);
        Assert.AreSame(first, workspace.ActivePane);

        workspace.ToggleMaximizedPane();
        Assert.IsNull(workspace.MaximizedPane);
        Assert.AreEqual(2, changes);
    }

    [TestMethod]
    public void ASinglePaneHasNothingToBeMaximizedOver()
    {
        using var workspace = new ViewerWorkspace(CreateTab);

        workspace.ToggleMaximizedPane();

        Assert.IsNull(workspace.MaximizedPane);
    }

    [TestMethod]
    public void SelectingAnotherPaneRestoresTheMaximizedOne()
    {
        using var workspace = new ViewerWorkspace(CreateTab);
        ViewerPane first = workspace.ActivePane;
        ViewerPane second = workspace.SplitPane(first, WorkspaceSplitOrientation.Horizontal);
        workspace.SelectPane(second);
        workspace.ToggleMaximizedPane();

        workspace.SelectPane(first);

        Assert.IsNull(workspace.MaximizedPane);
    }

    [TestMethod]
    public void ChangingTheLayoutEndsAMaximize()
    {
        using var workspace = new ViewerWorkspace(CreateTab);
        ViewerPane first = workspace.ActivePane;
        workspace.SplitPane(first, WorkspaceSplitOrientation.Horizontal);
        workspace.ToggleMaximizedPane();
        ViewerPane? maximizedDuringChange = first;
        workspace.Changed += _ => maximizedDuringChange = workspace.MaximizedPane;

        workspace.SplitPane(first, WorkspaceSplitOrientation.Vertical);

        Assert.IsNull(maximizedDuringChange);
    }

    private static ViewerTab CreateTab()
    {
        var monitor = new SilentFolderMonitor();
        var session = new ViewerSession(new FolderNavigator(), new FolderSortMemory(), monitor, new SilentImageLoader());
        return new ViewerTab(session);
    }

    private static PaneLayoutArea LayoutArea(float width, float height) =>
        new(width, height, SplitterSize: 0.0f, PaneHeaderHeight: 0.0f, MinimumPaneSize: 0.0f);

    private sealed class SilentImageLoader : IImageLoader
    {
        public void Load(string path, Action<ImageLoadResult> completed)
        {
        }

        public void CancelLoad()
        {
        }

        public void Preload(IEnumerable<string?> paths)
        {
        }

        public void Dispose()
        {
        }
    }

    private sealed class SilentFolderMonitor : IFolderMonitor
    {
        public event Action<FolderUpdate>? Updated
        {
            add { }
            remove { }
        }
        public FolderScope? Scope { get; private set; }

        public void Open(FolderScope scope) => Scope = scope;
        public void Close() => Scope = null;
        public void Dispose() => Close();
    }
}
