namespace Dameview.Imaging.Loading;

/// <summary>Loads foreground images and optionally warms neighboring images.</summary>
/// <remarks>An <see cref="ImageLoaded"/> preview may precede the final result. Results are delivered on the loader's owning thread, and superseded requests are suppressed.</remarks>
internal interface IImageLoader : IDisposable
{
    /// <summary>Loads an image and delivers the latest result to <paramref name="completed"/>.</summary>
    public void Load(string path, Action<ImageLoadResult> completed);
    /// <summary>Stops the current load, so nothing more is delivered for it.</summary>
    public void CancelLoad();
    /// <summary>Speculatively loads the supplied paths without reporting failures to the caller.</summary>
    public void Preload(IEnumerable<string?> paths);
}
