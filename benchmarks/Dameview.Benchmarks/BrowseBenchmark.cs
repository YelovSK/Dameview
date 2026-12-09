using System.Diagnostics;
using Dameview.Imaging.Loading;
using Dameview.Navigation;
using Dameview.Viewing;

namespace Dameview.Benchmarks;

/// <summary>
/// Opens an image, waits for it, then steps forward through the folder at a fixed pace, loading
/// and preloading the way a tab does. A short interval is the arrow key held down; a long one is
/// someone looking at each image.
/// </summary>
internal static class BrowseBenchmark
{
    private static readonly TimeSpan GiveUpAfter = TimeSpan.FromSeconds(30);

    internal static void Run(FreshFiles files, TimeSpan interval, int steps, int preloadAhead, int rounds, long cacheBytes)
    {
        Console.WriteLine(
            $"browse: {steps} steps every {interval.TotalMilliseconds:F0} ms, preloading {preloadAhead} ahead, {rounds} rounds");
        List<double> shownTimes = [];
        List<double> firstTimes = [];
        List<double> lastTimes = [];
        int shown = 0;
        int passed = 0;
        for (int round = 0; round < rounds; round++)
        {
            if (files.TakeRun(steps + preloadAhead) is not { } run)
            {
                Console.WriteLine("Out of unused files. Run 'forget' or pass --reuse.");
                break;
            }

            RoundResult result = RunRound(run, interval, steps, preloadAhead, cacheBytes);
            double[] inTime = [.. result.Full.Skip(1).SkipLast(1).OfType<double>()];
            shown += inTime.Length;
            passed += steps - 2;
            shownTimes.AddRange(inTime);
            if (result.Full[0] is { } first)
            {
                firstTimes.Add(first);
            }

            if (result.Full[^1] is { } last)
            {
                lastTimes.Add(last);
            }

            Console.WriteLine(
                $"round {round}: full image before moving on {inTime.Length,3}/{steps - 2}"
                + $", previews only {result.PreviewOnly,3}, failed {result.Failed}"
                + $" | first {Format(result.Full[0])}, after stopping {Format(result.Full[^1])}"
                + $" | {Path.GetDirectoryName(run[0])}");
        }

        Console.WriteLine();
        Console.WriteLine($"full image before moving on: {shown}/{passed} ({100.0 * shown / Math.Max(passed, 1):F0}%)");
        Console.WriteLine($"  time to full image:     {Stats.Describe(shownTimes)}");
        Console.WriteLine($"first image:              {Stats.Describe(firstTimes)}");
        Console.WriteLine($"last image, after stopping: {Stats.Describe(lastTimes)}");
    }

    private static RoundResult RunRound(string[] run, TimeSpan interval, int steps, int preloadAhead, long cacheBytes)
    {
        using var viewer = new BenchmarkViewer(cacheBytes);
        using var loader = new ViewerImageLoader(viewer.Pipeline, new PreloadPause());
        double?[] full = new double?[steps];
        bool[] preview = new bool[steps];
        int failed = 0;
        // Held like the viewer holds what it shows, which keeps it from being evicted.
        ImageLoaded? displayed = null;
        int[] offsets = ViewerSession.GetPreloadOffsets(BrowseDirection.Forward, preloadAhead);
        long nextStep = Stopwatch.GetTimestamp();
        for (int step = 0; step < steps; step++)
        {
            long stepStarted = Stopwatch.GetTimestamp();
            int index = step;
            loader.Load(run[step], result =>
            {
                if (result is not ImageLoaded loaded)
                {
                    failed++;
                    return;
                }

                if (loaded.IsPreview)
                {
                    preview[index] = true;
                }
                else
                {
                    full[index] ??= Stopwatch.GetElapsedTime(stepStarted).TotalMilliseconds;
                }

                displayed?.Dispose();
                displayed = loaded;
            });
            loader.Preload(offsets.Select(offset => step + offset is int neighbour && neighbour >= 0 && neighbour < run.Length
                ? run[neighbour]
                : null));

            if (step > 0 && step < steps - 1)
            {
                nextStep += (long)(interval.TotalSeconds * Stopwatch.Frequency);
                viewer.Pump(nextStep);
            }
            else
            {
                int failedBefore = failed;
                viewer.Pump(
                    stepStarted + (long)(GiveUpAfter.TotalSeconds * Stopwatch.Frequency),
                    () => full[index] is not null || failed > failedBefore);
                nextStep = Stopwatch.GetTimestamp();
            }
        }

        displayed?.Dispose();
        int previewOnly = Enumerable.Range(1, steps - 2).Count(step => full[step] is null && preview[step]);
        return new RoundResult(full, previewOnly, failed);
    }

    private static string Format(double? milliseconds) =>
        milliseconds is { } value ? $"{value,6:F0} ms" : "     -   ";

    private sealed record RoundResult(double?[] Full, int PreviewOnly, int Failed);
}
