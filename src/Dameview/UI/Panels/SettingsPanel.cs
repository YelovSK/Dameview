using System.Drawing;
using Dameview.Commands;
using Dameview.Navigation;
using Dameview.Settings;
using Dameview.UI.Animation;
using Dameview.UI.Components;
using Dameview.UI.Foundation;
using Dameview.UI.Layout;
using Dameview.Updates;

namespace Dameview.UI.Panels;

internal sealed class SettingsPanel : ModalContent
{
    private enum SettingsTab
    {
        Appearance,
        Layout,
        Image,
        Sorting,
        Behavior,
        Updates,
    }

    private enum SortField
    {
        Name,
        DateModified,
        DateCreated,
        Size,
        Type,
    }

    private enum SortDirection
    {
        First,
        Second,
    }

    private static readonly SortDefinition[] Sorts =
    [
        new(SortField.Name, FolderSort.NameAscending, FolderSort.NameDescending, "A–Z", "Z–A"),
        new(SortField.DateModified, FolderSort.DateModifiedNewest, FolderSort.DateModifiedOldest, "Newest", "Oldest"),
        new(SortField.DateCreated, FolderSort.DateCreatedNewest, FolderSort.DateCreatedOldest, "Newest", "Oldest"),
        new(SortField.Size, FolderSort.SizeLargest, FolderSort.SizeSmallest, "Largest", "Smallest"),
        new(SortField.Type, FolderSort.TypeAscending, FolderSort.TypeDescending, "A–Z", "Z–A"),
    ];

    // Pages sit side by side like one long strip, this far apart, and the pages area cuts them off.
    private const float PageGapDips = 24.0f;
    private static readonly UiTransition PageTransition = new(Motion.Snappy);

    private readonly List<Action<AppSettings>> _applySettings = [];
    private readonly Dropdown<SortField> _sortField;
    private readonly SegmentedControl<SortDirection> _sortDirection;
    private readonly TabStrip<SettingsTab> _tabs;
    // In the order of SettingsTab, so a tab indexes its own page.
    private readonly ScrollView[] _tabPages;
    private readonly Overlay _pages;
    private readonly TextBlock _updateStatus;
    private readonly Button _updateButton;
    private readonly Toggle _autoUpdateCheckToggle;
    private readonly Button _shortcutsButton;
    private readonly Button _resetShortcutsButton;
    private readonly PopupHost _popupHost;
    private readonly ISettingsActions _commands;
    private SettingsTab _shownTab;

