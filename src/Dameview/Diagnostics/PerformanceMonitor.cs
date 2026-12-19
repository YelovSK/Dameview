using System.Diagnostics;

namespace Dameview.Diagnostics;

internal readonly record struct VideoMemoryUsage(long UsedBytes, long BudgetBytes);

internal readonly record struct ProcessMemoryUsage(long WorkingSetBytes, long ManagedHeapBytes);

/// <param name="Wait">Queued, and then waiting for other loads to finish reading their files.</param>
/// <param name="Read">Includes decoding when the decoder reads the file as it goes.</param>
internal readonly record struct ImageLoadTimings(TimeSpan Wait, TimeSpan Read, TimeSpan Decode, TimeSpan Upload)
{
    internal TimeSpan Total => Wait + Read + Decode + Upload;
}

internal readonly record struct BitmapCacheUsage(int Images, long UsedBytes, long CapacityBytes);

internal readonly record struct PerformanceFrameTiming(
    long FrameStartedTimestamp,
    TimeSpan CpuTime,
    TimeSpan? GpuTime,
    TimeSpan UpdateTime = default,
    TimeSpan LayoutTime = default,
    int LayoutPasses = 0,
    long AllocatedBytes = 0,
    int DrawnElements = 0,
    int DrawOperations = 0,
    TimeSpan DrawTime = default,
    TimeSpan SubmitTime = default,
    VideoMemoryUsage? VideoMemory = null,
    ProcessMemoryUsage? Memory = null,
    BitmapCacheUsage? ImageCache = null,
    BitmapCacheUsage? ThumbnailCache = null,
    ImageLoadTimings? CurrentImageLoad = null,
    TimeSpan? FolderScan = null);

/// <summary>An average over the sample window and the worst frame behind it.</summary>
internal readonly record struct Reading(double AverageMilliseconds, double MaximumMilliseconds);

/// <summary>What a frame's CPU time went on. These account for the CPU reading between them.</summary>
internal readonly record struct CpuPhases(
    double UpdateMilliseconds,
    double LayoutMilliseconds,
    double DrawMilliseconds,
    double SubmitMilliseconds,
    double OtherMilliseconds);

/// <summary>How much of a frame's cost is work it asked for rather than time it took.</summary>
internal readonly record struct FrameWork(
    double DrawnElements,
    double DrawOperations,
    double LayoutPassesPerSecond,
    double AllocatedBytesPerSecond);

/// <summary>The latest reading of each, which stays current while no frames are timed.</summary>
internal readonly record struct MemoryLevels(
    VideoMemoryUsage? Video,
    ProcessMemoryUsage? Process,
    BitmapCacheUsage? ImageCache,
    BitmapCacheUsage? ThumbnailCache);

internal readonly record struct PerformanceSnapshot(
    int SampleCount,
    double FramesPerSecond,
    Reading Frame,
    Reading Cpu,
    Reading? Gpu,
    CpuPhases Phases,
    FrameWork Work);

internal sealed class PerformanceMonitor
{
    private const int MaximumSamples = 2048;
    private static readonly long SampleWindowTicks = (long)(Stopwatch.Frequency * 1.0);
    private static readonly long IdleResetTicks = (long)(Stopwatch.Frequency * 0.25);

    private readonly Sample[] _samples = new Sample[MaximumSamples];
    private int _nextSample;
    private int _sampleCount;
    private VideoMemoryUsage? _videoMemory;
    private ProcessMemoryUsage? _memory;
    private BitmapCacheUsage? _imageCache;
    private BitmapCacheUsage? _thumbnailCache;
    private long _previousFrameStarted;
    private bool _hasPreviousFrame;

