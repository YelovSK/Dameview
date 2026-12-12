using Dameview.Imaging;
using Dameview.Imaging.Loading;
using Dameview.Rendering;
using Dameview.Win32;

namespace Dameview.UI.Presentation;

internal sealed class TileDecodeScheduler : IDisposable
{
    internal const int MaximumPendingTiles = 64;
    internal static readonly int DefaultMaximumWorkers = Math.Clamp(
        Environment.ProcessorCount / 2,
        2,
        8);

    private readonly IImageTileSource _source;
    private readonly IBitmapUploader _uploader;
    private readonly SynchronizationContext _uiContext;
    private readonly Action<ImageTile, IUploadedBitmap?> _completed;
    private readonly int _maximumWorkers;
    private readonly Lock _gate = new();
    private readonly List<ImageTile> _pending = [];
    private readonly HashSet<ImageTile> _scheduled = [];
    private readonly CancellationTokenSource _cancellation = new();
    private ComWorkerQueue<Worker>? _workers;
    private int _activeWorkers;
    private bool _disposed;

    internal TileDecodeScheduler(
        IImageTileSource source,
        IBitmapUploader uploader,
        Action<ImageTile, IUploadedBitmap?> completed,
        int? maximumWorkers = null,
        SynchronizationContext? uiContext = null)
    {
        _source = source;
        _uploader = uploader;
        _completed = completed;
        _maximumWorkers = Math.Min(source.MaximumDecoders, maximumWorkers ?? DefaultMaximumWorkers);
        _uiContext = uiContext
            ?? SynchronizationContext.Current
            ?? throw new InvalidOperationException("Tile decoding requires a UI SynchronizationContext.");
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(_maximumWorkers);
    }

    internal void ReplaceRequests(IReadOnlyList<ImageTile> prioritizedTiles)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            foreach (ImageTile tile in _pending)
            {
                _scheduled.Remove(tile);
            }

            _pending.Clear();
            int count = Math.Min(prioritizedTiles.Count, MaximumPendingTiles);
            for (int index = count - 1; index >= 0; index--)
            {
                ImageTile tile = prioritizedTiles[index];
                if (_scheduled.Add(tile))
                {
                    _pending.Add(tile);
                }
            }

            StartAvailableWorkers();
        }
    }

    private sealed class Worker(IImageTileSource source) : IDisposable
    {
        private IImageTileDecoder? _decoder;

        internal IImageTileDecoder Decoder => _decoder ??= source.CreateTileDecoder();

        public void Dispose() => _decoder?.Dispose();
    }

    private void ProcessRequests(Worker worker, CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested && TryTakeNext(out ImageTile tile))
            {
                try
                {
                    IUploadedBitmap uploaded;
                    using (DecodedImageUpload image = worker.Decoder.DecodeTile(tile, token))
                    {
                        uploaded = _uploader.Upload(image);
                    }

                    Publish(tile, uploaded, token);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    return;
                }
                catch
                {
                    Publish(tile, null, token);
                }
            }
        }
        finally
        {
            lock (_gate)
            {
                _activeWorkers--;
                StartAvailableWorkers();
            }
        }
    }

    private void StartAvailableWorkers()
    {
        int count = Math.Min(_pending.Count, _maximumWorkers - _activeWorkers);
        if (count == 0)
        {
            return;
        }

        _workers ??= new ComWorkerQueue<Worker>("Tile decoder", _maximumWorkers, () => new Worker(_source));
        _activeWorkers += count;
        for (int i = 0; i < count; i++)
        {
            _ = _workers.Enqueue(ProcessRequests, cancellationToken: _cancellation.Token);
        }
    }

    private bool TryTakeNext(out ImageTile tile)
    {
        lock (_gate)
        {
            if (_pending.Count == 0)
            {
                tile = default;
                return false;
            }

            int index = _pending.Count - 1;
            tile = _pending[index];
            _pending.RemoveAt(index);
            return true;
        }
    }

    private void Publish(
        ImageTile tile,
        IUploadedBitmap? uploaded,
        CancellationToken token)
    {
        var published = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            _uiContext.Post(_ =>
            {
                try
                {
                    _completed(tile, uploaded);
                }
                finally
                {
                    uploaded?.Dispose();
                    lock (_gate)
                    {
                        _scheduled.Remove(tile);
                    }

                    published.TrySetResult();
                }
            }, null);
            // Do not let finished tiles pile up in memory behind the UI thread.
            published.Task.Wait(token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch
        {
            // Only posting can fail here, so the callback never got the image.
            uploaded?.Dispose();
            lock (_gate)
            {
                _scheduled.Remove(tile);
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _pending.Clear();
            _scheduled.Clear();
        }

        _cancellation.Cancel();
        _workers?.Dispose();
        _cancellation.Dispose();
    }
}
