using System.Buffers.Binary;
using Dameview.Imaging.Animation;
using Dameview.Imaging.Decoding;
using SharpGen.Runtime;
using WicResult = Vortice.WIC.ResultCode;

namespace Dameview.Tests.Imaging;

[TestClass]
public sealed class WicWebpAnimationDecoderTests
{
    // Lossless 4x1 canvas: red, transparent delta, replacement with disposal,
    // then a half-transparent blue pixel and yellow. Durations are 20/40/60/80 ms.
    private const string Animation =
        "UklGRuoAAABXRUJQVlA4WAoAAAASAAAAAwAAAAAAQU5JTQYAAAAAAAAAAgBBTk1GKAAAAAAAAAAAAAMAAAAAABQAAAJWUDhMDwAAAC8DAAAABxD9j/4HIqL/AQBBTk1GKgAAAAEAAAAAAAEAAAAAACgAAABWUDhMEQAAAC8BAAAQDxAx//MfjApE9D8AAEFOTUYoAAAAAAAAAAAAAQAAAAAAPAAAA1ZQOEwQAAAALwEAABAPMP8R8x+MjOh/AEFOTUYsAAAAAQAAAAAAAQAAAAAAUAAAAlZQOEwTAAAALwEAABAPsP/7P/8P/I8lZET/AwA=";
    private const string StaticImage = "UklGRhwAAABXRUJQVlA4TA8AAAAvAwAAAAcQ/Y/+ByKi/wEA";

    [ClassInitialize]
    public static void RequireWicWebpDecoder(TestContext _)
    {
        string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.webp");
        try
        {
            File.WriteAllBytes(path, Convert.FromBase64String(StaticImage));
            using var decoder = new WicDecoder();
            try
            {
                Assert.AreEqual(1, ReadFrameCount(decoder, path));
            }
            catch (SharpGenException exception) when (
                exception.ResultCode == WicResult.ComponentInitializeFailure ||
                exception.ResultCode == WicResult.ComponentNotFound)
            {
                Assert.Inconclusive("The WIC WebP decoder is unavailable on this machine.");
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    public void ComposesFramesAndReadsTheLoopCount(int loops)
    {
        string path = WriteAnimation((ushort)loops);
        try
        {
            using var decoder = new WicDecoder();
            Assert.AreEqual(4, ReadFrameCount(decoder, path));
            using IAnimationSession session = new WicWebpAnimationDecoder().Open(path, long.MaxValue);
            Assert.AreEqual(4, session.FrameCount);
            Assert.AreEqual(loops, session.LoopCount);
            Assert.IsTrue(SpinWait.SpinUntil(() =>
            {
                while (session.TryGetNextFrame(out _))
                {
                }

                return session.HasAllFrames;
            }, TimeSpan.FromSeconds(5)));

            Assert.IsTrue(SpinWait.SpinUntil(() => session.IsComplete, TimeSpan.FromSeconds(5)));
            Assert.IsNull(session.Error);
            AnimationFrame[] frames = [.. Enumerable.Range(0, 4).Select(session.GetFrame)];
            byte[][] expected =
            [
                [0, 0, 255, 255, 0, 0, 255, 255, 0, 0, 255, 255, 0, 0, 255, 255],
                [0, 0, 255, 255, 0, 0, 255, 255, 0, 0, 255, 255, 255, 0, 0, 255],
                [0, 255, 0, 255, 0, 0, 0, 0, 0, 0, 255, 255, 255, 0, 0, 255],
                [0, 0, 0, 0, 0, 0, 0, 0, 128, 0, 0, 128, 0, 255, 255, 255],
            ];
            for (int index = 0; index < frames.Length; index++)
            {
                Assert.AreEqual(4, frames[index].Image.Width);
                Assert.AreEqual(1, frames[index].Image.Height);
                Assert.AreEqual(TimeSpan.FromMilliseconds((index % 4 + 1) * 20), frames[index].Duration);
                CollectionAssert.AreEqual(expected[index % 4], frames[index].Image.Pixels);
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void AnimationIsRecognizedWhateverTheFileIsCalled()
    {
        string animation = WriteAnimation(1);
        string misnamed = Path.ChangeExtension(animation, ".png");
        File.Move(animation, misnamed);
        try
        {
            using var decoder = new WicDecoder();
            using WicDecoder.OpenedImage image = decoder.Open(misnamed);
            Assert.IsInstanceOfType<WicWebpAnimationDecoder>(image.AnimationDecoder);
        }
        finally
        {
            File.Delete(misnamed);
        }
    }

    [TestMethod]
    public void AnimationTooLargeToHoldStreamsRepeatedlyAndCanBeCancelledWithoutDrainingTheQueue()
    {
        string path = WriteAnimation(1);
        try
        {
            using IAnimationSession session = new WicWebpAnimationDecoder().Open(path, frameCacheCapacityBytes: 0);
            var durations = new List<TimeSpan>();
            Assert.IsTrue(SpinWait.SpinUntil(() =>
            {
                if (session.TryGetNextFrame(out AnimationFrame frame))
                {
                    durations.Add(frame.Duration);
                }

                return durations.Count >= 11;
            }, TimeSpan.FromSeconds(5)));
            // Frame 11 is the last frame of the third loop, though the file asks for one.
            Assert.AreEqual(TimeSpan.FromMilliseconds(80), durations[^1]);
            Assert.IsFalse(session.HasAllFrames);
            Assert.IsFalse(session.IsComplete);
            session.Dispose();
            Assert.IsTrue(SpinWait.SpinUntil(() => session.IsComplete, TimeSpan.FromSeconds(5)));
            Assert.IsNull(session.Error);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void StaticWebpDoesNotRequireAnimationMetadata()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, Convert.FromBase64String(StaticImage));
            using var decoder = new WicDecoder();
            Assert.AreEqual(1, ReadFrameCount(decoder, path));
            using IAnimationSession session = new WicWebpAnimationDecoder().Open(path, long.MaxValue);
            Assert.AreEqual(1, session.FrameCount);
            Assert.IsTrue(session.HasAllFrames);
            Assert.IsFalse(session.TryGetNextFrame(out _));
            Assert.IsNull(session.Error);
            Assert.AreEqual(4, session.FirstFrame.Image.Width);
            CollectionAssert.AreEqual(
                new byte[] { 0, 0, 255, 255, 0, 0, 255, 255, 0, 0, 255, 255, 0, 0, 255, 255 },
                session.FirstFrame.Image.Pixels);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static string WriteAnimation(ushort loops)
    {
        byte[] bytes = Convert.FromBase64String(Animation);
        // ANIM's loop count follows its four-byte background color.
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(42, 2), loops);
        string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.WEBP");
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static int ReadFrameCount(WicDecoder decoder, string path)
    {
        using WicDecoder.OpenedImage image = decoder.Open(path);
        return image.Info.FrameCount;
    }
}