    internal bool Enabled
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            ClearSamples();
            _hasPreviousFrame = false;
            _videoMemory = null;
            _memory = null;
            _imageCache = null;
            _thumbnailCache = null;
            CurrentImageLoad = null;
            FolderScan = null;
        }
    }

    internal PerformanceSnapshot Snapshot => CalculateSnapshot();

    internal MemoryLevels Memory => new(_videoMemory, _memory, _imageCache, _thumbnailCache);

    internal ImageLoadTimings? CurrentImageLoad { get; private set; }

    internal TimeSpan? FolderScan { get; private set; }

    internal void Record(in PerformanceFrameTiming timing)
    {
        if (!Enabled)
        {
            return;
        }

        // Levels rather than rates, so the latest reading stands on its own.
        _videoMemory = timing.VideoMemory ?? _videoMemory;
        _memory = timing.Memory ?? _memory;
        _imageCache = timing.ImageCache ?? _imageCache;
        _thumbnailCache = timing.ThumbnailCache ?? _thumbnailCache;
        CurrentImageLoad = timing.CurrentImageLoad;
        FolderScan = timing.FolderScan;

        if (_hasPreviousFrame)
        {
            long intervalTicks = timing.FrameStartedTimestamp - _previousFrameStarted;
            if (intervalTicks <= 0 || intervalTicks > IdleResetTicks)
            {
                ClearSamples();
            }
            else
            {
                AddSample(new Sample(
                    timing.FrameStartedTimestamp,
                    intervalTicks * 1000.0 / Stopwatch.Frequency,
                    timing.CpuTime.TotalMilliseconds,
                    timing.GpuTime?.TotalMilliseconds,
                    timing.UpdateTime.TotalMilliseconds,
                    timing.LayoutTime.TotalMilliseconds,
                    timing.LayoutPasses,
                    timing.AllocatedBytes,
                    timing.DrawnElements,
                    timing.DrawOperations,
                    timing.DrawTime.TotalMilliseconds,
                    timing.SubmitTime.TotalMilliseconds));
            }
        }

        _previousFrameStarted = timing.FrameStartedTimestamp;
        _hasPreviousFrame = true;
        RemoveExpiredSamples(timing.FrameStartedTimestamp);
    }

    private void AddSample(Sample sample)
    {
        _samples[_nextSample] = sample;
        _nextSample = (_nextSample + 1) % MaximumSamples;
        _sampleCount = Math.Min(_sampleCount + 1, MaximumSamples);
    }

    private void RemoveExpiredSamples(long now)
    {
        while (_sampleCount > 0)
        {
            int oldestIndex = (_nextSample - _sampleCount + MaximumSamples) % MaximumSamples;
            if (now - _samples[oldestIndex].FrameStartedTimestamp <= SampleWindowTicks)
            {
                break;
            }

            _sampleCount--;
        }
    }

    private PerformanceSnapshot CalculateSnapshot()
    {
        if (_sampleCount == 0)
        {
            return default;
        }

        double frameTotal = 0.0;
        double frameMaximum = 0.0;
        double cpuTotal = 0.0;
        double cpuMaximum = 0.0;
        double gpuTotal = 0.0;
        double gpuMaximum = 0.0;
        int gpuSampleCount = 0;
        double updateTotal = 0.0;
        double layoutTotal = 0.0;
        long layoutPasses = 0;
        long allocatedBytes = 0;
        long drawnElements = 0;
        long drawOperations = 0;
        double drawTotal = 0.0;
        double submitTotal = 0.0;
        int oldestIndex = (_nextSample - _sampleCount + MaximumSamples) % MaximumSamples;
        for (int offset = 0; offset < _sampleCount; offset++)
        {
            Sample sample = _samples[(oldestIndex + offset) % MaximumSamples];
            frameTotal += sample.FrameMilliseconds;
            frameMaximum = Math.Max(frameMaximum, sample.FrameMilliseconds);
            cpuTotal += sample.CpuMilliseconds;
            cpuMaximum = Math.Max(cpuMaximum, sample.CpuMilliseconds);
            updateTotal += sample.UpdateMilliseconds;
            layoutTotal += sample.LayoutMilliseconds;
            layoutPasses += sample.LayoutPasses;
            allocatedBytes += sample.AllocatedBytes;
            drawnElements += sample.DrawnElements;
            drawOperations += sample.DrawOperations;
            drawTotal += sample.DrawMilliseconds;
            submitTotal += sample.SubmitMilliseconds;
            if (sample.GpuMilliseconds is { } gpuMilliseconds)
            {
                gpuTotal += gpuMilliseconds;
                gpuMaximum = Math.Max(gpuMaximum, gpuMilliseconds);
                gpuSampleCount++;
            }
        }

        double averageFrame = frameTotal / _sampleCount;
        double elapsedSeconds = _sampleCount * averageFrame / 1000.0;
        double averageCpu = cpuTotal / _sampleCount;
        double averageUpdate = updateTotal / _sampleCount;
        double averageLayout = layoutTotal / _sampleCount;
        double averageDraw = drawTotal / _sampleCount;
        double averageSubmit = submitTotal / _sampleCount;
        return new PerformanceSnapshot(
            _sampleCount,
            1000.0 / averageFrame,
            new Reading(averageFrame, frameMaximum),
            new Reading(averageCpu, cpuMaximum),
            gpuSampleCount > 0 ? new Reading(gpuTotal / gpuSampleCount, gpuMaximum) : null,
            new CpuPhases(
                averageUpdate,
                averageLayout,
                averageDraw,
                averageSubmit,
                // Everything the measured phases did not account for, shown rather than folded
                // into one of them, so a phase can never quietly absorb work that is not its own.
                Math.Max(
                    0.0,
                    averageCpu - averageUpdate - averageLayout - averageDraw - averageSubmit)),
            new FrameWork(
                (double)drawnElements / _sampleCount,
                (double)drawOperations / _sampleCount,
                elapsedSeconds > 0.0 ? layoutPasses / elapsedSeconds : 0.0,
                elapsedSeconds > 0.0 ? allocatedBytes / elapsedSeconds : 0.0));
    }

    private void ClearSamples()
    {
        _nextSample = 0;
        _sampleCount = 0;
    }

    private readonly record struct Sample(
        long FrameStartedTimestamp,
        double FrameMilliseconds,
        double CpuMilliseconds,
        double? GpuMilliseconds,
        double UpdateMilliseconds,
        double LayoutMilliseconds,
        int LayoutPasses,
        long AllocatedBytes,
        int DrawnElements,
        int DrawOperations,
        double DrawMilliseconds,
        double SubmitMilliseconds);
}
