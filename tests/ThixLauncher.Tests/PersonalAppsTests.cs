using ThixLauncher.Core.Business;
using ThixLauncher.Core.Infrastructure;
using ThixLauncher.Core.Models;

namespace ThixLauncher.Tests;

/// <summary>
/// Personal apps (docs/PERSONAL-APPS.md): the catalog of the signed-in account from the store, its cache, the ticket of MatCloud that goes
/// only to a store that trusts its issuer, the merge with the built-in apps, install / update / remove against the store, its signature and
/// its short-lived addresses, and the withdrawal – with MatCloud, the store and the computer in memory.
/// </summary>
public sealed class PersonalAppsTests
{
    private static Task SignInAsync() => CloudService.ConnectAsync(SampleCloud.Address, SampleCloud.UserName, SampleCloud.Password, "ANNA-PC");

    /// <summary>Signed in, the catalog fetched and the apps read (what the coordinator does after a sign-in).</summary>
    private static async Task SignInAndFetchAsync()
    {
        await SignInAsync();
        await CatalogService.RefreshAsync(manual: true);
        await AppService.RefreshAsync();
    }

    private static string[] PersonalShown() => AppService.Apps.Where(app => app.IsPersonal).Select(app => app.Id).ToArray();

    [Fact]
    public async Task After_the_sign_in_the_catalog_of_the_account_is_fetched_kept_and_merged()
    {
        using var data = new TestData();
        Assert.Equal(PersonalCatalogState.Off, CatalogService.Status.State);
        Assert.Equal("Melde dich an, um Apps zu sehen, die für dein Konto freigegeben sind.", CatalogService.Status.Message);
        await CatalogService.RefreshAsync(manual: true);
        Assert.Equal(0, data.Store.IssuerCalls + data.Store.CatalogCalls); // not signed in: nothing is asked

        await SignInAndFetchAsync();
        var status = CatalogService.Status;
        Assert.Equal((PersonalCatalogState.Ready, 2), (status.State, status.Count));
        Assert.Equal("2 persönliche Apps für dein Konto freigegeben.", status.Message);
        Assert.Equal(["thixbeta", "thixlab"], PersonalShown());
        Assert.Equal(AppCatalog.Apps, AppService.Apps.Take(AppCatalog.Apps.Count)); // the built-in apps first, in their order

        var lab = AppService.Get("thixlab");
        Assert.Equal((AppAccess.Granted, AppState.NotInstalled, "0.3.7-20261130"), (lab.Access, lab.State, lab.Latest?.Version.Text));
        Assert.Equal("", lab.Latest!.DownloadUrl);
        Assert.All(AppService.All().Where(each => !each.App.IsPersonal), each => Assert.Equal(AppAccess.Public, each.Access));

        // the cache and the logo: no ticket, no address in it
        var cacheFile = Path.Combine(AppPaths.DataDirectory, CatalogService.CacheFileName);
        var cache = await File.ReadAllTextAsync(cacheFile);
        Assert.Contains("\"thixlab\"", cache);
        Assert.DoesNotContain(data.Store.TicketsSeen[0], cache);
        Assert.DoesNotContain("githubusercontent", cache);
        Assert.True(File.Exists(CatalogService.LogoFile("thixlab")));
        Assert.Null(CatalogService.LogoFile("thixbeta"));

        // after a restart the cache is there again
        var before = CatalogService.KnownApps;
        CatalogService.ResetForTests();
        Assert.Empty(CatalogService.KnownApps);
        await CatalogService.LoadCacheAsync();
        Assert.Equal(before.Select(app => app.Id), CatalogService.KnownApps.Select(app => app.Id));
        Assert.Equal(before[1].LogoSha256, CatalogService.KnownApps[1].LogoSha256);

        // the next catalog: the logo the launcher has is not sent again, an unchanged entry stays the same instance
        var known = CatalogService.KnownApps;
        await CatalogService.RefreshAsync(manual: true);
        Assert.Same(known[1], CatalogService.KnownApps[1]);
        Assert.True(File.Exists(CatalogService.LogoFile("thixlab")));
    }

