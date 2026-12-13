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
    private int _loopsStarted = 1;
    private int _pendingSteps;
    private double _remainingSeconds;
    private long? _timestamp;
    private bool _playing = true;
    private bool _finished;

    internal AnimatedImagePlayer(IAnimationSession session, TimeProvider? timeProvider = null)
    {
        _session = session;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _current = session.FirstFrame;
        _remainingSeconds = ToSeconds(_current.Duration);
    }

    /// <summary>Raised when playing, pausing or stepping needs an <see cref="Update"/> to show.</summary>
    internal event Action? Changed;

    internal DecodedImage CurrentImage => _current.Image;
    internal Exception? Error { get; private set; }
    internal bool IsPlaying => _playing && !_finished;
    internal int FrameIndex { get; private set; }
    internal int FrameCount => _session.FrameCount;

    /// <summary>Whether any frame can be shown, earlier ones included, which needs the whole loop in memory.</summary>
    internal bool CanSeek => _session.HasAllFrames;

    internal TimeSpan? NextFrameDelay
    {
        get
        {
            if (!IsPlaying)
            {
                return _pendingSteps > 0 ? TimeSpan.FromSeconds(DecoderPollSeconds) : null;
            }

            return TimeSpan.FromSeconds(_remainingSeconds > 0.0 ? _remainingSeconds : DecoderPollSeconds);
        }
    }

    /// <summary>Stops the clock until the next update, so time spent off screen is not played.</summary>
    internal void StopClock()
    {
        _timestamp = null;
    }

    /// <summary>Pauses, or plays again from the start once the file's loops have all played.</summary>
    internal void TogglePlayback()
    {
        if (IsPlaying)
        {
            _playing = false;
        }
        else if (Error is null)
        {
            _playing = true;
            if (_finished)
            {
                // The last frame of the loop is showing, so the next one starts the first loop.
                _finished = false;
                _loopsStarted = 0;
                _remainingSeconds = 0.0;
            }

            _timestamp = null;
        }

        Changed?.Invoke();
    }

    /// <summary>Pauses and moves by whole frames, wrapping around the loop.</summary>
    internal void Step(int frames)
    {
        _playing = false;
        _pendingSteps += frames;
        Changed?.Invoke();
    }

    /// <summary>Pauses on a frame. Does nothing unless <see cref="CanSeek"/>.</summary>
    internal void Seek(int index)
    {
        if (!CanSeek)
        {
            return;
        }

        _playing = false;
        _pendingSteps = index - FrameIndex;
        Changed?.Invoke();
    }

    /// <remarks>The first update after construction or <see cref="StopClock"/> only starts the clock.</remarks>
    internal bool Update()
    {
        if (!IsPlaying)
        {
            _timestamp = null;
            return ApplySteps();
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
            int next = (FrameIndex + 1) % _session.FrameCount;
            if (next == 0 && _session.LoopCount != 0 && _loopsStarted >= _session.LoopCount)
            {
                _finished = true;
                return transitions > 0;
            }

            if (!TryGetFrame(next, out AnimationFrame frame))
            {
                if (Error is null)
                {
                    _remainingSeconds = 0.0;
                }

                return transitions > 0;
            }

            if (next == 0)
            {
                _loopsStarted++;
            }

            FrameIndex = next;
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

    private bool ApplySteps()
    {
        if (_pendingSteps == 0)
        {
            return false;
        }

        int frameCount = _session.FrameCount;
        if (CanSeek)
        {
            int index = (((FrameIndex + _pendingSteps) % frameCount) + frameCount) % frameCount;
            _pendingSteps = 0;
            ShowStepped(index, _session.GetFrame(index));
            return true;
        }

        // A streaming session only has the frames ahead, one at a time.
        bool changed = false;
        while (_pendingSteps > 0)
        {
            int next = (FrameIndex + 1) % frameCount;
            if (!TryGetFrame(next, out AnimationFrame frame))
            {
                break;
            }

            _pendingSteps--;
            ShowStepped(next, frame);
            changed = true;
        }

        if (_pendingSteps < 0 || Error is not null)
        {
            _pendingSteps = 0;
        }

        return changed;
    }

    private void ShowStepped(int index, AnimationFrame frame)
    {
        FrameIndex = index;
        _current = frame;
        _remainingSeconds = ToSeconds(frame.Duration);
        _loopsStarted = 1;
        _finished = false;
    }

    // Sets Error when the frame will never come.
    private bool TryGetFrame(int index, out AnimationFrame frame)
    {
        if (_session.HasAllFrames)
        {
            frame = _session.GetFrame(index);
            return true;
        }

        // Read before taking a frame: once the error is set, no more frames will arrive.
        Exception? error = _session.Error;
        if (_session.TryGetNextFrame(out frame))
        {
            return true;
        }

        if (error is not null)
        {
            Error = error;
            _finished = true;
        }

        return false;
    }

    private static double ToSeconds(TimeSpan duration)
    {
        return Math.Clamp(duration.TotalSeconds, 0.01, 60.0);
    }
}
