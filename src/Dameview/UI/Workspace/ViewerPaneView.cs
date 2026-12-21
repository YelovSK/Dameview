using System.Drawing;
using Dameview.Commands;
using Dameview.Imaging;
using Dameview.Imaging.Animation;
using Dameview.Imaging.Loading;
using Dameview.Rendering;
using Dameview.UI.Foundation;
using Dameview.UI.Layout;
using Dameview.UI.Panels;
using Dameview.Viewing;
using Dameview.Win32.Input;
using Vortice.Direct2D1;

namespace Dameview.UI.Workspace;

// Presents the active tab of one viewer pane. Shared application chrome remains in ViewerUi.
internal sealed class ViewerPaneView : UiElement, IDisposable
{
    internal static readonly UiThickness TabStripMargin = new(UiDesign.Spacing, UiDesign.SmallSpacing);

    /// <summary>The height the tab strip takes from the top of a pane while it is shown.</summary>
    internal const float TabRowHeightDips = ViewerTabStrip.HeightDips + (2.0f * UiDesign.SmallSpacing);

    private readonly ImagePanel _imagePanel;
    private readonly TabRow _tabRow;
    private readonly EmptyStatePanel _emptyStatePanel;
    private readonly Overlay _contentOverlay;
    private readonly ToolbarPanel _toolbarPanel;
    private readonly StatusPanel _statusPanel;
    private readonly PlaybackPanel _playbackPanel;
    private readonly ImageDetailsReader _detailsReader;
    // The image whose info is read or being read; none while the panel is collapsed.
    private string? _infoPath;
    private CancellationTokenSource? _infoCancellation;
    private ViewerSessionState _state;
    private string _fileName;
    private bool _pointerNearToolbar;
    private bool _pointerNearStatus;

    internal ViewerPaneView(
        ID2D1DeviceContext deviceContext,
        ID2D1DeviceContext? offscreenContext,
        IBitmapUploader uploader,
        ViewerPane pane,
        ICommandRunner commands,
        ViewerContextMenus contextMenus,
        Action<int> selectTab,
        Action<ViewerPane, TabGrab, UiDragEvent> tabDragPointer,
        ViewerKeyBindings keyBindings,
        ImageDetailsReader detailsReader,
        Action<string, string> copyDetail)
    {
        void Run(Command command, ViewerTab target) => commands.Execute(command, CommandContext.For(target));

        Pane = pane;
        _detailsReader = detailsReader;
        ViewerTab tab = pane.ActiveTab;
        ViewerSession session = tab.Session;
        _state = session.State;
        _fileName = Path.GetFileName(_state.RequestedPath) ?? string.Empty;
        _imagePanel = new ImagePanel(
            deviceContext,
            offscreenContext,
            uploader,
            session.Viewport,
            session.Animator,
            point => contextMenus.ShowForImage(Pane.ActiveTab, _imagePanel!, point),
            direction => Run(direction > 0 ? AppCommands.NextImage : AppCommands.PreviousImage, Pane.ActiveTab));
        TabStrip = new ViewerTabStrip(
            GetTabs(),
            pane.ActiveIndex,
            selectTab,
            tab => Run(AppCommands.CloseTab, tab),
            () => Run(AppCommands.NewTab, pane.ActiveTab),
            (grab, input) => tabDragPointer(Pane, grab, input),
            contextMenus.ShowForTab)
        {
            Margin = TabStripMargin,
        };
        _emptyStatePanel = new EmptyStatePanel(deviceContext, commands, pane, keyBindings);
        _toolbarPanel = new ToolbarPanel(commands, pane)
        {
            HorizontalAlignment = UiAlignment.Center,
            VerticalAlignment = UiAlignment.Start,
            Margin = new UiThickness(UiDesign.WindowMargin),
        };
        _playbackPanel = new PlaybackPanel(commands, pane);
        _statusPanel = new StatusPanel(
            () => Run(AppCommands.ToggleImageInfo, Pane.ActiveTab),
            AppCommands.ToggleImageInfo.Label,
            copyDetail,
            _playbackPanel)
        {
            HorizontalAlignment = UiAlignment.Center,
            VerticalAlignment = UiAlignment.End,
            Margin = new UiThickness(UiDesign.WindowMargin),
        };
        _contentOverlay = new Overlay(_imagePanel, _emptyStatePanel, _toolbarPanel, _statusPanel);
        _tabRow = new TabRow(TabStrip);

        AddChild(new StackPanel(UiOrientation.Vertical, _tabRow, _contentOverlay)
        {
            Fill = _contentOverlay,
        });

        UpdateChromeVisibility();
        if (_state.DisplayedImage is { } displayed)
        {
            ApplyDisplayedImage(displayed);
        }
    }

