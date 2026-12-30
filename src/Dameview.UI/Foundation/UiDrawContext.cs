using System.Drawing;
using System.Numerics;
using Vortice;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.Mathematics;

namespace Dameview.UI.Foundation;

// Frame-local value. Copies share a UI-thread-owned scratch brush, which is
// fully configured and consumed inside each drawing operation.
internal readonly record struct UiDrawContext
{
    private readonly ID2D1SolidColorBrush _brush;
    private readonly UiTextLayoutCache _textLayouts;
    private readonly UiDrawTally _tally;

    internal UiDrawContext(
        ID2D1RenderTarget renderTarget,
        ID2D1SolidColorBrush brush,
        UiTextLayoutCache textLayouts,
        UiDrawTally tally,
        UiTheme palette,
        float dpi)
    {
        RenderTarget = renderTarget;
        _brush = brush;
        _textLayouts = textLayouts;
        _tally = tally;
        Palette = palette;
        Dpi = dpi;
        Opacity = 1.0f;
    }

    internal ID2D1RenderTarget RenderTarget { get; }
    internal UiTheme Palette { get; }
    internal float Dpi { get; }
    internal float Opacity { get; private init; }
    /// <summary>
    /// The part of the root being redrawn, in DIPs. Elements outside it are skipped, and drawn
    /// ones remember where they were drawn. Without it everything is drawn and nothing remembered.
    /// </summary>
    internal RectangleF? CullBounds { get; init; }
    // What the ancestors' clips leave visible, in root DIPs, so hidden parts are neither drawn nor remembered.
    private RectangleF? ClipBounds { get; init; }

    internal void FillRoundedRectangle(RoundedRectangle rectangle, Color4 color, float opacity = 1.0f)
    {
        RenderTarget.FillRoundedRectangle(rectangle, PrepareBrush(color, opacity));
    }

    internal void DrawRoundedRectangle(RoundedRectangle rectangle, Color4 color, float strokeWidthPixels = 1.0f, float opacity = 1.0f)
    {
        float strokeWidth = PixelsToDips(strokeWidthPixels);
        float inset = strokeWidth / 2.0f;
        RectangleF bounds = rectangle.Rect;
        var innerRectangle = new RoundedRectangle(
            new RectangleF(
                bounds.X + inset,
                bounds.Y + inset,
                MathF.Max(0.0f, bounds.Width - strokeWidth),
                MathF.Max(0.0f, bounds.Height - strokeWidth)),
            MathF.Max(0.0f, rectangle.RadiusX - inset),
            MathF.Max(0.0f, rectangle.RadiusY - inset));
        RenderTarget.DrawRoundedRectangle(innerRectangle, PrepareBrush(color, opacity), strokeWidth);
    }

    internal void DrawText(string text, UiFont font, Rect bounds, Color4 color,
        DrawTextOptions options = DrawTextOptions.None, float opacity = 1.0f)
    {
        IDWriteTextLayout layout = _textLayouts.Get(
            text, font, new SizeF(bounds.Width, bounds.Height));
        RenderTarget.DrawTextLayout(
            new Vector2(bounds.Left, bounds.Top),
            layout,
            PrepareBrush(color, opacity),
            options);
    }

    /// <summary>Clips everything drawn until the matching <see cref="PopClip"/> to these bounds.</summary>
    internal void PushClip(RectangleF bounds)
    {
        RenderTarget.PushAxisAlignedClip(
            new Rect(bounds.X, bounds.Y, bounds.Width, bounds.Height),
            AntialiasMode.Aliased);
    }

    internal void PopClip() => RenderTarget.PopAxisAlignedClip();

    /// <summary>Draws a whole bitmap into the destination.</summary>
    internal void DrawBitmap(ID2D1Bitmap bitmap, Rect destination, float opacity = 1.0f)
    {
        _tally.Operations++;
        Vortice.Mathematics.Size size = bitmap.Size;
        RenderTarget.DrawBitmap(
            bitmap,
            destination,
            Opacity * Math.Clamp(opacity, 0.0f, 1.0f),
            BitmapInterpolationMode.Linear,
            new Rect(0.0f, 0.0f, size.Width, size.Height));
    }

    /// <summary>
    /// Draws part of an image into the destination. Unlike <see cref="DrawBitmap"/> it takes images
    /// that aren't bitmaps, but it only works on a device context.
    /// </summary>
    internal void DrawImage(
        ID2D1Image image,
        SizeI pixelSize,
        Rect destination,
        Rect source,
        BitmapInterpolationMode interpolationMode)
    {
        _tally.Operations++;
        // The brush holds the whole image even when only a part is drawn, so that smoothing at the
        // part's edges blends with the pixels next to it and adjoining parts show no seam.
        var properties = new ImageBrushProperties
        {
            SourceRectangle = new RawRectF(0.0f, 0.0f, pixelSize.Width, pixelSize.Height),
            InterpolationMode = (InterpolationMode)interpolationMode,
        };
        // ID2D1DeviceContext.DrawImage is much slower and ignores opacity.
        using ID2D1ImageBrush brush = ((ID2D1DeviceContext)RenderTarget)
            .CreateImageBrush(image, properties, new BrushProperties(Opacity));
        var scale = new Vector2(destination.Width / source.Width, destination.Height / source.Height);
        brush.Transform = Matrix3x2.CreateScale(scale)
            * Matrix3x2.CreateTranslation(destination.X - (source.X * scale.X), destination.Y - (source.Y * scale.Y));
        RenderTarget.FillRectangle(destination, brush);
    }

    /// <summary>
    /// Draws in a space that <paramref name="transform"/> maps onto the current one, until the
    /// returned scope is disposed.
    /// </summary>
    internal TransformScope PushTransform(Matrix3x2 transform)
    {
        Matrix3x2 previous = RenderTarget.Transform;
        RenderTarget.Transform = transform * previous;
        return new TransformScope(RenderTarget, previous);
    }

    /// <summary>
    /// Stops smoothing edges until the returned scope is disposed. Smoothed shapes that share an
    /// edge each cover part of the pixels along it, and the background shows through the seam.
    /// </summary>
    internal AntialiasScope PushAliased()
    {
        AntialiasMode previous = RenderTarget.AntialiasMode;
        RenderTarget.AntialiasMode = AntialiasMode.Aliased;
        return new AntialiasScope(RenderTarget, previous);
    }

    internal void DrawTextLayout(IDWriteTextLayout layout, Vector2 origin, Color4 color,
        DrawTextOptions options = DrawTextOptions.None, float opacity = 1.0f)
    {
        RenderTarget.DrawTextLayout(origin, layout, PrepareBrush(color, opacity), options);
    }

    private ID2D1SolidColorBrush PrepareBrush(Color4 color, float opacity)
    {
        _tally.Operations++;
        _brush.Color = color;
        _brush.Opacity = Opacity * Math.Clamp(opacity, 0.0f, 1.0f);
        return _brush;
    }

    internal float PixelsToDips(float pixels) => UiDpi.PixelsToDips(pixels, Dpi);

    internal void DrawElement(UiElement element)
    {
        RectangleF bounds = element.Bounds;
        Matrix3x2 previousTransform = RenderTarget.Transform;
        Matrix3x2 transform = element.VisualTransform * previousTransform;
        RectangleF? drawn = null;
        if (CullBounds is { } cull)
        {
            RectangleF visible = TransformBounds(transform, new RectangleF(PointF.Empty, bounds.Size));
            if (ClipBounds is { } clip)
            {
                visible.Intersect(clip);
            }

            if (!visible.IntersectsWith(cull))
            {
                return;
            }

            element.LastDrawnBounds = visible;
            drawn = visible;
        }

        _tally.Elements++;
        RenderTarget.Transform = transform;
        PushClip(new RectangleF(0.0f, 0.0f, bounds.Width, bounds.Height));

        try
        {
            UiDrawContext elementContext = WithOpacity(element.Opacity) with { ClipBounds = drawn };
            int operations = _tally.Operations;
            element.Draw(elementContext);
            if (CullBounds is not null)
            {
                element.PaintedLastDraw = _tally.Operations != operations;
            }

            foreach (UiElement child in element.Children)
            {
                if (child.IsVisible)
                {
                    elementContext.DrawElement(child);
                }
            }
        }
        finally
        {
            PopClip();
            RenderTarget.Transform = previousTransform;
        }
    }

    internal static RectangleF TransformBounds(Matrix3x2 transform, RectangleF rectangle)
    {
        var topLeft = Vector2.Transform(new Vector2(rectangle.Left, rectangle.Top), transform);
        var topRight = Vector2.Transform(new Vector2(rectangle.Right, rectangle.Top), transform);
        var bottomLeft = Vector2.Transform(new Vector2(rectangle.Left, rectangle.Bottom), transform);
        var bottomRight = Vector2.Transform(new Vector2(rectangle.Right, rectangle.Bottom), transform);
        var min = Vector2.Min(Vector2.Min(topLeft, topRight), Vector2.Min(bottomLeft, bottomRight));
        var max = Vector2.Max(Vector2.Max(topLeft, topRight), Vector2.Max(bottomLeft, bottomRight));
        return RectangleF.FromLTRB(min.X, min.Y, max.X, max.Y);
    }

    internal UiDrawContext WithOpacity(float opacity)
    {
        return this with { Opacity = Opacity * Math.Clamp(opacity, 0.0f, 1.0f) };
    }
}

internal readonly struct TransformScope(ID2D1RenderTarget renderTarget, Matrix3x2 previous) : IDisposable
{
    public void Dispose() => renderTarget.Transform = previous;
}

internal readonly struct AntialiasScope(ID2D1RenderTarget renderTarget, AntialiasMode previous) : IDisposable
{
    public void Dispose() => renderTarget.AntialiasMode = previous;
}