    [Fact]
    public async Task One_ticket_serves_the_catalog_and_every_release_and_a_refused_one_is_replaced_once()
    {
        using var data = new TestData();
        await SignInAndFetchAsync();
        Assert.Equal(1, data.Cloud.TicketsIssued);
        Assert.Equal(1, data.Store.IssuerCalls);
        Assert.Equal(1, data.Store.CatalogCalls);
        Assert.Equal(2, data.Store.ReleaseCalls);
        Assert.All(data.Store.ReleaseRequests, request => Assert.False(request.Download)); // the version query fetches no address

        // the store refuses the ticket: exactly one new one, and the catalog is read
        data.Store.RefuseNextTickets = 1;
        await CatalogService.RefreshAsync(manual: true);
        Assert.Equal(2, data.Cloud.TicketsIssued);
        Assert.Equal(PersonalCatalogState.Ready, CatalogService.Status.State);

        // refused again and again: one new ticket, then the store counts as not reachable
        data.Store.RefuseNextTickets = 5;
        await CatalogService.RefreshAsync(manual: true);
        Assert.Equal(3, data.Cloud.TicketsIssued);
        Assert.Equal(PersonalCatalogState.Unavailable, CatalogService.Status.State);
    }

    [Fact]
    public async Task A_MatCloud_the_store_does_not_trust_sends_nothing_to_the_store()
    {
        using var data = new TestData();
        data.Cloud.UntrustedIssuer = true;
        await SignInAndFetchAsync();

        var status = CatalogService.Status;
        Assert.Equal(PersonalCatalogState.IssuerUntrusted, status.State);
        Assert.Equal("Diese MatCloud ist für persönliche Apps nicht freigeschaltet.", status.Message);
        Assert.Equal(1, data.Store.IssuerCalls);
        Assert.Equal(0, data.Store.CatalogCalls + data.Store.ReleaseCalls);
        Assert.Empty(data.Store.TicketsSeen);
        Assert.Empty(PersonalShown());
    }

    [Fact]
    public async Task A_store_that_redirects_gets_the_ticket_once_and_never_again()
    {
        using var data = new TestData();
        data.Store.RedirectTo = "evil.example";
        await SignInAndFetchAsync();

        Assert.Equal(PersonalCatalogState.Unavailable, CatalogService.Status.State);
        Assert.Single(data.Store.TicketsSeen);

        // the ticket was dropped: the next call asks MatCloud for a new one
        data.Store.RedirectTo = null;
        await CatalogService.RefreshAsync(manual: true);
        Assert.Equal(2, data.Cloud.TicketsIssued);
        Assert.Equal(PersonalCatalogState.Ready, CatalogService.Status.State);
        Assert.NotEqual(data.Store.TicketsSeen[0], data.Store.TicketsSeen[1]);
    }

    [Fact]
    public async Task Answers_of_the_host_without_a_JSON_error_mean_not_reachable_never_withdrawn()
    {
        using var data = new TestData();
        await SignInAndFetchAsync();
        await AppService.InstallAsync("thixbeta");

        foreach (var disturb in new Action<bool>[] { on => data.Store.PlainText429 = on, on => data.Store.Bare404 = on })
        {
            disturb(true);
            await CatalogService.RefreshAsync(manual: true);
            Assert.Equal(PersonalCatalogState.Unavailable, CatalogService.Status.State);
            Assert.Equal("Der Store ist gerade nicht erreichbar.", CatalogService.Status.Message);
            await AppService.RefreshAsync();
            var lab = AppService.Get("thixlab");
            Assert.Equal(AppAccess.Granted, lab.Access);
            Assert.Equal("Der Store ist gerade nicht erreichbar – ThixLab kann später installiert werden.", lab.FeedError);
            Assert.Equal(AppAccess.Granted, AppService.Get("thixbeta").Access);
            disturb(false);
        }

        // the store is not set up: its own words
        data.Store.NotConfigured = true;
        CatalogService.ForgetIssuers();
        await CatalogService.RefreshAsync(manual: true);
        Assert.Equal("Persönliche Apps sind im Store noch nicht eingerichtet.", CatalogService.Status.Message);
        Assert.Equal(["thixbeta", "thixlab"], PersonalShown());
    }