    internal ViewerPane Pane { get; }
    internal bool HasImage => _state.DisplayedImage is not null;
    internal bool HasStatus => HasImage
        || _state.Status.Message is not null
        || _state.FolderError is not null;
    internal ViewerTabStrip TabStrip { get; }
    internal RectangleF ContentBounds => _contentOverlay.GetBoundsRelativeTo(this);
    internal UiElement FocusScope => HasImage ? _toolbarPanel : _emptyStatePanel;

    internal override bool ObservePointerMoves => true;

    internal bool ChromeVisible
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            UpdateChromeVisibility();
        }
    } = true;

    internal void ToggleInfo()
    {
        _statusPanel.IsExpanded = !_statusPanel.IsExpanded;
        UpdateChromeVisibility();
        RefreshInfo();
    }

    internal bool SharpPixels
    {
        get => _imagePanel.SharpPixels;
        set => _imagePanel.SharpPixels = value;
    }

    internal bool WheelNavigates
    {
        get => _imagePanel.WheelNavigates;
        set => _imagePanel.WheelNavigates = value;
    }

    /// <summary>Puts the tab row in the window's title bar, keeping clear of the window buttons at its end.</summary>
    internal void SetTitleBar(TitleBarInsets? insets)
    {
        if (_tabRow.SetTitleBar(insets))
        {
            UpdateChromeVisibility();
        }
    }

    internal void SetPaneButtons(bool split, bool synced, bool maximized) =>
        _toolbarPanel.SetPaneButtons(split, synced, maximized);

    internal void ApplyKeyBindings(ViewerKeyBindings keyBindings) =>
        _emptyStatePanel.ApplyKeyBindings(keyBindings);

    internal bool IsActivePane
    {
        set => TabStrip.IsActive = value;
    }

    private void UpdateChromeVisibility()
    {
        bool hasImage = HasImage;
        _imagePanel.IsVisible = hasImage;
        _emptyStatePanel.IsVisible = !hasImage && _state.Status is not LoadStatus.Loading;
        // A single tab that holds nothing is not worth a strip to switch between.
        TabStrip.IsVisible = ChromeVisible && (Pane.Count > 1 || hasImage);
        // The title bar stays to drag the window by even with no tabs to show.
        _tabRow.IsVisible = TabStrip.IsVisible || _tabRow.InTitleBar;
        _toolbarPanel.IsPresent = ChromeVisible && hasImage && _pointerNearToolbar;
        _statusPanel.IsPresent = ChromeVisible && HasStatus && (_pointerNearStatus || _statusPanel.HasMessage || _statusPanel.IsExpanded);
    }

    internal RectangleF GetImageBoundsRelativeTo(UiElement ancestor) => _imagePanel.GetBoundsRelativeTo(ancestor);

    internal void BindTab(ViewerTab tab)
    {
        Root?.CancelPointerWithin(_contentOverlay);
        ViewerSession session = tab.Session;
        _imagePanel.Bind(session.Viewport, session.Animator);
    }

    internal void ApplyState(ViewerSessionState state)
    {
        bool displayedImageChanged = !ReferenceEquals(_state.DisplayedImage, state.DisplayedImage);
        _state = state;
        _fileName = Path.GetFileName(state.RequestedPath) ?? string.Empty;
        if (displayedImageChanged && state.DisplayedImage is null)
        {
            _imagePanel.ClearImage();
        }
        else if (displayedImageChanged && state.DisplayedImage is { } displayed)
        {
            Root?.CancelPointerWithin(_contentOverlay);
            ApplyDisplayedImage(displayed);
        }

        UpdateStatus();
        UpdateChromeVisibility();
        RefreshInfo();
    }

    // Reading the info touches the file, so it only happens while the panel shows it.
    private void RefreshInfo()
    {
        string? path = _statusPanel.IsExpanded ? _state.DisplayedImage?.Path : null;
        if (path == _infoPath)
        {
            return;
        }

        _infoCancellation?.Cancel();
        _infoCancellation = null;
        _infoPath = path;
        if (path is not null)
        {
            _infoCancellation = new CancellationTokenSource();
            _ = LoadInfoAsync(path, _infoCancellation);
        }
    }

    // Owns the cancellation source, so a newer read only cancels it and never disposes it while this one uses it.
    private async Task LoadInfoAsync(string path, CancellationTokenSource cancellation)
    {
        CancellationToken token = cancellation.Token;
        try
        {
            ImageDetails info = await _detailsReader.ReadAsync(path, token);
            if (!token.IsCancellationRequested)
            {
                _statusPanel.SetInfo(info);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        finally
        {
            if (ReferenceEquals(_infoCancellation, cancellation))
            {
                _infoCancellation = null;
            }

            cancellation.Dispose();
        }
    }

    internal void ApplyTabs()
    {
        TabStrip.SetTabs(GetTabs(), Pane.ActiveIndex);
        UpdateChromeVisibility();
        InvalidateLayout();
    }

    private ViewerTabInfo[] GetTabs() => [.. Pane.Tabs.Select(ViewerTabInfo.For)];

    /// <summary>Catches up with model changes nothing reported, once per frame before drawing.</summary>
    internal void RefreshFromModel()
    {
        UpdateStatus();
        _toolbarPanel.SetViewportMode(Pane.ActiveSession.Viewport.Mode);
        UpdateChromeVisibility();
    }

    /// <inheritdoc cref="ImagePanel.PrepareFrame"/>
    internal void PrepareImage() => _imagePanel.PrepareFrame();

    private void UpdateStatus()
    {
        if (!HasStatus)
        {
            return;
        }

        string? presentationError = _imagePanel.PresentationError;
        string? message = presentationError ?? _state.Status.Message;
        if (message is null && _state.FolderError is { } folderError)
        {
            message = $"Image opened, but its folder could not be read: {folderError}";
        }

        SizeF imageSize = HasImage ? _imagePanel.ImageSize : SizeF.Empty;
        AnimatedImagePlayer? animation = Pane.ActiveSession.Animation;
        _statusPanel.SetStatus(new ViewerStatus(
            _fileName,
            (int)imageSize.Width,
            (int)imageSize.Height,
            _state.Folder.CurrentEntry?.Length,
            (int)MathF.Round(_imagePanel.ZoomPercentage, MidpointRounding.AwayFromZero),
            message,
            presentationError is not null || _state.Status is LoadStatus.Failed || _state.FolderError is not null,
            _state.Folder.CurrentPosition,
            _state.Folder.Entries.Length,
            animation?.FrameCount));
        _playbackPanel.Show(animation);
    }

    protected override SizeF MeasureCore(SizeF availableSize)
    {
        // Hidden elements aren't measured, but how close the pointer must come to show the toolbar depends on its height.
        _toolbarPanel.Measure(availableSize);
        return base.MeasureCore(availableSize);
    }

    protected override bool HitTestCore(PointF position) => false;

    protected override void ObservePointerMove(in WindowPointerEvent input)
    {
        bool insidePane = input.Position.X >= 0.0f
            && input.Position.X < Bounds.Width
            && input.Position.Y >= 0.0f
            && input.Position.Y < Bounds.Height;
        _pointerNearStatus = insidePane && input.Position.Y >= Bounds.Height - _statusPanel.PointerReachDips;
        _pointerNearToolbar = insidePane
            && input.Position.Y >= ContentBounds.Y
            && input.Position.Y <= ContentBounds.Y + _toolbarPanel.PointerReachDips;
        UpdateChromeVisibility();
    }

    protected override void ObservePointerLeave()
    {
        _pointerNearStatus = false;
        _pointerNearToolbar = false;
        UpdateChromeVisibility();
    }

    internal void RecreateDeviceResources(ID2D1DeviceContext deviceContext, ID2D1DeviceContext? offscreenContext)
    {
        _imagePanel.RecreateDeviceResources(deviceContext, offscreenContext);
        _emptyStatePanel.RecreateDeviceResources(deviceContext);
    }

    public void Dispose()
    {
        _infoCancellation?.Cancel();
        _emptyStatePanel.Dispose();
        _imagePanel.Dispose();
    }

    private void ApplyDisplayedImage(ImageLoaded displayed)
    {
        _imagePanel.SetImage(displayed.Representation, displayed.IsPreview);
    }

    // Keeps its height with the tabs hidden, so it can stay in the title bar to drag the window by.
    private sealed class TabRow : UiElement
    {
        // Room past the tabs that is always left to drag the window by, however many tabs there are.
        private const float TitleBarDragGapDips = 48.0f;

        private readonly ViewerTabStrip _tabs;

        internal TabRow(ViewerTabStrip tabs)
        {
            _tabs = tabs;
            AddChild(tabs);
        }

        internal bool InTitleBar { get; private set; }

        /// <returns>Whether anything changed.</returns>
        internal bool SetTitleBar(TitleBarInsets? insets)
        {
            bool inTitleBar = insets is not null;
            UiThickness margin = insets is { } covered
                ? TabStripMargin with
                {
                    Left = TabStripMargin.Left + covered.Start,
                    Right = TabStripMargin.Right + TitleBarDragGapDips + covered.End,
                }
                : TabStripMargin;
            if (InTitleBar == inTitleBar && _tabs.Margin == margin)
            {
                return false;
            }

            InTitleBar = inTitleBar;
            _tabs.Margin = margin;
            return true;
        }

        internal override bool IsWindowDragArea(PointF position) => true;

        protected override SizeF MeasureCore(SizeF availableSize) =>
            new(base.MeasureCore(availableSize).Width, TabRowHeightDips);
    }
}
