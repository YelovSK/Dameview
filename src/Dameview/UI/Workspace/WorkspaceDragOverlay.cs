using System.Drawing;
using Dameview.Imaging.Loading;
using Dameview.UI.Animation;
using Dameview.UI.Foundation;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.Mathematics;

namespace Dameview.UI.Workspace;

internal sealed class WorkspaceDragOverlay : UiElement, IDisposable
{
    private const float GhostWidth = 132.0f;
    private const float GhostThumbnailHeight = 88.0f;
    private const float GhostLabelHeight = 26.0f;
    private const float GhostPadding = 6.0f;
    private const float GhostOffset = 14.0f;
    private const float GhostOpacity = 0.92f;
    private const float PreviewInset = 6.0f;
    private const float PreviewFillOpacity = 0.18f;
    private static readonly UiFont LabelFont = new(12.0f, FontWeight.SemiBold, TextAlignment.Center, Trimming: UiTextTrimming.Middle);

    private readonly IImagePipeline _images;
    // Where the dragged item would land. It glides between landing spots and fades
    // in and out as the pointer enters or leaves one.
    private readonly AnimatedRectangle _preview;
    private readonly AnimatedFloat _previewOpacity;
    // How far a dragged tab looks like a tab rather than the floating card it becomes off the tab strips.
    private readonly AnimatedFloat _tabAmount;
    private bool _previewPlaced;
    private string _label = string.Empty;
    private bool _hasThumbnail;
    private ImageRequest? _thumbnail;
    private PointF _pointer;
    private ViewerTabInfo? _tab;
    private RectangleF _tabBounds;
    private float _tabGrabOffset;
    // Where the tab strip the dragged tab is over has it, read on every frame since the strip can still be moving.
    private Func<RectangleF>? _attachedTabBounds;

    internal WorkspaceDragOverlay(IImagePipeline images)
    {
        _images = images;
        _preview = new AnimatedRectangle(Motion.Snappy, changed: InvalidateVisual);
        _previewOpacity = new AnimatedFloat(0.0f, Motion.Snappy, changed: InvalidateVisual);
        _tabAmount = new AnimatedFloat(0.0f, Motion.Snappy, changed: InvalidateVisual);
        IsVisible = false;
    }

    internal override bool IsHitTestVisible => false;

    internal void Show(string label, string? imagePath)
    {
        Hide();
        _label = label;
        _hasThumbnail = imagePath is not null;
        if (imagePath is not null)
        {
            _thumbnail = _images.RequestThumbnail(imagePath, ImagePriority.Display, _ => InvalidateVisual());
        }

        IsVisible = true;
    }

    /// <summary>Shows a tab picked up from a tab strip, starting where it was.</summary>
    /// <param name="grabOffset">Where across the tab the pointer holds it, from 0 at its left edge to 1 at its right.</param>
    internal void ShowTab(ViewerTabInfo tab, RectangleF bounds, float grabOffset)
    {
        Show(tab.Label, tab.ImagePath);
        _tab = tab;
        _tabBounds = bounds;
        _tabGrabOffset = grabOffset;
        _tabAmount.SetValue(1.0f);
    }

    /// <param name="attachedTabBounds">Where a dragged tab sits in the tab strip it is over, or null off the strips.</param>
    /// <param name="landingBounds">The area a split would give the dragged item, or empty.</param>
    internal void Update(PointF pointer, Func<RectangleF>? attachedTabBounds, RectangleF landingBounds)
    {
        _pointer = pointer;
        if (_tab is not null)
        {
            _attachedTabBounds = attachedTabBounds;
            FollowTab();
            _tabAmount.SetTarget(attachedTabBounds is null ? 0.0f : 1.0f);
        }

        if (landingBounds.IsEmpty)
        {
            _previewOpacity.SetTarget(0.0f);
        }
        else
        {
            var preview = RectangleF.Inflate(landingBounds, -PreviewInset, -PreviewInset);
            // The first preview of a drag has nowhere to glide from, so it appears in place.
            if (_previewPlaced)
            {
                _preview.SetTarget(preview);
            }
            else
            {
                _preview.SetValue(preview);
                _previewPlaced = true;
            }

            _previewOpacity.SetTarget(1.0f);
        }

        InvalidateVisual();
    }

    internal void Hide()
    {
        IsVisible = false;
        ReleaseThumbnail();
        _tab = null;
        _attachedTabBounds = null;
        _tabAmount.SetValue(0.0f);
        _previewOpacity.SetValue(0.0f);
        _previewPlaced = false;
    }

    protected override SizeF MeasureCore(SizeF availableSize) => availableSize;

    protected override bool UpdateCore(in UiUpdateContext context)
    {
        bool continues = _preview.Update(context)
            | _previewOpacity.Update(context)
            | _tabAmount.Update(context);
        if (_attachedTabBounds is not null)
        {
            FollowTab();
        }

        return continues;
    }

