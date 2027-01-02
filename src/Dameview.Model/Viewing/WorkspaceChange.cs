namespace Dameview.Viewing;

/// <summary>What one workspace operation changed, reported once the workspace is consistent again.</summary>
/// <param name="LayoutChanged">Panes were added, removed or rearranged, which also ends any maximize.</param>
/// <param name="OpeningSplit">The split a new pane just opened in, when that is what changed the layout.</param>
/// <param name="RatiosChanged">Only the split ratios changed, with the panes staying where they were.</param>
/// <param name="TabsChanged">The panes, already in the layout before, whose tabs were added, removed, moved or selected, or opened a different path.</param>
/// <param name="ActiveTabChanged">Those of them that show a different tab.</param>
internal sealed record WorkspaceChange(
    bool LayoutChanged,
    WorkspaceSplit? OpeningSplit,
    bool RatiosChanged,
    IReadOnlyList<ViewerPane> TabsChanged,
    IReadOnlyList<ViewerPane> ActiveTabChanged,
    bool ActivePaneChanged,
    bool MaximizedPaneChanged)
{
    internal static WorkspaceChange OfTabs(ViewerPane pane) => new(false, null, false, [pane], [], false, false);

    /// <returns>Null when nothing changed.</returns>
    internal static WorkspaceChange? Between(Snapshot before, Snapshot after)
    {
        bool layoutChanged = !before.Nodes.SequenceEqual(after.Nodes);
        WorkspaceSplit? openingSplit = null;
        List<ViewerPane> tabsChanged = [];
        List<ViewerPane> activeTabChanged = [];
        foreach ((ViewerPane pane, PaneState state) in after.Panes)
        {
            if (!before.Panes.TryGetValue(pane, out PaneState previous))
            {
                // Operations add at most one pane, and always in a split of its own.
                openingSplit = state.Parent;
                continue;
            }

            if (previous.Revision != state.Revision)
            {
                tabsChanged.Add(pane);
            }

            if (!ReferenceEquals(previous.ActiveTab, state.ActiveTab))
            {
                activeTabChanged.Add(pane);
            }
        }

        var change = new WorkspaceChange(
            layoutChanged,
            openingSplit,
            !layoutChanged && !before.Ratios.SequenceEqual(after.Ratios),
            tabsChanged,
            activeTabChanged,
            !ReferenceEquals(before.ActivePane, after.ActivePane),
            !ReferenceEquals(before.MaximizedPane, after.MaximizedPane));
        return change is { LayoutChanged: false, RatiosChanged: false, TabsChanged.Count: 0, ActivePaneChanged: false, MaximizedPaneChanged: false }
            ? null
            : change;
    }

    /// <summary>What a workspace looks like at one moment, to tell what an operation changed.</summary>
    /// <param name="Nodes">Every split and pane, in tree order.</param>
    /// <param name="Ratios">Every split's ratio, in the same order.</param>
    internal sealed record Snapshot(
        WorkspaceNode[] Nodes,
        float[] Ratios,
        Dictionary<ViewerPane, PaneState> Panes,
        ViewerPane ActivePane,
        ViewerPane? MaximizedPane)
    {
        internal static Snapshot Of(ViewerWorkspace workspace)
        {
            List<WorkspaceNode> nodes = [];
            List<float> ratios = [];
            Dictionary<ViewerPane, PaneState> panes = [];
            Collect(workspace.Root, parent: null);
            return new Snapshot([.. nodes], [.. ratios], panes, workspace.ActivePane, workspace.MaximizedPane);

            void Collect(WorkspaceNode node, WorkspaceSplit? parent)
            {
                nodes.Add(node);
                switch (node)
                {
                    case WorkspaceSplit split:
                        ratios.Add(split.Ratio);
                        Collect(split.First, split);
                        Collect(split.Second, split);
                        break;

                    case ViewerPane pane:
                        panes.Add(pane, new PaneState(pane.Revision, pane.ActiveTab, parent));
                        break;
                }
            }
        }
    }

    internal readonly record struct PaneState(int Revision, ViewerSession ActiveTab, WorkspaceSplit? Parent);
}
