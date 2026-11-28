using System.Drawing;
using Dameview.Navigation;

namespace Dameview.Viewing;

internal sealed class ViewerWorkspace : IDisposable
{
    private const int ClosedTabLimit = 10;

    private readonly Func<ViewerTab> _createTab;
    private readonly List<ClosedTab> _closedTabs = [];
    private readonly List<ImageViewport> _shownViewports = [];
    // How the workspace looked when the operation under way began.
    private WorkspaceChange.Snapshot? _beforeEdit;
    private ViewportSync? _viewportSync;
    private FolderSort _sort = FolderSort.NameAscending;
    private double _zoomStep = ImageViewport.DefaultZoomStep;
    private int _preloadAhead = 1;

    internal ViewerWorkspace(Func<ViewerTab> createTab)
    {
        _createTab = createTab;
        ActivePane = new ViewerPane(CreateTab());
        Root = ActivePane;
        AttachPane(ActivePane);
    }

    /// <summary>Raised once after each operation that changed the panes, their tabs, or which pane is active or maximized.</summary>
    /// <remarks>A removed pane is disposed only after this returns, so listeners can still read it.</remarks>
    internal event Action<WorkspaceChange>? Changed;
    internal event Action<ViewerPane>? PaneSessionStateChanged;
    internal event Action? ViewportSyncChanged;

    internal WorkspaceNode Root { get; private set; }
    internal ViewerPane ActivePane { get; private set; }
    /// <summary>The pane shown in place of the whole layout, which is always the active one.</summary>
    internal ViewerPane? MaximizedPane { get; private set; }
    internal bool AutoBalancePanes { get; set; }

    /// <summary>Every session in the workspace, including the tabs that are not active.</summary>
    internal IEnumerable<ViewerSession> Sessions =>
        Root.Panes.SelectMany(pane => pane.Tabs).Select(tab => tab.Session);

    internal bool IsSplit => Root is not ViewerPane;
    internal bool IsViewportSynced => _viewportSync is not null;
    internal bool HasClosedTabs => _closedTabs.Count > 0;

    internal ViewerTab ActiveTab => ActivePane.ActiveTab;
    internal ViewerSession ActiveSession => ActivePane.ActiveSession;

    internal void ToggleViewportSync()
    {
        _viewportSync = _viewportSync is null ? new ViewportSync() : null;
        ViewportSyncChanged?.Invoke();
    }

    internal void ToggleMaximizedPane()
    {
        using EditScope edit = Edit();
        if (MaximizedPane is not null || IsSplit)
        {
            MaximizedPane = MaximizedPane is null ? ActivePane : null;
        }
    }

    /// <summary>Lines up the panes' views when they are synced. Called once per frame.</summary>
    internal void SyncViewports()
    {
        if (_viewportSync is null)
        {
            return;
        }

        _shownViewports.Clear();
        CollectShownViewports(Root, _shownViewports);
        _viewportSync.Sync(_shownViewports, ActiveSession.Viewport);
    }

    internal void OpenImage(string path) => ActiveSession.OpenImage(path);
    internal void SelectImage(string path) => ActiveSession.SelectImage(path);

    internal void OpenImageInNewTab(string path)
    {
        using EditScope edit = Edit();
        ActivePane.AddTab(CreateTab(path));
    }

    /// <summary>Opens each image in a new tab of the active pane and selects the first of them.</summary>
    /// <returns>Whether any tab was opened.</returns>
    internal bool OpenImagesInNewTabs(IEnumerable<string> paths)
    {
        string[] listed = [.. paths];
        using EditScope edit = Edit();
        bool opened = false;
        foreach (string path in listed)
        {
            ActivePane.InsertTab(CreateTab(path), ActivePane.Count, select: !opened);
            opened = true;
        }

        return opened;
    }

