using System.Diagnostics;
using Dameview.Diagnostics;
using Dameview.Rendering;
using Dameview.Win32;
using Vortice.Direct2D1;

namespace Dameview.Imaging.Loading;

// Each wanted image is one job, however many requests share it. A job is loaded by its
// variant's source on that source's workers, uploaded to the GPU on the same worker, and
// cached on the window thread, which is also where all of the bookkeeping here happens.
internal sealed class ImagePipeline : IImagePipeline, IDisposable
{
    // Null when the pipeline was disposed before it was connected.
    private readonly TaskCompletionSource<Output?> _output = new();
    private readonly Store[] _stores;
    private readonly Dictionary<ImageKey, Job> _jobs = [];
    private bool _disposed;

    internal ImagePipeline(
        (IImageSource Source, RenderBitmapCache Cache) full,
        (IImageSource Source, RenderBitmapCache Cache) thumbnails)
    {
        _stores = new Store[2];
        _stores[(int)ImageVariant.Full] = new Store(full.Source, full.Cache);
        _stores[(int)ImageVariant.Thumbnail] = new Store(thumbnails.Source, thumbnails.Cache);
    }

    // Decoding can begin before the window exists. Only uploads and delivery need it.
    internal void Connect(SynchronizationContext uiContext, IBitmapUploader uploader) =>
        _output.SetResult(new Output(uiContext, uploader));

    private sealed record Output(SynchronizationContext Context, IBitmapUploader Uploader);

    // Blocks until connected, so never on the window thread.
    private Output? WaitForOutput() => _output.Task.GetAwaiter().GetResult();

    /// <summary>Whether every requested image has been delivered or dropped.</summary>
    internal bool IsIdle => _jobs.Count == 0;

    /// <summary>For moving the cached bitmaps to a new device.</summary>
    internal IEnumerable<RenderBitmapCache> Caches => _stores.Select(store => store.Cache);

    /// <summary>Keeps preloads from starting until <see cref="ReleasePreloads"/>.</summary>
    internal void HoldPreloads()
    {
        foreach (Store store in _stores)
        {
            store.HoldPreloads();
        }
    }

    internal void ReleasePreloads()
    {
        foreach (Store store in _stores)
        {
            store.ReleasePreloads();
        }
    }

    public ImageRequest Request(ImageKey key, ImagePriority priority, Action<ImageRequest>? completed = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Store store = _stores[(int)key.Variant];
        if (store.Cache.TryAcquire(key.Path, out CachedBitmapLease? lease))
        {
            var cached = new ImageRequest(completed, cancel: null);
            cached.Complete(new ImageLoaded(key.Path, lease));
            return cached;
        }

        if (!_jobs.TryGetValue(key, out Job? job))
        {
            job = new Job(key, store);
            _jobs.Add(key, job);
        }

        var subscription = new Subscription(this, job, priority, completed);
        job.Subscriptions.Add(subscription);
        if (priority > job.Priority)
        {
            job.Priority = priority;
        }

        if (job.Attempt is null)
        {
            Start(job);
        }
        else if (job.Priority > job.Attempt.QueuedPriority && job.Attempt.TryWithdraw())
        {
            // Still queued, so it can be queued again further ahead.
            DecodedImageUpload? loaded = job.Attempt.TakeLoaded();
            job.Attempt.Dispose();
            Start(job, loaded);
        }
        else if (priority == ImagePriority.Display)
        {
            job.Attempt.HoldPreloadsUntilFileRead();
        }

        return subscription.Request;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (Job job in _jobs.Values)
        {
            job.Attempt?.Abandon();
        }

        _jobs.Clear();
        _output.TrySetResult(null);
        foreach (Store store in _stores)
        {
            store.Dispose();
        }
    }

