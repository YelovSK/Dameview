using System.Drawing;
using Dameview.Imaging;
using Dameview.Imaging.Animation;
using Dameview.Rendering;
using Dameview.UI.Foundation;
using Vortice.Direct2D1;

namespace Dameview.UI.Presentation;

// Frames change too often to be worth the high-quality rescale, so they are drawn as they are.
internal sealed class AnimatedImagePresenter : IImagePresenter
{
    private readonly ID2D1DeviceContext _deviceContext;
    private readonly AnimatedImagePlayer _player;
    private readonly Action _requestUpdate;
    private GpuImage _frame;

    /// <param name="requestUpdate">Asks for an <see cref="Update"/> when playback is paused, played or stepped.</param>
    internal AnimatedImagePresenter(ID2D1DeviceContext deviceContext, AnimatedImagePlayer player, Action requestUpdate)
    {
        _deviceContext = deviceContext;
        _player = player;
        _requestUpdate = requestUpdate;
        _frame = D2DBitmapFactory.Create(deviceContext, player.CurrentImage);
        _player.Changed += _requestUpdate;
    }

    public string? ErrorMessage => _player.Error is { } error ? $"Animation stopped: {error.Message}" : null;

    public TimeSpan? NextUpdate => _player.NextFrameDelay;

    public bool Update()
    {
        if (!_player.Update())
        {
            return false;
        }

        CopyFrame(_player.CurrentImage);
        return true;
    }

    public void Draw(in UiDrawContext context, in ImageDrawState state) =>
        ImageDrawState.DrawImage(
            context,
            _frame,
            state.GetPlacement(new SizeF(_frame.PixelSize.Width, _frame.PixelSize.Height)),
            state.Interpolation);

    private unsafe void CopyFrame(DecodedImage image)
    {
        if (_frame.PixelSize.Width != image.Width || _frame.PixelSize.Height != image.Height)
        {
            GpuImage frame = D2DBitmapFactory.Create(_deviceContext, image);
            _frame.Dispose();
            _frame = frame;
            return;
        }

        fixed (byte* pixels = image.Pixels)
        {
            _frame.Planes[0].CopyFromMemory((nint)pixels, (uint)image.Stride);
        }
    }

    public void Dispose()
    {
        // The player belongs to the representation, which may be shown again later.
        _player.Changed -= _requestUpdate;
        _player.StopClock();
        _frame.Dispose();
    }
}
