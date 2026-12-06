namespace Dameview.Imaging.Animation;

// Borrows the animation session. The playback position lives here rather than in the
// presenter, because the session's frame queue cannot rewind when a presenter rebinds.
internal sealed class AnimatedImagePlayer
{
    private const int MaximumCatchUpFrames = 8;
    private const double DecoderPollSeconds = 0.01;
    private readonly IAnimationSession _session;
    private readonly TimeProvider _timeProvider;
    private AnimationFrame _current;
    private double _remainingSeconds;
    private long? _timestamp;
    private bool _finished;
    private bool _frameChanged;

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
        bool changed = false;
        int transitions = 0;
        while (_remainingSeconds <= 0.0 && transitions < MaximumCatchUpFrames)
        {
            if (!_session.TryGetReadyFrame(out AnimationFrame next))
            {
                _finished = _session.IsComplete;
                if (_finished)
                {
                    Error = _session.Error;
                }
                else
                {
                    _remainingSeconds = 0.0;
                }

                return changed;
            }

            _current = next;
            _remainingSeconds += ToSeconds(next.Duration);
            changed = true;
            _frameChanged = true;
            transitions++;
        }

        if (_remainingSeconds <= 0.0)
        {
            _remainingSeconds = ToSeconds(_current.Duration);
        }

        return changed;
    }

    internal bool TryTakeUpdatedImage(out DecodedImage image)
    {
        image = _current.Image;
        bool changed = _frameChanged;
        _frameChanged = false;
        return changed;
    }

    private static double ToSeconds(TimeSpan duration)
    {
        return Math.Clamp(duration.TotalSeconds, 0.01, 60.0);
    }
}