    /// <param name="loaded">Pixels that only still need uploading, which saves loading them again.</param>
    private void Start(Job job, DecodedImageUpload? loaded = null)
    {
        var attempt = new Attempt(job, loaded);
        job.Attempt = attempt;
        // The work posts its own result. Only a queue that failed to start never runs it.
        job.Store.QueueFor(attempt.QueuedPriority)
            .Enqueue((state, _) => Run(job, attempt, state), (int)attempt.QueuedPriority, attempt.CancellationToken)
            .ContinueWith(
                task => Post(job, attempt, task.Exception!.GetBaseException()),
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted,
                TaskScheduler.Default);
    }

    // On a worker.
    private void Run(Job job, Attempt attempt, object? workerState)
    {
        if (!attempt.TryStart())
        {
            return;
        }

        LoadedImage? image = null;
        try
        {
            image = attempt.TakeLoaded() is { } loaded
                ? loaded
                : job.Store.Source.Load(workerState, job.Key.Path, attempt);
            attempt.EndLoad();
            if (image is DecodedImageUpload pixels && attempt.ShouldUpload(pixels)
                && WaitForOutput() is { } output)
            {
                attempt.Upload(output.Uploader, pixels);
            }
        }
        catch (Exception exception)
        {
            attempt.EndFileRead();
            image?.Dispose();
            Post(job, attempt, exception);
            return;
        }

        Post(job, attempt, image is { } result ? result : default(LoadOutcome?));
    }

    // A null outcome means the source stopped without loading anything.
    private void Post(Job job, Attempt attempt, LoadOutcome? outcome)
    {
        if (WaitForOutput() is { } output)
        {
            output.Context.Post(_ => Finish(job, attempt, outcome), null);
        }
        else if (outcome is LoadedImage image)
        {
            image.Dispose();
        }
    }

    private void Finish(Job job, Attempt attempt, LoadOutcome? outcome)
    {
        if (_disposed)
        {
            if (outcome is LoadedImage image)
            {
                image.Dispose();
            }

            attempt.Dispose();
            return;
        }

        switch (outcome)
        {
            case Exception failure when !attempt.IsCancelled:
                Fail(job, attempt, failure);
                break;

            case LoadedImage image:
                Deliver(job, attempt, image);
                break;

            default:
                Stop(job, attempt);
                break;
        }
    }

    private void Deliver(Job job, Attempt attempt, LoadedImage image)
    {
        switch (image)
        {
            case ImageRepresentation representation:
                attempt.Dispose();
                Hand(job, representation);
                break;

            case DecodedImageUpload pixels when attempt.Uploaded is not null:
                Cache(job, attempt, pixels);
                break;

            default:
                image.Dispose();
                Stop(job, attempt);
                break;
        }
    }

    // Stopped because nobody wanted it anymore, or skipped as a preload that would not be kept.
    // Whoever asked for it since then still gets it.
    private void Stop(Job job, Attempt attempt)
    {
        attempt.Dispose();
        if (job.Subscriptions.Count > 0 && (attempt.IsCancelled || job.Priority > ImagePriority.Preload))
        {
            Start(job);
        }
        else
        {
            Remove(job);
        }
    }

    private void Cache(Job job, Attempt attempt, DecodedImageUpload pixels)
    {
        if (!attempt.Uploaded!.TryCreateBitmap(out ID2D1Bitmap1? bitmap))
        {
            // The device was switched right after the upload, so only the upload is done again.
            attempt.Dispose();
            Start(job, pixels);
            return;
        }

        // The pixels are on the GPU by now. Only their size is still needed.
        pixels.Dispose();
        Remove(job);
        // A delivery can dispose other subscriptions, which takes them out of the job.
        Subscription[] subscriptions = [.. job.Subscriptions];
        if (subscriptions.Length == 0)
        {
            bitmap.Dispose();
            attempt.Dispose();
            return;
        }

        RenderBitmapCache cache = job.Store.Cache;
        string path = job.Key.Path;
        // Leased up front, since a lease released by an earlier delivery can let the cache
        // evict the image before a later one.
        var leases = new CachedBitmapLease[subscriptions.Length];
        leases[0] = cache.Add(path, pixels.Width, pixels.Height, pixels.Orientation, bitmap, attempt.Timings);
        for (int index = 1; index < leases.Length; index++)
        {
            cache.TryAcquire(path, out CachedBitmapLease? lease);
            leases[index] = lease!;
        }

        // Releases the space a preload reserved, now that the image itself counts.
        attempt.Dispose();
        for (int index = 0; index < subscriptions.Length; index++)
        {
            subscriptions[index].Request.Complete(new ImageLoaded(path, leases[index]));
        }

        cache.Trim();
    }

