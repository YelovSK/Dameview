namespace Dameview.Imaging.Animation;

// Borrows the animation session. The playback position lives here rather than in the
// presenter, because a streaming session cannot rewind when a presenter rebinds.
internal sealed class AnimatedImagePlayer
{
    private const int MaximumCatchUpFrames = 8;
    private const double DecoderPollSeconds = 0.01;
    private readonly IAnimationSession _session;
    private readonly TimeProvider _timeProvider;
    private AnimationFrame _current;
    private int _index;
    private int _loopsPlayed;
    private double _remainingSeconds;
    private long? _timestamp;
    private bool _finished;

    internal AnimatedImagePlayer(IAnimationSession session, TimeProvider? timeProvider = null)
    {
        _session = session;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _current = session.FirstFrame;
        _remainingSeconds = ToSeconds(_current.Duration);
    }

    internal DecodedImage CurrentImage => _current.Image;
    internal Exception? Error { get; private set; }

    internal TimeSpan? NextFrameDelay => _finished
        ? null
        : TimeSpan.FromSeconds(_remainingSeconds > 0.0 ? _remainingSeconds : DecoderPollSeconds);

    /// <summary>Stops the clock until the next update, so time spent off screen is not played.</summary>
    internal void Pause()
    {
        _timestamp = null;
    }

    /// <remarks>The first update after construction or <see cref="Pause"/> only starts the clock.</remarks>
    internal bool Update()
    {
        if (_finished)
        {
            return false;
        }

        long timestamp = _timeProvider.GetTimestamp();
        double elapsedSeconds = _timestamp is { } previous
            ? _timeProvider.GetElapsedTime(previous, timestamp).TotalSeconds
            : 0.0;
        _timestamp = timestamp;
        _remainingSeconds -= Math.Max(0.0, elapsedSeconds);
        int transitions = 0;
        while (_remainingSeconds <= 0.0 && transitions < MaximumCatchUpFrames)
        {
            int next = (_index + 1) % _session.FrameCount;
            if (next == 0 && _session.LoopCount != 0 && _loopsPlayed + 1 >= _session.LoopCount)
            {
                _finished = true;
                return transitions > 0;
            }

            // Read before taking a frame: once the error is set, no more frames will arrive.
            Exception? error = _session.Error;
            if (!TryGetFrame(next, out AnimationFrame frame))
            {
                if (error is not null)
                {
                    Error = error;
                    _finished = true;
                }
                else
                {
                    _remainingSeconds = 0.0;
                }

                return transitions > 0;
            }

            if (next == 0)
            {
                _loopsPlayed++;
            }

            _index = next;
            _current = frame;
            _remainingSeconds += ToSeconds(frame.Duration);
            transitions++;
        }

        if (_remainingSeconds <= 0.0)
        {
            _remainingSeconds = ToSeconds(_current.Duration);
        }

        return transitions > 0;
    }

    private bool TryGetFrame(int index, out AnimationFrame frame)
    {
        if (_session.HasAllFrames)
        {
            frame = _session.GetFrame(index);
            return true;
        }

        return _session.TryGetNextFrame(out frame);
    }

    private static double ToSeconds(TimeSpan duration)
    {
        return Math.Clamp(duration.TotalSeconds, 0.01, 60.0);
    }
}
