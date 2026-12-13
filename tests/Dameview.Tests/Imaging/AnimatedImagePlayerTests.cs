using Dameview.Imaging;
using Dameview.Imaging.Animation;

namespace Dameview.Tests.Imaging;

[TestClass]
public sealed class AnimatedImagePlayerTests
{
    [TestMethod]
    public void AdvancesOnlyAfterTheCurrentFrameDuration()
    {
        var session = new FakeSession(
            new AnimationFrame(Image(1), TimeSpan.FromMilliseconds(100)),
            new AnimationFrame(Image(2), TimeSpan.FromMilliseconds(100)),
            new AnimationFrame(Image(3), TimeSpan.FromMilliseconds(100)));
        var time = new ManualTimeProvider();
        var player = new AnimatedImagePlayer(session, time);
        player.Update();

        time.Advance(TimeSpan.FromMilliseconds(99));
        Assert.IsFalse(player.Update());
        Assert.AreEqual(1, player.CurrentImage.Pixels[0]);

        time.Advance(TimeSpan.FromMilliseconds(3));
        Assert.IsTrue(player.Update());
        Assert.AreEqual(2, player.CurrentImage.Pixels[0]);

        // Exactly one duration later, without the earlier overshoot carrying it further.
        time.Advance(TimeSpan.FromMilliseconds(100));
        Assert.IsTrue(player.Update());
        Assert.AreEqual(3, player.CurrentImage.Pixels[0]);
    }

    [TestMethod]
    public void StopsAfterAFiniteSequenceIsConsumed()
    {
        var session = new FakeSession(
            new AnimationFrame(Image(1), TimeSpan.FromMilliseconds(10)),
            new AnimationFrame(Image(2), TimeSpan.FromMilliseconds(10)));
        var time = new ManualTimeProvider();
        var player = new AnimatedImagePlayer(session, time);
        player.Update();

        time.Advance(TimeSpan.FromMilliseconds(10));
        Assert.IsTrue(player.Update());
        Assert.AreEqual(2, player.CurrentImage.Pixels[0]);
        time.Advance(TimeSpan.FromMilliseconds(10));
        Assert.IsFalse(player.Update());
        Assert.IsNull(player.NextFrameDelay);
    }

    [TestMethod]
    public void ExposesAWorkerFailureAfterReadyFramesAreConsumed()
    {
        var failure = new InvalidDataException("Broken frame");
        var session = new FakeSession(
            new AnimationFrame(Image(1), TimeSpan.FromMilliseconds(10)),
            error: failure);
        var time = new ManualTimeProvider();
        var player = new AnimatedImagePlayer(session, time);
        player.Update();

        time.Advance(TimeSpan.FromMilliseconds(10));
        Assert.IsFalse(player.Update());

        Assert.AreSame(failure, player.Error);
        Assert.IsNull(player.NextFrameDelay);
    }

    [TestMethod]
    public void DoesNotPlayTimeSpentPaused()
    {
        var session = new FakeSession(
            new AnimationFrame(Image(1), TimeSpan.FromMilliseconds(100)),
            new AnimationFrame(Image(2), TimeSpan.FromMilliseconds(100)));
        var time = new ManualTimeProvider();
        var player = new AnimatedImagePlayer(session, time);
        player.Update();

        time.Advance(TimeSpan.FromMilliseconds(60));
        player.Update();
        player.StopClock();
        time.Advance(TimeSpan.FromSeconds(10));
        Assert.IsFalse(player.Update());
        Assert.AreEqual(1, player.CurrentImage.Pixels[0]);

        time.Advance(TimeSpan.FromMilliseconds(41));
        Assert.IsTrue(player.Update());
        Assert.AreEqual(2, player.CurrentImage.Pixels[0]);
    }

    [TestMethod]
    public void NextFrameDelayReportsRemainingTimeBelowTenMilliseconds()
    {
        var session = new FakeSession(
            new AnimationFrame(Image(1), TimeSpan.FromMilliseconds(100)),
            new AnimationFrame(Image(2), TimeSpan.FromMilliseconds(100)));
        var time = new ManualTimeProvider();
        var player = new AnimatedImagePlayer(session, time);
        player.Update();

        time.Advance(TimeSpan.FromMilliseconds(98));
        Assert.IsFalse(player.Update());
        Assert.AreEqual(TimeSpan.FromMilliseconds(2), player.NextFrameDelay);
    }