    // A tiled or animated image has a single owner, so the others waiting on it load their own.
    private void Hand(Job job, ImageRepresentation image)
    {
        Remove(job);
        Subscription? owner = null;
        foreach (Subscription subscription in job.Subscriptions)
        {
            if (owner is null || subscription.Priority > owner.Priority)
            {
                owner = subscription;
            }
        }

        if (owner is null)
        {
            image.Dispose();
            return;
        }

        job.Subscriptions.Remove(owner);
        job.Priority = HighestPriority(job.Subscriptions);
        if (job.Priority > ImagePriority.Preload)
        {
            _jobs.Add(job.Key, job);
            Start(job);
        }

        owner.Request.Complete(new ImageLoaded(job.Key.Path, image));
    }

    private void Fail(Job job, Attempt attempt, Exception exception)
    {
        Remove(job);
        attempt.Dispose();
        Log.Debug("Image", $"Could not load {job.Key.Variant} of '{Path.GetFileName(job.Key.Path)}'.", exception);
        foreach (Subscription subscription in job.Subscriptions.ToArray())
        {
            subscription.Request.Complete(new ImageLoadFailed(job.Key.Path, exception));
        }
    }

    private void Remove(Job job)
    {
        _jobs.Remove(job.Key);
        job.Attempt = null;
    }

    private void Unsubscribe(Subscription subscription)
    {
        Job job = subscription.Job;
        if (_disposed || !job.Subscriptions.Remove(subscription))
        {
            return;
        }

        job.Priority = HighestPriority(job.Subscriptions);
        if (job.Subscriptions.Count > 0 || job.Attempt is not { } attempt)
        {
            return;
        }

        // Nobody wants it anymore.
        if (attempt.Abandon())
        {
            Remove(job);
        }
    }

    private static ImagePriority HighestPriority(List<Subscription> subscriptions)
    {
        ImagePriority highest = ImagePriority.Preload;
        foreach (Subscription subscription in subscriptions)
        {
            if (subscription.Priority > highest)
            {
                highest = subscription.Priority;
            }
        }

        return highest;
    }

    private readonly union LoadOutcome(LoadedImage, Exception);

    private sealed class Store(IImageSource source, RenderBitmapCache cache) : IDisposable
    {
        // More reads at once barely add throughput, and on a hard drive they make the heads
        // jump between files.
        private const int MaxPreloadReads = 2;

        private readonly ComWorkerQueue<object?> _queue =
            new(source.WorkerName, source.WorkerCount, source.CreateWorkerState);
        private readonly object _reads = new();
        // Workers of their own, so preloads never hold up an image on display. Started on the
        // first preload, which some sources never get.
        private ComWorkerQueue<object?>? _preloadQueue;
        private bool _preloadsHeld;
        private int _displayReads;
        private int _preloadReads;

        internal IImageSource Source { get; } = source;
        internal RenderBitmapCache Cache { get; } = cache;

        internal ComWorkerQueue<object?> QueueFor(ImagePriority priority)
        {
            if (priority != ImagePriority.Preload)
            {
                return _queue;
            }

            if (_preloadQueue is null)
            {
                _preloadQueue = new($"{Source.WorkerName} preloads", Source.PreloadWorkerCount, Source.CreateWorkerState);
                if (_preloadsHeld)
                {
                    _preloadQueue.Pause();
                }
            }

            return _preloadQueue;
        }

        internal void HoldPreloads()
        {
            _preloadsHeld = true;
            _preloadQueue?.Pause();
        }

