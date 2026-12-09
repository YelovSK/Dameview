using System.Diagnostics;
using Dameview.Imaging.Loading;

namespace Dameview.Benchmarks;

/// <summary>
/// Preloads a run of files all at once and times until every one is loaded, or skipped as a
/// preload the pipeline would not keep, such as an animated image.
/// </summary>
internal static class BurstBenchmark
{
    private static readonly TimeSpan GiveUpAfter = TimeSpan.FromSeconds(60);

    internal static void Run(FreshFiles files, int count, int rounds, long cacheBytes)
    {
        Console.WriteLine($"burst: {count} preloads at once, {rounds} rounds");
        List<double> walls = [];
        long totalBytes = 0;
        double totalSeconds = 0;
        for (int round = 0; round < rounds; round++)
        {
            if (files.TakeRun(count) is not { } run)
            {
                Console.WriteLine("Out of unused files. Run 'forget' or pass --reuse.");
                break;
            }

            long bytes = run.Sum(path => new FileInfo(path).Length);
            using var viewer = new BenchmarkViewer(cacheBytes);
            int done = 0;
            int failed = 0;
            long started = Stopwatch.GetTimestamp();
            ImageRequest[] requests = [.. run.Select(path => viewer.Pipeline.Request(
                new ImageKey(path, ImageVariant.Full),
                ImagePriority.Preload,
                request =>
                {
                    done++;
                    switch (request.TakeResult())
                    {
                        case ImageLoaded loaded:
                            loaded.Dispose();
                            break;
                        default:
                            failed++;
                            break;
                    }
                }))];
            viewer.Pump(started + (long)(GiveUpAfter.TotalSeconds * Stopwatch.Frequency), () => viewer.Pipeline.IsIdle);
            double wall = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            Array.ForEach(requests, request => request.Dispose());

            walls.Add(wall);
            totalBytes += bytes;
            totalSeconds += wall / 1000.0;
            Console.WriteLine(
                $"round {round}: {wall,6:F0} ms, {bytes / 1048576.0,6:F1} MB, {bytes / 1048576.0 / (wall / 1000.0),6:F1} MB/s"
                + $", skipped {run.Length - done}, failed {failed} | {Path.GetDirectoryName(run[0])}");
        }

        Console.WriteLine();
        Console.WriteLine($"time per burst: {Stats.Describe(walls)}");
        Console.WriteLine($"throughput:     {totalBytes / 1048576.0 / Math.Max(totalSeconds, double.Epsilon):F1} MB/s");
    }
}
