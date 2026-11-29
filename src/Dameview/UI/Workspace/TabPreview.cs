using System.Drawing;
using Dameview.Imaging.Loading;
using Dameview.UI.Animation;
using Dameview.UI.Foundation;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.Mathematics;

namespace Dameview.UI.Workspace;

internal sealed class TabPreview : UiElement, IDisposable
{
    private static readonly TimeSpan HoverDelay = TimeSpan.FromSeconds(0.45);
    private const float PreviewWidthDips = 280.0f;
    private const float PreviewHeightDips = 190.0f;
    private const float MarginDips = 8.0f;
    private const float GapDips = 4.0f;
    private const float PaddingDips = 8.0f;
    private const float CaptionHeightDips = 22.0f;
    private static readonly UiFont CaptionFont = new(12.0f, Alignment: TextAlignment.Center, Ellipsis: true);

    private readonly IImagePipeline _images;
    private readonly PreviewPanel _panel;
    // Kept after the tab is left while the panel fades out, since the panel still draws it.
    private ImageRequest? _thumbnail;
    private ImageRequest? _nextThumbnail;
    private string? _path;
    // Outlives the path while the panel fades out.
    private string _caption = string.Empty;
    // Kept as the strip and the tab's place in it, so the preview follows the strip if it moves.
    private ViewerTabStrip? _strip;
    private RectangleF _tabBounds;
    private long _hoverStarted;
    private bool _waiting;

    internal TabPreview(IImagePipeline images)
    {
        _images = images;
        _panel = new PreviewPanel(this);
        AddChild(_panel);
    }

    internal override bool IsHitTestVisible => false;

    /// <summary>Follows the hovered element, previewing the tab under the pointer if it is a tab strip.</summary>
    internal void Show(UiElement? hovered)
    {
        if (hovered is not ViewerTabStrip { HoveredTab: { Tab.ImagePath: string path } tab } strip)
        {
            Hide();
            return;
        }

        _strip = strip;
        _tabBounds = tab.Bounds;
        InvalidateLayout();
        if (_panel.IsVisible && _thumbnail is not null)
        {
            _path = path;
            LoadThumbnail(path);
            return;
        }

        Reset();
        _path = path;
        _waiting = true;
        _hoverStarted = Root?.Time.GetTimestamp() ?? 0;
        RequestUpdateAfter(HoverDelay);
    }

    internal void Hide()
    {
        _nextThumbnail?.Dispose();
        _nextThumbnail = null;
        _path = null;
        _waiting = false;
        _panel.IsPresent = false;
    }

    protected override SizeF MeasureCore(SizeF availableSize) => availableSize;

    protected override void ArrangeCore(SizeF finalSize)
    {
        RectangleF anchor = _tabBounds;
        if (_strip is not null)
        {
            anchor.Offset(_strip.GetBoundsRelativeTo(this).Location);
        }

        _panel.Arrange(GetPanelBounds(finalSize, anchor));
    }

    protected override bool UpdateCore(in UiUpdateContext context)
    {
        if (_path is null && !_panel.IsVisible)
        {
            _thumbnail?.Dispose();
            _thumbnail = null;
        }

        if (!_waiting || _path is null || Root is not { } root || root.Time.GetElapsedTime(_hoverStarted) < HoverDelay)
        {
            return false;
        }

        _waiting = false;
        LoadThumbnail(_path);
        return false;
    }

    public void Dispose() => Reset();

    private static RectangleF GetPanelBounds(SizeF availableSize, RectangleF anchor)
    {
        float width = MathF.Min(PreviewWidthDips, MathF.Max(0.0f, availableSize.Width - 2.0f * MarginDips));
        float height = MathF.Min(
            PreviewHeightDips,
            MathF.Max(0.0f, availableSize.Height - anchor.Bottom - GapDips - MarginDips));
        float x = Math.Clamp(
            anchor.Left + (anchor.Width - width) / 2.0f,
            MarginDips,
            MathF.Max(MarginDips, availableSize.Width - MarginDips - width));
        return new RectangleF(x, anchor.Bottom + GapDips, width, height);
    }

    private void LoadThumbnail(string path)
    {
        _nextThumbnail?.Dispose();
        string caption = Path.GetFileName(path);
        ImageRequest request = _images.RequestThumbnail(path, ImagePriority.Display, loaded => ShowThumbnail(loaded, caption));
        _nextThumbnail = request.IsCompleted ? null : request;
    }

    private void ShowThumbnail(ImageRequest loaded, string caption)
    {
        if (ReferenceEquals(loaded, _nextThumbnail))
        {
            _nextThumbnail = null;
        }

        if (loaded.Bitmap is null)
        {
            loaded.Dispose();
            _panel.IsPresent = _thumbnail?.Bitmap is not null;
            return;
        }

        _thumbnail?.Dispose();
        _thumbnail = loaded;
        _caption = caption;
        _panel.IsPresent = true;
        _panel.Redraw();
    }

    private void Reset()
    {
        _thumbnail?.Dispose();
        _thumbnail = null;
        _nextThumbnail?.Dispose();
        _nextThumbnail = null;
        _path = null;
        _waiting = false;
        _panel.IsPresent = false;
        _panel.FinishTransition();
    }

    private sealed class PreviewPanel : UiElement
    {
        private readonly TabPreview _owner;

        internal PreviewPanel(TabPreview owner)
        {
            _owner = owner;
            Transition = new UiTransition(Motion.Snappy, Fade: true, HiddenScale: 0.9f);
            MoveMotion = Motion.Snappy;
            IsPresent = false;
        }

        internal void Redraw() => InvalidateVisual();

        protected override void DrawCore(in UiDrawContext context)
        {
            ID2D1Bitmap1? bitmap = _owner._thumbnail?.Bitmap;
            if (bitmap is null || Bounds.Width <= 2.0f * PaddingDips || Bounds.Height <= 2.0f * PaddingDips)
            {
                return;
            }

            var bounds = new RectangleF(0.0f, 0.0f, Bounds.Width, Bounds.Height);
            var panel = new RoundedRectangle(bounds, UiDesign.PanelCornerRadius, UiDesign.PanelCornerRadius);
            context.FillRoundedRectangle(panel, context.Palette.OverlaySurface);
            context.DrawRoundedRectangle(panel, context.Palette.SurfaceBorder);
            var content = RectangleF.Inflate(bounds, -PaddingDips, -PaddingDips);
            var image = new RectangleF(
                content.X,
                content.Y,
                content.Width,
                MathF.Max(0.0f, content.Height - CaptionHeightDips));
            context.DrawBitmapFitted(bitmap, image);
            context.DrawText(
                _owner._caption,
                CaptionFont,
                new Rect(content.X, image.Bottom, content.Width, CaptionHeightDips),
                context.Palette.PrimaryText,
                DrawTextOptions.Clip);
        }
    }
}
