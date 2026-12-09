using System.Net;
using System.Text.Json;
using ThixLauncher.Core.Business;
using ThixLauncher.Core.Infrastructure;
using ThixLauncher.Core.Models;
using ThixLauncher.Core.Platform;

namespace ThixLauncher.Tests;

/// <summary>
/// Personal apps when something answers in a way it should not (docs/PERSONAL-APPS.md §7.3, §7.4, §7.6): a badly shaped block "installer"
/// or a package pattern that runs out of time is the error of its app alone; the platform the store knows; a request of the catalog never
/// names the apps of another account; a passing refusal of MatCloud keeps the cache; the list of issuers is asked again when it matters;
/// the rules of the platforms which installation is a personal app's own.
/// </summary>
public sealed class PersonalAppsRobustnessTests
{
    private const string Unreachable = "Der Store ist gerade nicht erreichbar – ThixLab kann später installiert werden.";

    private static Task SignInAsync() => CloudService.ConnectAsync(SampleCloud.Address, SampleCloud.UserName, SampleCloud.Password, "ANNA-PC");

    private static async Task SignInAndFetchAsync()
    {
        await SignInAsync();
        await CatalogService.RefreshAsync(manual: true);
        await AppService.RefreshAsync();
    }

    private static string[] PersonalShown() => AppService.Apps.Where(app => app.IsPersonal).Select(app => app.Id).ToArray();

    [Fact]
    public async Task A_personal_app_can_be_a_favourite_and_keeps_its_star_while_its_catalog_is_not_read()
    {
        using var data = new TestData();
        await SignInAndFetchAsync();
        Assert.Contains("thixlab", PersonalShown());

        SettingsService.SetFavorite("thixclip", true);
        SettingsService.SetFavorite("thixlab", true);
        Assert.Equal(["thixclip", "thixlab"], SettingsService.Favorites());

        // the next start before the catalog was read: the star is not offered, but it is not lost either – starring another app keeps it
        CatalogService.ResetForTests();
        Assert.Equal(["thixclip"], SettingsService.Favorites());
        SettingsService.SetFavorite("thixfred", true);
        Assert.Equal(["thixclip", "thixlab", "thixfred"], SettingsService.Get().FavoriteApps);

        await CatalogService.LoadCacheAsync();
        Assert.Equal(["thixclip", "thixlab", "thixfred"], SettingsService.Favorites());
    }

    [Theory]
    [InlineData("\"2026-11-30T17:55:00\"")]
    [InlineData("\"gestern\"")]
    [InlineData("1764525300")]
    [InlineData("null")]
    public void A_publishedAt_the_launcher_cannot_read_counts_as_missing_and_never_refuses_the_release(string publishedAt)
    {
        var json = $$"""{"app":"thixlab","version":"0.3.7-20261130","buildNumber":7,"channel":"release","publishedAt":{{publishedAt}},"fileName":"ThixLabSetup.exe","size":41234567,"sha256":"3a7bd3e2360a3d29eea436fcfb7e44c735d117c42d1c1835420b6b9942dd4f1b","signature":"x","signatureKey":"y","url":"https://release-assets.githubusercontent.com/github-production-release-asset/1","urlExpiresAt":"2026-12-01T10:04:00Z"}""";
        using var document = JsonDocument.Parse(json);

        var release = StoreApi.ReadRelease(document.RootElement, "thixlab", "release", download: true);

        Assert.Null(release.PublishedAt);
        Assert.Equal(41234567, release.Size);
    }

