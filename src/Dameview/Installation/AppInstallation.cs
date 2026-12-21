using System.ComponentModel;
using System.Diagnostics;
using Dameview.Diagnostics;
using Dameview.Imaging.Loading;
using Dameview.Win32;

namespace Dameview.Installation;

internal enum AppInstallationAction
{
    Install,
    Update,
    Reinstall,
    Uninstall,
}

internal enum AppInstallKind
{
    Portable,
    Installed,

    /// <summary>Installed from an MSIX package, which Windows installs, updates, and removes.</summary>
    Package,
}

internal readonly record struct AppInstallationRequest(
    AppInstallationAction Action,
    string CurrentVersion,
    string? InstalledVersion);

internal enum UninstallResult
{
    Uninstalled,

    /// <summary>The installed copy is running, so nothing was removed.</summary>
    InUse,
}

internal static class AppInstallation
{
    private const string InstallArgument = "--install";
    private const string SilentArgument = "--silent";
    private const string UninstallArgument = "--uninstall";

    /// <summary>
    /// Installed versions run newer ones with these to update, and so does winget, so they must keep
    /// working and exit with 0 on success.
    /// </summary>
    internal const string SilentInstallArguments = $"{InstallArgument} {SilentArgument}";

    private const string OldExecutablePattern = "Dameview.old.*.exe";

    // Lets a script tell "close Dameview first" apart from other failures.
    private const int AppInUseExitCode = 2;

    internal const string InUseMessage = "Close Dameview before uninstalling.";

    private static readonly InstalledProgramRegistration InstalledProgram = new("Dameview");
    private static readonly FileAssociationRegistration FileAssociations = new("Dameview", "Dameview.Image");

    internal static string InstallDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Programs", "Dameview");

    internal static string InstalledExecutablePath => Path.Combine(InstallDirectory, "Dameview.exe");

    internal static string CurrentExecutablePath => Environment.ProcessPath
        ?? throw new InvalidOperationException("Could not determine the executable path.");

    /// <summary>The running executable's version, read once.</summary>
    internal static string CurrentDisplayVersion { get; } = GetDisplayVersion(Environment.ProcessPath);

    internal static AppInstallKind CurrentKind { get; } = GetCurrentKind();

    private static string StagedExecutablePath => Path.Combine(InstallDirectory, "Dameview.new.exe");

    internal static AppInstallationAction? GetSilentAction(string[] args)
    {
        if (args.Length != 2 || !args.Contains(SilentArgument, StringComparer.OrdinalIgnoreCase))
        {
            return null;
        }

        if (args.Contains(InstallArgument, StringComparer.OrdinalIgnoreCase))
        {
            return AppInstallationAction.Install;
        }

        return args.Contains(UninstallArgument, StringComparer.OrdinalIgnoreCase)
            ? AppInstallationAction.Uninstall
            : null;
    }

    internal static int RunSilent(AppInstallationAction action)
    {
        try
        {
            if (action == AppInstallationAction.Uninstall)
            {
                if (Uninstall() == UninstallResult.InUse)
                {
                    Log.Warning("Installation", InUseMessage);
                    return AppInUseExitCode;
                }

                DeleteInstalledFilesAfterExit();
            }
            else
            {
                Install(CurrentExecutablePath);
            }

            Log.Info("Installation", $"Silent {action} completed.");
            return 0;
        }
        catch (Exception exception)
        {
            Log.Error("Installation", $"Silent {action} failed.", exception);
            return 1;
        }
    }

    internal static AppInstallationRequest? GetRequest(string[] args)
    {
        if (args.Length == 1 && args[0].Equals(UninstallArgument, StringComparison.OrdinalIgnoreCase))
        {
            return new AppInstallationRequest(
                AppInstallationAction.Uninstall,
                GetDisplayVersion(Environment.ProcessPath),
                File.Exists(InstalledExecutablePath) ? GetDisplayVersion(InstalledExecutablePath) : null);
        }

        bool explicitlyRequested = args.Length == 1
            && args[0].Equals(InstallArgument, StringComparison.OrdinalIgnoreCase);
#if DEBUG
        if (!explicitlyRequested)
        {
            return null;
        }
#endif
        if (!explicitlyRequested && (CurrentKind != AppInstallKind.Portable || args.Length != 0))
        {
            return null;
        }

        string? sourcePath = Environment.ProcessPath;
        Version? currentVersion = ReadVersion(sourcePath);
        if (!File.Exists(InstalledExecutablePath))
        {
            return new AppInstallationRequest(
                AppInstallationAction.Install,
                GetDisplayVersion(sourcePath),
                null);
        }

        Version? installedVersion = ReadVersion(InstalledExecutablePath);
        AppInstallationAction action = currentVersion > installedVersion
            ? AppInstallationAction.Update
            : AppInstallationAction.Reinstall;
        return new AppInstallationRequest(
            action,
            GetDisplayVersion(sourcePath),
            GetDisplayVersion(InstalledExecutablePath));
    }

    internal static void Install(string sourcePath)
    {
        IEnumerable<string> supportedExtensions = ImageFormats.CreateDefault().GetExtensions();
        Directory.CreateDirectory(InstallDirectory);
        Log.Info("Installation", "Staging executable.");
        File.Copy(sourcePath, StagedExecutablePath, overwrite: true);
        Log.Info("Installation", "Replacing installed executable.");
        ReplaceExecutable(StagedExecutablePath, InstalledExecutablePath);
        Log.Info("Installation", "Installed executable replaced, updating registration.");
        ShellIntegration.CreateShortcut(
            GetStartMenuShortcutPath(), InstalledExecutablePath, InstallDirectory,
            "Dameview image viewer", InstalledExecutablePath);
        InstalledProgram.Register(
            "Dameview", "YelovSK", GetDisplayVersion(InstalledExecutablePath), InstallDirectory,
            InstalledExecutablePath, UninstallArgument, $"{UninstallArgument} {SilentArgument}");
        FileAssociations.Register(
            applicationName: "Dameview",
            applicationDescription: "View images with Dameview",
            fileTypeDescription: "Image",
            executablePath: InstalledExecutablePath,
            supportedExtensions: supportedExtensions);
    }

