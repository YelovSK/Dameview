using BenchmarkDotNet.Attributes;
using Dameview.Imaging.Animation;
using Dameview.Imaging.Decoding;

namespace Dameview.Benchmarks.Micro;

/// <summary>
/// Opens an animated image the way the viewer does and takes one full loop of frames from its
/// decoding thread. Divide by the frame count for the time per frame.
/// </summary>
// A loop of a WIC-decoded JXL takes the square of its frame count, so this can take many seconds a run.
[WarmupCount(1)]
[IterationCount(5)]
public class AnimationBenchmarks
{
    private IAnimatedImageDecoder _decoder = null!;

    [ParamsSource(nameof(Images))]
    public SampleImage Image { get; set; } = null!;

    public static IEnumerable<SampleImage> Images() => SampleImage.Animated();

    [GlobalSetup]
    public void Setup()
    {
        _ = File.ReadAllBytes(Image.FilePath);
        using var decoder = new WicDecoder();
        using WicDecoder.OpenedImage image = decoder.Open(Image.FilePath);
        _decoder = image.AnimationDecoder!;
    }

    /// <summary>Opening an animation and closing it once its first frame is shown, as browsing past it does.</summary>
    [Benchmark]
    public int FirstFrame()
    {
        IAnimationSession session = _decoder.Open(Image.FilePath, frameCacheCapacityBytes: 0);
        int width = session.FirstFrame.Image.Width;
        Close(session);
        return width;
    }

    [Benchmark]
    public int OneLoop()
    {
        // Streamed rather than held, so the loop is measured frame by frame as the player takes it.
        IAnimationSession session = _decoder.Open(Image.FilePath, frameCacheCapacityBytes: 0);
        AnimationFrame last = session.FirstFrame;
        var spinner = default(SpinWait);
        for (int taken = 1; taken < Image.FrameCount;)
        {
            // Read first, so that a session that just failed has nothing left to take.
            Exception? error = session.Error;
            if (session.TryGetNextFrame(out last))
            {
                taken++;
                spinner.Reset();
            }
            else if (error is not null)
            {
                throw error;
            }
            else
            {
                spinner.SpinOnce();
            }
        }

        Close(session);
        return last.Image.Width;
    }

    // The decoding thread finishes the frame it is on before it stops, which would otherwise
    // overlap the next run and slow it down.
    private static void Close(IAnimationSession session)
    {
        session.Dispose();
        var spinner = default(SpinWait);
        while (!session.IsComplete)
        {
            spinner.SpinOnce();
        }
    }
}