    [Fact]
    public async Task A_badly_shaped_installer_block_is_the_error_of_its_app_and_never_ends_the_refresh_of_the_others()
    {
        using var data = new TestData();
        await SignInAndFetchAsync();
        string[] blocks =
        [
            """{"autostart":true}""",
            """{"autostart":{"default":"false"}}""",
            """{"fileTypes":[{"extension":".md --start","name":"Notiz"}]}""",
            """{"fileTypes":[{"extension":".md"},{"extension":".MD"}]}""",
            """{"fileTypes":{"extension":".md"}}""",
            "[]",
        ];
        foreach (var block in blocks)
        {
            data.Store.RawInstallers["thixlab"] = block;
            await AppService.RefreshAsync(); // never throws

            var lab = AppService.Get("thixlab");
            Assert.Equal(Unreachable, lab.FeedError);
            Assert.Equal(AppAccess.Granted, lab.Access);
            Assert.NotNull(AppService.Get("thixclip").Latest); // the built-in apps were read all the same
            Assert.Null(AppService.Get("thixclip").FeedError);
            Assert.Null(AppService.Get("thixbeta").FeedError);
            Assert.NotNull(AppService.LastRefresh);

            var refused = await Assert.ThrowsAsync<BusinessException>(() => AppService.InstallAsync("thixlab"));
            Assert.Equal(Unreachable, refused.Message);
            Assert.Empty(data.System.Setups);
        }

        // a block of the right shape, its names in any case, "fileTypes": null – taken
        data.Store.RawInstallers["thixlab"] = """{"Autostart":{"Default":true},"fileTypes":null,"unknown":1}""";
        await AppService.RefreshAsync();
        Assert.Null(AppService.Get("thixlab").FeedError);
        await AppService.InstallAsync("thixlab");
        Assert.True(AppService.Get("thixlab").IsInstalled);
    }

    [Fact]
    public void The_installer_block_of_a_release_is_read_by_hand_and_checked()
    {
        static InstallerConfig? Read(string json)
        {
            using var document = JsonDocument.Parse(json);
            return StoreApi.ReadInstaller(document.RootElement);
        }

        var config = Read("""
            {"desktopShortcut":{"default":true},"autostart":{"default":false},"automaticUpdates":null,
             "fileTypes":[{"extension":".md","name":"Markdown-Notiz","default":true},{"extension":".txt","name":"Text"}]}
            """)!;
        Assert.Equal(new InstallerSwitch { Default = true }, config.DesktopShortcut);
        Assert.Equal(new InstallerSwitch { Default = false }, config.Autostart);
        Assert.Null(config.AutomaticUpdates);
        Assert.Equal([(".md", "Markdown-Notiz", true), (".txt", "Text", false)], config.FileTypes.Select(type => (type.Extension, type.Name, type.Default)));

        var empty = Read("{}")!;
        Assert.Equal((null, null, null, 0), (empty.DesktopShortcut, empty.Autostart, empty.AutomaticUpdates, empty.FileTypes.Count));
        Assert.Empty(Read("""{"fileTypes":null}""")!.FileTypes); // never a null list (InstallerOptions.DefaultsOf counts it)
        Assert.Equal(new InstallerSwitch { Default = false }, Read("""{"autostart":{}}""")!.Autostart);
        Assert.Equal(new InstallerSwitch { Default = true }, Read("""{"minimizeToTray":{"default":true}}""")!.MinimizeToTray);

        string[] refused =
        [
            "[]", "true", "\"installer\"",
            """{"autostart":true}""", """{"autostart":{"default":"true"}}""", """{"autostart":[]}""", """{"minimizeToTray":"yes"}""",
            """{"fileTypes":".md"}""", """{"fileTypes":[".md"]}""", """{"fileTypes":[{"name":"ohne Endung"}]}""",
            """{"fileTypes":[{"extension":"md"}]}""", """{"fileTypes":[{"extension":".m,d"}]}""", """{"fileTypes":[{"extension":".a b"}]}""",
            """{"fileTypes":[{"extension":".md","name":5}]}""", """{"fileTypes":[{"extension":".md","default":1}]}""",
            """{"fileTypes":[{"extension":".md"},{"extension":".Md"}]}""",
            "{\"fileTypes\":[" + string.Join(',', Enumerable.Range(0, StoreApi.MaxFileTypes + 1).Select(index => $"{{\"extension\":\".t{index}\"}}")) + "]}",
        ];
        Assert.All(refused, json => Assert.Null(Read(json)));
    }

