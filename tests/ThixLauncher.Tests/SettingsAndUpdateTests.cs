using ThixLauncher.Core.Business;
using ThixLauncher.Core.Infrastructure;
using ThixLauncher.Core.Models;

namespace ThixLauncher.Tests;

/// <summary>The settings with their checks and policies, and the update of ThixLauncher itself.</summary>
public sealed class SettingsAndUpdateTests
{
    [Fact]
    public void Settings_are_saved_and_read_again()
    {
        using var data = new TestData();
        SettingsService.Update(settings => settings with { AppChannel = AppChannel.Nightly, Theme = ThemeChoice.Dark, UpdateAppsAutomatically = true });
        SettingsStore.Reset();

        var read = SettingsService.Get();
        Assert.Equal(AppChannel.Nightly, read.AppChannel);
        Assert.Equal(ThemeChoice.Dark, read.Theme);
        Assert.True(read.UpdateAppsAutomatically);
        Assert.True(File.Exists(AppPaths.SettingsFile));
    }

    [Fact]
    public void Favourites_keep_the_order_they_were_starred_in_and_survive_a_save()
    {
        using var data = new TestData();
        Assert.Empty(SettingsService.Favorites());

        SettingsService.SetFavorite("thixnote", true);
        SettingsService.SetFavorite("ThixClip", true); // the catalog's spelling is kept
        SettingsService.SetFavorite("thixcalc", true);
        Assert.Equal(["thixnote", "thixclip", "thixcalc"], SettingsService.Favorites());
        Assert.True(SettingsService.IsFavorite("thixclip"));
        Assert.False(SettingsService.IsFavorite("thixfred"));

        // starring again changes nothing (the place stays); taking the star away and back puts it at the end
        SettingsService.SetFavorite("thixnote", true);
        Assert.Equal(["thixnote", "thixclip", "thixcalc"], SettingsService.Favorites());
        SettingsService.SetFavorite("thixnote", false);
        SettingsService.SetFavorite("thixnote", false);
        Assert.Equal(["thixclip", "thixcalc"], SettingsService.Favorites());
        SettingsService.SetFavorite("thixnote", true);
        Assert.Equal(["thixclip", "thixcalc", "thixnote"], SettingsService.Favorites());

        // the settings page cannot change them by the way
        SettingsService.Update(settings => settings with { Theme = ThemeChoice.Dark, FavoriteApps = [] });
        SettingsStore.Reset();
        Assert.Equal(["thixclip", "thixcalc", "thixnote"], SettingsService.Get().FavoriteApps);
        Assert.Equal(ThemeChoice.Dark, SettingsService.Get().Theme);
    }

    [Fact]
    public void An_unknown_app_cannot_be_a_favourite_and_an_app_gone_from_the_catalog_is_left_out()
    {
        using var data = new TestData();
        var refused = Assert.Throws<BusinessException>(() => SettingsService.SetFavorite("thixnothing", true));
        Assert.Equal(nameof(AppSettings.FavoriteApps), refused.Field);
        Assert.Empty(SettingsService.Get().FavoriteApps);

        // settings.json of an older catalog: the app that is gone is skipped, the others keep their order; its id stays in the file
        // (it may be a personal app whose catalog is not read yet), what is no app id at all goes
        Directory.CreateDirectory(AppPaths.DataDirectory);
        File.WriteAllText(AppPaths.SettingsFile, """{ "FavoriteApps": [ "thixfred", "thixgone", "thixclip", "thixfred", "Thix Gone!" ] }""");
        SettingsStore.Reset();
        Assert.Equal(["thixfred", "thixclip"], SettingsService.Favorites());
        Assert.False(SettingsService.IsFavorite("thixgone"));
        SettingsService.SetFavorite("thixnote", true);
        Assert.Equal(["thixfred", "thixclip", "thixnote"], SettingsService.Favorites());
        Assert.Equal(["thixfred", "thixgone", "thixclip", "thixnote"], SettingsService.Get().FavoriteApps);
    }

    [Fact]
    public void A_locked_configuration_leaves_the_favourites_free()
    {
        using var data = new TestData();
        data.Policies.Add("LockConfiguration");
        SettingsService.SetFavorite("thixclip", true);
        Assert.True(SettingsService.IsFavorite("thixclip"));
    }