    internal void OpenImageInNewTab(string path, WorkspaceDropTarget target)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        EnsureContains(target.Pane);
        EnsureInsertable(target);
        using EditScope edit = Edit();
        switch (target)
        {
            case WorkspaceTabDropTarget tabTarget:
                InsertDroppedTab(tabTarget.Pane, CreateTab(path), tabTarget.InsertionIndex);
                SelectPane(tabTarget.Pane);
                break;

            case WorkspacePaneDropTarget paneTarget:
                SelectPane(SplitPane(paneTarget.Pane, paneTarget.Side, CreateTab(path)));
                break;

            default:
                throw new ArgumentException("Unsupported workspace drop target.", nameof(target));
        }
    }

    internal bool MoveTab(ViewerPane sourcePane, ViewerTab tab, WorkspaceDropTarget target)
    {
        EnsureContains(sourcePane);
        EnsureContains(target.Pane);
        if (!sourcePane.Tabs.Contains(tab))
        {
            throw new ArgumentException("The tab does not belong to the source pane.", nameof(tab));
        }

        EnsureInsertable(target);
        using EditScope edit = Edit();
        switch (target)
        {
            case WorkspaceTabDropTarget tabTarget:
                if (ReferenceEquals(sourcePane, tabTarget.Pane))
                {
                    sourcePane.MoveTab(tab, tabTarget.InsertionIndex);
                    return true;
                }

                MoveTabBetweenPanes(sourcePane, tab, tabTarget.Pane, tabTarget.InsertionIndex);
                return true;

            case WorkspacePaneDropTarget paneTarget:
                if (ReferenceEquals(sourcePane, paneTarget.Pane) && sourcePane.Count == 1)
                {
                    return false;
                }

                MoveTabToNewPane(sourcePane, tab, paneTarget.Pane, paneTarget.Side);
                return true;

            default:
                throw new ArgumentException("Unsupported workspace drop target.", nameof(target));
        }
    }

    internal ViewerPane PaneOf(ViewerTab tab) =>
        Root.Panes.FirstOrDefault(pane => pane.Tabs.Contains(tab))
        ?? throw new ArgumentException("The tab is not in the workspace.", nameof(tab));

    internal void DuplicateTab(ViewerTab tab)
    {
        ViewerPane pane = PaneOf(tab);
        ViewerSessionState state = tab.Session.State;
        ViewerTab copy = CreateTab();
        if (state.FlattensFolder)
        {
            copy.Session.ToggleFlattenFolder();
        }

        if (state.RequestedPath is { } path)
        {
            copy.Session.OpenImage(path);
        }

        copy.Session.SetNameFilter(state.NameFilter);

        using EditScope edit = Edit();
        pane.InsertTab(copy, pane.Count, select: true);
    }

    internal void SelectTab(ViewerPane pane, int index)
    {
        EnsureContains(pane);
        using EditScope edit = Edit();
        pane.SelectTab(index);
    }

    /// <summary>Selects a tab of the active pane relative to its active one, wrapping around.</summary>
    internal void SelectRelativeTab(int offset)
    {
        using EditScope edit = Edit();
        ActivePane.SelectRelativeTab(offset);
    }

    internal bool CloseTab(ViewerPane pane, int index)
    {
        EnsureContains(pane);
        using EditScope edit = Edit();
        string? path = pane.Tabs[index].Session.State.RequestedPath;
        // A pane refuses to close its last tab, so the pane goes instead and takes the tab with it.
        bool closed = pane.CloseTab(index);
        Remember(closed ? pane : null, index, path);

        return closed || RemovePane(pane);
    }

    internal bool ReopenClosedTab()
    {
        if (_closedTabs.Count == 0)
        {
            return false;
        }

        using EditScope edit = Edit();
        ClosedTab closed = _closedTabs[^1];
        _closedTabs.RemoveAt(_closedTabs.Count - 1);

        ViewerPane pane = closed.Pane is { } original && Root.Panes.Contains(original)
            ? original
            : ActivePane;
        pane.InsertTab(CreateTab(closed.Path), Math.Min(closed.Index, pane.Count), select: true);
        SelectPane(pane);
        return true;
    }

    internal ViewerPane SplitPane(ViewerPane pane, WorkspaceSplitOrientation orientation)
    {
        EnsureContains(pane);
        WorkspacePaneDropSide side = orientation == WorkspaceSplitOrientation.Horizontal
            ? WorkspacePaneDropSide.Right
            : WorkspacePaneDropSide.Bottom;
        using EditScope edit = Edit();
        return SplitPane(pane, side, CreateTab(pane.ActiveSession.State.RequestedPath));
    }

    internal void BalancePanes()
    {
        using EditScope edit = Edit();
        BalanceSubtree(Root);
    }

    internal void OptimizePaneLayout(PaneLayoutArea area)
    {
        using EditScope edit = Edit();
        WorkspaceNode optimized = PaneLayoutOptimizer.Optimize(
            Root,
            area,
            static pane => pane.ActiveSession.State.DisplayedImage is not null
                ? pane.ActiveSession.Viewport.ImageSize
                : SizeF.Empty);

        // The same splits keep their identity, which the view's panels are keyed by.
        if (HasSameTopology(Root, optimized))
        {
            ApplyRatios(Root, optimized);
            return;
        }

        ReplaceNode(Root, optimized);
    }

    internal void SelectPane(ViewerPane pane)
    {
        EnsureContains(pane);
        if (ReferenceEquals(pane, ActivePane))
        {
            return;
        }

        using EditScope edit = Edit();
        MaximizedPane = null;
        ActivePane = pane;
    }

    /// <returns>How many panes the node holds.</returns>
    private static int BalanceSubtree(WorkspaceNode node)
    {
        if (node is not WorkspaceSplit split)
        {
            return 1;
        }

        int firstPaneCount = BalanceSubtree(split.First);
        int paneCount = firstPaneCount + BalanceSubtree(split.Second);
        split.SetRatio((float)firstPaneCount / paneCount);
        return paneCount;
    }

    private static bool HasSameTopology(WorkspaceNode current, WorkspaceNode replacement)
    {
        if (current is ViewerPane currentPane && replacement is ViewerPane replacementPane)
        {
            return ReferenceEquals(currentPane, replacementPane);
        }

        return current is WorkspaceSplit currentSplit
            && replacement is WorkspaceSplit replacementSplit
            && currentSplit.Orientation == replacementSplit.Orientation
            && HasSameTopology(currentSplit.First, replacementSplit.First)
            && HasSameTopology(currentSplit.Second, replacementSplit.Second);
    }

    private static void ApplyRatios(WorkspaceNode current, WorkspaceNode replacement)
    {
        if (current is WorkspaceSplit currentSplit && replacement is WorkspaceSplit replacementSplit)
        {
            currentSplit.SetRatio(replacementSplit.Ratio);
            ApplyRatios(currentSplit.First, replacementSplit.First);
            ApplyRatios(currentSplit.Second, replacementSplit.Second);
        }
    }

    internal bool RemovePane(ViewerPane pane)
    {
        EnsureContains(pane);
        if (ReferenceEquals(Root, pane))
        {
            return false;
        }

        using EditScope edit = Edit();
        bool wasActive = ReferenceEquals(ActivePane, pane);
        WorkspaceNode sibling = RemovePaneNode(pane);
        if (wasActive)
        {
            SelectPane(sibling.FirstPane);
        }

        return true;
    }

    internal void SetSort(FolderSort sort)
    {
        _sort = sort;
        foreach (ViewerSession session in Sessions)
        {
            session.SetDefaultSort(sort);
        }
    }

    /// <param name="zoomStep">The factor one wheel notch zooms by, in every tab.</param>
    internal void SetZoomStep(double zoomStep)
    {
        _zoomStep = zoomStep;
        foreach (ViewerSession session in Sessions)
        {
            session.Viewport.ZoomStep = zoomStep;
        }
    }

    /// <param name="count">How many images every tab preloads in the direction of browsing.</param>
    internal void SetPreloadAhead(int count)
    {
        if (_preloadAhead == count)
        {
            return;
        }

        _preloadAhead = count;
        foreach (ViewerSession session in Sessions)
        {
            session.SetPreloadAhead(count);
        }
    }

    public void Dispose()
    {
        foreach (ViewerPane pane in Root.Panes)
        {
            pane.Dispose();
        }
    }

    private ViewerTab CreateTab(string? path = null)
    {
        ViewerTab tab = _createTab();
        tab.Session.SetDefaultSort(_sort);
        tab.Session.Viewport.ZoomStep = _zoomStep;
        tab.Session.SetPreloadAhead(_preloadAhead);
        if (path is not null)
        {
            tab.Session.OpenImage(path);
        }

        return tab;
    }

    private ViewerPane SplitPane(ViewerPane pane, WorkspacePaneDropSide side, ViewerTab initialTab)
    {
        (WorkspaceSplitOrientation orientation, bool newPaneFirst) = GetSplitPlacement(side);
        var newPane = new ViewerPane(initialTab);
        AttachPane(newPane);
        var split = new WorkspaceSplit(
            orientation,
            newPaneFirst ? newPane : pane,
            newPaneFirst ? pane : newPane);
        ReplaceNode(pane, split);
        Balance();
        return newPane;
    }

    private void MoveTabBetweenPanes(
        ViewerPane sourcePane,
        ViewerTab tab,
        ViewerPane targetPane,
        int insertionIndex)
    {
        bool removeSourcePane = sourcePane.Count == 1;
        sourcePane.DetachTab(tab);
        InsertDroppedTab(targetPane, tab, insertionIndex);
        SelectPane(targetPane);
        if (removeSourcePane)
        {
            RemovePane(sourcePane);
        }
    }

    // An empty pane's blank tab is only a placeholder, so a tab dropped into the pane replaces it.
    private static void InsertDroppedTab(ViewerPane pane, ViewerTab tab, int insertionIndex)
    {
        ViewerTab? placeholder = pane.IsEmpty ? pane.ActiveTab : null;
        pane.InsertTab(tab, insertionIndex, select: true);
        if (placeholder is not null)
        {
            pane.DetachTab(placeholder);
            placeholder.Dispose();
        }
    }

    private void MoveTabToNewPane(
        ViewerPane sourcePane,
        ViewerTab tab,
        ViewerPane targetPane,
        WorkspacePaneDropSide side)
    {
        bool removeSourcePane = sourcePane.Count == 1;
        sourcePane.DetachTab(tab);
        ViewerPane newPane = SplitPane(targetPane, side, tab);
        if (removeSourcePane)
        {
            RemovePaneNode(sourcePane);
        }

        SelectPane(newPane);
    }

    private WorkspaceNode RemovePaneNode(ViewerPane pane)
    {
        WorkspaceSplit parent = FindParent(Root, pane)
            ?? throw new InvalidOperationException("The pane has no parent split.");
        WorkspaceNode sibling = parent.GetSibling(pane);
        ReplaceNode(parent, sibling);
        Balance();
        return sibling;
    }

    private void Balance()
    {
        if (AutoBalancePanes)
        {
            BalanceSubtree(Root);
        }
    }

    private static (WorkspaceSplitOrientation Orientation, bool NewPaneFirst) GetSplitPlacement(
        WorkspacePaneDropSide side)
    {
        return side switch
        {
            WorkspacePaneDropSide.Left => (WorkspaceSplitOrientation.Horizontal, true),
            WorkspacePaneDropSide.Top => (WorkspaceSplitOrientation.Vertical, true),
            WorkspacePaneDropSide.Right => (WorkspaceSplitOrientation.Horizontal, false),
            WorkspacePaneDropSide.Bottom => (WorkspaceSplitOrientation.Vertical, false),
            _ => throw new ArgumentOutOfRangeException(nameof(side)),
        };
    }

    // A null pane no longer exists, so that tab reopens in whichever pane is active by then.
    private void Remember(ViewerPane? pane, int index, string? path)
    {
        if (path is null)
        {
            return;
        }

        _closedTabs.Add(new ClosedTab(pane, index, path));
        if (_closedTabs.Count > ClosedTabLimit)
        {
            _closedTabs.RemoveAt(0);
        }
    }

    private void AttachPane(ViewerPane pane)
    {
        // A removed pane stays readable until its removal is reported, but is no longer shown.
        pane.ActiveSessionStateChanged += () =>
        {
            if (Root.Panes.Contains(pane))
            {
                PaneSessionStateChanged?.Invoke(pane);
            }
        };

        // During an operation, the pane's revision already reports it.
        pane.TabPathChanged += () =>
        {
            if (_beforeEdit is null && Root.Panes.Contains(pane))
            {
                Changed?.Invoke(WorkspaceChange.OfTabs(pane));
            }
        };
    }

    /// <summary>
    /// Starts an operation, whose changes are reported once it ends, so listeners never see the
    /// workspace halfway through one. Within another operation, it is part of that one.
    /// </summary>
    private EditScope Edit()
    {
        if (_beforeEdit is not null)
        {
            return default;
        }

        _beforeEdit = WorkspaceChange.Snapshot.Of(this);
        return new EditScope(this);
    }

    private void EndEdit()
    {
        WorkspaceChange.Snapshot before = _beforeEdit!;
        _beforeEdit = null;
        var after = WorkspaceChange.Snapshot.Of(this);
        try
        {
            if (WorkspaceChange.Between(before, after) is { } change)
            {
                Changed?.Invoke(change);
            }
        }
        finally
        {
            foreach (ViewerPane pane in before.Panes.Keys)
            {
                if (!after.Panes.ContainsKey(pane))
                {
                    pane.Dispose();
                }
            }
        }
    }

    private readonly struct EditScope(ViewerWorkspace? owner) : IDisposable
    {
        public void Dispose() => owner?.EndEdit();
    }

    // Checked before anything moves, so a bad target cannot leave a tab halfway between panes.
    private static void EnsureInsertable(WorkspaceDropTarget target)
    {
        switch (target)
        {
            case WorkspaceTabDropTarget tabTarget:
                ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)tabTarget.InsertionIndex, (uint)tabTarget.Pane.Count);
                break;

            case WorkspacePaneDropTarget paneTarget:
                GetSplitPlacement(paneTarget.Side);
                break;
        }
    }

    private void EnsureContains(ViewerPane pane)
    {
        ArgumentNullException.ThrowIfNull(pane);
        if (!Root.Panes.Contains(pane))
        {
            throw new ArgumentException("The pane does not belong to this workspace.", nameof(pane));
        }
    }

    // Every change to the tree goes through here, and changing the layout ends any maximize.
    private void ReplaceNode(WorkspaceNode node, WorkspaceNode replacement)
    {
        MaximizedPane = null;
        if (ReferenceEquals(Root, node))
        {
            Root = replacement;
            return;
        }

        WorkspaceSplit parent = FindParent(Root, node)
            ?? throw new InvalidOperationException("The node does not belong to this workspace.");
        if (!parent.ReplaceChild(node, replacement))
        {
            throw new InvalidOperationException("The parent does not contain the node.");
        }
    }

    private static WorkspaceSplit? FindParent(WorkspaceNode current, WorkspaceNode child)
    {
        if (current is not WorkspaceSplit split)
        {
            return null;
        }

        if (ReferenceEquals(split.First, child) || ReferenceEquals(split.Second, child))
        {
            return split;
        }

        return FindParent(split.First, child) ?? FindParent(split.Second, child);
    }

    // A loop rather than Panes, because it runs every frame.
    private static void CollectShownViewports(WorkspaceNode node, List<ImageViewport> viewports)
    {
        if (node is WorkspaceSplit split)
        {
            CollectShownViewports(split.First, viewports);
            CollectShownViewports(split.Second, viewports);
        }
        else if (node is ViewerPane pane)
        {
            viewports.Add(pane.ActiveSession.Viewport);
        }
    }

    private readonly record struct ClosedTab(ViewerPane? Pane, int Index, string Path);
}
