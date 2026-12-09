using Dameview.Imaging.Decoding;

namespace Dameview.Benchmarks;

/// <summary>
/// Runs of consecutive images from one folder that no earlier run has touched, so they are read
/// from the disk rather than from a cache. Used files are remembered across runs.
/// </summary>
internal sealed class FreshFiles
{
    private static readonly string UsedListPath = Path.Combine(Path.GetTempPath(), "Dameview.Benchmarks.used.txt");

    private readonly List<string[]> _folders = [];
    private readonly HashSet<string> _used = [with(StringComparer.OrdinalIgnoreCase)];
    private readonly bool _reuse;
    private readonly Random _random = new();

    /// <param name="extensions">Only these, or every format WIC can decode when null.</param>
    /// <param name="reuse">Allow files earlier runs read, for folders too small to stay cold.</param>
    internal FreshFiles(string root, IReadOnlySet<string>? extensions, bool reuse)
    {
        _reuse = reuse;
        if (extensions is null)
        {
            using var decoder = new ImageDecoder();
            extensions = decoder.GetProbablySupportedExtensions();
        }

        var options = new EnumerationOptions { IgnoreInaccessible = true };
        var recursive = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true };
        foreach (string folder in Directory.EnumerateDirectories(root, "*", recursive).Prepend(root))
        {
            string[] files = [.. Directory.EnumerateFiles(folder, "*", options)
                .Where(file => extensions.Contains(Path.GetExtension(file)))
                .Order(StringComparer.OrdinalIgnoreCase)];
            if (files.Length > 0)
            {
                _folders.Add(files);
            }
        }

        if (!reuse && File.Exists(UsedListPath))
        {
            _used.UnionWith(File.ReadLines(UsedListPath));
        }
    }

    internal int FileCount => _folders.Sum(files => files.Length);

    /// <summary>A random run of <paramref name="count"/> unused files, or null when none is left.</summary>
    internal string[]? TakeRun(int count)
    {
        List<(string[] Files, int Start)> candidates = [];
        foreach (string[] files in _folders)
        {
            int unusedInARow = 0;
            for (int index = 0; index < files.Length; index++)
            {
                unusedInARow = _used.Contains(files[index]) ? 0 : unusedInARow + 1;
                if (unusedInARow >= count)
                {
                    candidates.Add((files, index - count + 1));
                }
            }
        }

        if (candidates.Count == 0)
        {
            return null;
        }

        (string[] folder, int start) = candidates[_random.Next(candidates.Count)];
        string[] run = folder[start..(start + count)];
        if (!_reuse)
        {
            _used.UnionWith(run);
            File.AppendAllLines(UsedListPath, run);
        }

        return run;
    }

    internal static void ForgetUsed() => File.Delete(UsedListPath);
}