    [Fact]
    public async Task Only_installed_favourites_are_offered_to_start_and_a_removed_one_comes_back_with_its_installation()
    {
        using var data = new TestData();
        data.System.Add(AppCatalog.Find("thixclip")!, "0.1.12-20261115");
        data.System.Add(AppCatalog.Find("thixfred")!, "0.1.1-20261117");
        await AppService.RefreshAsync();
        Assert.Empty(AppService.InstalledFavorites()); // installed is not a favourite yet

        SettingsService.SetFavorite("thixnote", true); // not installed
        SettingsService.SetFavorite("thixfred", true);
        SettingsService.SetFavorite("thixclip", true);
        Assert.Equal(["thixfred", "thixclip"], AppService.InstalledFavorites().Select(status => status.App.Id));

        await AppService.UninstallAsync("thixfred");
        Assert.Equal(["thixclip"], AppService.InstalledFavorites().Select(status => status.App.Id));
        Assert.True(SettingsService.IsFavorite("thixfred")); // the star stays for a new installation

        await AppService.InstallAsync("thixnote");
        Assert.Equal(["thixnote", "thixclip"], AppService.InstalledFavorites().Select(status => status.App.Id));
    }

    [Fact]
    public void Values_that_do_not_exist_are_refused_at_their_field()
    {
        using var data = new TestData();
        var refused = Assert.Throws<BusinessException>(() => SettingsService.Update(settings => settings with { AppChannel = (AppChannel)7 }));
        Assert.Equal(nameof(AppSettings.AppChannel), refused.Field);
        Assert.Equal(AppChannel.Release, SettingsService.Get().AppChannel);
    }

    [Fact]
    public void A_locked_configuration_keeps_the_settings_but_remembers_the_window()
    {
        using var data = new TestData();
        data.Policies.Add("LockConfiguration");

        Assert.Contains("LockConfiguration", Assert.Throws<BusinessException>(() => SettingsService.Update(settings => settings with { Theme = ThemeChoice.Dark })).Message);
        Assert.Throws<BusinessException>(() => AutostartService.Enable("ThixLauncher"));
        SettingsService.Remember(settings => settings with { WindowWidth = 900, IsSidebarCollapsed = true });
        Assert.Equal(900, SettingsService.Get().WindowWidth);
        Assert.True(SettingsService.Get().IsSidebarCollapsed);
    }

    [Fact]
    public void Automatic_updates_cannot_be_switched_on_against_a_policy()
    {
        using var data = new TestData();
        SettingsService.Update(settings => settings with { InstallUpdatesAutomatically = false });
        data.Policies.Add("DisableUpdates");
        data.Policies.Add("DisableAppChanges");

        Assert.Equal(nameof(AppSettings.InstallUpdatesAutomatically),
            Assert.Throws<BusinessException>(() => SettingsService.Update(settings => settings with { InstallUpdatesAutomatically = true })).Field);
        Assert.Equal(nameof(AppSettings.UpdateAppsAutomatically),
            Assert.Throws<BusinessException>(() => SettingsService.Update(settings => settings with { UpdateAppsAutomatically = true })).Field);
    }

    [Fact]
    public void The_window_size_stays_in_sensible_bounds()
    {
        using var data = new TestData();
        SettingsService.Remember(settings => settings with { WindowWidth = 10, WindowHeight = 99_999 });
        Assert.Equal(640, SettingsService.Get().WindowWidth);
        Assert.Equal(3000, SettingsService.Get().WindowHeight);
    }

    [Fact]
    public void The_window_place_and_mode_are_remembered_and_a_strange_mode_is_normal()
    {
        using var data = new TestData();
        Assert.Equal((null, null, "Normal"), (SettingsService.Get().WindowX, SettingsService.Get().WindowY, SettingsService.Get().WindowMode));

        SettingsService.Remember(settings => settings with { WindowX = -1800, WindowY = 120, WindowMode = "Maximized" });
        Assert.Equal((-1800, 120, "Maximized"), (SettingsService.Get().WindowX, SettingsService.Get().WindowY, SettingsService.Get().WindowMode));

        SettingsService.Remember(settings => settings with { WindowMode = "Minimized" });
        Assert.Equal("Normal", SettingsService.Get().WindowMode);
    }

