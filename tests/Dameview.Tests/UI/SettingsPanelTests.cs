using System.Drawing;
using Dameview.Commands;
using Dameview.Navigation;
using Dameview.Settings;
using Dameview.UI.Components;
using Dameview.UI.Foundation;
using Dameview.UI.Layout;
using Dameview.UI.Panels;
using Dameview.Updates;
using Dameview.Win32.Input;

namespace Dameview.Tests.UI;

[TestClass]
public sealed class SettingsPanelTests
{
    [TestMethod]
    public void AppearanceTabCanDisableAnimations()
    {
        var popupHost = new PopupHost();
        var commands = new TestSettingsCommands();
        var settings = new SettingsPanel(
            popupHost,
            () => { },
            () => { },
            commands);
        var scene = new TestScene(settings, popupHost);
        var root = new UiRoot(scene, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(440.0f, 460.0f));
        root.SetFocus(settings.InitialFocus);

        root.HandleKey(new WindowKeyEvent(WindowKey.Tab), settings, wrapFocus: true, directionalNavigation: true);
        root.HandleKey(new WindowKeyEvent(WindowKey.Tab), settings, wrapFocus: true, directionalNavigation: true);
        root.HandleKey(new WindowKeyEvent(WindowKey.Space), settings, wrapFocus: true, directionalNavigation: true);

        Assert.IsFalse(commands.Settings.AnimationsEnabled);
    }

    [TestMethod]
    public void LayoutTabCanConfigureTheGallery()
    {
        var popupHost = new PopupHost();
        var commands = new TestSettingsCommands();
        var settings = new SettingsPanel(
            popupHost,
            () => { },
            () => { },
            commands);
        var scene = new TestScene(settings, popupHost);
        var root = new UiRoot(scene, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(440.0f, 460.0f));
        root.SetFocus(settings.InitialFocus);

        root.HandleKey(new WindowKeyEvent(WindowKey.Right), settings, wrapFocus: true, directionalNavigation: true);
        root.HandleKey(new WindowKeyEvent(WindowKey.Tab), settings, wrapFocus: true, directionalNavigation: true);
        root.HandleKey(new WindowKeyEvent(WindowKey.Space), settings, wrapFocus: true, directionalNavigation: true);
        root.HandleKey(new WindowKeyEvent(WindowKey.Tab), settings, wrapFocus: true, directionalNavigation: true);
        root.HandleKey(new WindowKeyEvent(WindowKey.Left), settings, wrapFocus: true, directionalNavigation: true);
        root.HandleKey(new WindowKeyEvent(WindowKey.Tab), settings, wrapFocus: true, directionalNavigation: true);
        root.HandleKey(new WindowKeyEvent(WindowKey.Right), settings, wrapFocus: true, directionalNavigation: true);

        Assert.IsFalse(commands.Settings.GalleryEnabled);
        Assert.AreEqual(GalleryPlacement.Left, commands.Settings.GalleryPlacement);
        Assert.AreEqual(GalleryThumbnailSize.Large, commands.Settings.GalleryThumbnailSize);
    }

    [TestMethod]
    public void SortingTabKeepsSortMeaning()
    {
        var popupHost = new PopupHost();
        var commands = new TestSettingsCommands();
        var settings = new SettingsPanel(
            popupHost,
            () => { },
            () => { },
            commands);
        var scene = new TestScene(settings, popupHost);
        var root = new UiRoot(scene, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(440.0f, 220.0f));
        root.SetFocus(settings.InitialFocus);

        root.HandleKey(new WindowKeyEvent(WindowKey.Right), settings, wrapFocus: true, directionalNavigation: true);
        root.HandleKey(new WindowKeyEvent(WindowKey.Right), settings, wrapFocus: true, directionalNavigation: true);
        root.HandleKey(new WindowKeyEvent(WindowKey.Right), settings, wrapFocus: true, directionalNavigation: true);
        root.HandleKey(new WindowKeyEvent(WindowKey.Tab), settings, wrapFocus: true, directionalNavigation: true);
        root.HandleKey(new WindowKeyEvent(WindowKey.Down), settings, wrapFocus: true, directionalNavigation: true);
        Assert.AreEqual(FolderSort.DateModifiedNewest, commands.Settings.Sort);

        root.HandleKey(new WindowKeyEvent(WindowKey.Tab), settings, wrapFocus: true, directionalNavigation: true);
        root.HandleKey(new WindowKeyEvent(WindowKey.Right), settings, wrapFocus: true, directionalNavigation: true);
        Assert.AreEqual(FolderSort.DateModifiedOldest, commands.Settings.Sort);
    }

