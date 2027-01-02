using System.Globalization;
using System.Runtime.ExceptionServices;
using Dameview.Imaging.Decoding;
using Dameview.Win32;
using SharpGen.Runtime;
using Vortice.WIC;

namespace Dameview.Imaging.Animation;

internal abstract class WicAnimationDecoder : IAnimatedImageDecoder
{
    public IAnimationSession Open(string path, long frameCacheCapacityBytes) =>
        new Session(Path.GetFullPath(path), this, frameCacheCapacityBytes);

    protected abstract int ReadLoopCount(IWICBitmapDecoder decoder);

    /// <summary>Decodes the frames in order, starting over after the last one, forever.</summary>
    /// <param name="allocate">
    /// Provides the array for a frame's pixels, given its length. It may hold an older frame.
    /// </param>
    protected abstract IEnumerable<AnimationFrame> DecodeFrames(
        IWICImagingFactory2 factory,
        IWICBitmapDecoder decoder,
        WicColorConversion color,
        Func<int, byte[]> allocate);

    protected static int ReadLoopCount(IWICBitmapDecoder decoder, string query)
    {
        try
        {
            using IWICMetadataQueryReader metadata = decoder.MetadataQueryReader;
            return Convert.ToInt32(metadata.GetMetadataByName(query).Value, CultureInfo.InvariantCulture);
        }
        catch (Exception exception) when (IsMetadataError(exception))
        {
            return 1;
        }
    }

    protected static bool IsMetadataError(Exception exception) =>
        exception is SharpGenException or InvalidCastException or FormatException or OverflowException;

    private sealed class Session : IAnimationSession
    {
        private const int QueueCapacity = 2;

        private readonly object _sync = new();
        private readonly Queue<AnimationFrame> _frames = new(QueueCapacity);
        private readonly Stack<byte[]> _spareBuffers = new();
        private AnimationFrame? _takenFrame;
        private bool _holdsLoop;
        private AnimationFrame? _firstFrame;
        private AnimationFrame[]? _allFrames;
        private Exception? _startupError;
        private bool _disposed;

        internal Session(string path, WicAnimationDecoder format, long frameCacheCapacityBytes)
        {
            var worker = new Thread(() => DecodeLoop(path, format, frameCacheCapacityBytes))
            {
                IsBackground = true,
                Name = "Dameview animation decoder",
            };
            worker.Start();

            lock (_sync)
            {
                while (_firstFrame is null && _startupError is null)
                {
                    Monitor.Wait(_sync);
                }

                if (_startupError is not null)
                {
                    ExceptionDispatchInfo.Throw(_startupError);
                }

                FirstFrame = _firstFrame!;
            }
        }

        public AnimationFrame FirstFrame { get; }
        public int FrameCount { get; private set; }
        public int LoopCount { get; private set; }
        public bool HasAllFrames => Volatile.Read(ref _allFrames) is not null;

        public bool IsComplete
        {
            get
            {
                lock (_sync)
                {
                    return field;
                }
            }

            private set;
        }

        public Exception? Error
        {
            get
            {
                lock (_sync)
                {
                    return field;
                }
            }

            private set;
        }

        public bool TryGetNextFrame(out AnimationFrame frame)
        {
            lock (_sync)
            {
                if (_frames.TryDequeue(out frame!))
                {
                    if (_takenFrame is not null && !_holdsLoop)
                    {
                        _spareBuffers.Push(_takenFrame.Image.Pixels);
                    }

                    _takenFrame = frame;
                    Monitor.Pulse(_sync);
                    return true;
                }

                return false;
            }
        }

        public AnimationFrame GetFrame(int index) =>
            (Volatile.Read(ref _allFrames) ?? throw new InvalidOperationException("The animation is still streaming."))[index];

        public void Dispose()
        {
            lock (_sync)
            {
                _disposed = true;
                Monitor.PulseAll(_sync);
            }
        }

        private void DecodeLoop(string path, WicAnimationDecoder format, long frameCacheCapacityBytes)
        {
            bool comInitialized = false;
            try
            {
                NativeMethods.InitializeComApartment(ComApartment.MultiThreaded);
                comInitialized = true;
                using var factory = new IWICImagingFactory2();
                using IWICBitmapDecoder decoder = factory.CreateDecoderFromFileName(
                    path, FileAccess.Read, DecodeOptions.CacheOnLoad);
                int frameCount = checked((int)decoder.FrameCount);
                if (frameCount == 0)
                {
                    throw new InvalidDataException("The image contains no frames.");
                }

                WicColorConversion color;
                // Animated formats carry one profile for the whole file.
                using (IWICBitmapFrameDecode first = decoder.GetFrame(0))
                {
                    color = WicColorConversion.ForFrame(factory, first);
                }

                using IEnumerator<AnimationFrame> frames = format.DecodeFrames(factory, decoder, color, AllocatePixels).GetEnumerator();
                frames.MoveNext();
                AnimationFrame firstFrame = frames.Current;
                int loopCount = frameCount > 1 ? format.ReadLoopCount(decoder) : 1;
                lock (_sync)
                {
                    _firstFrame = firstFrame;
                    FrameCount = frameCount;
                    LoopCount = loopCount;
                    // Every decoder composes frames onto a canvas of the same size.
                    _holdsLoop = (long)firstFrame.Image.Pixels.Length * frameCount <= frameCacheCapacityBytes;
                    if (frameCount == 1)
                    {
                        _allFrames = [firstFrame];
                    }

                    Monitor.Pulse(_sync);
                }

                if (frameCount == 1)
                {
                    return;
                }

                // Without room for the loop, this streams until the session is disposed.
                List<AnimationFrame>? loop = _holdsLoop ? [firstFrame] : null;
                while (loop?.Count != frameCount)
                {
                    frames.MoveNext();
                    loop?.Add(frames.Current);
                    if (!Enqueue(frames.Current))
                    {
                        return;
                    }
                }

                lock (_sync)
                {
                    _allFrames = [.. loop];
                    _frames.Clear();
                }
            }
            catch (Exception exception)
            {
                lock (_sync)
                {
                    if (_firstFrame is null)
                    {
                        _startupError = exception;
                        Monitor.Pulse(_sync);
                    }
                    else
                    {
                        Error = exception;
                    }
                }
            }
            finally
            {
                lock (_sync)
                {
                    IsComplete = true;
                }

                if (comInitialized)
                {
                    NativeMethods.UninitializeComApartment();
                }
            }
        }

        private byte[] AllocatePixels(int length)
        {
            lock (_sync)
            {
                return _spareBuffers.TryPop(out byte[]? spare) && spare.Length == length
                    ? spare
                    : GC.AllocateUninitializedArray<byte>(length);
            }
        }

        private bool Enqueue(AnimationFrame frame)
        {
            lock (_sync)
            {
                while (_frames.Count >= QueueCapacity && !_disposed)
                {
                    Monitor.Wait(_sync);
                }

                if (_disposed)
                {
                    return false;
                }

                _frames.Enqueue(frame);
                return true;
            }
        }
    }
}
