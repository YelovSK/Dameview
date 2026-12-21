using Dameview.Diagnostics;
using Dameview.Installation;

namespace Dameview.Updates;

internal sealed class UpdateService
{
    /// <summary>How long after a successful check the next automatic one is due.</summary>
    internal static readonly TimeSpan BackgroundCheckInterval = TimeSpan.FromDays(1);

    private readonly IUpdateClient _client;
    private readonly SynchronizationContext _uiContext;
    private readonly Version? _currentVersion;
    private readonly Func<string, UpdateFailure?> _install;

    /// <param name="install">Installs a downloaded executable. Blocks, so it runs on a worker.</param>
    internal UpdateService(
        IUpdateClient client,
        SynchronizationContext uiContext,
        AppInstallKind installKind,
        Version? currentVersion,
        Func<string, UpdateFailure?> install)
    {
        _install = install;
        _client = client;
        _uiContext = uiContext;
        _currentVersion = currentVersion;
        State = installKind switch
        {
            AppInstallKind.Installed when currentVersion is not null => new UpdateState.Idle(),
            AppInstallKind.Package => new UpdateState.ManagedByPackage(),
            _ => new UpdateState.Unavailable(),
        };
    }

    internal event Action<UpdateState>? Changed;
    /// <summary>A newer version is installed, and only runs once this one is restarted.</summary>
    internal event Action? Installed;
    /// <summary>A background check found a newer release, which nobody asked to hear about yet.</summary>
    internal event Action<AppRelease>? FoundInBackground;

    internal UpdateState State { get; private set; }

    /// <summary>
    /// Checks for a newer release if the last successful check is old enough. Unlike a check
    /// someone asked for, a failure here only goes to the log and leaves the state idle.
    /// </summary>
    internal void CheckInBackgroundIfDue(DateTimeOffset lastCheck, DateTimeOffset now)
    {
        if (State is UpdateState.Idle or UpdateState.Current
            && now - lastCheck >= BackgroundCheckInterval)
        {
            Check(inBackground: true);
        }
    }

    internal void Activate()
    {
        AppRelease? release = State switch
        {
            UpdateState.Available available => available.Release,
            UpdateState.Failed failed => failed.Release,
            _ => null,
        };
        if (release is not null)
        {
            Download(release);
        }
        else if (State is UpdateState.Idle or UpdateState.Current or UpdateState.Failed)
        {
            Check(inBackground: false);
        }
    }

    private void Check(bool inBackground)
    {
        if (_currentVersion is null)
        {
            return;
        }

        SetState(new UpdateState.Checking());
        Log.Debug("Updates", "Checking for updates.");
        RunInBackground<ReleaseResult>(
            _client.GetLatestRelease,
            failure => failure,
            result => FinishCheck(result, inBackground));
    }

    private void FinishCheck(ReleaseResult result, bool inBackground)
    {
        switch (result)
        {
            case AppRelease release when release.Version > _currentVersion:
                Log.Info("Updates", $"Update available: {release.Version}.");
                SetState(new UpdateState.Available(release));
                if (inBackground)
                {
                    FoundInBackground?.Invoke(release);
                }

                break;

            case AppRelease release:
                Log.Debug("Updates", "No update available.");
                SetState(new UpdateState.Current(release));
                break;

            case UpdateFailure failure when inBackground:
                Log.Warning("Updates", $"Could not check for updates in the background: {failure.Message}");
                SetState(new UpdateState.Idle());
                break;

            case UpdateFailure failure:
                Fail("Could not check for updates", failure);
                break;
        }
    }

    private void Download(AppRelease release)
    {
        SetState(new UpdateState.Downloading(release));
        Log.Info("Updates", $"Downloading update {release.Version}.");
        RunInBackground<DownloadResult>(
            () => _client.Download(release),
            failure => failure,
            result => FinishDownload(result, release));
    }

    private void FinishDownload(DownloadResult result, AppRelease release)
    {
        switch (result)
        {
            case string path:
                Log.Info("Updates", $"Update {release.Version} downloaded.");
                Install(path, release);
                break;

            case UpdateFailure failure:
                Fail("Could not download the update", failure, release);
                break;
        }
    }

    private void Install(string path, AppRelease release)
    {
        SetState(new UpdateState.Installing(release));
        RunInBackground<UpdateFailure?>(
            () => _install(path),
            failure => failure,
            failure => FinishInstall(failure, release));
    }

    private void FinishInstall(UpdateFailure? failure, AppRelease release)
    {
        if (failure is not null)
        {
            Fail("Could not install the update", failure, release);
            return;
        }

        Log.Info("Updates", $"Update {release.Version} installed.");
        Installed?.Invoke();
    }

    /// <param name="fromFailure">Makes the result to finish with when the work throws.</param>
    private void RunInBackground<T>(Func<T> work, Func<UpdateFailure, T> fromFailure, Action<T> finish) =>
        _ = Task.Run(() =>
        {
            T result;
            try
            {
                result = work();
            }
            catch (Exception exception)
            {
                Log.Error("Updates", "An update step threw.", exception);
                result = fromFailure(new UpdateFailure(exception.Message));
            }

            _uiContext.Post(_ => finish(result), null);
        });

    private void Fail(string operation, UpdateFailure failure, AppRelease? release = null)
    {
        string message = $"{operation}: {failure.Message}";
        Log.Error("Updates", message);
        SetState(new UpdateState.Failed(message, release));
    }

    private void SetState(UpdateState state)
    {
        State = state;
        Changed?.Invoke(state);
    }
}
