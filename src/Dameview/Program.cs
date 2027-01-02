using System.Runtime.CompilerServices;
using Dameview.App;
using Dameview.Diagnostics;
using Dameview.Installation;
using Dameview.Settings;
using Dameview.Win32;

namespace Dameview;

internal static class Program
{
    private const string SoftwareArgument = "--software";

    [STAThread]
    private static int Main(string[] args)
    {
        StartupTrace.Begin();
        StartupTrace.Mark("runtime");
        InitializeLogger();
        StartupTrace.Mark("log");
        NativeMethods.EnablePerMonitorDpiAwareness();
        NativeMethods.InitializeComApartment(ComApartment.ApartmentThreaded);
        StartupTrace.Mark("com");

        try
        {
            if (AppInstallation.GetSilentAction(args) is { } silentAction)
            {
                return AppInstallation.RunSilent(silentAction);
            }

            if (AppInstallation.GetRequest(args) is { } installationRequest)
            {
                bool runPortable;
                using (var installer = new InstallerApp(installationRequest))
                {
                    runPortable = installer.Run();
                }

                if (!runPortable)
                {
                    return 0;
                }

                args = [];
            }

            bool forceSoftware = args.Contains(SoftwareArgument, StringComparer.OrdinalIgnoreCase);
            args = [.. args.Where(static arg => !arg.Equals(SoftwareArgument, StringComparison.OrdinalIgnoreCase))];

            StartupTrace.Mark("mode");
            AppSettings startupSettings = SettingsService.LoadForStartup();
            StartupTrace.Mark("settings");
            SingleInstanceHost? instance = null;
            // A running copy may already be on the graphics card, so software rendering needs its own.
            if (startupSettings.SingleInstance && !forceSoftware)
            {
                switch (SingleInstanceHost.AcquireOrForward(args))
                {
                    case SingleInstanceHost acquired:
                        instance = acquired;
                        break;

                    case ForwardedToRunningCopy:
                        return 0;

                    case RunningCopyUnreachable:
                        Log.Warning("App", "The running copy did not answer, so this one opens its own window.");
                        break;
                }
            }

            bool restart;
            using (instance)
            {
                StartupTrace.Mark("instance");
                using var app = new DameviewApp(startupSettings, args, forceSoftware, acceptsForwardedFiles: instance is not null);
                app.Run();
                restart = app.RestartRequested;
            }

            // Only once the instance is released, or the new version would forward to this one.
            if (restart)
            {
                AppInstallation.LaunchInstalled();
            }

            return 0;
        }
        catch (Exception exception)
        {
            Log.Error("App", "Unhandled application exception.", exception);
            throw;
        }
        finally
        {
            Log.Shutdown();
            NativeMethods.UninitializeComApartment();
        }
    }

    private static void InitializeLogger()
    {
        Log.Initialize();
        Log.Info("App", $"Dameview {AppInstallation.CurrentDisplayVersion}");
        Version osVersion = Environment.OSVersion.Version;
        string osName = osVersion.Build >= 22000 ? "Windows 11" : "Windows";
        Log.Info("App", $"{osName} {osVersion.Major}.{osVersion.Minor}.{osVersion.Build}");
        Log.Info("App", $"NativeAOT={!RuntimeFeature.IsDynamicCodeCompiled}");
    }
}

