using Dameview.Imaging.Loading;
using Dameview.Navigation;
using Dameview.Viewing;

namespace Dameview.Tests.Viewing;

internal static class TestTabs
{
    internal static ViewerTab Create()
    {
        var session = new ViewerSession(new FolderNavigator(), new FolderSortMemory(), new SilentFolderMonitor(), new SilentImageLoader());
        return new ViewerTab(session);
    }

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
