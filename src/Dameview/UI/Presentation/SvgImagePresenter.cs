using System.Drawing;
using System.Numerics;
using Dameview.Imaging.Loading;
using Dameview.Rendering;
using Dameview.UI.Foundation;
using SharpGen.Runtime;
using Vortice.Direct2D1;

namespace Dameview.UI.Presentation;

internal sealed class SvgImagePresenter : IImagePresenter
{
    private readonly SizeF _size;
    private readonly ID2D1SvgDocument? _document;

    public string? ErrorMessage { get; }

    internal SvgImagePresenter(ID2D1DeviceContext deviceContext, SvgImageRepresentation image)
    {
        _size = new SizeF(image.Width, image.Height);
        try
        {
            using ID2D1DeviceContext5 context = deviceContext.QueryInterface<ID2D1DeviceContext5>();
            _document = SvgDocument.Create(context, image);
        }
        catch (SharpGenException error)
        {
            ErrorMessage = $"Could not display SVG: {error.Message}";
        }
    }

    public void Draw(in UiDrawContext context, in ImageDrawState state)
    {
        if (_document is null)
        {
            return;
        }

        using TransformScope scope = context.PushTransform(
            state.GetPlacement(_size) * Matrix3x2.CreateScale(context.PixelsToDips(1.0f)));
        context.DrawSvgDocument(_document);
    }

    public void Dispose() => _document?.Dispose();
}
