using System.Drawing;
using System.Numerics;
using Dameview.Imaging.Loading;
using Dameview.Rendering;
using Dameview.UI.Animation;
using Dameview.UI.Foundation;
using Dameview.UI.Presentation;
using Dameview.Viewing;
using Dameview.Win32.Input;
using Vortice.Direct2D1;
using Vortice.Mathematics;

namespace Dameview.UI.Panels;

internal sealed class ImagePanel : UiElement, IDisposable
{
    private ID2D1DeviceContext _deviceContext;
    private ID2D1DeviceContext? _offscreenContext;
    private readonly IBitmapUploader _uploader;
    private readonly Action<PointF> _contextMenuRequested;
    private readonly Action<int> _navigate;
    private ImageViewport _viewport;
    private ViewportAnimator _animator;
    private const float PanStartThresholdDips = 4.0f;
    // Long enough to ride out the gaps between pointer moves while dragging.
    private static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(20);
    // Borrowed from the session, which disposes it after replacing it or clearing the panel.
    private ImageRepresentation? _image;
    private IImagePresenter? _presenter;
    private ID2D1Bitmap1? _previewImage;
    private ImageRepresentation? _placedImage;
    private Matrix3x2 _followedTransform;
    private long? _lastMove;
    private bool _pointerPressed;
    private PointF _panFrom;
    private double _wheelNotches;
    private bool _isPreview;
    private readonly AnimatedFloat _previewFade;
    internal const float PreviewBlurStandardDeviation = 0.75f;
    private System.Drawing.Size _viewportPixelSize;

    internal ImagePanel(
        ID2D1DeviceContext deviceContext,
        ID2D1DeviceContext? offscreenContext,
        IBitmapUploader uploader,
        ImageViewport viewport,
        ViewportAnimator animator,
        Action<PointF> contextMenuRequested,
        Action<int> navigate)
    {
        _contextMenuRequested = contextMenuRequested;
        _navigate = navigate;
        _previewFade = new AnimatedFloat(0.0f, Motion.Snappy, changed: InvalidateVisual);
        _deviceContext = deviceContext;
        _offscreenContext = offscreenContext;
        _uploader = uploader;
        _viewport = viewport;
        _animator = animator;
        _animator.Started += RequestUpdate;
    }