    internal SettingsPanel(
        PopupHost popupHost,
        Action close,
        Action openCommandPalette,
        ISettingsActions commands)
    {
        _popupHost = popupHost;
        _commands = commands;
        AppSettings defaults = new();

        Toggle BindToggle(
            string label,
            Func<AppSettings, bool> get,
            Func<AppSettings, bool, AppSettings> set,
            string? toolTip = null)
        {
            var toggle = new Toggle(label, get(defaults), value => Update(settings => set(settings, value)))
            {
                ToolTip = toolTip is null ? null : new(toolTip),
            };
            _applySettings.Add(settings => toggle.Value = get(settings));
            return toggle;
        }

        Slider BindSlider(
            double min,
            double max,
            double step,
            Func<AppSettings, double> get,
            Func<AppSettings, double, AppSettings> set,
            Func<double, string> format)
        {
            var slider = new Slider(min, max, step, get(defaults), value => Update(settings => set(settings, value)), format);
            _applySettings.Add(settings => slider.Value = get(settings));
            return slider;
        }

        SegmentedControl<T> BindSegmented<T>(
            Choice<T>[] choices,
            Func<AppSettings, T> get,
            Func<AppSettings, T, AppSettings> set)
        {
            var control = new SegmentedControl<T>(choices, get(defaults), value => Update(settings => set(settings, value)));
            _applySettings.Add(settings => control.SelectedValue = get(settings));
            return control;
        }

        Dropdown<T> BindDropdown<T>(
            Choice<T>[] choices,
            Func<AppSettings, T> get,
            Func<AppSettings, T, AppSettings> set)
        {
            var dropdown = new Dropdown<T>(popupHost, choices, get(defaults), value => Update(settings => set(settings, value)));
            _applySettings.Add(settings => dropdown.SelectedValue = get(settings));
            return dropdown;
        }

        _sortField = new Dropdown<SortField>(
            popupHost,
            [
                new("Name", SortField.Name),
                new("Modified date", SortField.DateModified),
                new("Created date", SortField.DateCreated),
                new("Size", SortField.Size),
                new("Type", SortField.Type),
            ],
            SortField.Name,
            field => ApplySort(field, _sortDirection!.SelectedValue));
        _sortDirection = new SegmentedControl<SortDirection>(
            [
                new("A–Z", SortDirection.First),
                new("Z–A", SortDirection.Second),
            ],
            SortDirection.First,
            direction => ApplySort(_sortField.SelectedValue, direction));

        _updateStatus = new TextBlock(
            string.Empty,
            UiTextStyle.Body,
            UiTextTone.Secondary,
            UiTextWrapping.Wrap);
        _updateButton = new Button("Check for updates", _commands.ActivateUpdate);
        _autoUpdateCheckToggle = BindToggle(
            "Check for updates automatically",
            settings => settings.CheckForUpdatesAutomatically,
            (settings, enabled) => settings with { CheckForUpdatesAutomatically = enabled },
            "Checks at most once a day and lets you know when a new version is out");
        _shortcutsButton = new Button("Open command palette", openCommandPalette);
        _resetShortcutsButton = new Button("Reset to defaults", ConfirmResetShortcuts);

        static ScrollView Page(params UiElement[] settings) =>
            new(new StackPanel(UiOrientation.Vertical, settings) { Spacing = UiDesign.LargeSpacing })
            {
                Transition = PageTransition,
                RevealMargin = 48.0f,
            };

        bool softwareForced = commands.IsSoftwareRenderingForced;
        Toggle softwareToggle = BindToggle(
            "Render on the CPU",
            settings => softwareForced || settings.SoftwareRendering,
            (settings, enabled) => settings with { SoftwareRendering = enabled },
            softwareForced
                ? "Turned on by --software until Dameview is closed"
                : "Unless you have a good reason to enable CPU rendering, keep this option disabled.");
        softwareToggle.IsEnabled = !softwareForced;

        _tabPages =
        [
            Page(
                new SettingsRow("Theme", BindDropdown(
                    [.. Themes.All.Select(theme => new Choice<ThemeId>(theme.DisplayName, theme.Id))],
                    settings => settings.Theme,
                    (settings, theme) => settings with { Theme = theme })),
                BindToggle(
                    "Animations",
                    settings => settings.AnimationsEnabled,
                    (settings, enabled) => settings with { AnimationsEnabled = enabled })),
            Page(
                new SettingsGroup(
                    "Gallery",
                    BindToggle(
                        "Show gallery",
                        settings => settings.GalleryEnabled,
                        (settings, enabled) => settings with { GalleryEnabled = enabled }),
                    new SettingsRow("Position", BindSegmented(
                        [
                            new("Left", GalleryPlacement.Left),
                            new("Right", GalleryPlacement.Right),
                            new("Top", GalleryPlacement.Top),
                            new("Bottom", GalleryPlacement.Bottom),
                        ],
                        settings => settings.GalleryPlacement,
                        (settings, placement) => settings with { GalleryPlacement = placement })),
                    new SettingsRow("Thumbnail size", BindSegmented(
                        [
                            new("Small", GalleryThumbnailSize.Small),
                            new("Medium", GalleryThumbnailSize.Medium),
                            new("Large", GalleryThumbnailSize.Large),
                        ],
                        settings => settings.GalleryThumbnailSize,
                        (settings, size) => settings with { GalleryThumbnailSize = size }))),
                new SettingsGroup(
                    "Panes",
                    BindToggle(
                        "Balance panes automatically",
                        settings => settings.AutoBalancePanes,
                        (settings, enabled) => settings with { AutoBalancePanes = enabled },
                        "Give all panes equal space whenever a pane is split or closed"))),
            Page(
                BindToggle(
                    "Show pixels when zoomed in",
                    settings => settings.SharpPixelsWhenZoomed,
                    (settings, enabled) => settings with { SharpPixelsWhenZoomed = enabled },
                    "Show individual pixels instead of smoothing them when zoomed past 100%"),
                BindToggle(
                    "Mouse wheel switches images",
                    settings => settings.WheelNavigates,
                    (settings, enabled) => settings with { WheelNavigates = enabled },
                    "Hold Ctrl to zoom"),
                new SettingsRow(
                    "Zoom speed",
                    BindSlider(
                        AppSettings.MinimumWheelZoomPercent,
                        AppSettings.MaximumWheelZoomPercent,
                        step: 1.0,
                        settings => settings.WheelZoomPercent,
                        (settings, percent) => settings with { WheelZoomPercent = (float)percent },
                        percent => $"{percent:0}%"),
                    "How much one step of the mouse wheel zooms in or out"),
                new SettingsGroup(
                    "Loading",
                    new SettingsRow(
                        "Preload ahead",
                        BindSlider(
                            AppSettings.MinimumPreloadAhead,
                            AppSettings.MaximumPreloadAhead,
                            step: 1.0,
                            settings => settings.PreloadAhead,
                            (settings, count) => settings with { PreloadAhead = (int)count },
                            count => count == 0.0 ? "Off" : $"{count:0}"),
                        "How many images to load ahead in the direction you browse, plus one behind"),
                    BindToggle(
                        "Preload online-only files",
                        settings => settings.PreloadOnlineOnlyFiles,
                        (settings, enabled) => settings with { PreloadOnlineOnlyFiles = enabled },
                        "Downloads nearby images that are only in the cloud, such as in OneDrive"),
                    new SettingsRow(
                        "Image memory",
                        BindSlider(
                            AppSettings.MinimumImageCacheMegabytes,
                            AppSettings.MaximumImageCacheMegabytes,
                            step: 128.0,
                            settings => settings.ImageCacheMegabytes,
                            (settings, megabytes) => settings with { ImageCacheMegabytes = (int)megabytes },
                            megabytes => $"{megabytes:0} MB"),
                        "How much memory loaded images may use"))),
            Page(
                new SettingsRow(
                    "Default sort",
                    _sortField,
                    "Used by every tab unless you pick a sort for it in the gallery"),
                new SettingsRow("Direction", _sortDirection)),
            Page(
                BindToggle(
                    "Open files in existing window (restart required)",
                    settings => settings.SingleInstance,
                    (settings, enabled) => settings with { SingleInstance = enabled }),
                new SettingsRow(
                    "Keyboard shortcuts",
                    new StackPanel(UiOrientation.Horizontal, _shortcutsButton, _resetShortcutsButton)
                    {
                        Spacing = UiDesign.Spacing,
                    },
                    "View and customize shortcuts in the command palette"),
                BindToggle(
                    "Escape closes the window",
                    settings => settings.EscapeClosesWindow,
                    (settings, enabled) => settings with { EscapeClosesWindow = enabled },
                    "Once there is nothing else for Escape to close, such as fullscreen or a menu"),
                softwareToggle),
            Page(_updateStatus, _updateButton, _autoUpdateCheckToggle),
        ];
        _pages = new Overlay(_tabPages)
        {
            Margin = new UiThickness(0.0f, UiDesign.SmallSpacing, 0.0f, 0.0f),
        };
        _tabs = new TabStrip<SettingsTab>(
            [
                new("Appearance", SettingsTab.Appearance),
                new("Layout", SettingsTab.Layout),
                new("Image", SettingsTab.Image),
                new("Sorting", SettingsTab.Sorting),
                new("Behavior", SettingsTab.Behavior),
                new("Updates", SettingsTab.Updates),
            ],
            SettingsTab.Appearance,
            SelectTab);

        var title = new TextBlock(
            "Settings",
            UiTextStyle.Heading,
            UiTextTone.Primary,
            UiTextWrapping.NoWrap);
        var message = new TextBlock(
            "Changes are saved automatically.",
            UiTextStyle.Body,
            UiTextTone.Secondary,
            UiTextWrapping.Wrap);
        var closeButton = new Button(
            UiTypography.CloseIcon,
            close,
            font: UiTypography.IconFont(16.0f))
        {
            ToolTip = new("Close"),
            MaxWidth = 72.0f,
        };
        var header = new StackPanel(UiOrientation.Horizontal, title, closeButton)
        {
            Spacing = UiDesign.Spacing,
            Fill = title,
        };
        AddChild(new StackPanel(UiOrientation.Vertical, header, _tabs, _pages, message)
        {
            Spacing = 12.0f,
            Fill = _pages,
            Margin = new UiThickness(24.0f, 20.0f, 24.0f, 12.0f),
        });

        SelectTab(SettingsTab.Appearance);
        ApplySettings(defaults);
        ApplyUpdateState(new UpdateState.Unavailable());
    }

