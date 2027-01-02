using Dameview.Navigation;
using Dameview.Viewing;

namespace Dameview.Tests.Viewing;

internal static class TestTabs
{
    internal static ViewerSession Create() =>
        new(new FolderNavigator(), new FolderSortMemory(), new SilentFolderMonitor(), new ManualImageLoader());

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
