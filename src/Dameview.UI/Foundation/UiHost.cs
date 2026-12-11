using System.Drawing;
using System.Numerics;
using Dameview.UI.Animation;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.DXGI;
using Vortice.Mathematics;
using Size = System.Drawing.Size;

namespace Dameview.UI.Foundation;

/// <summary>Connects a UI tree to the Direct2D device it draws on and the clock that animates it.</summary>
/// <remarks>
/// The root is created before the tree is built, so children added afterwards attach to it
/// and can already reach <see cref="DeviceContext"/> while they are being created.
/// </remarks>
internal sealed class UiHost : IDisposable
{
    private readonly UiTextLayoutCache _textLayouts;
    private readonly UiAnimationClock _animationClock;
    private readonly UiDrawTally _drawTally = new();
    private readonly UiDirtyRegion _changed = new();
    private ID2D1SolidColorBrush _brush;
    // From the start of a frame until it has collected what changed, anything that changes is
    // drawn by that frame, so it needs no frame of its own.
    private bool _collecting;
    private bool _continues;

    internal UiHost(
        UiElement content,
        ID2D1DeviceContext deviceContext,
        IDWriteFactory directWriteFactory,
        float dpi,
        UiTheme palette,
        TimeProvider? timeProvider = null)
    {
        DeviceContext = deviceContext;
        _brush = deviceContext.CreateSolidColorBrush(default(Color4));
        _textLayouts = new UiTextLayoutCache(directWriteFactory);
        _animationClock = new UiAnimationClock(timeProvider);
        Root = new UiRoot(content, dpi, _textLayouts, timeProvider);
        Root.Invalidated += () => RequestFrame(TimeSpan.Zero);
        Root.UpdateRequested += RequestDelayedFrame;
        Palette = palette;
    }

    /// <summary>Raised when the tree needs a frame, right away or after the delay.</summary>
    internal event Action<TimeSpan>? FrameRequested;

    internal UiRoot Root { get; }
    /// <summary>The context the tree draws with, which is replaced when the graphics device is.</summary>
    internal ID2D1DeviceContext DeviceContext { get; private set; }
    internal UiTheme Palette
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            Root.InvalidateVisual();
        }
    }

    internal int LastDrawnElements => _drawTally.Elements;
    internal int LastDrawOperations => _drawTally.Operations;
    internal UiRedrawFlashes RedrawFlashes { get; } = new();

    /// <summary>Whether animations play or jump straight to their end.</summary>
    internal bool AnimationsEnabled
    {
        get => Root.AnimationsEnabled;
        set
        {
            if (Root.AnimationsEnabled == value)
            {
                return;
            }

            Root.AnimationsEnabled = value;
            _animationClock.Reset();
            Root.InvalidateVisual();
        }
    }

    /// <summary>Starts a frame by advancing the tree's animations by the time since the previous one.</summary>
    /// <remarks>Every frame ends with <see cref="EndFrame"/>, which asks for the next one when it is due.</remarks>
    internal void BeginFrame()
    {
        _collecting = true;
        _continues = Root.Update(_animationClock.GetNextFrame(AnimationsEnabled)) | RedrawFlashes.IsFading;
        // The next animation starts from a still frame, not from however long the window idled.
        if (!_continues)
        {
            _animationClock.Reset();
        }
    }

    internal void EndFrame()
    {
        _collecting = false;
        if (_continues)
        {
            FrameRequested?.Invoke(TimeSpan.Zero);
        }
        else
        {
            RequestDelayedFrame();
        }
    }

    /// <summary>Lays out the tree and returns the pixels that changed since the previous frame.</summary>
    /// <remarks>The region belongs to the host and is only valid until the next call.</remarks>
    internal UiDirtyRegion PrepareFrame(Size pixelSize)
    {
        Root.CollectDirtyRegion(pixelSize, _changed);
        _collecting = false;
        RedrawFlashes.Track(_changed);
        return _changed;
    }

    private void RequestFrame(TimeSpan delay)
    {
        if (!_collecting)
        {
            FrameRequested?.Invoke(delay);
        }
    }

    private void RequestDelayedFrame()
    {
        if (!_collecting && Root.NextUpdateDelay is { } delay)
        {
            FrameRequested?.Invoke(delay);
        }
    }

    /// <summary>Draws the tree within a region, which may be larger than what changed.</summary>
    internal void Draw(UiDirtyRegion region)
    {
        _drawTally.Reset();
        foreach (Rectangle pixels in region.Rectangles)
        {
            RectangleF bounds = UiDpi.PixelsToDips(pixels, Root.Dpi);
            DeviceContext.PushAxisAlignedClip(
                new Rect(bounds.X, bounds.Y, bounds.Width, bounds.Height),
                AntialiasMode.Aliased);
            DeviceContext.Clear(Palette.Background);
            Root.Draw(new UiDrawContext(DeviceContext, _brush, _textLayouts, _drawTally, Palette, Root.Dpi)
            {
                CullBounds = bounds,
            });
            DeviceContext.PopAxisAlignedClip();
        }

        RedrawFlashes.Draw(DeviceContext, _brush, Root.Dpi);
    }

    /// <summary>Draws an element as it looks now into a picture that can outlive it.</summary>
    /// <returns>The picture, or <see langword="null"/> when the element has no area to draw.</returns>
    internal UiSnapshot? CreateSnapshot(UiElement element)
    {
        RectangleF bounds = element.Bounds;
        var pixelSize = new SizeI(
            (int)MathF.Ceiling(Root.DipsToPixels(bounds.Width)),
            (int)MathF.Ceiling(Root.DipsToPixels(bounds.Height)));
        if (pixelSize.Width <= 0 || pixelSize.Height <= 0)
        {
            return null;
        }

        ID2D1Bitmap1 bitmap = DeviceContext.CreateBitmap(
            pixelSize,
            0,
            0,
            new BitmapProperties1(
                new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied),
                Root.Dpi,
                Root.Dpi,
                BitmapOptions.Target));
        using ID2D1Image previousTarget = DeviceContext.Target;
        Matrix3x2 previousTransform = DeviceContext.Transform;
        try
        {
            DeviceContext.Target = bitmap;
            // Drawing an element moves to where it sits in its parent, so this moves back to the origin.
            DeviceContext.Transform = Matrix3x2.CreateTranslation(-bounds.X, -bounds.Y);
            DeviceContext.BeginDraw();
            DeviceContext.Clear(default(Color4));
            new UiDrawContext(DeviceContext, _brush, _textLayouts, _drawTally, Palette, Root.Dpi).DrawElement(element);
            DeviceContext.EndDraw().CheckError();
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
        finally
        {
            DeviceContext.Target = previousTarget;
            DeviceContext.Transform = previousTransform;
        }

        return new UiSnapshot(bitmap);
    }

    internal void RecreateDeviceResources(ID2D1DeviceContext deviceContext)
    {
        DeviceContext = deviceContext;
        _brush.Dispose();
        _brush = deviceContext.CreateSolidColorBrush(default(Color4));
        Root.InvalidateVisual();
    }

    public void Dispose()
    {
        Root.ClearPointer();
        Root.SetFocus(null);
        _textLayouts.Dispose();
        _brush.Dispose();
    }
}
