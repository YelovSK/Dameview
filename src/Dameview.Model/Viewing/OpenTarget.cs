using Dameview.Navigation;

namespace Dameview.Viewing;

/// <summary>A path to open, resolved to an image and its folder, to a folder alone, or to an error.</summary>
public sealed class OpenTarget
{
    public OpenTarget(string path)
    {
        OriginalPath = path;
        try
        {
            string fullPath = Path.GetFullPath(path);
            if (Directory.Exists(fullPath))
            {
                DirectoryPath = fullPath;
                return;
            }

            DirectoryPath = Path.GetDirectoryName(fullPath)
                ?? throw new ArgumentException("The image path has no containing directory.", nameof(path));
            ImagePath = fullPath;
        }
        catch (Exception exception) when (FolderSource.IsRecoverableError(exception))
        {
            Error = exception.Message;
        }
    }

    internal string OriginalPath { get; }
    internal string? DirectoryPath { get; }
    public string? ImagePath { get; }
    internal string? Error { get; }
}