    internal override SizeF PreferredSize => new(600.0f, 580.0f);
    internal override UiElement InitialFocus => _tabs.SelectedSegment;

    internal void ApplySettings(AppSettings settings)
    {
        foreach (Action<AppSettings> apply in _applySettings)
        {
            apply(settings);
        }

        SortDefinition sort = Array.Find(
            Sorts,
            candidate => candidate.First == settings.Sort || candidate.Second == settings.Sort);
        _sortField.SelectedValue = sort.Field;
        UpdateDirectionLabels(sort);
        _sortDirection.SelectedValue = settings.Sort == sort.First
            ? SortDirection.First
            : SortDirection.Second;
        string? paletteShortcut = settings.KeyBindings.GetShortcuts(AppCommands.ShowCommandPalette) is [var first, ..]
            ? first.Text
            : null;
        _shortcutsButton.Label = paletteShortcut is null
            ? "Open command palette"
            : $"Open command palette ({paletteShortcut})";
        _resetShortcutsButton.IsEnabled = !settings.KeyBindings.Equals(ViewerKeyBindings.Defaults);
    }

    private void ConfirmResetShortcuts() =>
        ContextMenu.ShowBelow(
            _popupHost,
            _resetShortcutsButton,
            [[new ContextMenuItem(
                "Reset all shortcuts",
                () => _commands.UpdateSettings(settings => settings with { KeyBindings = ViewerKeyBindings.Defaults }),
                Tone: UiButtonTone.Danger)]],
            footer: "Your custom shortcuts will be lost");