    [Fact]
    public async Task A_personal_app_that_collides_with_a_built_in_app_is_dropped()
    {
        using var data = new TestData();
        foreach (var (name, change) in new (string, Action<SampleStoreApp>)[]
                 {
                     ("ThixEins", app => app.Id = "thixclip"),
                     ("ThixZwei", app => app.ShortName = "note"),
                     ("ThixDrei", app => app.WindowsUninstallKey = "ThixFred"),
                     ("ThixVier", app => app.MacBundleId = "info.schmoldt.thixwrite"),
                 })
        {
            var app = SampleStoreApp.Named(name, name.ToLowerInvariant()[4..], "", "apps", withLogo: false);
            change(app);
            data.Store.Apps.Add(app);
            data.Store.Grants.Add(app.Id);
        }

        await SignInAndFetchAsync();
        Assert.Equal(["thixbeta", "thixlab"], CatalogService.KnownApps.Select(app => app.Id));
        Assert.Equal(AppCatalog.Find("thixclip"), AppService.Find("thixclip"));
    }

    [Fact]
    public async Task The_installation_asks_the_store_for_the_address_right_before_the_download()
    {
        using var data = new TestData();
        await SignInAndFetchAsync();
        var releasesBefore = data.Store.ReleaseRequests.Count;

        var account = await AppService.InstallAsync("thixlab");
        Assert.Null(account); // ThixLab has no cloud app
        var lab = AppService.Get("thixlab");
        Assert.Equal(("0.3.7-20261130", AppState.Installed), (lab.Installed?.VersionText, lab.State));
        Assert.Equal([("thixlab", true)], data.Store.ReleaseRequests.Skip(releasesBefore));
        Assert.Equal(1, data.Store.Downloads);
        Assert.Equal(0, data.Store.DownloadsWithAuthorization);
        Assert.Equal(["--update"], data.System.Setups.Single().Setup.WindowsArguments);
        Assert.Equal(1, data.Cloud.TicketsIssued);
        Assert.False(Directory.Exists(Path.Combine(AppPaths.DownloadDirectory, "thixlab")));

        await AppService.LaunchAsync("thixlab");
        Assert.Equal(["thixlab"], data.System.Launched);
    }

    [Fact]
    public async Task A_package_that_does_not_fit_what_was_signed_is_never_installed_and_nothing_stays()
    {
        using var data = new TestData();
        await SignInAndFetchAsync();
        var cases = new (Action<bool> Set, string Message)[]
        {
            (on => data.Store.TamperedSha = on, "Die heruntergeladene Datei ist beschädigt (Prüfsumme stimmt nicht)."),
            (on => data.Store.UnsignedRelease = on, "Das Paket von ThixLab ist nicht richtig signiert und wird nicht installiert."),
            (on => data.Store.ForeignUrlHost = on, "Der Download von ThixLab wurde abgebrochen, weil er nicht zur Angabe des Stores passt."),
            (on => data.Store.OversizedDownload = on, "Der Download von ThixLab wurde abgebrochen, weil er nicht zur Angabe des Stores passt."),
            (on => ReleaseSignature.KeysForTests = on ? new Dictionary<string, (string X, string Y)>() : SampleStore.ReleaseKeys,
                "Das Paket von ThixLab ist nicht richtig signiert und wird nicht installiert."),
        };
        foreach (var (set, message) in cases)
        {
            set(true);
            var refused = await Assert.ThrowsAsync<BusinessException>(() => AppService.InstallAsync("thixlab"));
            Assert.Equal(message, refused.Message);
            Assert.False(AppService.Get("thixlab").IsInstalled);
            Assert.Empty(data.System.Setups);
            Assert.True(!Directory.Exists(AppPaths.DownloadDirectory) || Directory.GetFiles(AppPaths.DownloadDirectory, "*", SearchOption.AllDirectories).Length == 0);
            set(false);
        }

        // and a build without a valid signature is never offered as an update either
        await AppService.InstallAsync("thixlab");
        data.Store.Releases[("thixlab", AppVersion.Release)] = "0.3.8-20261201";
        data.Store.UnsignedRelease = true;
        await AppService.RefreshAsync();
        Assert.False(AppService.Get("thixlab").HasUpdate);
        Assert.Equal("Das Paket von ThixLab ist nicht richtig signiert und wird nicht installiert.", AppService.Get("thixlab").FeedError);
    }

