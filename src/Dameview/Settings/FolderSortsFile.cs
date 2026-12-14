using Dameview.Diagnostics;
using Dameview.Navigation;

namespace Dameview.Settings;

internal sealed class FolderSortsFile : IFolderSorts
{
    private readonly string _path;
    private FolderSortMemory _memory;

    internal FolderSortsFile(string? path = null)
    {
        _path = path ?? Path.Combine(Path.GetDirectoryName(SettingsService.DefaultPath)!, "folder-sorts.txt");
        try
        {
            _memory = Read();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.Error("Settings", "Could not load folder sorts.", exception);
            _memory = new FolderSortMemory();
        }
    }

    public event Action? Changed;

    public FolderSortChoice Resolve(string folderPath) => _memory.Resolve(folderPath);

    public void Set(string folderPath, FolderSort? sort, bool includesSubfolders)
    {
        try
        {
            _memory = Save(folderPath, sort, includesSubfolders);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or WaitHandleCannotBeOpenedException)
        {
            Log.Error("Settings", "Could not save folder sorts.", exception);
            _memory.Set(folderPath, sort, includesSubfolders);
        }

        Changed?.Invoke();
    }

    private FolderSortMemory Save(string folderPath, FolderSort? sort, bool includesSubfolders)
    {
        using var mutex = new Mutex("Dameview.FolderSorts", new NamedWaitHandleOptions { CurrentSessionOnly = false });
        try
        {
            if (!mutex.WaitOne(TimeSpan.FromSeconds(2)))
            {
                throw new IOException("Timed out waiting to save folder sorts.");
            }
        }
        catch (AbandonedMutexException)
        {
            // WaitOne granted ownership when the previous writer exited.
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            FolderSortMemory latest = Read();
            latest.Set(folderPath, sort, includesSubfolders);
            AtomicFile.WriteAllText(_path, latest.Write());
            return latest;
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }

    private FolderSortMemory Read()
    {
        try
        {
            // An instance starting up must allow another to replace the file.
            using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return FolderSortMemory.Read(reader.ReadToEnd());
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return new FolderSortMemory();
        }
    }
}
