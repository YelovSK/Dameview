using Dameview.Imaging;
using Dameview.Imaging.Animation;
using Dameview.Imaging.Loading;
using Dameview.Tests.Imaging;

namespace Dameview.Tests.Viewing;

// Matches the loader contract: a new request supersedes the old callback.
internal sealed class ManualImageLoader : IImageLoader
{
    private Action<ImageLoadResult>? _completed;
    internal string Path { get; private set; } = string.Empty;
    internal int LoadCount { get; private set; }
    internal string?[] Preloads { get; private set; } = [];
    internal bool IsLoading => _completed is not null;
    internal bool IsDisposed { get; private set; }

    /// <summary>Runs inside every load, so it can deliver a result before the load returns, as for cached images.</summary>
    internal Action? Loading { get; set; }

    public void Load(string path, Action<ImageLoadResult> completed)
    {
        Path = path;
        LoadCount++;
        _completed = completed;
        Loading?.Invoke();
    }

    public void CancelLoad()
    {
        _completed = null;
    }

    public void Preload(IEnumerable<string?> paths)
    {
        Preloads = [.. paths];
    }

    public void Dispose()
    {
        IsDisposed = true;
    }

    internal void Preview(DecodedImage image)
    {
        _completed!(new ImageLoaded(
            Path,
            new FakeRepresentation(image),
            IsPreview: true));
    }

    internal void Complete(DecodedImage? image = null)
    {
        _completed!(new ImageLoaded(Path, new FakeRepresentation(image ?? FakeRasterDecoder.CreateImage())));
    }

    internal void Complete(IAnimationSession animation)
    {
        _completed!(new ImageLoaded(
            Path,
            new AnimatedImageRepresentation(animation)));
    }

    internal void Complete(IImageTileSource tiles)
    {
        _completed!(new ImageLoaded(Path, new TiledImageRepresentation(tiles)));
    }

    internal void Fail(Exception? exception = null)
    {
        _completed!(new ImageLoadFailed(Path, exception ?? new InvalidDataException("Broken image")));
    }
}