    internal void ApplyUpdateState(UpdateState state)
    {
        _updateStatus.Tone = state is UpdateState.Failed
            ? UiTextTone.Error
            : UiTextTone.Secondary;
        _updateButton.IsVisible = state is not (UpdateState.Unavailable or UpdateState.ManagedByPackage);
        _autoUpdateCheckToggle.IsVisible = _updateButton.IsVisible;
        _updateButton.IsEnabled = state is UpdateState.Idle
            or UpdateState.Current
            or UpdateState.Available
            or UpdateState.Failed;

        (_updateStatus.Text, _updateButton.Label) = state switch
        {
            UpdateState.Unavailable => (
                "Updates are only available when running the installed copy of Dameview.",
                "Check for updates"),
            UpdateState.ManagedByPackage => (
                "Dameview is updated by the Microsoft Store.",
                "Check for updates"),
            UpdateState.Idle => ("Check whether a newer Dameview release is available.", "Check for updates"),
            UpdateState.Checking => ("Checking for updates…", "Checking…"),
            UpdateState.Current(var release) => ($"Dameview {release.Tag} is up to date.", "Check again"),
            UpdateState.Available(var release) => ($"Dameview {release.Tag} is available.", $"Update to {release.Tag}"),
            UpdateState.Downloading(var release) => ($"Downloading Dameview {release.Tag}…", "Downloading…"),
            UpdateState.Installing(var release) => ($"Installing Dameview {release.Tag}…", "Installing…"),
            UpdateState.Failed(var error, _) => (error, "Try again"),
        };
    }

    private void SelectTab(SettingsTab tab)
    {
        _popupHost.Close();
        // The new page slides in from the side its tab is on, and the old one leaves the other way.
        float slide = Math.Sign(tab - _shownTab) * (_pages.Bounds.Width + PageGapDips);
        for (int index = 0; index < _tabPages.Length; index++)
        {
            ScrollView page = _tabPages[index];
            bool present = index == (int)tab;
            if (page.IsPresent == present)
            {
                continue;
            }

            page.Transition = PageTransition with
            {
                HiddenOffset = new PointF((present ? 1.0f : -1.0f) * slide, 0.0f),
            };
            page.IsPresent = present;
        }

        _shownTab = tab;
    }

    private void ApplySort(SortField field, SortDirection direction)
    {
        SortDefinition sort = Sorts[(int)field];
        UpdateDirectionLabels(sort);
        FolderSort chosen = direction == SortDirection.First ? sort.First : sort.Second;
        Update(settings => settings with { Sort = chosen });
    }

    private void Update(Func<AppSettings, AppSettings> change) => _commands.UpdateSettings(change);

    private void UpdateDirectionLabels(SortDefinition sort)
    {
        _sortDirection.SetChoiceLabel(SortDirection.First, sort.FirstLabel);
        _sortDirection.SetChoiceLabel(SortDirection.Second, sort.SecondLabel);
    }

    private readonly record struct SortDefinition(
        SortField Field,
        FolderSort First,
        FolderSort Second,
        string FirstLabel,
        string SecondLabel);
}
