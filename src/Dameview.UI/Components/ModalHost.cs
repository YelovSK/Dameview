using System.Drawing;
using Dameview.UI.Animation;
using Dameview.UI.Foundation;
using Dameview.Win32.Input;
using Vortice.Direct2D1;
using Vortice.Mathematics;

namespace Dameview.UI.Components;

internal abstract class ModalContent : UiElement
{
    internal abstract SizeF PreferredSize { get; }
    internal virtual bool DismissOnBackdrop => true;
    internal abstract UiElement InitialFocus { get; }
    internal override bool PreservesFocusOnPointerPress => true;
}

// Owns modal interaction and placement, not the lifetime of its content.
internal sealed class ModalHost : UiElement
{
    private const float BackdropAlpha = 0.45f;
    // Bounces less than Motion.Bouncy, since the panel rises from the bottom of the window.
    private static readonly Motion OpenMotion = new(0.27, 0.8);

    private static readonly UiTransition Transitions = new(OpenMotion, ExitMotion: Motion.Snappy);

    // Two surfaces, so new content can enter while the old leaves.
    private ModalSurface _surface;
    private ModalSurface _leaving;
    private Action? _dismiss;
    private bool _backdropPressed;

    internal ModalHost()
    {
        _surface = new ModalSurface(this);
        _leaving = new ModalSurface(this);
        AddChild(_leaving);
        AddChild(_surface);
        Transition = Transitions;
        IsPresent = false;
    }

    internal bool IsOpen => Content is not null;
    internal ModalContent? Content { get; private set; }
    internal override bool PreservesFocusOnPointerPress => true;

    internal void Show(ModalContent content, Action dismiss)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(dismiss);
        Root?.ClearPointer();
        if (Content is not null && !ReferenceEquals(Content, content))
        {
            _surface.IsPresent = false;
            (_surface, _leaving) = (_leaving, _surface);
        }

        if (!ReferenceEquals(_surface.Content, content))
        {
            if (ReferenceEquals(_leaving.Content, content))
            {
                _leaving.SetContent(null);
            }

            _surface.SetContent(content);
        }

        _surface.IsPresent = true;
        Content = content;
        _dismiss = dismiss;
        _backdropPressed = false;
        IsPresent = true;
    }

    internal void Close()
    {
        if (Content is null)
        {
            return;
        }

        Content = null;
        _dismiss = null;
        _backdropPressed = false;
        _surface.IsPresent = false;
        IsPresent = false;
    }

    // Reached only when nothing inside the content used the key.
    internal override bool OnKeyEvent(WindowKeyEvent input)
    {
        if (input.Key != WindowKey.Escape || _dismiss is null)
        {
            return false;
        }

        _dismiss();
        return true;
    }

    protected override SizeF MeasureCore(SizeF availableSize)
    {
        foreach (ModalSurface surface in (ReadOnlySpan<ModalSurface>)[_leaving, _surface])
        {
            if (surface.Content is not null)
            {
                surface.Measure(availableSize);
            }
        }

        return availableSize;
    }

    protected override void ArrangeCore(SizeF finalSize)
    {
        Place(_leaving, finalSize);
        Place(_surface, finalSize);
    }

    private static void Place(ModalSurface surface, SizeF finalSize)
    {
        if (surface.Content is not { } content)
        {
            return;
        }

        const float margin = 12.0f;
        SizeF desired = content.PreferredSize;
        float width = MathF.Min(desired.Width, MathF.Max(0.0f, finalSize.Width - (2.0f * margin)));
        float height = MathF.Min(desired.Height, MathF.Max(0.0f, finalSize.Height - (2.0f * margin)));
        surface.Arrange(new RectangleF(
            (finalSize.Width - width) / 2.0f,
            (finalSize.Height - height) / 2.0f,
            width,
            height));
    }

    protected override void DrawCore(in UiDrawContext context)
    {
        context.FillRoundedRectangle(
            new RoundedRectangle(new RectangleF(0.0f, 0.0f, Bounds.Width, Bounds.Height), 0.0f, 0.0f),
            new Color4(0.0f, 0.0f, 0.0f, BackdropAlpha * Math.Clamp(Presence, 0.0f, 1.0f)));
    }

    internal override UiPointerResult OnPointerEvent(in WindowPointerEvent input)
    {
        switch (input.Kind)
        {
            case WindowPointerEventKind.Pressed when input.Button == PointerButton.Primary:
                _backdropPressed = true;
                return new UiPointerResult(Consumed: true, CapturePointer: true);

            case WindowPointerEventKind.Released when _backdropPressed:
                _backdropPressed = false;
                if (!_surface.Bounds.Contains(input.Position) && Content?.DismissOnBackdrop == true)
                {
                    _dismiss!();
                }

                return new UiPointerResult(Consumed: true);

            case WindowPointerEventKind.Cancelled:
                _backdropPressed = false;
                return new UiPointerResult(Consumed: true);

            default:
                return new UiPointerResult(Consumed: true);
        }
    }

    private sealed class ModalSurface : UiElement
    {
        private readonly ModalHost _host;

        internal ModalSurface(ModalHost host)
        {
            _host = host;
            Transition = Transitions with { Fade = true };
            IsPresent = false;
        }

        // The content last shown, which stays after the surface leaves so that it can fade out.
        internal ModalContent? Content { get; private set; }
        internal override bool PreservesFocusOnPointerPress => true;
        // The panel rises into place from just below the window.
        internal override PointF VisualOffset => new(0.0f, (_host.Bounds.Height - Bounds.Top) * (1.0f - Presence));

        internal void SetContent(ModalContent? content)
        {
            if (Content is not null)
            {
                RemoveChild(Content);
            }

            Content = content;
            if (content is not null)
            {
                AddChild(content);
            }
        }

        protected override SizeF MeasureCore(SizeF availableSize)
        {
            if (Content is null)
            {
                return SizeF.Empty;
            }

            var contentSize = new SizeF(
                MathF.Min(Content.PreferredSize.Width, availableSize.Width),
                MathF.Min(Content.PreferredSize.Height, availableSize.Height));
            Content.Measure(contentSize);
            return new SizeF(
                MathF.Min(Content.PreferredSize.Width, availableSize.Width),
                MathF.Min(Content.PreferredSize.Height, availableSize.Height));
        }

        protected override void ArrangeCore(SizeF finalSize)
        {
            if (Content is null)
            {
                return;
            }

            Content.Arrange(new RectangleF(PointF.Empty, finalSize));
        }

        protected override void DrawCore(in UiDrawContext context)
        {
            var panel = new RoundedRectangle(
                new RectangleF(0.0f, 0.0f, Bounds.Width, Bounds.Height),
                UiDesign.PanelCornerRadius,
                UiDesign.PanelCornerRadius);
            context.FillRoundedRectangle(panel, context.Palette.Surface);
            context.DrawRoundedRectangle(panel, context.Palette.SurfaceBorder);
        }

        internal override UiPointerResult OnPointerEvent(in WindowPointerEvent input)
        {
            return new UiPointerResult(Consumed: true);
        }
    }
}
