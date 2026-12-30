namespace Dameview.Navigation;

/// <param name="CurrentPosition">Where the current file is in the entries, or null when it is not listed there.</param>
internal sealed record FolderListing(FolderEntry[] Entries, FolderEntry? CurrentEntry, int? CurrentPosition)
{
    internal static FolderListing Empty { get; } = new([], null, null);
}

/// <summary>
/// The sorted, filtered files of a folder and which one is current. The current file does not have
/// to be among them: a scan may not have found it yet, or the filter may hide it. Moving then
/// starts from where it would be.
/// </summary>
internal sealed class FolderNavigator
{
    // Never modified in place, since Entries can be the same array and is handed out.
    private FolderEntry[] _files = [];
    private FolderEntryComparer _comparer = new(FolderSort.NameAscending);
    private string? _currentPath;

    internal FolderSort Sort => _comparer.Sort;

    /// <summary>Limits listing and navigation to matching names. A nonmatching current file stays current.</summary>
    internal string NameFilter
    {
        get;
        set
        {
            field = value;
            ApplyFilter();
        }
    } = string.Empty;

    /// <summary>The scanned files that match the filter, in order. Stays the same array until they change.</summary>
    internal FolderEntry[] Entries { get; private set; } = [];

    /// <summary>The current file as last scanned, or null when no scan has listed it.</summary>
    internal FolderEntry? CurrentEntry { get; private set; }

    /// <summary>Where the current file is in <see cref="Entries"/>, or null when it is not listed there.</summary>
    internal int? CurrentPosition =>
        CurrentEntry is { } current && FindPosition(current) is >= 0 and int position ? position : null;

    internal FolderListing Listing => new(Entries, CurrentEntry, CurrentPosition);

    internal bool HasOtherMatch => GetRelativeEntry(1) is not null;

    internal void Clear()
    {
        SetCurrent(null);
        SetFiles([]);
    }

    /// <summary>Replaces the files with a fresh listing, such as a rescan's.</summary>
    /// <returns>
    /// The file that became current because the current one is gone, which is the one now in its
    /// place, or the last one when none follow. Null when the current file is still there, was
    /// never listed, or nothing is left to replace it.
    /// </returns>
    internal string? ReplaceFiles(IEnumerable<FolderEntry> files) => SetFiles(SortFiles(files));

    /// <summary>Adds files found after those already known, such as a later batch of a scan.</summary>
    internal void AddFiles(IEnumerable<FolderEntry> files)
    {
        FolderEntry[] added = SortFiles(files);
        if (added.Length > 0)
        {
            SetFiles(Merge(_files, added));
        }
    }

    internal void SetSort(FolderSort sort)
    {
        if (sort == Sort)
        {
            return;
        }

        _comparer = new FolderEntryComparer(sort);
        _files = SortFiles(_files);
        ApplyFilter();
    }

    /// <summary>Makes a file current, listed or not. A null path clears the selection.</summary>
    /// <returns>The direction in sort order when moving between two distinct listed files, otherwise null.</returns>
    internal BrowseDirection? SetCurrent(string? path)
    {
        FolderEntry? previous = CurrentEntry;
        _currentPath = path is null ? null : Path.GetFullPath(path);
        CurrentEntry = FindFile(_currentPath);
        if (previous is null || CurrentEntry is null)
        {
            return null;
        }

        return _comparer.Compare(CurrentEntry, previous) switch
        {
            > 0 => BrowseDirection.Forward,
            < 0 => BrowseDirection.Backward,
            _ => null,
        };
    }

    internal string? MoveToNextPath() => MoveToRelativePath(1);
    internal string? MoveToPreviousPath() => MoveToRelativePath(-1);

    /// <summary>Offsets count matching files and wrap around, omitting the current path and repeats.</summary>
    internal List<string> GetRelativePaths(IEnumerable<int> offsets)
    {
        List<string> paths = [];
        foreach (int offset in offsets)
        {
            if (GetRelativeEntry(offset) is { } entry && !paths.Contains(entry.FullName))
            {
                paths.Add(entry.FullName);
            }
        }

        return paths;
    }

    private string? MoveToRelativePath(int offset) =>
        GetRelativeEntry(offset) is { } entry ? MoveTo(entry) : null;

    private string MoveTo(FolderEntry entry)
    {
        CurrentEntry = entry;
        _currentPath = entry.FullName;
        return entry.FullName;
    }

    private FolderEntry? GetRelativeEntry(int offset)
    {
        if (_currentPath is null || Entries.Length == 0 || offset == 0)
        {
            return null;
        }

        int count = Entries.Length;
        int position = FindCurrentPosition(_currentPath);
        int available = position < 0 ? count : count - 1;
        if (Math.Abs(offset) > available)
        {
            return null;
        }

        // From a gap, the file after it is already one step forward.
        if (position < 0)
        {
            position = ~position - (offset > 0 ? 1 : 0);
        }

        return Entries[(position + offset + count) % count];
    }

    private int FindCurrentPosition(string currentPath)
    {
        if (CurrentEntry is not null)
        {
            return FindPosition(CurrentEntry);
        }

        // Only a scan knows the dates and size, so without one those sorts have no place for it.
        return _comparer.ComparesMetadata
            ? ~0
            : FindPosition(new FolderEntry(currentPath, 0, default, default));
    }

    /// <returns>The position in <see cref="Entries"/>, or the complement of where the file would be.</returns>
    private int FindPosition(FolderEntry entry) => Array.BinarySearch(Entries, entry, _comparer);

    private FolderEntry? FindFile(string? path) =>
        path is null ? null : Array.Find(_files, file => string.Equals(file.FullName, path, StringComparison.OrdinalIgnoreCase));

    /// <returns>The file that became current because the current one is gone, if any.</returns>
    private string? SetFiles(FolderEntry[] files)
    {
        _files = files;
        ApplyFilter();

        FolderEntry? previous = CurrentEntry;
        CurrentEntry = FindFile(_currentPath);
        if (previous is null || CurrentEntry is not null || Entries.Length == 0)
        {
            return null;
        }

        int gap = ~FindPosition(previous);
        return MoveTo(Entries[Math.Min(gap, Entries.Length - 1)]);
    }

    private void ApplyFilter()
    {
        Entries = NameFilter.Length == 0
            ? _files
            : Array.FindAll(_files, file => file.Name.Contains(NameFilter, StringComparison.OrdinalIgnoreCase));
    }

    private FolderEntry[] SortFiles(IEnumerable<FolderEntry> files)
    {
        FolderEntry[] sorted = [.. files];
        Array.Sort(sorted, _comparer);
        return sorted;
    }

    private FolderEntry[] Merge(FolderEntry[] left, FolderEntry[] right)
    {
        var merged = new FolderEntry[left.Length + right.Length];
        int leftIndex = 0;
        int rightIndex = 0;
        for (int index = 0; index < merged.Length; index++)
        {
            bool takeLeft = rightIndex == right.Length
                || (leftIndex < left.Length && _comparer.Compare(left[leftIndex], right[rightIndex]) <= 0);
            merged[index] = takeLeft ? left[leftIndex++] : right[rightIndex++];
        }

        return merged;
    }
}
