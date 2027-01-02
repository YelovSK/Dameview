namespace Dameview.Viewing;

// Owns a non-empty tab group and its active-tab state. Changes to its tabs are announced by the
// workspace, once a whole workspace operation is done.
internal sealed class ViewerPane : WorkspaceNode, IDisposable
{
    private readonly List<ViewerSession> _tabs = [];
    private readonly Dictionary<ViewerSession, Action> _sessionChangedHandlers = [];

    internal ViewerPane(ViewerSession initialTab)
    {
        AddTab(initialTab);
    }

    internal event Action? ActiveTabStateChanged;
    internal event Action? TabPathChanged;

    /// <summary>Goes up whenever the tabs are added, removed, moved or selected, or a tab opens a different path.</summary>
    internal int Revision { get; private set; }

    internal int Count => _tabs.Count;
    internal int ActiveIndex { get; private set; }
    internal IReadOnlyList<ViewerSession> Tabs => _tabs;
    internal ViewerSession ActiveTab => _tabs[ActiveIndex];
    internal override IEnumerable<ViewerPane> Panes => [this];
    internal override ViewerPane FirstPane => this;

    internal int IndexOf(ViewerSession tab) => _tabs.IndexOf(tab);
    /// <summary>Whether the pane holds nothing but a tab that never opened an image.</summary>
    internal bool IsEmpty => Count == 1 && ActiveTab.State.RequestedPath is null;

    internal void AddTab(ViewerSession tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        AttachTab(tab);
        _tabs.Add(tab);
        Revision++;
    }

    internal void InsertTab(ViewerSession tab, int index, bool select)
    {
        ArgumentNullException.ThrowIfNull(tab);
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)index, (uint)_tabs.Count);
        ViewerSession activeTab = ActiveTab;
        AttachTab(tab);
        _tabs.Insert(index, tab);
        ActiveIndex = select ? index : _tabs.IndexOf(activeTab);
        Revision++;
    }

    /// <remarks>Detaching the last tab leaves the pane empty, which only its removal may follow.</remarks>
    internal ViewerSession DetachTab(ViewerSession tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        int index = _tabs.IndexOf(tab);
        if (index < 0)
        {
            throw new ArgumentException("The tab does not belong to this pane.", nameof(tab));
        }

        ViewerSession activeTab = ActiveTab;
        UnsubscribeTab(tab);
        _tabs.RemoveAt(index);
        if (_tabs.Count > 0)
        {
            int activeIndex = _tabs.IndexOf(activeTab);
            ActiveIndex = activeIndex >= 0 ? activeIndex : Math.Min(index, _tabs.Count - 1);
        }

        Revision++;
        return tab;
    }

    /// <param name="insertionIndex">Where the tab goes among the pane's other tabs, which is also where it ends up.</param>
    internal void MoveTab(ViewerSession tab, int insertionIndex)
    {
        ArgumentNullException.ThrowIfNull(tab);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)insertionIndex, (uint)_tabs.Count);
        int sourceIndex = _tabs.IndexOf(tab);
        if (sourceIndex < 0)
        {
            throw new ArgumentException("The tab does not belong to this pane.", nameof(tab));
        }

        if (sourceIndex == insertionIndex)
        {
            return;
        }

        ViewerSession activeTab = ActiveTab;
        _tabs.RemoveAt(sourceIndex);
        _tabs.Insert(insertionIndex, tab);
        ActiveIndex = _tabs.IndexOf(activeTab);
        Revision++;
    }

    internal void SelectRelativeTab(int offset)
    {
        if (_tabs.Count < 2)
        {
            return;
        }

        SelectTab((ActiveIndex + offset + _tabs.Count) % _tabs.Count);
    }

    internal void SelectTab(int index)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, (uint)_tabs.Count);
        if (ActiveIndex == index)
        {
            return;
        }

        ActiveIndex = index;
        Revision++;
    }

    internal bool CloseTab(int index)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, (uint)_tabs.Count);
        if (_tabs.Count == 1)
        {
            return false;
        }

        ViewerSession closing = DetachTab(_tabs[index]);
        closing.Dispose();
        return true;
    }

    public void Dispose()
    {
        foreach (ViewerSession tab in _tabs)
        {
            UnsubscribeTab(tab);
            tab.Dispose();
        }

        _tabs.Clear();
    }

    private void AttachTab(ViewerSession tab)
    {
        string? listedPath = tab.State.RequestedPath;
        Action handler = () =>
        {
            if (ReferenceEquals(tab, ActiveTab))
            {
                ActiveTabStateChanged?.Invoke();
            }

            string? path = tab.State.RequestedPath;
            if (path != listedPath)
            {
                listedPath = path;
                Revision++;
                TabPathChanged?.Invoke();
            }
        };
        _sessionChangedHandlers.Add(tab, handler);
        tab.StateChanged += handler;
    }

    private void UnsubscribeTab(ViewerSession tab)
    {
        Action handler = _sessionChangedHandlers[tab];
        tab.StateChanged -= handler;
        _sessionChangedHandlers.Remove(tab);
    }
}
