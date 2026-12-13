using System.Drawing;
using Dameview.Installation;
using Dameview.Rendering;
using Dameview.Settings;
using Dameview.UI.Components;
using Dameview.UI.Foundation;
using Dameview.UI.Layout;
using Dameview.Win32.Input;
using Vortice.Direct2D1;
using Vortice.DirectWrite;

namespace Dameview.UI;

internal enum InstallerStep
{
    Install,
    Uninstall,
    ConfirmUninstall,
    UninstallComplete,
}

internal sealed class InstallerUi : UiElement, IFrameContent, IDisposable
{
    private readonly UiHost _host;
    private readonly AppInstallationRequest _request;
    private readonly TextBlock _title;
    private readonly TextBlock _description;
    private readonly TextBlock _location;
    private readonly TextBlock _status;
    private readonly Button _primaryButton;
    private readonly Button _secondaryButton;
    private readonly Button _uninstallButton;

    internal InstallerUi(
        ID2D1DeviceContext deviceContext,
        IDWriteFactory directWriteFactory,
        AppInstallationRequest request,
        InstallerStep initialStep,
        float dpi,
        Action primaryAction,
        Action secondaryAction,
        Action uninstall)
    {
        _host = new UiHost(this, deviceContext, directWriteFactory, dpi, Themes.Dark.Palette);
        _request = request;
        _title = new TextBlock(string.Empty, UiTextStyle.Heading, UiTextTone.Primary, UiTextWrapping.NoWrap);
        _description = new TextBlock(string.Empty, UiTextStyle.Body, UiTextTone.Secondary, UiTextWrapping.Wrap);
        _location = new TextBlock(string.Empty, UiTextStyle.Body, UiTextTone.Secondary, UiTextWrapping.NoWrap);
        _status = new TextBlock(string.Empty, UiTextStyle.Body, UiTextTone.Error, UiTextWrapping.Wrap)
        {
            IsVisible = false,
        };
        _primaryButton = new Button(string.Empty, primaryAction)
        {
            IsSelected = true,
        };
        _secondaryButton = new Button(string.Empty, secondaryAction);
        _uninstallButton = new Button("Uninstall", uninstall, tone: UiButtonTone.Danger)
        {
            MaxWidth = 140.0f,
        };

        // Takes the slack even while the status is hidden, which keeps the buttons at the bottom.
        var statusArea = new Overlay(_status);
        var buttons = new StackPanel(UiOrientation.Horizontal, _primaryButton, _secondaryButton)
        {
            Spacing = UiDesign.Spacing,
            Distribution = StackPanelDistribution.Equal,
        };
        var content = new StackPanel(
            UiOrientation.Vertical,
            _title, _description, _location, statusArea, buttons, _uninstallButton)
        {
            Spacing = UiDesign.Spacing,
            Fill = statusArea,
            Margin = new UiThickness(24.0f),
        };

        AddChild(new Surface(content)
        {
            MaxWidth = 500.0f,
            MaxHeight = 320.0f,
            Margin = new UiThickness(UiDesign.WindowMargin),
        });
        ApplyStep(initialStep);
    }

    /// <inheritdoc cref="UiHost.FrameRequested"/>
    internal event Action<TimeSpan>? FrameRequested
    {
        add => _host.FrameRequested += value;
        remove => _host.FrameRequested -= value;
    }

    internal event Action<WindowCursor>? CursorChanged
    {
        add => _host.Root.CursorChanged += value;
        remove => _host.Root.CursorChanged -= value;
    }

    internal void ShowError(string message)
    {
        _status.Text = message;
        _status.Tone = UiTextTone.Error;
        _status.IsVisible = true;
    }

    internal void ApplyStep(InstallerStep step)
    {
        switch (step)
        {
            case InstallerStep.Install:
                (_title.Text, _description.Text, _primaryButton.Label) = GetInstallCopy(_request);
                _location.Text = $"Install to {AppInstallation.InstallDirectory}";
                _location.IsVisible = true;
                _secondaryButton.Label = "Run Portable";
                _secondaryButton.IsVisible = true;
                _uninstallButton.IsVisible = _request.Action is AppInstallationAction.Update or AppInstallationAction.Reinstall;
                break;

            case InstallerStep.Uninstall or InstallerStep.ConfirmUninstall:
                _title.Text = "Uninstall Dameview";
                _description.Text = "Remove Dameview from this account. Your settings will be kept.";
                _location.Text = $"Installed in {AppInstallation.InstallDirectory}";
                _location.IsVisible = true;
                _primaryButton.Label = "Uninstall";
                _secondaryButton.Label = step == InstallerStep.ConfirmUninstall ? "Back" : "Cancel";
                _secondaryButton.IsVisible = true;
                _uninstallButton.IsVisible = false;
                break;

            case InstallerStep.UninstallComplete:
                _title.Text = "Uninstall Dameview";
                _description.Text = "Dameview was uninstalled. Your settings were kept.";
                _location.IsVisible = false;
                _primaryButton.Label = "Close";
                _secondaryButton.IsVisible = false;
                _uninstallButton.IsVisible = false;
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(step), step, null);
        }

        _status.IsVisible = false;
        _host.Root.SetFocus(_primaryButton);
        _host.Root.InvalidateLayout();
    }

    internal bool HandleKey(WindowKeyEvent input) =>
        !_host.Root.HandleClaimedKey(input)
        && _host.Root.HandleKey(input, this, wrapFocus: true, directionalNavigation: true);

    internal void SetDpi(float dpi) => _host.Root.SetDpi(dpi);

    /// <inheritdoc cref="UiHost.BeginFrame"/>
    internal void BeginFrame() => _host.BeginFrame();

    internal void EndFrame() => _host.EndFrame();

    // The installer is small and still repaints from outside the tree, so it redraws whole frames.
    public UiDirtyRegion PrepareFrame(Size pixelSize)
    {
        UiDirtyRegion region = _host.PrepareFrame(pixelSize);
        region.AddFull();
        return region;
    }

    public void DrawFrame(UiDirtyRegion region) => _host.Draw(region);

    internal bool HandlePointer(in WindowPointerEvent input) => _host.Root.HandlePointer(input);

    protected override bool HitTestCore(PointF position) => false;

    public void Dispose() => _host.Dispose();

    private static (string Title, string Description, string PrimaryLabel) GetInstallCopy(
        AppInstallationRequest request) => request.Action switch
    {
        AppInstallationAction.Install => (
            $"Install Dameview {request.CurrentVersion}",
            "Install Dameview for this account.",
            "Install"),
        AppInstallationAction.Update => (
            $"Update Dameview to {request.CurrentVersion}",
            $"Replace the installed version {request.InstalledVersion} with this version.",
            "Update"),
        AppInstallationAction.Reinstall => (
            $"Reinstall Dameview {request.CurrentVersion}",
            "This version of Dameview is already installed.",
            "Reinstall"),
        _ => throw new InvalidOperationException("Unknown installation action."),
    };
}
