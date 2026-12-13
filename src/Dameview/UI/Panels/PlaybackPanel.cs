using System.Drawing;
using Dameview.Commands;
using Dameview.Imaging.Animation;
using Dameview.UI.Animation;
using Dameview.UI.Components;
using Dameview.UI.Foundation;
using Dameview.UI.Layout;
using Dameview.Viewing;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.Mathematics;

namespace Dameview.UI.Panels;

/// <summary>Plays, pauses, steps and scrubs the pane's animation, above the status summary.</summary>
internal sealed class PlaybackPanel : UiElement
{
    private const float HeightDips = 36.0f;

    private const float ButtonWidth = 32.0f;
    private const float CounterPadding = 8.0f;
    private const float PreferredWidth = 380.0f;
    private const string PlayIcon = "";
    private const string PauseIcon = "";
    private const string PreviousIcon = "";
    private const string NextIcon = "";

    private readonly Button _playButton;
    private readonly Button _previousButton;
    private readonly Slider _slider;
    private readonly FrameCounter _counter = new();
    private readonly StackPanel _row;

    internal PlaybackPanel(ICommandRunner commands, ViewerPane pane)
    {
        Button CommandButton(string icon, Command command) =>
            new(icon, () => commands.Execute(command, CommandContext.For(pane.ActiveTab)),
                fontFamily: UiTypography.IconFontFamily, fontSize: 14.0f, filled: false)
            {
                ToolTip = new(command.Label),
                MaxWidth = ButtonWidth,
            };

        _playButton = CommandButton(PauseIcon, AppCommands.TogglePlayback);
        _previousButton = CommandButton(PreviousIcon, AppCommands.PreviousFrame);
        _slider = new Slider(0.0, 1.0, 1.0, 0.0, frame => pane.ActiveSession.Animation?.Seek((int)frame))
        {
            Margin = new UiThickness(8.0f, 0.0f, 8.0f, 0.0f),
        };
        _row = new StackPanel(
            UiOrientation.Horizontal,
            _playButton,
            _previousButton,
            CommandButton(NextIcon, AppCommands.NextFrame),
            _slider,
            _counter)
        {
            Fill = _slider,
        };
        AddChild(_row);
        Transition = new UiTransition(Motion.Snappy, Fade: true, Collapse: true);
        IsPresent = false;
    }

    /// <summary>Shows the animation's state, or hides the panel when the pane shows none.</summary>
    internal void Show(AnimatedImagePlayer? animation)
    {
        IsPresent = animation is not null;
        if (animation is null)
        {
            return;
        }

        _playButton.Label = animation.IsPlaying ? PauseIcon : PlayIcon;
        _previousButton.IsEnabled = animation.CanSeek;
        _slider.IsEnabled = animation.CanSeek;
        _slider.Maximum = animation.FrameCount - 1;
        _slider.Value = animation.FrameIndex;
        _counter.Show(animation.FrameIndex, animation.FrameCount);
    }

    // Wide enough to scrub, without stretching the panel past the summary for short names.
    protected override SizeF MeasureCore(SizeF availableSize)
    {
        float width = MathF.Min(availableSize.Width, PreferredWidth);
        _row.Measure(new SizeF(width, HeightDips));
        return new SizeF(width, HeightDips);
    }

    protected override bool HitTestCore(PointF position) => false;

    // Sized for the widest position in the animation, so the slider keeps still while it plays.
    private sealed class FrameCounter : UiElement
    {
        private static readonly UiFont Font = new(13.0f, Alignment: TextAlignment.Trailing);

        private string _text = string.Empty;
        private string _widestText = string.Empty;

        internal void Show(int frameIndex, int frameCount)
        {
            string widest = $"{frameCount:N0} / {frameCount:N0}";
            if (widest != _widestText)
            {
                _widestText = widest;
                InvalidateLayout();
            }

            string text = $"{frameIndex + 1:N0} / {frameCount:N0}";
            if (text != _text)
            {
                _text = text;
                InvalidateVisual();
            }
        }

        protected override SizeF MeasureCore(SizeF availableSize)
        {
            float width = _widestText.Length == 0
                ? 0.0f
                : TextLayouts.Get(_widestText, Font, new SizeF(1000.0f, HeightDips)).Metrics.WidthIncludingTrailingWhitespace;
            return new SizeF(MathF.Ceiling(width) + CounterPadding, HeightDips);
        }

        protected override bool HitTestCore(PointF position) => false;

        protected override void DrawCore(in UiDrawContext context) =>
            context.DrawText(_text, Font, new Rect(0.0f, 0.0f, Bounds.Width - CounterPadding, Bounds.Height), context.Palette.SecondaryText, DrawTextOptions.Clip);
    }
}
