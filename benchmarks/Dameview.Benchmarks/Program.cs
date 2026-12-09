using System.Globalization;
using Dameview.Benchmarks;
using Dameview.Settings;

const string Usage = """
    End-to-end benchmarks of image loading through the app's own pipeline.
    Build in Release: dotnet run -c Release --project benchmarks/Dameview.Benchmarks -- <command>

    browse <folder> [--interval 33] [--steps 30] [--preload 3] [--rounds 5]
        Steps through images at a fixed pace. 33 ms is roughly a held arrow key.
    burst <folder> [--files 10] [--rounds 8]
        Preloads a run of images at once.
    forget
        Forgets which files earlier runs read, so they count as unused again.

    Shared options:
      --ext .jpg,.png   only these formats (default: everything WIC decodes)
      --cache <MB>      image cache size (default: the app's default)
      --reuse           allow files earlier runs read; reads then come from caches
    """;

if (args.Length == 0)
{
    Console.WriteLine(Usage);
    return 1;
}

if (args[0] == "forget")
{
    FreshFiles.ForgetUsed();
    return 0;
}

if (args.Length < 2 || args[0] is not ("browse" or "burst"))
{
    Console.WriteLine(Usage);
    return 1;
}

Dictionary<string, string?> options = ParseOptions(args[2..]);
IReadOnlySet<string>? extensions = options.TryGetValue("--ext", out string? extList) && extList is not null
    ? extList.Split(',').ToHashSet(StringComparer.OrdinalIgnoreCase)
    : null;
int cacheMegabytes = Number("--cache", new AppSettings().ImageCacheMegabytes);
var files = new FreshFiles(args[1], extensions, options.ContainsKey("--reuse"));
Console.WriteLine($"{files.FileCount} images under {args[1]}");

if (args[0] == "browse")
{
    BrowseBenchmark.Run(
        files,
        TimeSpan.FromMilliseconds(Number("--interval", 33)),
        // The first and last steps wait for their image, so they don't count as browsing.
        Math.Max(Number("--steps", 30), 3),
        Number("--preload", new AppSettings().PreloadAhead),
        Number("--rounds", 5),
        cacheMegabytes * 1024L * 1024L);
}
else
{
    BurstBenchmark.Run(files, Number("--files", 10), Number("--rounds", 8), cacheMegabytes * 1024L * 1024L);
}

return 0;

int Number(string name, int fallback) =>
    options.TryGetValue(name, out string? value) && value is not null
        ? int.Parse(value, CultureInfo.InvariantCulture)
        : fallback;

static Dictionary<string, string?> ParseOptions(string[] args)
{
    var options = new Dictionary<string, string?>(StringComparer.Ordinal);
    for (int index = 0; index < args.Length; index++)
    {
        bool hasValue = index + 1 < args.Length && !args[index + 1].StartsWith("--", StringComparison.Ordinal);
        options[args[index]] = hasValue ? args[++index] : null;
    }

    return options;
}
