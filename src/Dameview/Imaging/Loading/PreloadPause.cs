namespace Dameview.Imaging.Loading;

internal enum PreloadPauseReason
{
    DeviceSwitch,
    Background,
}

/// <summary>Lets every tab drop its preloads at once, and take them up again when no reason to pause is left.</summary>
internal sealed class PreloadPause
{
    private readonly HashSet<PreloadPauseReason> _reasons = [];

    internal bool IsPaused => _reasons.Count > 0;

    internal event Action? Changed;

    internal void Pause(PreloadPauseReason reason)
    {
        bool wasPaused = IsPaused;
        _reasons.Add(reason);
        if (!wasPaused)
        {
            Changed?.Invoke();
        }
    }

    internal void Resume(PreloadPauseReason reason)
    {
        if (_reasons.Remove(reason) && !IsPaused)
        {
            Changed?.Invoke();
        }
    }
}