    protected override void DrawCore(in UiDrawContext context)
    {
        float previewOpacity = _previewOpacity.Current;
        if (previewOpacity > 0.0f)
        {
            DrawPreview(context, previewOpacity);
        }

        // A dragged tab morphs between itself and the ghost, so both follow the pointer the whole way.
        RectangleF ghostBounds = GetGhostBounds();
        float tabAmount = _tabAmount.Current;
        RectangleF bounds = _tab is null ? ghostBounds : RectangleMath.Lerp(ghostBounds, _tabBounds, tabAmount);
        if (tabAmount < 1.0f)
        {
            DrawGhost(context.WithOpacity(GhostOpacity * (1.0f - tabAmount)), bounds);
        }

        if (_tab is { } tab && tabAmount > 0.0f)
        {
            DrawTab(context.WithOpacity(tabAmount), tab, bounds);
        }
    }

    public void Dispose() => ReleaseThumbnail();

    private void FollowTab()
    {
        RectangleF bounds = _attachedTabBounds?.Invoke() ?? GetDetachedTabBounds();
        if (bounds != _tabBounds)
        {
            _tabBounds = bounds;
            InvalidateVisual();
        }
    }

    // Off the strips the tab stays held where it was grabbed, centred on the pointer's height.
    private RectangleF GetDetachedTabBounds()
    {
        SizeF size = _tabBounds.Size;
        float x = _pointer.X - (_tabGrabOffset * size.Width);
        float y = _pointer.Y - (size.Height / 2.0f);
        return new RectangleF(new PointF(x, y), size);
    }

    private void ReleaseThumbnail()
    {
        _thumbnail?.Dispose();
        _thumbnail = null;
    }

    private void DrawPreview(in UiDrawContext context, float opacity)
    {
        var preview = new RoundedRectangle(_preview.Current, UiDesign.PanelCornerRadius, UiDesign.PanelCornerRadius);
        context.FillRoundedRectangle(preview, context.Palette.Accent, PreviewFillOpacity * opacity);
        context.DrawRoundedRectangle(preview, context.Palette.Accent, strokeWidthPixels: 2.0f, opacity: opacity);
    }

    private static void DrawTab(in UiDrawContext context, ViewerTabInfo tab, RectangleF bounds)
    {
        // The highlight is see-through, so the tabs sliding underneath would show through it.
        var background = new RoundedRectangle(bounds, UiDesign.ControlCornerRadius, UiDesign.ControlCornerRadius);
        context.FillRoundedRectangle(background, context.Palette.Background);
        ViewerTabStrip.DrawHighlight(context, bounds, activeAmount: 1.0f);
        ViewerTabView.Draw(context, tab.Label, bounds, context.Palette.PrimaryText, showsClose: true, closeHovered: false);
    }

    private void DrawGhost(in UiDrawContext context, RectangleF bounds)
    {
        var card = new RoundedRectangle(bounds, UiDesign.ControlCornerRadius, UiDesign.ControlCornerRadius);
        context.FillRoundedRectangle(card, context.Palette.OverlaySurface);
        context.DrawRoundedRectangle(card, context.Palette.Accent);

        float innerWidth = bounds.Width - (2.0f * GhostPadding);
        // The card keeps its size while the thumbnail loads, so it does not jump when it arrives.
        float thumbnailHeight = bounds.Height - GhostPadding - GhostLabelHeight;
        if (_thumbnail?.Bitmap is { } bitmap && thumbnailHeight > 0.0f)
        {
            var thumbnailBounds = new RectangleF(bounds.X + GhostPadding, bounds.Y + GhostPadding, innerWidth, thumbnailHeight);
            context.DrawBitmapFitted(bitmap, thumbnailBounds);
        }

        var labelBounds = new Rect(bounds.X + GhostPadding, bounds.Bottom - GhostLabelHeight, innerWidth, GhostLabelHeight);
        context.DrawText(_label, LabelFont, labelBounds, context.Palette.PrimaryText, DrawTextOptions.Clip);
    }

    private RectangleF GetGhostBounds()
    {
        float height = _hasThumbnail
            ? GhostPadding + GhostThumbnailHeight + GhostLabelHeight
            : GhostLabelHeight;
        float maximumX = MathF.Max(0.0f, Bounds.Width - GhostWidth);
        float maximumY = MathF.Max(0.0f, Bounds.Height - height);
        float x = Math.Clamp(_pointer.X + GhostOffset, 0.0f, maximumX);
        float y = Math.Clamp(_pointer.Y + GhostOffset, 0.0f, maximumY);
        return new RectangleF(x, y, MathF.Min(GhostWidth, Bounds.Width), MathF.Min(height, Bounds.Height));
    }
}
