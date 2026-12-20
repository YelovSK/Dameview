using System.Drawing;
using Dameview.Imaging;
using Dameview.UI.Animation;
using Dameview.UI.Components;
using Dameview.UI.Foundation;
using Dameview.UI.Layout;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.Mathematics;

namespace Dameview.UI.Panels;

internal sealed class StatusPanel : UiElement
{
    internal const float HeightDips = 32.0f;

    private const float TextGap = 12.0f;
    private const float MaximumWidth = 720.0f;
    private const float ExpandedMinimumWidth = 380.0f;
    private const float RowHeight = 24.0f;
    // Longer than a row at the panel's widest, so cutting the text here is never visible.
    private const int MaximumShownLength = 300;
    private const float HighlightInset = 4.0f;
    private const float ContentPadding = 12.0f - HighlightInset;
    private static readonly UiFont TextFont = new(13.0f, FontWeight.Medium);
    private static readonly UiFont RowFont = new(13.0f);
    private static readonly UiFont ChevronFont = UiTypography.IconFont(10.0f);

    private const float Spacing = 10.0f;

    private readonly SummaryLine _summaryLine;
    private readonly InfoRows _rows;
    private readonly UiElement? _controls;

    /// <param name="controls">Shown above the summary while it is present, such as playback controls.</param>
    internal StatusPanel(Action toggleExpanded, string toggleLabel, Action<string, string> copyDetail, UiElement? controls = null)
    {
        _controls = controls;
        Transition = new UiTransition(Motion.Smooth, Fade: true, HiddenOffset: new PointF(0.0f, 8.0f));
        IsPresent = false;
        MaxWidth = MaximumWidth;
        _summaryLine = new SummaryLine();
        _rows = new InfoRows(copyDetail)
        {
            Margin = new UiThickness(0.0f, 6.0f, 0.0f, 0.0f),
            Transition = new UiTransition(Motion.Snappy, Fade: true, Collapse: true),
            IsPresent = false,
        };
        var summary = new Pressable(_summaryLine, toggleExpanded)
        {
            ToolTip = new(toggleLabel),
            HorizontalAlignment = UiAlignment.Center,
        };
        var stack = new StackPanel(UiOrientation.Vertical, _rows)
        {
            Margin = new UiThickness(HighlightInset),
            Spacing = Spacing,
        };
        if (controls is not null)
        {
            stack.Add(controls);
        }

        stack.Add(summary);
        AddChild(new Surface(stack)
        {
            CornerRadius = 10.0f,
            Fill = UiSurfaceFill.Overlay,
        });
    }

    internal void SetInfo(ImageDetails info) => _rows.SetRows(GetInfoRows(info));

    internal bool IsExpanded
    {
        get => _rows.IsPresent;
        set
        {
            _rows.IsPresent = value;
            _summaryLine.Chevron = value ? UiTypography.ChevronDownIcon : UiTypography.ChevronUpIcon;
        }
    }

    internal bool HasMessage => _summaryLine.Status.Message is not null;

    /// <summary>How far above the bottom of the pane the pointer calls for the panel.</summary>
    internal float PointerReachDips => HeightDips + 24.0f + (_controls is { IsPresent: true } controls ? controls.DesiredSize.Height + Spacing : 0.0f);

    internal void SetStatus(ViewerStatus status)
    {
        if (_summaryLine.Status == status)
        {
            return;
        }

        _summaryLine.Status = status;
        // Showing the panel lays it out anyway, so a hidden one need not relayout the tree.
        if (IsVisible)
        {
            InvalidateLayout();
        }
    }

    internal static string FormatFileSize(long sizeBytes)
    {
        const long kiloByte = 1024;
        const long megaByte = 1024 * kiloByte;
        const long gigaByte = 1024 * megaByte;
        return sizeBytes switch
        {
            < kiloByte => $"{sizeBytes} B",
            < megaByte => $"{sizeBytes / (double)kiloByte:0.#} KB",
            < gigaByte => $"{sizeBytes / (double)megaByte:0.#} MB",
            _ => $"{sizeBytes / (double)gigaByte:0.#} GB",
        };
    }

