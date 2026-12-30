namespace Dameview.Navigation;

/// <summary>Orders files by a sort. Only the same path compares as equal, since ties fall back to it.</summary>
internal sealed class FolderEntryComparer(FolderSort sort) : IComparer<FolderEntry>
{
    internal FolderSort Sort { get; } = sort;

    /// <summary>Whether the order depends on more than the path.</summary>
    internal bool ComparesMetadata => Sort is not (FolderSort.NameAscending or FolderSort.NameDescending
        or FolderSort.TypeAscending or FolderSort.TypeDescending);

    public int Compare(FolderEntry? left, FolderEntry? right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        int result = Sort switch
        {
            FolderSort.NameAscending => NaturalOrder.Compare(left.Name, right.Name),
            FolderSort.NameDescending => NaturalOrder.Compare(right.Name, left.Name),
            FolderSort.DateModifiedNewest => right.LastWriteTimeUtc.CompareTo(left.LastWriteTimeUtc),
            FolderSort.DateModifiedOldest => left.LastWriteTimeUtc.CompareTo(right.LastWriteTimeUtc),
            FolderSort.DateCreatedNewest => right.CreationTimeUtc.CompareTo(left.CreationTimeUtc),
            FolderSort.DateCreatedOldest => left.CreationTimeUtc.CompareTo(right.CreationTimeUtc),
            FolderSort.SizeLargest => right.Length.CompareTo(left.Length),
            FolderSort.SizeSmallest => left.Length.CompareTo(right.Length),
            FolderSort.TypeAscending => CompareExtensions(left.Name, right.Name),
            FolderSort.TypeDescending => CompareExtensions(right.Name, left.Name),
            _ => throw new InvalidOperationException($"Unknown sort {Sort}."),
        };

        return result != 0
            ? result
            : NaturalOrder.Compare(left.FullName, right.FullName);
    }

    private static int CompareExtensions(string left, string right) =>
        Path.GetExtension(left.AsSpan()).CompareTo(Path.GetExtension(right.AsSpan()), StringComparison.OrdinalIgnoreCase);
}