    [Fact]
    public void A_package_pattern_that_runs_out_of_time_does_not_match()
    {
        Assert.True(ReleaseFeed.MatchesPersonalPattern("^ThixLabSetup\\.exe$", "ThixLabSetup.exe"));
        Assert.False(ReleaseFeed.MatchesPersonalPattern("^ThixLabSetup\\.exe$", "thixlabsetup.exe")); // ordinal
        Assert.False(ReleaseFeed.MatchesPersonalPattern("^(a+)+$", new string('a', 40) + "!.exe")); // 1 s, then no match instead of an exception
    }

    [Fact]
    public void Windows_on_ARM_asks_the_store_for_the_x64_build_and_other_systems_for_nothing()
    {
        Assert.Equal("win-x64", PersonalAppRules.StorePlatformOf("win-x64"));
        Assert.Equal("win-x64", PersonalAppRules.StorePlatformOf("win-arm64"));
        Assert.Equal("osx-arm64", PersonalAppRules.StorePlatformOf("osx-arm64"));
        Assert.Equal("osx-x64", PersonalAppRules.StorePlatformOf("osx-x64"));
        Assert.Null(PersonalAppRules.StorePlatformOf("linux-x64"));
        Assert.Contains(PersonalAppRules.StorePlatform, PersonalAppRules.Platforms); // the machine of the tests is one of them
    }

    [Fact]
    public async Task A_platform_the_store_does_not_know_is_named_as_such()
    {
        using var data = new TestData();
        await SignInAndFetchAsync();

        data.Store.UnknownPlatform = true;
        await CatalogService.RefreshAsync(manual: true);
        Assert.Equal(PersonalCatalogState.Unavailable, CatalogService.Status.State);
        Assert.Equal("Persönliche Apps gibt es für dieses System nicht.", CatalogService.Status.Message);

        await AppService.RefreshAsync();
        Assert.Equal("Persönliche Apps gibt es für dieses System nicht.", AppService.Get("thixlab").FeedError);
        Assert.Equal(["thixbeta", "thixlab"], PersonalShown()); // the cache counts on
    }

    [Fact]
    public async Task A_request_of_the_catalog_never_names_the_apps_of_another_account()
    {
        using var data = new TestData();
        await SignInAndFetchAsync();
        Assert.Empty(data.Store.KnownLogosSeen[0]); // the first catalog brings every logo

        await CatalogService.RefreshAsync(manual: true);
        Assert.Equal(["thixlab"], data.Store.KnownLogosSeen[^1].Keys); // the same account: its logo is not sent again
        await AppService.InstallAsync("thixlab");

        // another account on the same computer: neither Anna's apps nor her installed (retained) one are named
        await CloudService.DisconnectAsync();
        data.Cloud.AccountId = 8;
        await SignInAsync();
        await CatalogService.RefreshAsync(manual: true);
        Assert.Empty(data.Store.KnownLogosSeen[^1]);
        Assert.Equal(PersonalCatalogState.Ready, CatalogService.Status.State);
        Assert.True(File.Exists(CatalogService.LogoFile("thixlab"))); // its logo came along again
    }