        internal void ReleasePreloads()
        {
            _preloadsHeld = false;
            _preloadQueue?.Resume();
        }

        // Any thread. While a wanted image reads its file, preloads don't start reading theirs.
        internal void BeginDisplayRead() => ChangeReads(() => _displayReads++);

        internal void EndDisplayRead() => ChangeReads(() => _displayReads--);

        /// <summary>
        /// On a worker. Waits until the preload may read its file, and returns whether it took
        /// one of the preload reads. A job that became wanted while waiting reads right away.
        /// </summary>
        internal bool EnterPreloadRead(Job job, CancellationToken cancellationToken)
        {
            using CancellationTokenRegistration wake = cancellationToken.Register(() => ChangeReads(() => { }));
            lock (_reads)
            {
                while (job.Priority == ImagePriority.Preload)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (_displayReads == 0 && _preloadReads < MaxPreloadReads)
                    {
                        _preloadReads++;
                        return true;
                    }

                    Monitor.Wait(_reads);
                }

                return false;
            }
        }

        internal void ExitPreloadRead() => ChangeReads(() => _preloadReads--);

        // Every change can let a waiting preload read, so they all wake the waiters to look again.
        private void ChangeReads(Action change)
        {
            lock (_reads)
            {
                change();
                Monitor.PulseAll(_reads);
            }
        }