    [Fact]
    public async Task An_address_that_ran_out_is_asked_for_once_more()
    {
        using var data = new TestData();
        await SignInAndFetchAsync();
        data.Store.ExpireNextDownloads = 1;

        await AppService.InstallAsync("thixlab");
        Assert.True(AppService.Get("thixlab").IsInstalled);
        Assert.Equal(2, data.Store.ReleaseRequests.Count(request => request.Download));
        Assert.Equal(2, data.Store.Downloads);

        // twice in a row: given up after the one retry
        data.Store.Releases[("thixlab", AppVersion.Release)] = "0.3.8-20261201";
        await AppService.RefreshAsync();
        data.Store.ExpireNextDownloads = 2;
        await Assert.ThrowsAsync<BusinessException>(() => AppService.InstallAsync("thixlab"));
        Assert.Equal("0.3.7-20261130", AppService.Get("thixlab").Installed?.VersionText);
    }

    [Fact]
    public async Task A_withdrawn_app_stays_installed_opens_and_can_be_removed_but_gets_no_update()
    {
        using var data = new TestData();
        await SignInAndFetchAsync();
        await AppService.InstallAsync("thixbeta");
        data.Store.Releases[("thixbeta", AppVersion.Release)] = "0.2.2-20261201";
        await AppService.RefreshAsync();
        Assert.True(AppService.Get("thixbeta").HasUpdate);

        data.Store.Revoke("thixbeta");
        await CatalogService.RefreshAsync(manual: true);
        await AppService.RefreshAsync();
        var beta = AppService.Get("thixbeta");
        Assert.Equal((AppAccess.NoLongerGranted, AppState.Installed, (AppRelease?)null), (beta.Access, beta.State, beta.Latest));
        Assert.Contains("thixbeta", PersonalShown());
        Assert.True(data.System.Installed.ContainsKey("thixbeta")); // nothing is removed unasked
        Assert.Equal("1 persönliche App für dein Konto freigegeben.", CatalogService.Status.Message);

        var update = await Assert.ThrowsAsync<BusinessException>(() => AppService.InstallAsync("thixbeta"));
        Assert.Equal("ThixBeta ist für dein Konto nicht mehr freigegeben.", update.Message);
        await AppService.LaunchAsync("thixbeta");
        Assert.Equal(["thixbeta"], data.System.Launched);

        await AppService.UninstallAsync("thixbeta");
        Assert.DoesNotContain("thixbeta", PersonalShown());
        Assert.DoesNotContain(CatalogService.KnownApps, app => app.Id == "thixbeta");
        Assert.DoesNotContain("thixbeta", await File.ReadAllTextAsync(Path.Combine(AppPaths.DataDirectory, CatalogService.CacheFileName)));
    }

