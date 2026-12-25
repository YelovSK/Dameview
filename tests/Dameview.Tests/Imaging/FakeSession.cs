using Dameview.Imaging.Animation;

namespace Dameview.Tests.Imaging;

// Streams the given frames once, like a session still decoding its first loop.
internal sealed class FakeSession : IAnimationSession
{
    private readonly AnimationFrame[] _all;
    private readonly Queue<AnimationFrame> _frames;

    internal FakeSession(AnimationFrame first, params AnimationFrame[] frames)
        : this(first, null, frames)
    {
    }

    internal FakeSession(AnimationFrame first, Exception? error, params AnimationFrame[] frames)
    {
        FirstFrame = first;
        Error = error;
        _all = [first, .. frames];
        _frames = new Queue<AnimationFrame>(frames);
        FrameCount = error is null ? _all.Length : _all.Length + 1;
    }

    public AnimationFrame FirstFrame { get; }
    public int FrameCount { get; }
    public int LoopCount { get; init; } = 1;
    public bool HasAllFrames { get; private set; }
    public bool IsComplete => HasAllFrames || Error is not null;
    public Exception? Error { get; }

    internal void HoldAllFrames()
    {
        HasAllFrames = true;
        _frames.Clear();
    }

    internal void Starve() => _frames.Clear();

    internal void Feed(AnimationFrame frame) => _frames.Enqueue(frame);

    public bool TryGetNextFrame(out AnimationFrame frame) => _frames.TryDequeue(out frame!);

    public AnimationFrame GetFrame(int index) => _all[index];

    public void Dispose()
    {
    }
}
