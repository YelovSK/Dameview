namespace Dameview.Navigation;

/// <param name="CurrentPosition">Where the current file is in the entries, or null when it is not listed there.</param>
internal sealed record FolderListing(FolderEntry[] Entries, FolderEntry? CurrentEntry, int? CurrentPosition)
{
    internal static FolderListing Empty { get; } = new([], null, null);
}

internal sealed class FolderNavigator
{
    private static readonly StringComparer _pathComparer = StringComparer.OrdinalIgnoreCase;

    private NavigationEntry[] _files = [];
    private int _currentIndex = -1;
    // Sorted indices into _files. Without a filter the file order already is the navigation order.
    private int[]? _matches;

    private int MatchCount => _matches?.Length ?? _files.Length;
    private int FileIndex(int position) => _matches?[position] ?? position;

    internal FolderSort Sort { get; private set; } = FolderSort.NameAscending;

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

    internal FolderListing Listing => new(Entries, CurrentEntry, CurrentPosition);

    private string? CurrentPath => _currentIndex >= 0 ? _files[_currentIndex].Path : null;
    internal FolderEntry? CurrentEntry => _currentIndex >= 0 ? _files[_currentIndex].Metadata : null;

    /// <summary>Where the current file is in <see cref="Entries"/>, or null when it is not listed there.</summary>
    internal int? CurrentPosition
    {
        get
        {
            if (CurrentEntry is null)
            {
                return null;
            }

            int position = _matches is null ? _currentIndex : Array.BinarySearch(_matches, _currentIndex);
            if (position < 0)
            {
                return null;
            }

            int unlisted = 0;
            for (int earlier = 0; earlier < position; earlier++)
            {
                if (_files[FileIndex(earlier)].Metadata is null)
                {
                    unlisted++;
                }
            }

            return position - unlisted;
        }
    }

    internal void Clear() => SetFiles([], null);

    /// <summary>Replaces the files with a fresh listing, such as a rescan's.</summary>
    /// <returns>
    /// The file that became current because the current one is gone, which is the next one that
    /// is still there. Null when the current file is still there or nothing is left to replace it.
    /// </returns>
    internal string? ReplaceFiles(IEnumerable<FolderEntry> files)
    {
        FolderEntry[] listing = [.. files];
        string? currentPath = CurrentPath;

        // A current file that was never listed, such as one the scan skipped, is not gone.
        string? successor = null;
        if (CurrentEntry is not null
            && !Array.Exists(listing, file => _pathComparer.Equals(file.FullName, currentPath)))
        {
            HashSet<string> remaining = [with(_pathComparer), .. listing.Select(file => file.FullName)];
            for (int offset = 1; RelativeIndex(offset) is int index; offset++)
            {
                if (remaining.Contains(_files[index].Path))
                {
                    successor = _files[index].Path;
                    break;
                }
            }
        }

        NavigationEntry[] entries = Array.ConvertAll(listing, static file => new NavigationEntry(file.FullName, file));
        SortFiles(entries, Sort);
        SetFiles(entries, successor ?? currentPath);
        return successor;
    }

    /// <summary>Adds files found after those already known, such as a later batch of a scan.</summary>
    internal void AddFiles(IEnumerable<FolderEntry> files)
    {
        NavigationEntry[] added = [.. files.Select(file => new NavigationEntry(file.FullName, file))];
        if (added.Length == 0)
        {
            return;
        }

        SortFiles(added, Sort);
        SetFiles(Merge(_files, added, Sort), CurrentPath);
    }

    private void SetFiles(NavigationEntry[] files, string? currentPath)
    {
        int index = currentPath is null ? -1 : IndexOf(files, currentPath);
        if (currentPath is not null && index < 0)
        {
            InsertUnlisted(files, currentPath);
            return;
        }

        SetFiles(files, index);
    }

    private void SetFiles(NavigationEntry[] files, int currentIndex)
    {
        _files = files;
        _currentIndex = currentIndex;
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        _matches = NameFilter.Length == 0
            ? null
            : [.. Enumerable.Range(0, _files.Length)
                .Where(index => _files[index].Name.Contains(NameFilter, StringComparison.OrdinalIgnoreCase))];

        var entries = new FolderEntry[MatchCount];
        int count = 0;
        for (int position = 0; position < entries.Length; position++)
        {
            if (_files[FileIndex(position)].Metadata is { } entry)
            {
                entries[count++] = entry;
            }
        }

        Array.Resize(ref entries, count);
        Entries = entries;
    }

    /// <summary>Offsets count matching files and wrap around, omitting the current path and repeats.</summary>
    internal List<string> GetRelativePaths(IEnumerable<int> offsets)
    {
        List<string> paths = [];
        foreach (int offset in offsets)
        {
            if (RelativeIndex(offset) is int index && !paths.Contains(_files[index].Path))
            {
                paths.Add(_files[index].Path);
            }
        }

        return paths;
    }

    internal bool HasOtherMatch => RelativeIndex(1) is not null;

    internal string? MoveToNextPath() => MoveToRelativePath(1);
    internal string? MoveToPreviousPath() => MoveToRelativePath(-1);

    private string? MoveToRelativePath(int direction)
    {
        if (RelativeIndex(direction) is not int index)
        {
            return null;
        }

        _currentIndex = index;
        return _files[index].Path;
    }

