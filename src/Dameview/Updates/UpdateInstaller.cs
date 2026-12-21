using System.Diagnostics;
using Dameview.Diagnostics;
using Dameview.Installation;

namespace Dameview.Updates;

internal static class UpdateInstaller
{
    // Far longer than an install takes, so only a version that hangs or ignores the arguments reaches it.
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Has a downloaded version install itself over this one, which keeps running from its renamed file.
    /// </summary>
    /// <returns>Null once the new version is installed.</returns>
    internal static UpdateFailure? Install(string updatePath)
    {
        try
        {
            using Process installer = Process.Start(new ProcessStartInfo(updatePath, AppInstallation.SilentInstallArguments)
            {
                UseShellExecute = false,
            }) ?? throw new InvalidOperationException("Could not start the installer.");
            if (!installer.WaitForExit(Timeout))
            {
                installer.Kill();
                // Its file can only be deleted once it is gone.
                installer.WaitForExit();
                return new UpdateFailure("The installer did not finish.");
            }

            // The installer logs the reason to the same file as this process.
            return installer.ExitCode == 0
                ? null
                : new UpdateFailure(@"The installer failed. The log in %LOCALAPPDATA%\Dameview\Logs has the reason.");
        }
        finally
        {
            DeleteDownload(updatePath);
        }
    }

    private static void DeleteDownload(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The next download overwrites it.
            Log.Warning("Updates", $"Could not delete the downloaded update: {exception.Message}");
        }
    }
}
