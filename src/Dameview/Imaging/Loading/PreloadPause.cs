namespace Dameview.Imaging.Loading;

/// <summary>Lets every tab drop its preloads at once, and take them up again when it ends.</summary>
internal sealed class PreloadPause
{
    internal bool IsPaused { get; private set; }

    internal event Action? Changed;

    internal void Set(bool paused)
    {
        if (paused != IsPaused)
        {
            IsPaused = paused;
            Changed?.Invoke();
        }
    }
}