        public void Dispose()
        {
            _queue.Dispose();
            _preloadQueue?.Dispose();
            Cache.Dispose();
        }
    }

    private sealed class Job(ImageKey key, Store store)
    {
        internal ImageKey Key { get; } = key;
        internal Store Store { get; } = store;
        internal List<Subscription> Subscriptions { get; } = [];
        internal Attempt? Attempt { get; set; }

        // Workers read it to tell whether the job is still only a preload.
        internal volatile ImagePriority Priority;
    }

    // One go at loading a job. It is replaced when the job is queued again at a higher priority.
    private sealed class Attempt : ImageLoadContext, IDisposable
    {
        private readonly Job _job;
        private readonly CancellationTokenSource _cancellation = new();
        private readonly long _queued = Stopwatch.GetTimestamp();
        private long _readStarted;
        private long _readEnded;
        private long _loadEnded;
        private TimeSpan _uploadTime;
        private AttemptState _state;
        private DisplayReadState _displayReadState;
        private bool _holdsPreloadRead;
        private long _reservedBytes;
        private DecodedImageUpload? _loaded;

        internal Attempt(Job job, DecodedImageUpload? loaded)
        {
            _job = job;
            _loaded = loaded;
            QueuedPriority = job.Priority;
            if (loaded is not null)
            {
                _displayReadState = DisplayReadState.Done;
            }
            else if (QueuedPriority == ImagePriority.Display)
            {
                HoldPreloadsUntilFileRead();
            }
        }

        internal ImagePriority QueuedPriority { get; }
        internal override CancellationToken CancellationToken => _cancellation.Token;
        internal override long CacheCapacityBytes => _job.Store.Cache.CapacityBytes;
        internal bool IsCancelled => _cancellation.IsCancellationRequested;

        /// <summary>Set by the worker, once it has uploaded a still image.</summary>
        internal IUploadedBitmap? Uploaded { get; private set; }

        /// <summary>Only an attempt that read the file has them, not one that only uploaded pixels loaded earlier.</summary>
        internal ImageLoadTimings? Timings => _readStarted == 0
            ? null
            : new ImageLoadTimings(
                Stopwatch.GetElapsedTime(_queued, _readStarted),
                Stopwatch.GetElapsedTime(_readStarted, _readEnded),
                Stopwatch.GetElapsedTime(_readEnded, _loadEnded),
                _uploadTime);

        internal void HoldPreloadsUntilFileRead()
        {
            if (Interlocked.CompareExchange(ref _displayReadState, DisplayReadState.Active, DisplayReadState.None) == DisplayReadState.None)
            {
                _job.Store.BeginDisplayRead();
            }
        }

        internal void ReleaseDisplayRead()
        {
            if (Interlocked.Exchange(ref _displayReadState, DisplayReadState.Done) == DisplayReadState.Active)
            {
                _job.Store.EndDisplayRead();
            }
        }

        internal override void BeginFileRead()
        {
            _holdsPreloadRead = _job.Store.EnterPreloadRead(_job, CancellationToken);
            _readStarted = Stopwatch.GetTimestamp();
        }

        internal override void EndFileRead()
        {
            if (_readEnded == 0)
            {
                _readEnded = Stopwatch.GetTimestamp();
            }

            if (_holdsPreloadRead)
            {
                _holdsPreloadRead = false;
                _job.Store.ExitPreloadRead();
            }

            ReleaseDisplayRead();
        }

        // On a worker, once the source returns. Ends the read for sources that never did.
        internal void EndLoad()
        {
            EndFileRead();
            _loadEnded = Stopwatch.GetTimestamp();
        }

        // On a worker.
        internal void Upload(IBitmapUploader uploader, DecodedImageUpload pixels)
        {
            long started = Stopwatch.GetTimestamp();
            Uploaded = uploader.Upload(pixels);
            _uploadTime = Stopwatch.GetElapsedTime(started);
        }

        // On a worker, which only runs the attempt if it hasn't been withdrawn.
        internal bool TryStart() => Interlocked.CompareExchange(ref _state, AttemptState.Running, AttemptState.Queued) == AttemptState.Queued;

        // Window thread. Takes the attempt back if no worker has started it yet.
        internal bool TryWithdraw()
        {
            if (Interlocked.CompareExchange(ref _state, AttemptState.Withdrawn, AttemptState.Queued) != AttemptState.Queued)
            {
                return false;
            }

            ReleaseDisplayRead();
            Cancel();
            return true;
        }

        internal void Cancel() => _cancellation.Cancel();

        /// <summary>Window thread. Drops a queued attempt and returns true, or asks a running one to stop.</summary>
        internal bool Abandon()
        {
            if (TryWithdraw())
            {
                Dispose();
                return true;
            }

            Cancel();
            return false;
        }

        internal DecodedImageUpload? TakeLoaded() => Interlocked.Exchange(ref _loaded, null);

        internal override bool ShouldLoad(long? cachedBytes) =>
            _job.Priority > ImagePriority.Preload || (cachedBytes is { } bytes && TryReserve(bytes));

        // On a worker. A preload is only uploaded if there is room to keep it, which sources
        // that can't tell the size up front haven't checked yet.
        internal bool ShouldUpload(DecodedImageUpload pixels) =>
            !IsCancelled
            && (_job.Priority > ImagePriority.Preload
                || TryReserve(DecodedImage.GetByteCount(pixels.Width, pixels.Height)));

        private bool TryReserve(long bytes)
        {
            if (_reservedBytes > 0)
            {
                return true;
            }

            if (!_job.Store.Cache.TryReserve(bytes))
            {
                return false;
            }

            _reservedBytes = bytes;
            return true;
        }

        // Window thread, once whatever the attempt loaded is cached or gone.
        public void Dispose()
        {
            ReleaseDisplayRead();
            _job.Store.Cache.Unreserve(_reservedBytes);
            _reservedBytes = 0;
            _loaded?.Dispose();
            Uploaded?.Dispose();
            _cancellation.Dispose();
        }
    }

    private enum AttemptState
    {
        Queued,
        Running,
        Withdrawn,
    }

    // Whether an attempt holds back preload reads, which it does at most once.
    private enum DisplayReadState
    {
        None,
        Active,
        Done,
    }

    private sealed class Subscription
    {
        internal Subscription(ImagePipeline owner, Job job, ImagePriority priority, Action<ImageRequest>? completed)
        {
            Job = job;
            Priority = priority;
            Request = new ImageRequest(completed, () => owner.Unsubscribe(this));
        }

        internal Job Job { get; }
        internal ImagePriority Priority { get; }
        internal ImageRequest Request { get; }
    }
}