    [Fact]
    public async Task The_answer_app_not_available_withdraws_at_once_without_waiting_for_the_catalog()
    {
        using var data = new TestData();
        await SignInAndFetchAsync();
        await AppService.InstallAsync("thixbeta");

        data.Store.Revoke("thixbeta");
        await AppService.RefreshAsync();
        var beta = AppService.Get("thixbeta");
        Assert.Equal((AppAccess.NoLongerGranted, (string?)null, false), (beta.Access, beta.FeedError, beta.HasUpdate));
        Assert.True(beta.IsInstalled);
    }

    [Fact]
    public async Task Signed_out_only_the_installed_personal_apps_are_shown_unverified()
    {
        using var data = new TestData();
        await SignInAndFetchAsync();
        await AppService.InstallAsync("thixlab");

        await CloudService.DisconnectAsync();
        await CatalogService.RefreshAsync(manual: true);
        Assert.Equal(["thixlab"], PersonalShown());
        Assert.Equal(AppAccess.Unverified, AppService.Get("thixlab").Access);
        Assert.Null(AppService.Get("thixlab").Latest);
        Assert.Equal("Für ThixBeta bitte zuerst bei der MatCloud anmelden.",
            (await Assert.ThrowsAsync<BusinessException>(() => AppService.InstallAsync("thixbeta"))).Message);

        // after a restart, still signed out: the cached app is found and shown
        CatalogService.ResetForTests();
        AppService.ResetForTests();
        await CatalogService.LoadCacheAsync();
        await AppService.DetectInstalledAsync();
        await WaitUntilAsync(() => PersonalShown().SequenceEqual(["thixlab"]));
        Assert.True(AppService.Get("thixlab").IsInstalled);
        Assert.Equal(AppAccess.Unverified, AppService.Get("thixlab").Access);

        // the uninstall works signed out too
        await AppService.UninstallAsync("thixlab");
        Assert.Empty(PersonalShown());
    }

    [Fact]
    public async Task Another_account_with_the_same_user_name_inherits_nothing()
    {
        using var data = new TestData();
        await SignInAndFetchAsync();
        await AppService.InstallAsync("thixlab");

        // signed in again as another account (a new device, another id at MatCloud) – before its first catalog
        await CloudService.DisconnectAsync();
        data.Cloud.AccountId = 8;
        data.Store.Revoke("thixlab");
        await SignInAsync();
        Assert.Equal(AppAccess.Unverified, AppService.Get("thixlab").Access);
        Assert.Equal(["thixlab"], PersonalShown());

        // its catalog: the old apps are kept only while installed, and the installed one is no longer granted to this account
        await CatalogService.RefreshAsync(manual: true);
        await AppService.RefreshAsync();
        Assert.Equal(AppAccess.NoLongerGranted, AppService.Get("thixlab").Access);
        Assert.Equal(AppAccess.Granted, AppService.Get("thixbeta").Access);
        Assert.Equal(1, CatalogService.Status.Count);
    }

    [Fact]
    public async Task Without_the_store_the_cache_counts_and_an_older_MatCloud_is_named()
    {
        using var data = new TestData();
        await SignInAndFetchAsync();

        data.Store.IsReachable = false;
        await CatalogService.RefreshAsync(manual: true);
        var status = CatalogService.Status;
        Assert.Equal((PersonalCatalogState.Unavailable, 2), (status.State, status.Count));
        Assert.NotNull(status.FetchedAt);
        Assert.Equal(["thixbeta", "thixlab"], PersonalShown());
        Assert.Equal(AppAccess.Granted, AppService.Get("thixlab").Access);
        Assert.Equal("Der Store ist gerade nicht erreichbar – ThixLab kann später installiert werden.",
            (await Assert.ThrowsAsync<BusinessException>(() => AppService.InstallAsync("thixlab"))).Message);

        data.Store.IsReachable = true;
        data.Cloud.TicketsSupported = false;
        CloudService.ForgetStoreTicket();
        await CatalogService.RefreshAsync(manual: true);
        Assert.Equal(PersonalCatalogState.NotSupported, CatalogService.Status.State);
        Assert.Equal("Diese MatCloud kennt persönliche Apps noch nicht.", CatalogService.Status.Message);
        Assert.Empty(PersonalShown());
    }

