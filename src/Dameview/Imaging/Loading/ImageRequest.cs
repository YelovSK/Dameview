using Vortice.Direct2D1;

namespace Dameview.Imaging.Loading;

/// <summary>
/// An image someone wants, from asking for it until disposing it. Once loaded, it holds the
/// result, so a cached image stays in the cache for as long as the request is kept.
/// </summary>
/// <remarks>Window thread only.</remarks>
internal sealed class ImageRequest : IDisposable
{
    private readonly Action<ImageRequest>? _completed;
    private readonly Action? _cancel;
    private bool _disposed;

    internal ImageRequest(Action<ImageRequest>? completed, Action? cancel)
    {
        _completed = completed;
        _cancel = cancel;
    }

    internal bool IsCompleted { get; private set; }

    /// <summary>Null until loaded, and again once taken.</summary>
    internal ImageLoadResult? Result { get; private set; }

    /// <summary>The loaded image's bitmap, when it is a still image.</summary>
    internal ID2D1Bitmap1? Bitmap =>
        Result is ImageLoaded { Representation: CachedBitmapLease lease } ? lease.Bitmap : null;

    /// <summary>Hands the result to the caller, who then disposes it instead of this request.</summary>
    internal ImageLoadResult TakeResult()
    {
        ImageLoadResult result = Result ?? throw new InvalidOperationException("The request has no result to take.");
        Result = null;
        return result;
    }

    internal void Complete(ImageLoadResult result)
    {
        if (_disposed || IsCompleted)
        {
            (result as ImageLoaded)?.Dispose();
            return;
        }

        IsCompleted = true;
        Result = result;
        _completed?.Invoke(this);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (!IsCompleted)
        {
            _cancel?.Invoke();
        }

        (Result as ImageLoaded)?.Dispose();
        Result = null;
    }
}