    [Fact]
    public async Task A_passing_refusal_of_the_ticket_keeps_the_granted_apps()
    {
        Assert.Equal(PersonalCatalogState.NotSupported, CloudService.TicketRefusal(HttpStatusCode.NotFound));
        Assert.Equal(PersonalCatalogState.NotSupported, CloudService.TicketRefusal(HttpStatusCode.BadRequest));
        Assert.Equal(PersonalCatalogState.NotSupported, CloudService.TicketRefusal(HttpStatusCode.Forbidden));
        Assert.Equal(PersonalCatalogState.NotSupported, CloudService.TicketRefusal(HttpStatusCode.ServiceUnavailable));
        Assert.Equal(PersonalCatalogState.Unavailable, CloudService.TicketRefusal(HttpStatusCode.TooManyRequests));
        Assert.Equal(PersonalCatalogState.Unavailable, CloudService.TicketRefusal(HttpStatusCode.RequestTimeout));
        Assert.Equal(PersonalCatalogState.Unavailable, CloudService.TicketRefusal(HttpStatusCode.InternalServerError));
        Assert.Equal(PersonalCatalogState.Unavailable, CloudService.TicketRefusal(HttpStatusCode.BadGateway));

        using var data = new TestData();
        await SignInAndFetchAsync();
        foreach (var status in new[] { HttpStatusCode.TooManyRequests, HttpStatusCode.BadGateway })
        {
            data.Cloud.TicketFailure = status;
            CloudService.ForgetStoreTicket();
            await CatalogService.RefreshAsync(manual: true);
            await AppService.RefreshAsync();
            Assert.Equal(PersonalCatalogState.Unavailable, CatalogService.Status.State);
            Assert.Equal(AppAccess.Granted, AppService.Get("thixlab").Access);
            Assert.Equal(["thixbeta", "thixlab"], PersonalShown());
        }

        data.Cloud.TicketFailure = null;
        await CatalogService.RefreshAsync(manual: true);
        Assert.Equal(PersonalCatalogState.Ready, CatalogService.Status.State);
    }

    [Fact]
    public async Task A_MatCloud_trusted_later_is_taken_at_the_next_manual_refresh()
    {
        using var data = new TestData();
        data.Store.Trusted.Clear();
        await SignInAndFetchAsync();
        Assert.Equal(PersonalCatalogState.IssuerUntrusted, CatalogService.Status.State);
        Assert.Equal((1, 0), (data.Store.IssuerCalls, data.Store.CatalogCalls));

        // the owner pastes the entry of this MatCloud; "Jetzt abrufen" asks the list again at once
        data.Store.Trusted.Add(data.Cloud.TrustedEntry);
        await CatalogService.RefreshAsync(manual: true);
        Assert.Equal(PersonalCatalogState.Ready, CatalogService.Status.State);
        Assert.Equal((2, 1), (data.Store.IssuerCalls, data.Store.CatalogCalls));
    }

    [Fact]
    public async Task The_store_refusing_the_issuer_itself_is_named_and_the_list_is_asked_again()
    {
        var start = DateTimeOffset.UtcNow;
        try
        {
            AppClock.Pin(start);
            using var data = new TestData();
            await SignInAndFetchAsync();
            Assert.Equal(PersonalCatalogState.Ready, CatalogService.Status.State);
            var issuerCalls = data.Store.IssuerCalls;

            // the owner took this MatCloud out of trustedIssuers (§4.4): the list held still names it, the store answers 403 issuer_untrusted
            data.Store.Trusted.Clear();
            AppClock.Pin(start.AddMinutes(6));
            await CatalogService.RefreshAsync(); // automatic: the list of issuers is still held
            Assert.Equal(issuerCalls, data.Store.IssuerCalls);
            Assert.Equal(PersonalCatalogState.IssuerUntrusted, CatalogService.Status.State);
            Assert.Equal("Diese MatCloud ist für persönliche Apps nicht freigeschaltet.", CatalogService.Status.Message);

            // the list was dropped: the next call asks it again (and then sends no ticket at all)
            var tickets = data.Store.TicketsSeen.Count;
            AppClock.Pin(start.AddMinutes(12));
            await CatalogService.RefreshAsync();
            Assert.Equal(issuerCalls + 1, data.Store.IssuerCalls);
            Assert.Equal(tickets, data.Store.TicketsSeen.Count);
            Assert.Equal(PersonalCatalogState.IssuerUntrusted, CatalogService.Status.State);
        }
        finally
        {
            AppClock.Pin(null);
        }
    }