    /// <summary>Whether zooming past 100% shows the image's pixels as squares instead of smoothing them.</summary>
    internal bool SharpPixels
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            InvalidateVisual();
        }
    }

    /// <summary>Whether the wheel switches images instead of zooming. Ctrl+wheel zooms either way.</summary>
    internal bool WheelNavigates { get; set; }

    internal float ZoomPercentage => _viewport.Scale * 100.0f;
    internal SizeF ImageSize => _viewport.ImageSize;
    internal string? PresentationError => _presenter?.ErrorMessage;

    /// <summary>
    /// Catches up with the viewport once per frame, after layout and before drawing. Panning,
    /// syncing with another pane and animation all move it from outside the UI.
    /// </summary>
    internal void PrepareFrame()
    {
        Matrix3x2 transform = _viewport.ImageTransform;
        bool moved = transform != _followedTransform;
        _followedTransform = transform;
        if (!ReferenceEquals(_placedImage, _image))
        {
            // A newly shown image should be sharp immediately.
            _placedImage = _image;
            _lastMove = null;
        }
        else if (moved && _image is not null)
        {
            _lastMove = Time.GetTimestamp();
        }

        bool settled = _lastMove is long start && !KeepWaiting(start, SettleTime);
        if (settled)
        {
            _lastMove = null;
        }

        if (moved || settled)
        {
            Root?.MarkDirty(this);
        }
    }

    internal void RecreateDeviceResources(ID2D1DeviceContext deviceContext, ID2D1DeviceContext? offscreenContext)
    {
        ImageRepresentation? image = _image;
        bool isPreview = _isPreview;
        ClearImage();
        _deviceContext = deviceContext;
        _offscreenContext = offscreenContext;
        if (image is not null)
        {
            SetImage(image, isPreview);
        }
    }

    internal void ClearImage()
    {
        ReleaseContent();
        ClearPreviewTransition();
        _isPreview = false;
        InvalidateVisual();
    }

    // Drops whatever the current image is drawn from. The preview fade is handled separately.
    private void ReleaseContent()
    {
        _image = null;
        _presenter?.Dispose();
        _presenter = null;
    }

    internal void Bind(
        ImageViewport viewport,
        ViewportAnimator animator)
    {
        ClearImage();
        _pointerPressed = false;
        _viewport = viewport;
        _animator.Started -= RequestUpdate;
        _animator = animator;
        _animator.Started += RequestUpdate;
        _animator.SetViewportSize(_viewportPixelSize);
    }

    internal void SetImage(ImageRepresentation image, bool isPreview)
    {
        if (isPreview)
        {
            ClearPreviewTransition();
        }
        else
        {
            BeginPreviewTransition();
        }

        ReleaseContent();
        _image = image;
        _isPreview = isPreview;
        _presenter = CreatePresenter(image);

        // Previews are thumbnails, which are always cached bitmaps.
        if (isPreview && image is CachedBitmapLease cached)
        {
            CreatePreviewImage(cached.Bitmap);
        }

        InvalidateVisual();
    }

    private IImagePresenter CreatePresenter(ImageRepresentation image) => image switch
    {
        SvgImageRepresentation svg => new SvgImagePresenter(_deviceContext, svg),
        CachedBitmapLease cached => new BitmapPresenter(cached.Bitmap, _offscreenContext),
        TiledImageRepresentation tiled => new TiledImagePresenter(_deviceContext, tiled.Source, _uploader, InvalidateVisual),
        AnimatedImageRepresentation animated => new AnimatedImagePresenter(_deviceContext, animated.Player),
        _ => throw new NotSupportedException($"Unsupported image representation: {image.GetType().Name}"),
    };

    protected override void ArrangeCore(SizeF finalSize)
    {
        var pixelSize = new System.Drawing.Size(
            Math.Max(0, (int)MathF.Round(ToPixels(finalSize.Width))),
            Math.Max(0, (int)MathF.Round(ToPixels(finalSize.Height))));
        if (pixelSize == _viewportPixelSize)
        {
            return;
        }

        _viewportPixelSize = pixelSize;
        _animator.SetViewportSize(pixelSize);
    }

    protected override bool UpdateCore(in UiUpdateContext context)
    {
        bool continues = _animator.Update(context.ElapsedSeconds, context.AnimationsEnabled);
        continues |= _previewFade.Update(context);
        if (!_isPreview && _previewFade.Current == 0.0f && _previewImage is not null)
        {
            ClearPreviewTransition();
        }

        if (_presenter is { } presenter)
        {
            if (presenter.Update())
            {
                Root?.MarkDirty(this);
            }

            if (presenter.NextUpdate is { } delay)
            {
                RequestUpdateAfter(delay);
            }
        }

        return continues;
    }

    protected override void DrawCore(in UiDrawContext context)
    {
        var state = new ImageDrawState(
            _viewport,
            _viewportPixelSize,
            SharpPixels && _viewport.Scale > 1.0f ? BitmapInterpolationMode.NearestNeighbor : BitmapInterpolationMode.Linear,
            IsMoving: _lastMove.HasValue,
            IsResizing: Root?.IsResizing == true);

        if (_isPreview && _previewImage is { } preview)
        {
            DrawPreview(context, preview, GetPreviewDestination(preview, state));
        }
        else
        {
            _presenter?.Draw(context, state);
        }

        if (_previewImage is { } fading && _previewFade.Current > 0.0f)
        {
            DrawPreview(context, fading, GetPreviewDestination(fading, state), _previewFade.Current);
        }
    }

    // Moved by the same snap as the full image, so the preview fades into it without a nudge.
    private RectangleF GetPreviewDestination(ID2D1Bitmap1 preview, in ImageDrawState state)
    {
        var sourceSize = new SizeF(preview.PixelSize.Width, preview.PixelSize.Height);
        Matrix3x2 placement = _viewport.GetImageTransform(sourceSize);
        Matrix3x2 snapped = state.GetPlacement(sourceSize);
        RectangleF destination = _viewport.GetDestinationRectangle();
        destination.Offset(snapped.M31 - placement.M31, snapped.M32 - placement.M32);
        return destination;
    }

    // Thumbnails come already turned upright, so previews skip the image's orientation.
    private static void DrawPreview(
        in UiDrawContext context,
        ID2D1Bitmap1 image,
        RectangleF destinationPixels,
        float opacity = 1.0f)
    {
        context.DrawBitmap(
            image,
            new Rect(
                context.PixelsToDips(destinationPixels.X),
                context.PixelsToDips(destinationPixels.Y),
                context.PixelsToDips(destinationPixels.Width),
                context.PixelsToDips(destinationPixels.Height)),
            opacity);
    }

    internal override UiPointerResult OnPointerEvent(in WindowPointerEvent input)
    {
        if (_isPreview)
        {
            return new UiPointerResult(Consumed: true);
        }

        switch (input.Kind)
        {
            case WindowPointerEventKind.Pressed when input.Button == PointerButton.Primary:
                _pointerPressed = true;
                _panFrom = ToPixels(input.Position);
                return new UiPointerResult(Consumed: true, CapturePointer: true);

            case WindowPointerEventKind.Moved when _pointerPressed:
                PointF pointer = ToPixels(input.Position);
                if (!_animator.IsPanning)
                {
                    float threshold = ToPixels(PanStartThresholdDips);
                    float distanceX = pointer.X - _panFrom.X;
                    float distanceY = pointer.Y - _panFrom.Y;
                    if ((distanceX * distanceX) + (distanceY * distanceY) < threshold * threshold)
                    {
                        return new UiPointerResult(Consumed: true);
                    }

                    _animator.BeginPan(_panFrom);
                }

                if (_animator.PanTo(pointer))
                {
                    RequestUpdate();
                }

                _panFrom = pointer;
                return new UiPointerResult(Consumed: true);

            case WindowPointerEventKind.Released when _pointerPressed:
                _pointerPressed = false;
                if (!_animator.IsPanning)
                {
                    return new UiPointerResult(Consumed: true);
                }

                _animator.EndPan();
                return new UiPointerResult(Consumed: true);

            case WindowPointerEventKind.Cancelled when _pointerPressed:
                _pointerPressed = false;
                _animator.Reset();
                return new UiPointerResult(Consumed: true);

            case WindowPointerEventKind.DoubleClicked when input.Button == PointerButton.Primary:
                _pointerPressed = false;
                _animator.ToggleFitAndActualSizeAt(ToPixels(input.Position));
                return new UiPointerResult(Consumed: true);

            case WindowPointerEventKind.Pressed when input.Button == PointerButton.Secondary:
                _contextMenuRequested(input.Position);
                return new UiPointerResult(Consumed: true);

            // Ctrl+wheel always zooms, since touchpads send a pinch as Ctrl+wheel.
            case WindowPointerEventKind.Wheel when WheelNavigates && !input.Control:
                // Touchpads send fractions of a notch, which would otherwise each switch an image.
                _wheelNotches += input.WheelNotches;
                int steps = (int)Math.Truncate(_wheelNotches);
                _wheelNotches -= steps;

                if (steps != 0)
                {
                    _navigate(-Math.Sign(steps));
                }

                return new UiPointerResult(Consumed: true);

            case WindowPointerEventKind.Wheel:
                _animator.ZoomAt(ToPixels(input.Position), input.WheelNotches);
                return new UiPointerResult(Consumed: true);

            default:
                return default;
        }
    }

    public void Dispose()
    {
        _animator.Started -= RequestUpdate;
        ClearImage();
    }

    private void CreatePreviewImage(ID2D1Bitmap1 source)
    {
        if (_offscreenContext is null)
        {
            return;
        }

        try
        {
            _previewImage = D2DBitmapFactory.CreateBlurred(
                _offscreenContext,
                source,
                PreviewBlurStandardDeviation);
        }
        catch
        {
            // The blurred preview is best-effort; fall back to drawing the sharp thumbnail.
            _previewImage = null;
        }
    }

    private void BeginPreviewTransition()
    {
        if (!_isPreview || _previewImage is null)
        {
            return;
        }

        _previewFade.SetValue(1.0f);
        _previewFade.SetTarget(0.0f);
    }

    private void ClearPreviewTransition()
    {
        _previewImage?.Dispose();
        _previewImage = null;
        _previewFade.SetValue(0.0f);
    }

    private float ToPixels(float value) => Root?.DipsToPixels(value) ?? value;

    private PointF ToPixels(PointF point) => new(ToPixels(point.X), ToPixels(point.Y));
}
