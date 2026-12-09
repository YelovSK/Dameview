using Dameview.Diagnostics;

namespace Dameview.Imaging.Loading;

/// <summary>
/// A tab's image loading: shows the thumbnail until the full image arrives, and keeps the
/// images next to it preloaded, except while preloads are paused.
/// </summary>
internal sealed class ViewerImageLoader : IImageLoader
{
    private readonly IImagePipeline _pipeline;
    private readonly PreloadPause _pause;
    private ImageRequest? _full;
    private ImageRequest? _preview;
    private string[] _preloadPaths = [];
    private List<ImageRequest> _preloads = [];
    private bool _disposed;

    internal ViewerImageLoader(IImagePipeline pipeline, PreloadPause pause)
    {
        _pipeline = pipeline;
        _pause = pause;
        _pause.Changed += RequestPreloads;
    }

    public void Load(string path, Action<ImageLoadResult> completed)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ImageRequest? previous = _full;
        DropPreview();
        _full = _pipeline.Request(
            new ImageKey(path, ImageVariant.Full),
            ImagePriority.Display,
            request =>
            {
                DropPreview();
                if (request.Result is ImageLoadFailed failed)
                {
                    Log.Error("Image", $"Failed to load '{Path.GetFileName(path)}'.", failed.Exception);
                }

                completed(request.TakeResult());
            });
        previous?.Dispose();
        if (_full.IsCompleted)
        {
            return;
        }

        // Thumbnails are best-effort, so a failed one is not reported.
        _preview = _pipeline.RequestThumbnail(
            path,
            ImagePriority.Display,
            request =>
            {
                if (request.Result is ImageLoaded)
                {
                    completed((ImageLoaded)request.TakeResult() with { IsPreview = true });
                }
            });
    }

    public void CancelLoad()
    {
        _full?.Dispose();
        _full = null;
        DropPreview();
    }

    public void Preload(IEnumerable<string?> paths)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _preloadPaths = [.. paths.Where(path => !string.IsNullOrWhiteSpace(path))!];
        RequestPreloads();
    }

    private void RequestPreloads()
    {
        List<ImageRequest> previous = _preloads;
        // A kept request keeps its image cached while it is still nearby.
        _preloads = _pause.IsPaused
            ? []
            : [.. _preloadPaths.Select(path => _pipeline.Request(new ImageKey(path, ImageVariant.Full), ImagePriority.Preload))];

        // Dropped only now, so an image that is still wanted keeps loading instead of starting over.
        previous.ForEach(preload => preload.Dispose());
    }

    private void DropPreview()
    {
        _preview?.Dispose();
        _preview = null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _pause.Changed -= RequestPreloads;
        CancelLoad();
        _preloads.ForEach(preload => preload.Dispose());
    }
}
