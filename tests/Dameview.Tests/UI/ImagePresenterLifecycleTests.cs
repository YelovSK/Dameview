using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Drawing;
using Dameview.Imaging;
using Dameview.Imaging.Animation;
using Dameview.Imaging.Loading;
using Dameview.Rendering;
using Dameview.Settings;
using Dameview.Tests.Imaging;
using Dameview.Tests.Rendering;
using Dameview.UI.Foundation;
using Dameview.UI.Panels;
using Dameview.UI.Presentation;
using Dameview.Viewing;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.DXGI;
using Vortice.Mathematics;
using Size = System.Drawing.Size;
using static Vortice.DirectWrite.DWrite;

namespace Dameview.Tests.UI;

[TestClass]
public sealed class ImagePresenterLifecycleTests
{
    private const int Side = 2;
    private static readonly TimeSpan FrameDuration = TimeSpan.FromMilliseconds(100);
    private static readonly byte[] Red = [0, 0, 255, 255];
    private static readonly byte[] Green = [0, 255, 0, 255];
    private static readonly byte[] Blue = [255, 0, 0, 255];
    private static readonly UiTextLayoutCache TextLayouts = new(DWriteCreateFactory<IDWriteFactory>());

    [TestMethod]
    public void TranslucentTilesReplaceTheOverviewAndPreviousLevel()
    {
        using var device = new TestDevice();
        using var source = new TestTileSource((_, _) => TestTileSource.CreateImage());
        source.Overview.Span.Fill(128);
        ImageViewport viewport = CreateViewport();
        viewport.SetImageSize(new Size(source.Width, source.Height));
        using var posted = new BlockingCollection<Action>();
        SynchronizationContext? previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new Win32.WindowSynchronizationContext(posted.Add));
        try
        {
            using var presenter = new TiledImagePresenter(device.Context, source,
                new TranslucentUploader(device.Context), () => { });
            foreach (float scale in new[] { 0.5f, 1.0f })
            {
                viewport.SetScaleAt(scale, PointF.Empty, PointF.Empty);
                Assert.AreEqual(128, Render(device.Context, presenter, viewport)[3]);
                for (int i = 0; i < Side * Side; i++)
                {
                    Assert.IsTrue(posted.TryTake(out Action? publish, TimeSpan.FromSeconds(5)));
                    publish();
                    Assert.AreEqual(128, Render(device.Context, presenter, viewport)[3]);
                }
            }
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    private sealed class TranslucentUploader(ID2D1DeviceContext context) : IBitmapUploader, IUploadedBitmap
    {
        public IUploadedBitmap Upload(DecodedImageUpload image) => this;

        public bool TryCreateBitmap([NotNullWhen(true)] out ID2D1Bitmap1? bitmap)
        {
            using DecodedImageUpload image = TestTileSource.CreateImage();
            image.Span.Fill(128);
            bitmap = D2DBitmapFactory.Create(context, image);
            return true;
        }

        public void Dispose()
        {
        }
    }

    [TestMethod]
    public void SvgRetainsSubpixelDetailAcrossDevices()
    {
        using SvgImageRepresentation image = SvgImageFormat.Parse(
            """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1 1"><rect width=".5" height="1" fill="red"/></svg>"""u8.ToArray(),
            CancellationToken.None);
        var viewport = new ImageViewport(new Size(Side, Side));
        viewport.SetImageSize(new Size(image.Width, image.Height));
        using var first = new TestDevice();
        using var second = new TestDevice();
        using var panel = new ImagePanel(first.Context, null, new FakeUploader(), viewport,
            new ViewportAnimator(viewport), _ => { }, _ => { });
        panel.Arrange(new RectangleF(0, 0, Side, Side));
        panel.SetImage(image, isPreview: false);
        Assert.IsNull(panel.PresentationError);
        CollectionAssert.AreEqual(Red, Render(first.Context, panel.Draw));
        panel.RecreateDeviceResources(second.Context, null);
        CollectionAssert.AreEqual(Red, Render(second.Context, panel.Draw));
        byte[] faded = Render(second.Context, (in UiDrawContext context) => panel.Draw(context.WithOpacity(0.5f)));
        Assert.IsTrue(faded[3] is 127 or 128);
    }

    [TestMethod]
    public void SvgUsesTheCurrentDrawTargetAndCountsTheDraw()
    {
        using SvgImageRepresentation image = SvgImageFormat.Parse(
            """<svg xmlns="http://www.w3.org/2000/svg" width="2" height="2"><rect width="2" height="2" fill="red"/></svg>"""u8.ToArray(),
            CancellationToken.None);
        using var device = new TestDevice();
        using var presenter = new SvgImagePresenter(device.Context, image);
        using ID2D1DeviceContext other = D2DBitmapFactory.CreateOffscreenContext(device.Context);
        var tally = new UiDrawTally();
        var state = new ImageDrawState(CreateViewport(), new Size(Side, Side), BitmapInterpolationMode.Linear, false, false);
        byte[] pixel = Render(other, (in UiDrawContext context) => presenter.Draw(context, state), tally);
        CollectionAssert.AreEqual(Red, pixel);
        Assert.AreEqual(1, tally.Operations);
    }

    [TestMethod]
    public void RejectedSvgReportsAnErrorUntilThePanelRebinds()
    {
        using var device = new TestDevice();
        using var rejected = new SvgImageRepresentation("<svg><"u8.ToArray(), Side, Side);
        using var valid = new AnimatedImageRepresentation(CreateSession());
        ImageViewport viewport = CreateViewport();
        using var panel = new ImagePanel(device.Context, null, new FakeUploader(), viewport,
            new ViewportAnimator(viewport), _ => { }, _ => { });
        panel.SetImage(rejected, isPreview: false);
        Assert.IsNotNull(panel.PresentationError);
        panel.SetImage(valid, isPreview: false);
        Assert.IsNull(panel.PresentationError);
    }

    [TestMethod]
    public void RebuiltPresenterShowsTheFrameThePlayerReached()
    {
        using var device = new TestDevice();
        var clock = new ManualTimeProvider();
        var player = new AnimatedImagePlayer(CreateSession(), clock);
        ImageViewport viewport = CreateViewport();

        using (var first = new AnimatedImagePresenter(device.Context, player))
        {
            first.Update();
            clock.Advance(FrameDuration * 1.5);
            Assert.IsTrue(first.Update());
            CollectionAssert.AreEqual(Green, Render(device.Context, first, viewport));
        }

        using var rebuilt = new AnimatedImagePresenter(device.Context, player);
        CollectionAssert.AreEqual(Green, Render(device.Context, rebuilt, viewport));
    }

    [TestMethod]
    public void TimeWithoutAPresenterIsNotPlayed()
    {
        using var device = new TestDevice();
        var clock = new ManualTimeProvider();
        var player = new AnimatedImagePlayer(CreateSession(), clock);

        using (var first = new AnimatedImagePresenter(device.Context, player))
        {
            first.Update();
            clock.Advance(FrameDuration / 2);
            Assert.IsFalse(first.Update());
        }

        clock.Advance(TimeSpan.FromSeconds(10));
        using var rebuilt = new AnimatedImagePresenter(device.Context, player);
        Assert.IsFalse(rebuilt.Update(), "The first update after a pause only starts the clock.");
        clock.Advance(FrameDuration * 0.6);
        Assert.IsTrue(rebuilt.Update());
        CollectionAssert.AreEqual(Green, Render(device.Context, rebuilt, CreateViewport()));
    }

    [TestMethod]
    public void PanelKeepsPlayingAnimationOnANewDevice()
    {
        var clock = new ManualTimeProvider();
        using var image = new AnimatedImageRepresentation(CreateSession(), clock);
        ImageViewport viewport = CreateViewport();
        var oldDevice = new TestDevice();
        using var newDevice = new TestDevice();
        using var panel = new ImagePanel(
            oldDevice.Context,
            offscreenContext: null,
            new FakeUploader(),
            viewport,
            new ViewportAnimator(viewport),
            _ => { },
            _ => { });
        try
        {
            panel.Arrange(new RectangleF(0, 0, Side, Side));
            panel.SetImage(image, isPreview: false);
            panel.UpdateTree(new UiUpdateContext(0.0));
            clock.Advance(FrameDuration * 1.5);
            panel.UpdateTree(new UiUpdateContext(0.0));

            panel.RecreateDeviceResources(newDevice.Context, offscreenContext: null);
        }
        finally
        {
            // Nothing the panel draws with may come from the old device anymore.
            oldDevice.Dispose();
        }

        CollectionAssert.AreEqual(Green, Render(newDevice.Context, panel.Draw));
    }

    private static FrameSession CreateSession() => new(Frame(Red), Frame(Green), Frame(Blue));

    private static AnimationFrame Frame(byte[] color)
    {
        int stride = DecodedImage.GetStride(Side);
        byte[] pixels = new byte[stride * Side];
        for (int index = 0; index < pixels.Length; index += color.Length)
        {
            color.CopyTo(pixels, index);
        }

        return new AnimationFrame(new DecodedImage(Side, Side, stride, pixels), FrameDuration);
    }

    private static ImageViewport CreateViewport()
    {
        var viewport = new ImageViewport(new Size(Side, Side));
        viewport.SetImageSize(new Size(Side, Side));
        return viewport;
    }

    private static byte[] Render(ID2D1DeviceContext deviceContext, IImagePresenter presenter, ImageViewport viewport) =>
        Render(
            deviceContext,
            (in UiDrawContext context) => presenter.Draw(
                context,
                new ImageDrawState(viewport, new Size(Side, Side), BitmapInterpolationMode.Linear, IsMoving: false, IsResizing: false)));

    // Returns the top left pixel, which is enough since every frame is one color.
    private static byte[] Render(ID2D1DeviceContext deviceContext, DrawAction draw, UiDrawTally? tally = null)
    {
        var properties = new BitmapProperties1(
            new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied),
            96,
            96,
            BitmapOptions.Target);
        using ID2D1Bitmap1 target = deviceContext.CreateBitmap(new SizeI(Side, Side), nint.Zero, 0, properties);
        using ID2D1SolidColorBrush brush = deviceContext.CreateSolidColorBrush(default(Color4));
        deviceContext.Target = target;
        deviceContext.SetDpi(96, 96);
        deviceContext.BeginDraw();
        deviceContext.Clear(default(Color4));
        draw(new UiDrawContext(deviceContext, brush, TextLayouts, tally ?? new UiDrawTally(), Themes.Dark.Palette, 96));
        deviceContext.EndDraw().CheckError();
        deviceContext.Target = null;

        using DecodedImageUpload pixels = D2DBitmapFactory.ReadBack(deviceContext, target);
        return pixels.Span[..4].ToArray();
    }

    private delegate void DrawAction(in UiDrawContext context);

    private sealed class FrameSession(AnimationFrame first, params AnimationFrame[] frames) : IAnimationSession
    {
        private readonly Queue<AnimationFrame> _frames = new(frames);

        public AnimationFrame FirstFrame { get; } = first;
        public bool IsAnimated => true;
        public bool IsComplete => false;
        public Exception? Error => null;

        public bool TryGetReadyFrame(out AnimationFrame frame) => _frames.TryDequeue(out frame!);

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