    [Fact]
    public async Task A_release_refused_for_the_issuer_drops_the_list_of_issuers()
    {
        using var data = new TestData();
        await SignInAndFetchAsync();
        var issuerCalls = data.Store.IssuerCalls;

        data.Store.Trusted.Clear();
        await AppService.RefreshAsync(); // the releases: the list held still names the issuer, the store refuses it
        Assert.Equal(Unreachable, AppService.Get("thixlab").FeedError);
        var afterRefusal = data.Store.IssuerCalls;
        Assert.True(afterRefusal <= issuerCalls + 1);

        var tickets = data.Store.TicketsSeen.Count;
        await AppService.RefreshAsync(); // the list is asked again and names it no more: no ticket goes to the store
        Assert.True(data.Store.IssuerCalls > afterRefusal);
        Assert.Equal(tickets, data.Store.TicketsSeen.Count);
    }

    [Fact]
    public async Task A_first_install_never_replaces_another_app_of_the_same_bundle_name()
    {
        using var data = new TestData();
        await SignInAndFetchAsync();
        var lab = AppService.Find("thixlab")!;

        // ThixLab.app is there, but it is another app: not detected, and Installieren leaves it alone
        data.System.Add(lab, "9.9.9");
        data.System.BundleIdentifiers["thixlab"] = "info.schmoldt.thixlab2";
        await AppService.DetectInstalledAsync();
        Assert.False(AppService.Get("thixlab").IsInstalled);

        var refused = await Assert.ThrowsAsync<BusinessException>(() => AppService.InstallAsync("thixlab"));
        Assert.Equal("Am Ziel liegt schon eine andere App namens ThixLab.app. ThixLab wird nicht installiert, damit sie nicht ersetzt wird.", refused.Message);
        Assert.Equal("9.9.9", data.System.Installed["thixlab"].VersionText);
        Assert.Empty(data.System.Setups);
    }

    [Fact]
    public void The_rules_which_installation_is_an_apps_own()
    {
        var builtIn = AppCatalog.Apps.First(app => app.Id == "thixclip");
        var personal = builtIn with
        {
            Id = "thixlab", Name = "ThixLab", Feed = FeedKind.Store, MacBundleName = "ThixLab.app", MacBundleId = "info.schmoldt.thixlab",
            WindowsMsiUpgradeCode = Guid.NewGuid(),
        };
        var msi = AppCatalog.Apps.FirstOrDefault(app => app.WindowsMsiUpgradeCode.HasValue);

        // Windows: a personal app only under HKCU, never through Windows Installer
        Assert.Equal([UninstallHive.CurrentUser], InstallInfo.UninstallHives(personal));
        Assert.Equal([UninstallHive.CurrentUser, UninstallHive.LocalMachine], InstallInfo.UninstallHives(builtIn));
        Assert.False(InstallInfo.UsesWindowsInstaller(personal));
        if (msi is not null)
        {
            Assert.True(InstallInfo.UsesWindowsInstaller(msi));
        }

        // macOS: a personal app only as the bundle with its own identifier
        var own = new Dictionary<string, string> { ["CFBundleIdentifier"] = "info.schmoldt.thixlab" };
        var other = new Dictionary<string, string> { ["CFBundleIdentifier"] = "info.schmoldt.thixlab2" };
        var none = new Dictionary<string, string>();
        Assert.True(InstallInfo.IsOwnBundle(personal, own));
        Assert.False(InstallInfo.IsOwnBundle(personal, other));
        Assert.False(InstallInfo.IsOwnBundle(personal, none));
        Assert.False(InstallInfo.IsOwnBundle(personal with { MacBundleId = null }, own));
        Assert.True(InstallInfo.IsOwnBundle(builtIn, other));

        // putting a bundle in place: the new one must be its own, a first install never replaces another one
        InstallInfo.CheckBundles(personal, own, null);
        InstallInfo.CheckBundles(personal, own, own);
        Assert.Throws<AppSystemException>(() => InstallInfo.CheckBundles(personal, other, null));
        Assert.Throws<AppSystemException>(() => InstallInfo.CheckBundles(personal, own, other));
        Assert.Throws<AppSystemException>(() => InstallInfo.CheckBundles(personal, own, none));
        InstallInfo.CheckBundles(builtIn, none, other);
    }
}
