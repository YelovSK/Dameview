namespace Dameview.Navigation;

internal interface IFolderWatcher : IDisposable
{
    // Null when the watcher could not report a specific path.
    public event Action<string?>? Changed;

    public void Start(FolderScope scope);
}

internal sealed class FileSystemFolderWatcher : IFolderWatcher
{
    private FileSystemWatcher? _watcher;

    public event Action<string?>? Changed;

    public void Start(FolderScope scope)
    {
        _watcher?.Dispose();
        _watcher = null;
        var watcher = new FileSystemWatcher(scope.DirectoryPath)
        {
            NotifyFilter = NotifyFilters.FileName
                | NotifyFilters.LastWrite
                | NotifyFilters.Size
                | NotifyFilters.CreationTime,
            IncludeSubdirectories = scope.Recursive,
        };
        watcher.Changed += (_, e) => Changed?.Invoke(e.FullPath);
        watcher.Created += (_, e) => Changed?.Invoke(e.FullPath);
        watcher.Deleted += (_, e) => Changed?.Invoke(e.FullPath);
        watcher.Renamed += (_, e) =>
        {
            Changed?.Invoke(e.FullPath);
            Changed?.Invoke(e.OldFullPath);
        };
        watcher.Error += (_, _) => Changed?.Invoke(null);
        watcher.EnableRaisingEvents = true;
        _watcher = watcher;
    }

    public void Dispose()
    {
        _watcher?.Dispose();
        _watcher = null;
    }
}