    [Fact]
    public async Task Updating_all_and_the_automatic_updates_leave_apps_out_that_are_not_granted()
    {
        using var data = new TestData();
        await SignInAndFetchAsync();
        await AppService.InstallAsync("thixlab");
        await AppService.InstallAsync("thixbeta");
        data.Store.Releases[("thixlab", AppVersion.Release)] = "0.3.8-20261201";
        data.Store.Releases[("thixbeta", AppVersion.Release)] = "0.2.2-20261201";
        data.Store.Revoke("thixbeta");
        await CatalogService.RefreshAsync(manual: true);
        await AppService.RefreshAsync();

        var report = await AppService.UpdateAllAsync(quietOnly: true);
        Assert.Contains("ThixLab", report.Updated);
        Assert.DoesNotContain("ThixBeta", report.Updated);
        Assert.Equal("0.2.1-20261120", AppService.Get("thixbeta").Installed?.VersionText);

        // signed out: nobody can tell – no update either
        data.Store.Releases[("thixlab", AppVersion.Release)] = "0.3.9-20261202";
        await CloudService.DisconnectAsync();
        await CatalogService.RefreshAsync(manual: true);
        await AppService.RefreshAsync();
        Assert.False(AppService.Get("thixlab").HasUpdate);
        Assert.DoesNotContain("ThixLab", (await AppService.UpdateAllAsync(quietOnly: false)).Updated);
        Assert.Equal("0.3.8-20261201", AppService.Get("thixlab").Installed?.VersionText);
    }

    [Fact]
    public async Task The_store_page_never_asks_GitHub_for_a_personal_app()
    {
        using var data = new TestData();
        await SignInAndFetchAsync();
        var lab = AppService.Find("thixlab")!;
        Assert.Null(await StoreService.PictureAsync(lab, new AppScreenshot("main-light.png", "x"), dark: false));
        Assert.Empty(await StoreService.ChangesAsync(lab));
        Assert.Equal("", StoreService.ChangesPage(lab));
        Assert.DoesNotContain(data.GitHub.Requests, url => url.Contains("thixlab", StringComparison.OrdinalIgnoreCase) || url.Contains("ThixLab", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_personal_app_is_found_only_as_a_per_user_installation_with_its_own_bundle_identifier()
    {
        using var data = new TestData();
        await SignInAndFetchAsync();
        await AppService.InstallAsync("thixlab");

        data.System.MachineWide.Add("thixlab");
        await AppService.DetectInstalledAsync();
        Assert.False(AppService.Get("thixlab").IsInstalled);

        data.System.MachineWide.Clear();
        data.System.BundleIdentifiers["thixlab"] = "com.example.other";
        await AppService.DetectInstalledAsync();
        Assert.False(AppService.Get("thixlab").IsInstalled);

        data.System.BundleIdentifiers["thixlab"] = "info.schmoldt.thixlab";
        await AppService.DetectInstalledAsync();
        Assert.True(AppService.Get("thixlab").IsInstalled);
    }

    [Fact]
    public async Task The_policy_DisableCloud_turns_the_personal_apps_off()
    {
        using var data = new TestData();
        await SignInAndFetchAsync();
        await AppService.InstallAsync("thixlab");
        data.Policies.Add("DisableCloud");

        await CatalogService.RefreshAsync(manual: true);
        Assert.Equal(PersonalCatalogState.Off, CatalogService.Status.State);
        Assert.Equal(["thixlab"], PersonalShown());
        Assert.Equal(AppAccess.Unverified, AppService.Get("thixlab").Access);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var round = 0; round < 200 && !condition(); round++)
        {
            await Task.Delay(20);
        }

        Assert.True(condition());
    }
}
