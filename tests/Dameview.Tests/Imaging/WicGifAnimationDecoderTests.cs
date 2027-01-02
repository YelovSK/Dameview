using Dameview.Imaging;
using Dameview.Imaging.Animation;

namespace Dameview.Tests.Imaging;

[TestClass]
public sealed class WicGifAnimationDecoderTests
{
    // Four frames on a 4x1 canvas. Each sets one pixel, which the second and third take away again.
    private const string Animation =
        "R0lGODlhBAABAIAAAAAAAP8AACH/C05FVFNDQVBFMi4wAwEBAAAh+QQFAQAAACwAAAAAAQABAAACAkwBACH5BAkBAAAALAEAAAABAAEAAAICTAEAIfkEDQEAAAAsAgAAAAEAAQAAAgJMAQAh+QQFAQAAACwDAAAAAQABAAACAkwBADs=";

    [TestMethod]
    public void ComposesOffsetFramesAndReadsTheLoopCount()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, Convert.FromBase64String(Animation));

            using IAnimationSession animation = new WicGifAnimationDecoder().Open(path, long.MaxValue);
            Assert.IsTrue(SpinWait.SpinUntil(() =>
            {
                while (animation.TryGetNextFrame(out _))
                {
                }

                return animation.HasAllFrames;
            }, TimeSpan.FromSeconds(5)));

            Assert.IsNull(animation.Error);
            Assert.AreEqual(4, animation.FrameCount);
            Assert.AreEqual(2, animation.LoopCount);
            AnimationFrame[] frames = [.. Enumerable.Range(0, 4).Select(animation.GetFrame)];
            Assert.IsTrue(frames.All(frame => frame.Image.Width == 4 && frame.Image.Height == 1));
            CollectionAssert.AreEqual(new byte[] { 255, 255, 0, 0 }, Alpha(frames[1].Image));
            CollectionAssert.AreEqual(new byte[] { 255, 0, 255, 0 }, Alpha(frames[2].Image));
            CollectionAssert.AreEqual(new byte[] { 255, 0, 0, 255 }, Alpha(frames[3].Image));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void StreamingReusesTheMemoryOfFramesNoLongerShown()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, Convert.FromBase64String(Animation));
            using IAnimationSession animation = new WicGifAnimationDecoder().Open(path, frameCacheCapacityBytes: 0);
            byte[][] expected = [[255, 0, 0, 0], [255, 255, 0, 0], [255, 0, 255, 0], [255, 0, 0, 255]];
            var buffers = new HashSet<byte[]>(ReferenceEqualityComparer.Instance);
            for (int index = 1; index <= 40; index++)
            {
                AnimationFrame? frame = null;
                Assert.IsTrue(SpinWait.SpinUntil(() => animation.TryGetNextFrame(out frame), TimeSpan.FromSeconds(5)));
                CollectionAssert.AreEqual(expected[index % 4], Alpha(frame!.Image));
                buffers.Add(frame.Image.Pixels);
            }

            // One shown, two queued and one being decoded.
            Assert.IsLessThanOrEqualTo(4, buffers.Count);
            CollectionAssert.AreEqual(expected[0], Alpha(animation.FirstFrame.Image));

            // The decoding thread keeps the file open until it has stopped.
            animation.Dispose();
            Assert.IsTrue(SpinWait.SpinUntil(() => animation.IsComplete, TimeSpan.FromSeconds(5)));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static byte[] Alpha(DecodedImage image) =>
        [image.Pixels[3], image.Pixels[7], image.Pixels[11], image.Pixels[15]];
}
