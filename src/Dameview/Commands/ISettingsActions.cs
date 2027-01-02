using Dameview.Settings;

namespace Dameview.Commands;

internal interface ISettingsActions
{
    /// <summary>Applies a change to the stored settings and saves them.</summary>
    public void UpdateSettings(Func<AppSettings, AppSettings> change);

    /// <summary>Whether this run was started with software rendering, whatever the setting says.</summary>
    public bool IsSoftwareRenderingForced { get; }

    public void ActivateUpdate();
}
