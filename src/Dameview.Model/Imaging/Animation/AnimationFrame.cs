namespace Dameview.Imaging.Animation;

/// <summary>A decoded animation frame and the time it should remain displayed.</summary>
public sealed record AnimationFrame(DecodedImage Image, TimeSpan Duration);

/// <summary>
/// A progressively decoded animation. Frames stream in order, looping forever, until the whole
/// loop is held in memory; from then on any frame can be read.
/// </summary>
public interface IAnimationSession : IDisposable
{
    /// <summary>The first frame, available before background decoding completes.</summary>
    public AnimationFrame FirstFrame { get; }

    /// <summary>The number of frames in one loop.</summary>
    public int FrameCount { get; }

    /// <summary>How many times the file asks to be played, or 0 to repeat forever.</summary>
    public int LoopCount { get; }

    /// <summary>Whether every frame of the loop is held, so <see cref="GetFrame"/> can be used.</summary>
    public bool HasAllFrames { get; }

    /// <summary>Whether the decoding thread has stopped.</summary>
    public bool IsComplete { get; }

    /// <summary>The terminal decode error, if decoding failed.</summary>
    public Exception? Error { get; }

    /// <summary>
    /// Attempts to take the next streamed frame without waiting. Its pixels are only valid until
    /// the next frame is taken, which may reuse their memory.
    /// </summary>
    /// <returns><see langword="false"/> when the frame is not decoded yet, decoding failed, or all frames are held.</returns>
    public bool TryGetNextFrame(out AnimationFrame frame);

    public AnimationFrame GetFrame(int index);
}
