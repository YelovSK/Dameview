using Dameview.Imaging;
using Dameview.Imaging.Animation;

namespace Dameview.Tests.Imaging;

[TestClass]
public sealed class WicGifAnimationDecoderTests
{
    [TestMethod]
    public void ComposesOffsetFramesAndReadsTheLoopCount()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, Convert.FromBase64String(
                "R0lGODlhBAABAIAAAAAAAP8AACH/C05FVFNDQVBFMi4wAwEBAAAh+QQFAQAAACwAAAAAAQABAAACAkwBACH5BAkBAAAALAEAAAABAAEAAAICTAEAIfkEDQEAAAAsAgAAAAEAAQAAAgJMAQAh+QQFAQAAACwDAAAAAQABAAACAkwBADs="));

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

    private static byte[] Alpha(DecodedImage image) =>
        [image.Pixels[3], image.Pixels[7], image.Pixels[11], image.Pixels[15]];
}
