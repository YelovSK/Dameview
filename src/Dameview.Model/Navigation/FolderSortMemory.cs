using System.Text;

namespace Dameview.Navigation;

internal interface IFolderSorts
{
    public event Action? Changed;
    public FolderSortChoice Resolve(string folderPath);

    /// <param name="sort">Null forgets the folder's own sort, so it inherits one again.</param>
    public void Set(string folderPath, FolderSort? sort, bool includesSubfolders);
}

internal sealed class FolderSortMemory : IFolderSorts
{
    private const int Limit = 1000;
    private const string FolderOnly = "folder";
    private const string WithSubfolders = "subfolders";

    private readonly OrderedDictionary<string, Entry> _entries = [with(StringComparer.OrdinalIgnoreCase)];

    public event Action? Changed;

    public FolderSortChoice Resolve(string folderPath) =>
        new(_entries.GetValueOrDefault(folderPath)?.Sort, FindInherited(folderPath));

    private InheritedFolderSort? FindInherited(string folderPath)
    {
        for (string? parent = Path.GetDirectoryName(folderPath);
             !string.IsNullOrEmpty(parent);
             parent = Path.GetDirectoryName(parent))
        {
            if (_entries.TryGetValue(parent, out Entry? entry, out int index) && entry.IncludesSubfolders)
            {
                return new InheritedFolderSort(entry.Sort, _entries.GetAt(index).Key);
            }
        }

        return null;
    }

    public void Set(string folderPath, FolderSort? sort, bool includesSubfolders)
    {
        bool removed = _entries.Remove(folderPath);
        if (sort is { } value)
        {
            _entries.Add(folderPath, new Entry(value, includesSubfolders));
            if (_entries.Count > Limit)
            {
                _entries.RemoveAt(0);
            }
        }
        else if (!removed)
        {
            return;
        }

        Changed?.Invoke();
    }

    /// <summary>
    /// One line per folder, least recently changed first, holding the sort, whether subfolders use
    /// it, and the folder path, separated by tabs.
    /// </summary>
    internal string Write()
    {
        var text = new StringBuilder();
        foreach ((string path, Entry entry) in _entries)
        {
            text.Append(entry.Sort)
                .Append('\t')
                .Append(entry.IncludesSubfolders ? WithSubfolders : FolderOnly)
                .Append('\t')
                .Append(path)
                .Append('\n');
        }

        return text.ToString();
    }

    /// <summary>Reads what <see cref="Write"/> wrote, skipping lines it cannot read.</summary>
    internal static FolderSortMemory Read(string text)
    {
        var memory = new FolderSortMemory();
        foreach (string line in text.Split('\n'))
        {
            if (line.TrimEnd('\r').Split('\t') is [string sortText, string scope and (FolderOnly or WithSubfolders), string path]
                && path.Length > 0
                && Enum.TryParse(sortText, out FolderSort sort)
                && Enum.IsDefined(sort))
            {
                memory.Set(path, sort, scope == WithSubfolders);
            }
        }

        return memory;
    }

    private sealed record Entry(FolderSort Sort, bool IncludesSubfolders);
}

/// <param name="Own">The sort picked for the folder itself.</param>
/// <param name="Inherited">The sort of the nearest parent folder whose sort applies to its subfolders.</param>
internal readonly record struct FolderSortChoice(FolderSort? Own, InheritedFolderSort? Inherited)
{
    internal FolderSort? Sort => Own ?? Inherited?.Sort;
}

internal readonly record struct InheritedFolderSort(FolderSort Sort, string FolderPath);