    [TestMethod]
    public void LargeStallDropsExcessCatchUpDebt()
    {
        AnimationFrame[] frames = [.. Enumerable.Range(2, 20)
            .Select(index => new AnimationFrame(Image((byte)index), TimeSpan.FromMilliseconds(50)))];
        var session = new FakeSession(new AnimationFrame(Image(1), TimeSpan.FromMilliseconds(50)), frames);
        var time = new ManualTimeProvider();
        var player = new AnimatedImagePlayer(session, time);
        player.Update();

        time.Advance(TimeSpan.FromSeconds(2));
        Assert.IsTrue(player.Update());
        byte landedFrame = player.CurrentImage.Pixels[0];

        time.Advance(TimeSpan.FromMilliseconds(10));
        Assert.IsFalse(player.Update());
        Assert.AreEqual(landedFrame, player.CurrentImage.Pixels[0]);

        time.Advance(TimeSpan.FromMilliseconds(40));
        Assert.IsTrue(player.Update());
        Assert.AreEqual(landedFrame + 1, player.CurrentImage.Pixels[0]);
    }

    [TestMethod]
    public void ReportsChangeWhenFiniteAnimationEndsDuringCatchUp()
    {
        var session = new FakeSession(
            new AnimationFrame(Image(1), TimeSpan.FromMilliseconds(10)),
            new AnimationFrame(Image(2), TimeSpan.FromMilliseconds(10)));
        var time = new ManualTimeProvider();
        var player = new AnimatedImagePlayer(session, time);
        player.Update();

        time.Advance(TimeSpan.FromMilliseconds(50));
        Assert.IsTrue(player.Update());
        Assert.AreEqual(2, player.CurrentImage.Pixels[0]);
        Assert.IsNull(player.NextFrameDelay);
    }

    [TestMethod]
    public void HeldFramesRepeatForever()
    {
        var session = new FakeSession(Frame(1), Frame(2), Frame(3)) { LoopCount = 0 };
        session.HoldAllFrames();
        var time = new ManualTimeProvider();
        var player = new AnimatedImagePlayer(session, time);
        player.Update();

        byte[] shown = new byte[7];
        for (int index = 0; index < shown.Length; index++)
        {
            shown[index] = player.CurrentImage.Pixels[0];
            time.Advance(TimeSpan.FromMilliseconds(10));
            player.Update();
        }

        CollectionAssert.AreEqual(new byte[] { 1, 2, 3, 1, 2, 3, 1 }, shown);
    }

    [TestMethod]
    public void StopsOnTheLastFrameAfterTheFilesLoopCount()
    {
        var session = new FakeSession(Frame(1), Frame(2)) { LoopCount = 2 };
        session.HoldAllFrames();
        var time = new ManualTimeProvider();
        var player = new AnimatedImagePlayer(session, time);
        player.Update();

        for (int step = 0; step < 3; step++)
        {
            time.Advance(TimeSpan.FromMilliseconds(10));
            Assert.IsTrue(player.Update());
        }

        time.Advance(TimeSpan.FromMilliseconds(10));
        Assert.IsFalse(player.Update());
        Assert.AreEqual(2, player.CurrentImage.Pixels[0]);
        Assert.IsNull(player.NextFrameDelay);
    }

    [TestMethod]
    public void KeepsItsPlaceWhenTheSessionStartsHoldingAllFrames()
    {
        var session = new FakeSession(Frame(1), Frame(2), Frame(3), Frame(4)) { LoopCount = 0 };
        var time = new ManualTimeProvider();
        var player = new AnimatedImagePlayer(session, time);
        player.Update();

        time.Advance(TimeSpan.FromMilliseconds(10));
        player.Update();
        session.HoldAllFrames();
        time.Advance(TimeSpan.FromMilliseconds(10));
        player.Update();

        Assert.AreEqual(3, player.CurrentImage.Pixels[0]);
    }

    [TestMethod]
    public void PausedPlayerHoldsItsFrameAndResumesWithTheRestOfIt()
    {
        var session = new FakeSession(
            new AnimationFrame(Image(1), TimeSpan.FromMilliseconds(100)),
            new AnimationFrame(Image(2), TimeSpan.FromMilliseconds(100)));
        var time = new ManualTimeProvider();
        var player = new AnimatedImagePlayer(session, time);
        int changes = 0;
        player.Changed += () => changes++;
        player.Update();

        time.Advance(TimeSpan.FromMilliseconds(60));
        player.Update();
        player.TogglePlayback();
        time.Advance(TimeSpan.FromSeconds(10));
        Assert.IsFalse(player.Update());
        Assert.IsNull(player.NextFrameDelay);
        Assert.AreEqual(1, player.CurrentImage.Pixels[0]);

        player.TogglePlayback();
        Assert.IsTrue(player.IsPlaying);
        Assert.AreEqual(2, changes);
        player.Update();
        time.Advance(TimeSpan.FromMilliseconds(41));
        Assert.IsTrue(player.Update());
        Assert.AreEqual(2, player.CurrentImage.Pixels[0]);
    }