    [TestMethod]
    public void DropdownPopupIsPlacedOutsideTheSmallScrollViewport()
    {
        var popupHost = new PopupHost();
        var settings = new SettingsPanel(
            popupHost,
            () => { },
            () => { },
            new TestSettingsCommands());
        var scene = new TestScene(settings, popupHost);
        var root = new UiRoot(scene, UiDpi.Default, TestTextLayouts.Shared);
        var size = new SizeF(440.0f, 220.0f);
        root.Arrange(size);
        root.SetFocus(settings.InitialFocus);
        root.HandleKey(new WindowKeyEvent(WindowKey.Right), settings, wrapFocus: true, directionalNavigation: true);
        root.HandleKey(new WindowKeyEvent(WindowKey.Right), settings, wrapFocus: true, directionalNavigation: true);
        root.HandleKey(new WindowKeyEvent(WindowKey.Right), settings, wrapFocus: true, directionalNavigation: true);
        root.HandleKey(new WindowKeyEvent(WindowKey.Tab), settings, wrapFocus: true, directionalNavigation: true);
        UiElement dropdown = root.FocusedElement!;
        root.HandleKey(new WindowKeyEvent(WindowKey.Enter), settings, wrapFocus: true, directionalNavigation: true);
        root.Arrange(size);
        for (int frame = 0; frame < 30; frame++)
        {
            root.Update(new UiUpdateContext(1.0 / 60.0));
            root.Arrange(size);
        }

        RectangleF scrollBounds = FindAncestor<ScrollView>(dropdown).GetBoundsRelativeTo(scene);
        RectangleF popupBounds = popupHost.Children[0].GetBoundsRelativeTo(scene);

        Assert.IsTrue(popupHost.IsOpen);
        Assert.IsGreaterThan(scrollBounds.Top, popupBounds.Bottom);
        Assert.IsLessThan(scrollBounds.Top, popupBounds.Top);
    }

    private static T FindAncestor<T>(UiElement element)
        where T : UiElement
    {
        for (UiElement? current = element.Parent; current is not null; current = current.Parent)
        {
            if (current is T match)
            {
                return match;
            }
        }

        throw new InvalidOperationException($"No {typeof(T).Name} contains the element.");
    }

    [TestMethod]
    public void AvailableUpdateCanBeActivatedFromUpdatesTab()
    {
        var popupHost = new PopupHost();
        int activations = 0;
        var commands = new TestSettingsCommands { Activate = () => activations++ };
        var settings = new SettingsPanel(
            popupHost,
            () => { },
            () => { },
            commands);
        var scene = new TestScene(settings, popupHost);
        var root = new UiRoot(scene, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(440.0f, 460.0f));
        root.SetFocus(settings.InitialFocus);
        settings.ApplyUpdateState(new UpdateState.Available(new AppRelease("v2.0.0", new Version(2, 0, 0, 0))));

        root.HandleKey(new WindowKeyEvent(WindowKey.Right), settings, wrapFocus: true, directionalNavigation: true);
        root.HandleKey(new WindowKeyEvent(WindowKey.Right), settings, wrapFocus: true, directionalNavigation: true);
        root.HandleKey(new WindowKeyEvent(WindowKey.Right), settings, wrapFocus: true, directionalNavigation: true);
        root.HandleKey(new WindowKeyEvent(WindowKey.Right), settings, wrapFocus: true, directionalNavigation: true);
        root.HandleKey(new WindowKeyEvent(WindowKey.Right), settings, wrapFocus: true, directionalNavigation: true);
        root.HandleKey(new WindowKeyEvent(WindowKey.Tab), settings, wrapFocus: true, directionalNavigation: true);
        root.HandleKey(new WindowKeyEvent(WindowKey.Enter), settings, wrapFocus: true, directionalNavigation: true);

        Assert.AreEqual(1, activations);
    }