    [Fact]
    public void Autostart_is_switched_through_the_business_layer()
    {
        using var data = new TestData();
        AutostartService.Enable("ThixLauncher");
        Assert.True(AutostartService.IsEnabled());
        AutostartService.Disable();
        Assert.False(AutostartService.IsEnabled());
    }

    [Fact]
    public async Task An_own_update_replaced_since_the_check_downloads_the_newer_build_and_a_damaged_one_is_refused()
    {
        using var data = new TestData();
        data.GitHub.Versions[("thixlauncher", AppVersion.Release)] = "0.1.7-20261116";
        try
        {
            AppInfo.Pin("0.1.5-20261115", AppVersion.Release, buildNumber: 5);
            var checkedManifest = (await UpdateService.CheckAsync()).Manifest!;

            // hours later the rolling channel holds the next build under the same address
            data.GitHub.Versions[("thixlauncher", AppVersion.Release)] = "0.1.8-20261117";
            var (version, packagePath) = await UpdateService.DownloadUpdateAsync(checkedManifest, null, CancellationToken.None);
            Assert.Equal("0.1.8-20261117", version);
            Assert.Equal(("thixlauncher", "0.1.8-20261117"), SampleGitHub.ReadPackage(packagePath));

            // a package that does not match its own manifest stays refused
            data.GitHub.BreakChecksums = true;
            var damaged = (await UpdateService.CheckAsync()).Manifest!;
            var refused = await Assert.ThrowsAsync<BusinessException>(() => UpdateService.DownloadUpdateAsync(damaged, null, CancellationToken.None));
            Assert.Contains("Prüfsumme", refused.Message);
        }
        finally
        {
            AppInfo.Pin(null);
        }
    }

    [Fact]
    public async Task The_launcher_finds_its_own_update_in_its_channel()
    {
        using var data = new TestData();
        data.GitHub.Versions[("thixlauncher", AppVersion.Release)] = "0.1.7-20261116";
        try
        {
            AppInfo.Pin("0.1.5-20261115", AppVersion.Release, buildNumber: 5);
            var result = await UpdateService.CheckAsync();
            Assert.True(result.IsUpdateAvailable, result.Message);
            Assert.Equal("0.1.7-20261116", result.Manifest!.Version);
            Assert.Contains(data.GitHub.Requests, url => url.EndsWith("/releases/download/release-channel/thixlauncher-update.json", StringComparison.Ordinal));

            AppInfo.Pin("0.1.7-20261116", AppVersion.Release, buildNumber: 7);
            Assert.False((await UpdateService.CheckAsync()).IsUpdateAvailable);

            AppInfo.Pin("local-20261116", AppVersion.Local, buildNumber: 0);
            Assert.Contains("Lokaler Build", (await UpdateService.CheckAsync()).Message);
        }
        finally
        {
            AppInfo.Pin(null);
        }
    }

    [Fact]
    public void After_an_update_asked_for_in_the_window_the_window_comes_back_once()
    {
        using var data = new TestData();
        Assert.False(UpdateService.TakeShowWindowAfterUpdate()); // an update in the background: the tray

        UpdateService.ShowWindowAfterUpdate();
        Assert.True(UpdateService.TakeShowWindowAfterUpdate());
        Assert.False(UpdateService.TakeShowWindowAfterUpdate()); // once: the next autostart stays in the tray

        // A marker left from long ago (an update that never ran) does not show the window.
        UpdateService.ShowWindowAfterUpdate();
        File.SetLastWriteTimeUtc(Directory.GetFiles(AppPaths.UpdateDirectory, "show-window-after-update").Single(), DateTime.UtcNow.AddHours(-1));
        Assert.False(UpdateService.TakeShowWindowAfterUpdate());
    }

    [Fact]
    public async Task The_policy_DisableUpdates_stops_the_update_check()
    {
        using var data = new TestData();
        data.Policies.Add("DisableUpdates");
        Assert.False(UpdateService.CanUpdate);
        await Assert.ThrowsAsync<BusinessException>(() => UpdateService.CheckAsync());
    }
}
