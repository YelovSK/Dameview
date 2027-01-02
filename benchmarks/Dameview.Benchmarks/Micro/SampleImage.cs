using System.Reflection;
using Dameview.Imaging.Decoding;
using Vortice.WIC;

namespace Dameview.Benchmarks.Micro;

/// <summary>
/// An image for the micro benchmarks: one of the samples make-samples.ps1 generates, or a typical
/// image picked from a folder given on the command line.
/// </summary>
public sealed class SampleImage
{
    // Read from the project rather than copied next to the build, so generating them needs no rebuild.
    internal static readonly string GeneratedFolder = typeof(SampleImage).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "SamplesFolder").Value!;
    private static readonly string PickedFolder = Path.Combine(Path.GetTempPath(), "Dameview.Benchmarks.samples");
    private const int MaxClassifiedPerFormat = 50;
    private static SampleImage[]? s_all;

    private SampleImage(string path, int frameCount)
    {
        FilePath = path;
        FrameCount = frameCount;
    }

    internal string FilePath { get; }
    internal int FrameCount { get; }

    /// <summary>A folder to pick images from instead of using the committed samples.</summary>
    internal static string? SourceFolder { get; set; }

    internal static IEnumerable<SampleImage> Still() => All().Where(image => image.FrameCount == 1);

    internal static IEnumerable<SampleImage> Animated() => All().Where(image => image.FrameCount > 1);

    private static SampleImage[] All()
    {
        if (s_all is not null)
        {
            return s_all;
        }

        using var decoder = new WicDecoder();
        HashSet<string> extensions = decoder.GetProbablySupportedExtensions();
        s_all = SourceFolder is null
            ? [.. Directory.EnumerateFiles(GeneratedFolder)
                .Where(path => extensions.Contains(Path.GetExtension(path)))
                .Order(StringComparer.Ordinal)
                .Select(path => new SampleImage(path, CountFrames(path)))]
            : PickFrom(SourceFolder, extensions);
        if (s_all.Length == 0)
        {
            throw new InvalidOperationException(
                $"No sample images in {GeneratedFolder}. Run make-samples.ps1 there, or pass --images <folder>.");
        }

        return s_all;
    }

    // Copies the median-sized still and animated file of each format, which are typical of the
    // folder without its outliers, to a local folder so decoding never waits on a network share.
    // Telling animated files apart means opening them, so only a spread of sizes is looked at.
    private static SampleImage[] PickFrom(string folder, HashSet<string> extensions)
    {
        using var decoder = new WicDecoder();
        Directory.CreateDirectory(PickedFolder);
        return [.. Directory.EnumerateFiles(folder, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
            .Where(path => extensions.Contains(Path.GetExtension(path)))
            .Select(path => new FileInfo(path))
            .GroupBy(file => file.Extension.ToLowerInvariant())
            .SelectMany(group =>
            {
                FileInfo[] bySize = [.. group.OrderBy(file => file.Length)];
                int step = Math.Max(1, bySize.Length / MaxClassifiedPerFormat);
                return bySize
                    .Where((_, index) => index % step == 0)
                    .Select(file => (File: file, IsAnimated: IsAnimated(decoder, file.FullName)));
            })
            .GroupBy(sample => (Extension: sample.File.Extension.ToLowerInvariant(), sample.IsAnimated))
            .OrderBy(group => group.Key.IsAnimated)
            .ThenBy(group => group.Key.Extension, StringComparer.Ordinal)
            .Select(group =>
            {
                FileInfo[] bySize = [.. group.Select(sample => sample.File)];
                string name = (group.Key.IsAnimated ? "animated" : "still") + group.Key.Extension;
                string local = Path.Combine(PickedFolder, name);
                bySize[bySize.Length / 2].CopyTo(local, overwrite: true);
                return new SampleImage(local, CountFrames(local));
            })];
    }

    private static bool IsAnimated(WicDecoder decoder, string path)
    {
        try
        {
            using WicDecoder.OpenedImage image = decoder.Open(path);
            return image.AnimationDecoder is not null && image.Info.FrameCount > 1;
        }
        catch (SharpGen.Runtime.SharpGenException)
        {
            return false;
        }
    }

    private static int CountFrames(string path)
    {
        try
        {
            using var factory = new IWICImagingFactory2();
            using IWICBitmapDecoder decoder = factory.CreateDecoderFromFileName(
                path, FileAccess.Read, DecodeOptions.CacheOnDemand);
            return (int)decoder.FrameCount;
        }
        catch (SharpGen.Runtime.SharpGenException)
        {
            return 0;
        }
    }

    // BenchmarkDotNet shortens parameter names past 20 characters.
    public override string ToString() => FrameCount > 1
        ? $"{Path.GetFileName(FilePath)} {FrameCount}f"
        : $"{Path.GetFileName(FilePath)} {new FileInfo(FilePath).Length / 1024} KB";
}