    internal static void ReplaceExecutable(string stagedPath, string installedPath)
    {
        if (!File.Exists(installedPath))
        {
            File.Move(stagedPath, installedPath);
            return;
        }

        string oldPath = Path.Combine(
            Path.GetDirectoryName(installedPath)!,
            $"Dameview.old.{Guid.NewGuid():N}.exe");

        File.Move(installedPath, oldPath);
        Log.Info("Installation", "Previous executable renamed aside.");

        try
        {
            File.Move(stagedPath, installedPath);
        }
        catch (Exception placementException)
        {
            try
            {
                File.Move(oldPath, installedPath);
            }
            catch (Exception rollbackException)
            {
                Log.Error("Installation", "Could not restore the previous executable.", rollbackException);
                throw new AggregateException("Could not install or restore the executable.", placementException, rollbackException);
            }

            Log.Warning("Installation", "New executable could not be placed, previous executable restored.");
            throw;
        }
    }

    /// <summary>
    /// Deletes versions that updates replaced. One that is still running can't be deleted yet, so
    /// the installed app calls this now and then instead of the installer.
    /// </summary>
    internal static void CleanUpOldExecutables()
    {
        foreach (string path in GetOldExecutablePaths())
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Log.Warning("Installation", $"Old executable could not be removed yet ({exception.GetType().Name}, 0x{exception.HResult:X8}).");
            }
        }
    }

    private static string[] GetOldExecutablePaths()
    {
        if (!Directory.Exists(InstallDirectory))
        {
            return [];
        }

        try
        {
            return Directory.GetFiles(InstallDirectory, OldExecutablePattern);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.Warning("Installation", $"Could not inspect old executables ({exception.GetType().Name}, 0x{exception.HResult:X8}).");
            return [];
        }
    }

    internal static void LaunchInstalled()
    {
        Process.Start(new ProcessStartInfo(InstalledExecutablePath)
        {
            UseShellExecute = true,
            WorkingDirectory = InstallDirectory,
        });
    }

    internal static UninstallResult Uninstall()
    {
        if (IsInstalledCopyRunning())
        {
            return UninstallResult.InUse;
        }

        string shortcutPath = GetStartMenuShortcutPath();
        if (File.Exists(shortcutPath))
        {
            File.Delete(shortcutPath);
        }

        FileAssociations.Unregister();
        InstalledProgram.Unregister();
        return UninstallResult.Uninstalled;
    }

    internal static void DeleteInstalledFilesAfterExit()
    {
        if (!Directory.Exists(InstallDirectory))
        {
            return;
        }

        string[] oldPaths = GetOldExecutablePaths();
        DeleteAfterExit([InstalledExecutablePath, StagedExecutablePath, .. oldPaths], InstallDirectory);
    }

    private static void DeleteAfterExit(IReadOnlyList<string> paths, string directory)
    {
        string command = "choice /C Y /N /D Y /T 1 > nul";

        foreach (string path in paths)
        {
            command += $" & del /F /Q \"{path}\"";
        }

        command += $" & rmdir \"{directory}\"";

        var startInfo = new ProcessStartInfo
        {
            FileName = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe",
            // cmd strips only the outer quotes, so the inner path quotes stay as they are.
            Arguments = $"/D /C \"{command}\"",
            CreateNoWindow = true,
            UseShellExecute = false,
            WindowStyle = ProcessWindowStyle.Hidden,
        };

        Process.Start(startInfo);
    }

    private static bool IsInstalledCopyRunning()
    {
        string installDirectory = Path.GetFullPath(InstallDirectory) + Path.DirectorySeparatorChar;
        foreach (Process process in Process.GetProcesses())
        {
            using (process)
            {
                // Prefix match also covers Dameview.old.*.exe copies still running after an upgrade.
                if (process.Id == Environment.ProcessId
                    || !process.ProcessName.StartsWith("Dameview", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                try
                {
                    string? path = process.MainModule?.FileName;
                    if (path is not null && path.StartsWith(installDirectory, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
                catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
                {
                    // The process exited or belongs to another user.
                }
            }
        }

        return false;
    }

    private static AppInstallKind GetCurrentKind()
    {
        if (NativeMethods.HasPackageIdentity())
        {
            return AppInstallKind.Package;
        }

        return string.Equals(
            Path.GetFullPath(Environment.ProcessPath ?? string.Empty),
            Path.GetFullPath(InstalledExecutablePath),
            StringComparison.OrdinalIgnoreCase)
            ? AppInstallKind.Installed
            : AppInstallKind.Portable;
    }

    private static string GetStartMenuShortcutPath()
    {
        return Path.Combine(NativeMethods.GetProgramsPath(), "Dameview.lnk");
    }

    internal static Version? ReadVersion(string? path)
    {
        if (path is null || !File.Exists(path))
        {
            return null;
        }

        return Version.TryParse(FileVersionInfo.GetVersionInfo(path).FileVersion, out Version? version)
            ? version
            : null;
    }

    internal static string GetDisplayVersion(string? path)
    {
        if (path is null || !File.Exists(path))
        {
            return "unknown";
        }

        var version = FileVersionInfo.GetVersionInfo(path);
        return version.ProductVersion?.Split('+')[0] ?? version.FileVersion ?? "unknown";
    }
}
