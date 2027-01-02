namespace Dameview.Navigation;

public sealed record FolderEntry(
    string FullName,
    long Length,
    DateTime CreationTimeUtc,
    DateTime LastWriteTimeUtc)
{
    public string Name { get; } = Path.GetFileName(FullName);
}
