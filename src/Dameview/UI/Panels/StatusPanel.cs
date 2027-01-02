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
    private readonly Pressable _summary;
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
        _summary = new Pressable(_summaryLine, toggleExpanded)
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

        stack.Add(_summary);
        AddChild(new Surface(stack)
        {
            CornerRadius = 10.0f,
            Fill = UiSurfaceFill.Overlay,
        });
    }

    internal void SetInfo(ImageDetails info) => _rows.SetItems(GetInfoItems(info));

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

    internal void SetStatus(ViewerStatus status) => _summaryLine.Status = status;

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

    // The info rows wrap to the width the summary needs, so a long value cannot widen the panel.
    protected override SizeF MeasureCore(SizeF availableSize)
    {
        float stackWidth = MathF.Max(0.0f, availableSize.Width - (2.0f * HighlightInset));
        float summaryWidth = _summary.Measure(new SizeF(stackWidth, float.PositiveInfinity)).Width;
        _rows.LayoutWidth = MathF.Max(summaryWidth, ExpandedMinimumWidth - (2.0f * HighlightInset));
        return base.MeasureCore(availableSize);
    }

    // Leaves out what the file does not have, such as camera details on a screenshot.
    private static InfoItem[] GetInfoItems(ImageDetails info)
    {
        var items = new List<InfoItem>();
        void Add(string label, string? value, UiTextTrimming trimming = UiTextTrimming.End)
        {
            if (!string.IsNullOrEmpty(value))
            {
                items.Add(new InfoItem(label, value, trimming));
            }
        }

        // Camera models usually repeat the maker's name already.
        string? camera = info.CameraMaker is { } maker
            && info.CameraModel?.StartsWith(maker, StringComparison.OrdinalIgnoreCase) != true
            ? $"{maker} {info.CameraModel}".TrimEnd()
            : info.CameraModel;

        // A path's end names the folder, so it is cut from the middle.
        Add("Folder", info.Folder, UiTextTrimming.Middle);
        Add("Type", JoinParts(info.Type, info.BitDepth is { } bitDepth ? $"{bitDepth}-bit" : null));
        Add("Color", info.ColorProfile);
        Add("Modified", info.Modified);
        Add("Created", info.Created);
        Add("Taken", info.Taken);
        Add("Camera", camera);
        Add("Lens", info.Lens);
        Add("Exposure", JoinParts(info.FNumber, info.ExposureTime, info.Iso));
        Add("Focal length", info.FocalLength);
        Add("Comment", info.Comment);
        return [.. items];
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
                if (field == value)
                {
                    return;
                }

                field = value;
                (_fileName, _details) = GetText(value);
                InvalidateLayout();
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

    /// <summary>Lays the details out in two columns, where two short values share a line and a long one takes it whole.</summary>
    private sealed class InfoRows(Action<string, string> copyDetail) : UiElement
    {
        private InfoRow[] _rows = [];
        private Pressable[] _cells = [];
        // Column 0 or 1, or -1 for a value that spans both.
        private (int Line, int Column)[] _placements = [];
        private int _lineCount;

        internal float LayoutWidth
        {
            get;
            set
            {
                if (field == value)
                {
                    return;
                }

                field = value;
                InvalidateLayout();
            }
        }

        internal float LabelWidth { get; private set; }

        internal void SetItems(InfoItem[] items)
        {
            foreach (Pressable cell in _cells)
            {
                RemoveChild(cell);
            }

            _rows = Array.ConvertAll(items, item => new InfoRow(this, item));
            _cells = Array.ConvertAll(_rows, row => new Pressable(row, () => copyDetail(row.Item.Label, row.Item.Value))
            {
                ToolTip = new("Click to copy"),
            });
            _placements = new (int, int)[items.Length];
            foreach (Pressable cell in _cells)
            {
                AddChild(cell);
            }

            InvalidateLayout();
        }

        protected override SizeF MeasureCore(SizeF availableSize)
        {
            float width = MathF.Min(availableSize.Width, LayoutWidth);
            LabelWidth = 0.0f;
            foreach (InfoRow row in _rows)
            {
                LabelWidth = MathF.Max(LabelWidth, MeasureText(row.Item.Label));
            }

            float halfValueWidth = (width / 2.0f) - (2.0f * ContentPadding) - LabelWidth - TextGap;
            bool FitsHalf(int index) => MeasureText(_rows[index].ShownValue) <= halfValueWidth;

            int line = 0;
            for (int index = 0; index < _rows.Length; index++, line++)
            {
                if (index + 1 < _rows.Length && FitsHalf(index) && FitsHalf(index + 1))
                {
                    _placements[index] = (line, 0);
                    _placements[++index] = (line, 1);
                }
                else
                {
                    _placements[index] = (line, -1);
                }
            }

            _lineCount = line;
            for (int index = 0; index < _cells.Length; index++)
            {
                float cellWidth = _placements[index].Column < 0 ? width : width / 2.0f;
                _cells[index].Measure(new SizeF(cellWidth, RowHeight));
            }

            return new SizeF(width, _lineCount * RowHeight);
        }

        // Anchored to the bottom, so the opening panel uncovers the rows instead of sliding them up.
        protected override void ArrangeCore(SizeF finalSize)
        {
            float half = finalSize.Width / 2.0f;
            for (int index = 0; index < _cells.Length; index++)
            {
                (int line, int column) = _placements[index];
                float x = column == 1 ? half : 0.0f;
                float width = column < 0 ? finalSize.Width : column == 0 ? half : finalSize.Width - half;
                _cells[index].Arrange(new RectangleF(
                    x,
                    finalSize.Height - ((_lineCount - line) * RowHeight),
                    width,
                    RowHeight));
            }
        }

        protected override bool HitTestCore(PointF position) => false;

        private float MeasureText(string text) => text.Length == 0
            ? 0.0f
            : TextLayouts.Get(text, RowFont, new SizeF(MaximumWidth, RowHeight)).Metrics.WidthIncludingTrailingWhitespace;
    }

    private sealed class InfoRow(InfoRows rows, InfoItem item) : UiElement
    {
        private readonly UiFont _valueFont = RowFont with { Trimming = item.Trimming };

        internal InfoItem Item => item;

        // A row shows the start of one line, while copying it gives the whole value.
        internal string ShownValue { get; } = item.Value[..Math.Min(item.Value.Length, MaximumShownLength)].ReplaceLineEndings(" ");

        protected override SizeF MeasureCore(SizeF availableSize) => availableSize;

        protected override bool HitTestCore(PointF position) => false;

        protected override void DrawCore(in UiDrawContext context)
        {
            float valueX = ContentPadding + rows.LabelWidth + TextGap;
            context.DrawText(item.Label, RowFont, new Rect(ContentPadding, 0.0f, rows.LabelWidth, Bounds.Height), context.Palette.SecondaryText, DrawTextOptions.Clip);
            context.DrawText(ShownValue, _valueFont, new Rect(valueX, 0.0f, MathF.Max(0.0f, Bounds.Width - valueX - ContentPadding), Bounds.Height), context.Palette.PrimaryText, DrawTextOptions.Clip);
        }
    }

    private readonly record struct InfoItem(string Label, string Value, UiTextTrimming Trimming);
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