    // Leaves out what the file does not have, such as camera details on a screenshot.
    private static (string Label, string Value)[] GetInfoRows(ImageDetails info)
    {
        var rows = new List<(string Label, string Value)>();
        void Add(string label, string? value)
        {
            if (!string.IsNullOrEmpty(value))
            {
                rows.Add((label, value));
            }
        }

        // Camera models usually repeat the maker's name already.
        string? camera = info.CameraMaker is { } maker
            && info.CameraModel?.StartsWith(maker, StringComparison.OrdinalIgnoreCase) != true
            ? $"{maker} {info.CameraModel}".TrimEnd()
            : info.CameraModel;

        Add("Folder", info.Folder);
        Add("Type", JoinParts(info.Type, info.BitDepth is { } bitDepth ? $"{bitDepth}-bit" : null));
        Add("Modified", info.Modified);
        Add("Created", info.Created);
        Add("Taken", info.Taken);
        Add("Camera", camera);
        Add("Lens", info.Lens);
        Add("Exposure", JoinParts(info.FNumber, info.ExposureTime, info.Iso));
        Add("Focal length", info.FocalLength);
        Add("Comment", info.Comment);
        return [.. rows];
    }

    private static string JoinParts(params string?[] parts) =>
        string.Join(" · ", parts.Where(part => !string.IsNullOrEmpty(part)));

    internal static (string FileName, string Details) GetText(ViewerStatus status)
    {
        if (status.Message is string message)
        {
            return (message, string.Empty);
        }

        string position = status.FolderIndex is int index && status.FolderCount > 0
            ? $"{index + 1:N0} / {status.FolderCount:N0}   "
            : string.Empty;
        string size = status.FileSizeBytes is { } sizeBytes
            ? $"   {FormatFileSize(sizeBytes)}"
            : string.Empty;
        string frames = status.FrameCount is int frameCount
            ? $"   {frameCount:N0} frames"
            : string.Empty;
        return (
            status.FileName,
            $"{position}{status.ImageWidth} × {status.ImageHeight}{size}{frames}   {status.ZoomPercentage}%");
    }

    private sealed class SummaryLine : UiElement
    {
        private const float ChevronWidth = 24.0f;
        private const float TrailingWidth = 6.0f + ChevronWidth;

        private string _fileName = string.Empty;
        private string _details = string.Empty;
        private float _fileNameWidth;
        private float _detailsWidth;
        private float _detailsX;

        internal ViewerStatus Status
        {
            get;
            set
            {
                field = value;
                (_fileName, _details) = GetText(value);
            }
        }

        internal string Chevron
        {
            get;
            set
            {
                field = value;
                InvalidateVisual();
            }
        } = UiTypography.ChevronUpIcon;

        protected override SizeF MeasureCore(SizeF availableSize)
        {
            float contentWidth = MathF.Max(0.0f, availableSize.Width - ContentPadding - TrailingWidth);
            _detailsWidth = MathF.Min(MeasureText(_details), contentWidth);

            float remainingWidth = MathF.Max(0.0f, contentWidth - _detailsWidth);
            float gap = _detailsWidth > 0.0f && remainingWidth > TextGap ? TextGap : 0.0f;
            _fileNameWidth = MathF.Min(MeasureText(_fileName), MathF.Max(0.0f, remainingWidth - gap));
            _detailsX = ContentPadding + _fileNameWidth + gap;
            return new SizeF(_detailsX + _detailsWidth + TrailingWidth, HeightDips - (2.0f * HighlightInset));
        }

        protected override bool HitTestCore(PointF position) => false;

        protected override void DrawCore(in UiDrawContext context)
        {
            float height = Bounds.Height;
            Color4 fileNameColor = Status.Message is null ? context.Palette.PrimaryText
                : Status.IsError ? context.Palette.ErrorText
                : context.Palette.SecondaryText;
            context.DrawText(_fileName, TextFont, new Rect(ContentPadding, 0.0f, _fileNameWidth, height), fileNameColor, DrawTextOptions.Clip);
            if (_detailsWidth > 0.0f)
            {
                context.DrawText(_details, TextFont, new Rect(_detailsX, 0.0f, _detailsWidth, height), context.Palette.SecondaryText, DrawTextOptions.Clip);
            }

            context.DrawText(Chevron, ChevronFont, new Rect(Bounds.Width - ChevronWidth, 0.0f, ChevronWidth, height), context.Palette.PrimaryText);
        }

