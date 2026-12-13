using Dameview.Installation;
using Dameview.Rendering;
using Dameview.Settings;
using Dameview.UI;
using Dameview.Win32;
using Dameview.Win32.Input;
using Vortice.Direct3D;

namespace Dameview;

internal sealed class InstallerApp : IDisposable
{
    private readonly AppWindow _window;
    private readonly D2DRenderer _renderer;
    private readonly InstallerUi _ui;
    private InstallerStep _step;
    private bool _runPortable;

    internal InstallerApp(AppInstallationRequest request)
    {
        _step = request.Action == AppInstallationAction.Uninstall
            ? InstallerStep.Uninstall
            : InstallerStep.Install;
        string title = request.Action == AppInstallationAction.Uninstall
            ? "Uninstall Dameview"
            : "Install Dameview";
        _window = new AppWindow(title, 580, 435);
        _window.CenterOnPrimaryMonitor();
        _window.SetTitleBarTheme(dark: true, Themes.Dark.Palette.WindowCaptionColor, Themes.Dark.Palette.WindowTextColor);
        _renderer = new D2DRenderer(
            _window.Handle,
            _window.ClientWidth,
            _window.ClientHeight,
            _window.Dpi,
            D2DRenderer.CreateDevice(DriverType.Hardware));
        _ui = new InstallerUi(
            _renderer.DeviceContext,
            _renderer.DirectWriteFactory,
            request,
            _step,
            _window.Dpi,
            HandlePrimaryAction,
            HandleSecondaryAction,
            () => SetStep(InstallerStep.ConfirmUninstall));
        _ui.FrameRequested += _window.RequestRepaintAfter;
        _ui.CursorChanged += _window.ApplyCursor;
        _window.RenderFrame += HandleRenderFrame;
        _window.Resized += HandleResize;
        _window.DpiChanged += HandleDpiChanged;
        _window.KeyPressed += HandleKeyPress;
        _window.PointerInput += HandlePointerInput;
    }

    internal bool Run()
    {
        _window.Run(() => _renderer.FrameLatencyWaitHandle);

        if (_step == InstallerStep.UninstallComplete)
        {
            AppInstallation.DeleteInstalledFilesAfterExit();
        }

        return _runPortable;
    }

    public void Dispose()
    {
        _ui.FrameRequested -= _window.RequestRepaintAfter;
        _ui.CursorChanged -= _window.ApplyCursor;
        _window.RenderFrame -= HandleRenderFrame;
        _window.Resized -= HandleResize;
        _window.DpiChanged -= HandleDpiChanged;
        _window.KeyPressed -= HandleKeyPress;
        _window.PointerInput -= HandlePointerInput;
        _ui.Dispose();
        _renderer.Dispose();
        _window.Dispose();
    }

    private void SetStep(InstallerStep step)
    {
        _step = step;
        _ui.ApplyStep(step);
    }

    private void HandlePrimaryAction()
    {
        if (_step == InstallerStep.UninstallComplete)
        {
            Close();
            return;
        }

        try
        {
            if (_step is InstallerStep.Uninstall or InstallerStep.ConfirmUninstall)
            {
                if (AppInstallation.Uninstall() == UninstallResult.InUse)
                {
                    _ui.ShowError(AppInstallation.InUseMessage);
                    return;
                }

                SetStep(InstallerStep.UninstallComplete);
                return;
            }

            AppInstallation.Install(AppInstallation.CurrentExecutablePath);
            AppInstallation.LaunchInstalled();
            Close();
        }
        catch (Exception exception)
        {
            _ui.ShowError(exception.Message);
        }
    }

    private void HandleSecondaryAction()
    {
        switch (_step)
        {
            case InstallerStep.ConfirmUninstall:
                SetStep(InstallerStep.Install);
                break;

            case InstallerStep.Uninstall:
                Close();
                break;

            case InstallerStep.Install:
                _runPortable = true;
                Close();
                break;
        }
    }

    private void Close() => _window.Close();

    private bool HandleKeyPress(WindowKeyEvent input)
    {
        if (input.Key == WindowKey.Escape)
        {
            if (_step == InstallerStep.ConfirmUninstall)
            {
                SetStep(InstallerStep.Install);
            }
            else
            {
                Close();
            }

            return true;
        }

        return _ui.HandleKey(input);
    }

    private void HandleDpiChanged(float dpi)
    {
        _renderer.SetDpi(dpi);
        _ui.SetDpi(dpi);
    }

    private void HandleResize(int width, int height)
    {
        _renderer.Resize(width, height);
        _window.RequestRepaint();
    }

    private void HandlePointerInput(WindowPointerEvent input)
    {
        _ui.HandlePointer(input);
    }

    private void HandleRenderFrame()
    {
        _ui.BeginFrame();
        _renderer.Render(_ui);
        _ui.EndFrame();
    }
}