    [TestMethod]
    public void BehaviorTabCanOpenCommandPalette()
    {
        var popupHost = new PopupHost();
        int opened = 0;
        var settings = new SettingsPanel(
            popupHost,
            () => { },
            () => opened++,
            new TestSettingsCommands());
        var scene = new TestScene(settings, popupHost);
        var root = new UiRoot(scene, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(440.0f, 460.0f));
        root.SetFocus(settings.InitialFocus);

        root.HandleKey(new WindowKeyEvent(WindowKey.Right), settings, wrapFocus: true, directionalNavigation: true);
        root.HandleKey(new WindowKeyEvent(WindowKey.Right), settings, wrapFocus: true, directionalNavigation: true);
        root.HandleKey(new WindowKeyEvent(WindowKey.Right), settings, wrapFocus: true, directionalNavigation: true);
        root.HandleKey(new WindowKeyEvent(WindowKey.Right), settings, wrapFocus: true, directionalNavigation: true);
        root.HandleKey(new WindowKeyEvent(WindowKey.Tab), settings, wrapFocus: true, directionalNavigation: true);
        root.HandleKey(new WindowKeyEvent(WindowKey.Tab), settings, wrapFocus: true, directionalNavigation: true);
        root.HandleKey(new WindowKeyEvent(WindowKey.Enter), settings, wrapFocus: true, directionalNavigation: true);

        Assert.AreEqual(1, opened);
    }

    [TestMethod]
    public void ResettingShortcutsAsksFirst()
    {
        var popupHost = new PopupHost();
        var commands = new TestSettingsCommands();
        commands.UpdateSettings(settings => settings with
        {
            KeyBindings = ViewerKeyBindings.Defaults.WithShortcuts(AppCommands.NextImage, []),
        });
        var settings = new SettingsPanel(popupHost, () => { }, () => { }, commands);
        settings.ApplySettings(commands.Settings);
        var scene = new TestScene(settings, popupHost);
        var root = new UiRoot(scene, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(440.0f, 460.0f));
        root.SetFocus(settings.InitialFocus);

        root.HandleKey(new WindowKeyEvent(WindowKey.Right), settings, wrapFocus: true, directionalNavigation: true);
        root.HandleKey(new WindowKeyEvent(WindowKey.Right), settings, wrapFocus: true, directionalNavigation: true);
        root.HandleKey(new WindowKeyEvent(WindowKey.Right), settings, wrapFocus: true, directionalNavigation: true);
        root.HandleKey(new WindowKeyEvent(WindowKey.Right), settings, wrapFocus: true, directionalNavigation: true);
        root.HandleKey(new WindowKeyEvent(WindowKey.Tab), settings, wrapFocus: true, directionalNavigation: true);
        root.HandleKey(new WindowKeyEvent(WindowKey.Tab), settings, wrapFocus: true, directionalNavigation: true);
        root.HandleKey(new WindowKeyEvent(WindowKey.Tab), settings, wrapFocus: true, directionalNavigation: true);
        root.HandleKey(new WindowKeyEvent(WindowKey.Enter), settings, wrapFocus: true, directionalNavigation: true);

        Assert.IsTrue(popupHost.IsOpen);
        Assert.IsFalse(commands.Settings.KeyBindings.Equals(ViewerKeyBindings.Defaults));

        UiElement menu = root.KeyboardCaptor!;
        menu.OnKeyEvent(new WindowKeyEvent(WindowKey.Down));
        menu.OnKeyEvent(new WindowKeyEvent(WindowKey.Enter));

        Assert.IsTrue(commands.Settings.KeyBindings.Equals(ViewerKeyBindings.Defaults));
    }

    private sealed class TestSettingsCommands : ISettingsActions
    {
        internal Action? Activate { get; init; }

        /// <summary>The settings as the panel has left them.</summary>
        internal AppSettings Settings { get; private set; } = new();

        public void UpdateSettings(Func<AppSettings, AppSettings> change) => Settings = change(Settings);

        public void ActivateUpdate() => Activate?.Invoke();
    }

    private sealed class TestScene : UiElement
    {
        private readonly SettingsPanel _settings;
        private readonly PopupHost _popupHost;

        internal TestScene(SettingsPanel settings, PopupHost popupHost)
        {
            _settings = settings;
            _popupHost = popupHost;
            AddChild(settings);
            AddChild(popupHost);
        }

        protected override SizeF MeasureCore(SizeF availableSize)
        {
            _settings.Measure(availableSize);
            _popupHost.Measure(availableSize);
            return availableSize;
        }

        protected override void ArrangeCore(SizeF finalSize)
        {
            var bounds = new RectangleF(PointF.Empty, finalSize);
            _settings.Arrange(bounds);
            _popupHost.Arrange(bounds);
        }
    }
}