    private int? RelativeIndex(int offset)
    {
        int count = MatchCount;
        if (_currentIndex < 0 || count == 0 || offset == 0)
        {
            return null;
        }

        int position = _matches is null ? _currentIndex : Array.BinarySearch(_matches, _currentIndex);
        int available = position < 0 ? count : count - 1;
        if (offset > available || offset < -available)
        {
            return null;
        }

        // If the current file is hidden, the next match is already at its insertion point.
        if (position < 0)
        {
            position = ~position - (offset > 0 ? 1 : 0);
        }

        return FileIndex((position + offset + count) % count);
    }

    private static int IndexOf(NavigationEntry[] files, string path) =>
        Array.FindIndex(files, file => _pathComparer.Equals(file.Path, path));

    private void InsertUnlisted(NavigationEntry[] files, string path)
    {
        var entry = new NavigationEntry(path, null);
        NavigationEntry[] merged = Merge(files, [entry], Sort);
        SetFiles(merged, Array.IndexOf(merged, entry));
    }

    /// <summary>Makes a file current, adding it if unlisted. A null path clears the selection.</summary>
    /// <returns>The direction in sort order when moving between two distinct files already in the folder, otherwise null.</returns>
    internal BrowseDirection? SetCurrent(string? path)
    {
        int previous = _currentIndex;
        if (path is null)
        {
            _currentIndex = -1;
            return null;
        }

        string fullPath = Path.GetFullPath(path);
        int index = IndexOf(_files, fullPath);
        if (index < 0)
        {
            InsertUnlisted(_files, fullPath);
            return null;
        }

        _currentIndex = index;
        return previous < 0 || previous == index ? null
            : index > previous ? BrowseDirection.Forward : BrowseDirection.Backward;
    }

    internal void SetSort(FolderSort sort)
    {
        if (sort == Sort)
        {
            return;
        }

        string? currentPath = CurrentPath;
        Sort = sort;
        SortFiles(_files, Sort);
        SetFiles(_files, currentPath);
    }

    private static void SortFiles(NavigationEntry[] files, FolderSort sort)
    {
        Array.Sort(files, (left, right) => Compare(left, right, sort));
    }

    private static NavigationEntry[] Merge(NavigationEntry[] left, NavigationEntry[] right, FolderSort sort)
    {
        var merged = new NavigationEntry[left.Length + right.Length];
        int leftIndex = 0;
        int rightIndex = 0;
        int count = 0;
        while (leftIndex < left.Length || rightIndex < right.Length)
        {
            if (leftIndex == left.Length
                || (rightIndex < right.Length && Compare(right[rightIndex], left[leftIndex], sort) < 0))
            {
                merged[count++] = right[rightIndex++];
                continue;
            }

            // The scan can reach an opened file after the user has already moved on.
            NavigationEntry known = left[leftIndex++];
            if (known.Metadata is not null || IndexOf(right, known.Path) < 0)
            {
                merged[count++] = known;
            }
        }

        Array.Resize(ref merged, count);
        return merged;
    }

    private static int Compare(NavigationEntry left, NavigationEntry right, FolderSort sort)
    {
        bool needsMetadata = sort is not (FolderSort.NameAscending or FolderSort.NameDescending
            or FolderSort.TypeAscending or FolderSort.TypeDescending);
        if (needsMetadata && (left.Metadata is null || right.Metadata is null))
        {
            return left.Metadata is null
                ? right.Metadata is null ? NaturalOrder.Compare(left.Path, right.Path) : 1
                : -1;
        }

        int result = sort switch
        {
            FolderSort.NameAscending => NaturalOrder.Compare(left.Name, right.Name),
            FolderSort.NameDescending => NaturalOrder.Compare(right.Name, left.Name),
            FolderSort.DateModifiedNewest => right.Metadata!.LastWriteTimeUtc.CompareTo(left.Metadata!.LastWriteTimeUtc),
            FolderSort.DateModifiedOldest => left.Metadata!.LastWriteTimeUtc.CompareTo(right.Metadata!.LastWriteTimeUtc),
            FolderSort.DateCreatedNewest => right.Metadata!.CreationTimeUtc.CompareTo(left.Metadata!.CreationTimeUtc),
            FolderSort.DateCreatedOldest => left.Metadata!.CreationTimeUtc.CompareTo(right.Metadata!.CreationTimeUtc),
            FolderSort.SizeLargest => right.Metadata!.Length.CompareTo(left.Metadata!.Length),
            FolderSort.SizeSmallest => left.Metadata!.Length.CompareTo(right.Metadata!.Length),
            FolderSort.TypeAscending => CompareExtensions(left.Name, right.Name),
            FolderSort.TypeDescending => CompareExtensions(right.Name, left.Name),
            _ => throw new ArgumentOutOfRangeException(nameof(sort), sort, null),
        };

        return result != 0
            ? result
            : NaturalOrder.Compare(left.Path, right.Path);
    }

    private static int CompareExtensions(string left, string right) =>
        Path.GetExtension(left.AsSpan()).CompareTo(Path.GetExtension(right.AsSpan()), StringComparison.OrdinalIgnoreCase);

    private readonly record struct NavigationEntry(string Path, FolderEntry? Metadata)
    {
        internal string Name { get; } = Metadata?.Name ?? System.IO.Path.GetFileName(Path);
    }
}