    [TestMethod]
    public void PlayingAfterTheLastLoopStartsOver()
    {
        var session = new FakeSession(Frame(1), Frame(2));
        session.HoldAllFrames();
        var time = new ManualTimeProvider();
        var player = new AnimatedImagePlayer(session, time);
        player.Update();
        time.Advance(TimeSpan.FromMilliseconds(50));
        player.Update();
        Assert.IsFalse(player.IsPlaying);

        player.TogglePlayback();
        Assert.IsTrue(player.Update());
        Assert.AreEqual(1, player.CurrentImage.Pixels[0]);
        Assert.IsTrue(player.IsPlaying);
    }

    [TestMethod]
    public void SteppingPausesAndWrapsAroundTheLoop()
    {
        var session = new FakeSession(Frame(1), Frame(2), Frame(3));
        session.HoldAllFrames();
        var time = new ManualTimeProvider();
        var player = new AnimatedImagePlayer(session, time);
        player.Update();

        player.Step(-1);
        Assert.IsFalse(player.IsPlaying);
        Assert.IsTrue(player.Update());
        Assert.AreEqual(3, player.CurrentImage.Pixels[0]);

        player.Step(1);
        player.Step(1);
        Assert.IsTrue(player.Update());
        Assert.AreEqual(2, player.CurrentImage.Pixels[0]);

        time.Advance(TimeSpan.FromSeconds(1));
        Assert.IsFalse(player.Update());
        Assert.AreEqual(2, player.CurrentImage.Pixels[0]);
    }

    [TestMethod]
    public void StreamingPlayerWaitsForTheNextFrameAndCannotStepBack()
    {
        var session = new FakeSession(Frame(1), Frame(2)) { LoopCount = 0 };
        var time = new ManualTimeProvider();
        var player = new AnimatedImagePlayer(session, time);
        Assert.IsFalse(player.CanSeek);

        player.Step(-1);
        Assert.IsFalse(player.Update());
        Assert.AreEqual(1, player.CurrentImage.Pixels[0]);

        session.Starve();
        player.Step(1);
        Assert.IsFalse(player.Update());
        Assert.IsNotNull(player.NextFrameDelay);

        session.Feed(Frame(2));
        Assert.IsTrue(player.Update());
        Assert.AreEqual(2, player.CurrentImage.Pixels[0]);
        Assert.IsNull(player.NextFrameDelay);
    }

    [TestMethod]
    public void SeekingPausesOnTheFrameWhenAllFramesAreHeld()
    {
        var session = new FakeSession(Frame(1), Frame(2), Frame(3), Frame(4)) { LoopCount = 0 };
        var time = new ManualTimeProvider();
        var player = new AnimatedImagePlayer(session, time);
        player.Update();

        player.Seek(2);
        Assert.IsTrue(player.IsPlaying, "A streaming player cannot seek.");

        session.HoldAllFrames();
        player.Seek(3);
        Assert.IsTrue(player.Update());
        Assert.AreEqual(3, player.FrameIndex);
        Assert.AreEqual(4, player.CurrentImage.Pixels[0]);
        Assert.IsFalse(player.IsPlaying);

        player.Seek(0);
        Assert.IsTrue(player.Update());
        Assert.AreEqual(1, player.CurrentImage.Pixels[0]);
    }

    private static DecodedImage Image(byte value) => new(1, 1, 4, [value, value, value, value]);

    private static AnimationFrame Frame(byte value) => new(Image(value), TimeSpan.FromMilliseconds(10));

    // Streams the given frames once, like a session still decoding its first loop.
    private sealed class FakeSession : IAnimationSession
    {
        private readonly AnimationFrame[] _all;
        private readonly Queue<AnimationFrame> _frames;

        internal FakeSession(AnimationFrame first, params AnimationFrame[] frames)
            : this(first, null, frames)
        {
        }

        internal FakeSession(AnimationFrame first, Exception? error, params AnimationFrame[] frames)
        {
            FirstFrame = first;
            Error = error;
            _all = [first, .. frames];
            _frames = new Queue<AnimationFrame>(frames);
            FrameCount = error is null ? _all.Length : _all.Length + 1;
        }

        public AnimationFrame FirstFrame { get; }
        public int FrameCount { get; }
        public int LoopCount { get; init; } = 1;
        public bool HasAllFrames { get; private set; }
        public bool IsComplete => HasAllFrames || Error is not null;
        public Exception? Error { get; }

        internal void HoldAllFrames()
        {
            HasAllFrames = true;
            _frames.Clear();
        }

        internal void Starve() => _frames.Clear();

        internal void Feed(AnimationFrame frame) => _frames.Enqueue(frame);

        public bool TryGetNextFrame(out AnimationFrame frame) => _frames.TryDequeue(out frame!);

        public AnimationFrame GetFrame(int index) => _all[index];

        public void Dispose()
        {
        }
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private long _timestamp;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _timestamp;

        internal void Advance(TimeSpan duration) => _timestamp += duration.Ticks;
    }
}