        private float MeasureText(string text) => text.Length == 0
            ? 0.0f
            : TextLayouts.Get(text, TextFont, new SizeF(MaximumWidth, HeightDips)).Metrics.WidthIncludingTrailingWhitespace;
    }

    private sealed class InfoRows(Action<string, string> copyDetail) : UiElement
    {
        private (string Label, string Value)[] _info = [];
        private Pressable[] _rows = [];

        internal float LabelWidth { get; private set; }

        internal void SetRows((string Label, string Value)[] rows)
        {
            foreach (Pressable row in _rows)
            {
                RemoveChild(row);
            }

            _info = new (string Label, string Value)[rows.Length];
            _rows = new Pressable[rows.Length];
            for (int index = 0; index < rows.Length; index++)
            {
                (string label, string value) = rows[index];
                // A row shows the start of one line, while copying it gives the whole value.
                string line = value[..Math.Min(value.Length, MaximumShownLength)].ReplaceLineEndings(" ");
                _info[index] = (label, line);
                _rows[index] = new Pressable(new InfoRow(this, label, line), () => copyDetail(label, value))
                {
                    ToolTip = new("Click to copy"),
                };
                AddChild(_rows[index]);
            }

            InvalidateLayout();
        }

        protected override SizeF MeasureCore(SizeF availableSize)
        {
            LabelWidth = 0.0f;
            float valueWidth = 0.0f;
            foreach ((string label, string value) in _info)
            {
                LabelWidth = MathF.Max(LabelWidth, MeasureText(label));
                valueWidth = MathF.Max(valueWidth, MeasureText(value));
            }

            float width = MathF.Min(
                availableSize.Width,
                MathF.Max(
                    ExpandedMinimumWidth - (2.0f * HighlightInset),
                    (2.0f * ContentPadding) + LabelWidth + TextGap + valueWidth));
            foreach (Pressable row in _rows)
            {
                row.Measure(new SizeF(width, RowHeight));
            }

            return new SizeF(width, _rows.Length * RowHeight);
        }

        // Anchored to the bottom, so the opening panel uncovers the rows instead of sliding them up.
        protected override void ArrangeCore(SizeF finalSize)
        {
            for (int index = 0; index < _rows.Length; index++)
            {
                _rows[index].Arrange(new RectangleF(
                    0.0f,
                    finalSize.Height - ((_rows.Length - index) * RowHeight),
                    finalSize.Width,
                    RowHeight));
            }
        }

        protected override bool HitTestCore(PointF position) => false;

        private float MeasureText(string text) => text.Length == 0
            ? 0.0f
            : TextLayouts.Get(text, RowFont, new SizeF(MaximumWidth, RowHeight)).Metrics.WidthIncludingTrailingWhitespace;
    }

    private sealed class InfoRow(InfoRows rows, string label, string value) : UiElement
    {
        protected override SizeF MeasureCore(SizeF availableSize) => availableSize;

        protected override bool HitTestCore(PointF position) => false;

        protected override void DrawCore(in UiDrawContext context)
        {
            float valueX = ContentPadding + rows.LabelWidth + TextGap;
            context.DrawText(label, RowFont, new Rect(ContentPadding, 0.0f, rows.LabelWidth, Bounds.Height), context.Palette.SecondaryText, DrawTextOptions.Clip);
            context.DrawText(value, RowFont, new Rect(valueX, 0.0f, MathF.Max(0.0f, Bounds.Width - valueX - ContentPadding), Bounds.Height), context.Palette.PrimaryText, DrawTextOptions.Clip);
        }
    }
}

internal readonly record struct ViewerStatus(
    string FileName,
    int ImageWidth,
    int ImageHeight,
    long? FileSizeBytes,
    int ZoomPercentage,
    string? Message,
    bool IsError,
    int? FolderIndex,
    int FolderCount,
    int? FrameCount = null);
