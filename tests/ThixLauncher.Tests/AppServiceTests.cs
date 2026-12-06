using System.Net;
using ThixLauncher.Core.Business;
using ThixLauncher.Core.Infrastructure;
using ThixLauncher.Core.Models;

namespace ThixLauncher.Tests;

/// <summary>
/// The business layer of the apps against GitHub and a computer in memory: the feeds, installing, updating, removing and
/// starting, and what it refuses (policy, state, a package without or with a wrong checksum).
/// </summary>
public sealed class AppServiceTests
{
    [Fact]
    public async Task The_feeds_name_the_newest_build_of_each_app_with_its_checksum()
    {
        using var data = new TestData();
        await AppService.RefreshAsync();

        var clip = AppService.Get("thixclip");
        Assert.Equal("0.1.12-20261115", clip.Latest!.Version.Text);
        Assert.Equal(12, clip.Latest.Version.BuildNumber);
        Assert.Equal(64, clip.Latest.Sha256!.Length);
        Assert.Contains("/releases/download/release-channel/", clip.Latest.DownloadUrl);

        var note = AppService.Get("thixnote");
        Assert.Equal("1.1.1-20261116", note.Latest!.Version.Text);
        Assert.Matches(@"^ThixNote(Setup\.exe|-macOS-(arm64|x64)\.zip)$", note.Latest.PackageFile);
        Assert.Contains("/releases/download/release-channel/", note.Latest.DownloadUrl);
        Assert.Equal(64, note.Latest.Sha256!.Length);
        Assert.Equal(AppState.NotInstalled, note.State);
        Assert.NotNull(AppService.LastRefresh);
    }

    [Fact]
    public async Task The_nightly_channel_offers_the_nightly_builds()
    {
        using var data = new TestData();
        SettingsService.Update(settings => settings with { AppChannel = AppChannel.Nightly });
        await AppService.RefreshAsync();

        Assert.Equal("nightly-14-20261116", AppService.Get("thixclip").Latest!.Version.Text);
        Assert.Equal("nightly-5-20261116", AppService.Get("thixnote").Latest!.Version.Text);
        Assert.Contains(data.GitHub.Requests, url => url.Contains("/nightly-channel/thixclip-update.json"));
    }

    [Theory]
    [InlineData("release", "win-x64", "ThixShot-win-x64.msi", "0.2.7-20261122", 7)]
    [InlineData("release", "osx-arm64", "ThixShot-osx-arm64.zip", "0.2.7-20261122", 7)]
    [InlineData("release", "osx-x64", "ThixShot-osx-x64.zip", "0.2.7-20261122", 7)]
    [InlineData("nightly", "win-x64", "ThixShot-win-x64.msi", "nightly-8-20261122", 8)]
    [InlineData("nightly", "osx-arm64", "ThixShot-osx-arm64.zip", "nightly-8-20261122", 8)]
    [InlineData("nightly", "osx-x64", "ThixShot-osx-x64.zip", "nightly-8-20261122", 8)]
    public async Task ThixShot_channel_manifests_offer_checked_packages_without_setup_fields_or_publication_date(
        string channel, string platform, string file, string version, int build)
    {
        using var data = new TestData();
        var shot = AppCatalog.Find("thixshot")!;
        var release = Assert.IsType<AppRelease>(await ReleaseFeed.LatestAsync(shot, channel, platform, CancellationToken.None));
        Assert.Equal(version, release.Version.Text);
        Assert.Equal(channel, release.Version.Channel);
        Assert.Equal(build, release.Version.BuildNumber);
        Assert.Equal(file, release.PackageFile);
        var root = $"https://github.com/Real-TTX/ThixShot/releases/download/{channel}-channel";
        Assert.Equal(root + "/thixshot-update.json", Assert.Single(data.GitHub.Requests));
        Assert.Equal(root + "/" + file, release.DownloadUrl);
        Assert.Null(release.PublishedAt);
        Assert.Null(release.Installer);
        var download = Path.Combine(data.Folder, file);
        await ReleaseFeed.DownloadAsync(release.DownloadUrl, download, release.Sha256!, null, CancellationToken.None);
        Assert.Equal(("thixshot", version), SampleGitHub.ReadPackage(download));
    }

    [Fact]
    public async Task After_a_change_of_the_channel_the_old_builds_no_longer_count()
    {
        using var data = new TestData();
        data.System.Add(AppCatalog.Find("thixclip")!, "0.1.9-20261110");
        await AppService.RefreshAsync();
        Assert.True(AppService.Get("thixclip").HasUpdate);

        SettingsService.Update(settings => settings with { AppChannel = AppChannel.Nightly });
        Assert.Null(AppService.Get("thixclip").Latest);
        Assert.Equal(AppState.Installed, AppService.Get("thixclip").State);
    }

    [Fact]
    public async Task A_feed_that_fails_keeps_its_last_answer_and_names_the_problem()
    {
        using var data = new TestData();
        await AppService.RefreshAsync();
        data.GitHub.FailWith = HttpStatusCode.Forbidden;
        await AppService.RefreshAsync();

        var note = AppService.Get("thixnote");
        Assert.Equal("1.1.1-20261116", note.Latest!.Version.Text);
        Assert.Contains("Limit", note.FeedError);
    }

    [Fact]
    public async Task A_channel_without_builds_offers_nothing_to_install()
    {
        using var data = new TestData();
        data.GitHub.Versions.Remove(("thixnote", AppVersion.Release));
        await AppService.RefreshAsync();

        var note = AppService.Get("thixnote");
        Assert.Null(note.Latest);
        Assert.Null(note.FeedError);
        var refused = await Assert.ThrowsAsync<BusinessException>(() => AppService.InstallAsync("thixnote"));
        Assert.Contains("noch keinen Build", refused.Message);
    }

    [Fact]
    public async Task Installing_downloads_checks_and_installs_the_newest_build()
    {
        using var data = new TestData();
        await AppService.RefreshAsync();
        var states = new List<AppState>();
        AppService.Changed += Record;
        try
        {
            await AppService.InstallAsync("thixclip");
        }
        finally
        {
            AppService.Changed -= Record;
        }

        var clip = AppService.Get("thixclip");
        Assert.Equal(AppState.Installed, clip.State);
        Assert.Equal("0.1.12-20261115", clip.Installed!.VersionText);
        Assert.Contains(AppState.Installing, states);
        Assert.Contains(data.GitHub.Requests, url => url.EndsWith("/release-channel/" + clip.Latest!.PackageFile, StringComparison.Ordinal));
        Assert.False(Directory.Exists(Path.Combine(AppPaths.DownloadDirectory, "thixclip")), "the package is deleted after the installation");

        void Record(object? sender, EventArgs e) => states.Add(AppService.Get("thixclip").State);
    }

    [Fact]
    public async Task An_installed_app_with_a_newer_build_is_updated()
    {
        using var data = new TestData();
        data.System.Add(AppCatalog.Find("thixnote")!, "1.0.1-20261115");
        await AppService.RefreshAsync();
        Assert.Equal(AppState.UpdateAvailable, AppService.Get("thixnote").State);
        Assert.Equal(1, AppService.Count(AppFilter.Updates));

        await AppService.InstallAsync("thixnote");
        Assert.Equal("1.1.1-20261116", AppService.Get("thixnote").Installed!.VersionText);
        Assert.Equal(0, AppService.Count(AppFilter.Updates));

        var refused = await Assert.ThrowsAsync<BusinessException>(() => AppService.InstallAsync("thixnote"));
        Assert.Contains("schon aktuell", refused.Message);
    }

    [Fact]
    public async Task A_damaged_download_is_not_installed()
    {
        using var data = new TestData();
        data.GitHub.BreakChecksums = true;
        await AppService.RefreshAsync();

        var refused = await Assert.ThrowsAsync<BusinessException>(() => AppService.InstallAsync("thixclip"));
        Assert.Contains("Prüfsumme", refused.Message);
        Assert.False(AppService.Get("thixclip").IsInstalled);
        Assert.False(AppService.Get("thixclip").IsBusy);
        Assert.Contains(Log.Recent(40), line => line.Contains("WARN  thixclip was not installed or updated: " + refused.Message, StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_launchers_own_update_pauses_the_apps_only_when_nothing_runs_and_a_paused_action_is_refused_with_a_sentence()
    {
        using var data = new TestData();
        data.System.Add(AppCatalog.Find("thixclip")!, "0.1.9-20261110");
        await AppService.RefreshAsync();

        // an install runs: no pause – ending the launcher now would cut it off
        data.System.Hold = new TaskCompletionSource();
        var installing = AppService.InstallAsync("thixfred");
        await WaitUntil(() => AppService.Get("thixfred").IsBusy);
        Assert.False(AppService.TryPauseActions());
        data.System.Hold.TrySetResult();
        await installing;
        Assert.True(AppService.Get("thixfred").IsInstalled);

        // nothing runs: paused; every new action is refused with a sentence the user sees, the apps stay as they are
        Assert.True(AppService.TryPauseActions());
        var install = await Assert.ThrowsAsync<BusinessException>(() => AppService.InstallAsync("thixnote"));
        Assert.Equal("ThixLauncher wird gerade aktualisiert und startet gleich neu – bitte danach noch einmal.", install.Message);
        await Assert.ThrowsAsync<BusinessException>(() => AppService.UninstallAsync("thixfred"));
        await Assert.ThrowsAsync<BusinessException>(() => AppService.UpdateAllAsync(quietOnly: false));
        Assert.Throws<BusinessException>(AppService.EnsureActionsAllowed);
        Assert.False(AppService.Get("thixnote").IsInstalled);
        Assert.True(AppService.Get("thixfred").IsInstalled);
        Assert.Equal("0.1.9-20261110", AppService.Get("thixclip").Installed!.VersionText);

        // the update did not start: the apps can be changed again
        AppService.ResumeActions();
        await AppService.InstallAsync("thixnote");
        Assert.True(AppService.Get("thixnote").IsInstalled);
    }

    [Fact]
    public async Task A_refusal_before_the_download_is_in_the_log_too()
    {
        using var data = new TestData();
        data.System.Add(AppCatalog.Find("thixfred")!, "0.1.1-20261117");
        await AppService.RefreshAsync();

        var refused = await Assert.ThrowsAsync<BusinessException>(() => AppService.InstallAsync("thixfred"));
        Assert.Contains("schon aktuell", refused.Message);
        Assert.Contains(Log.Recent(40), line => line.Contains("WARN  thixfred was not installed or updated: " + refused.Message, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_build_published_after_the_last_refresh_is_installed_instead_of_refused_as_damaged()
    {
        using var data = new TestData();
        await AppService.RefreshAsync();
        Assert.Equal("0.1.12-20261115", AppService.Get("thixclip").Latest!.Version.Text);

        // the rolling release channel holds the next build now – its package under the same address as the one before
        data.GitHub.Versions[("thixclip", AppVersion.Release)] = "0.1.13-20261206";
        await AppService.InstallAsync("thixclip");

        var clip = AppService.Get("thixclip");
        Assert.Equal("0.1.13-20261206", clip.Installed!.VersionText);
        Assert.Equal("0.1.13-20261206", clip.Latest!.Version.Text);
        Assert.Equal(AppState.Installed, clip.State);
    }

    [Fact]
    public async Task A_build_published_during_the_download_is_downloaded_once_more_with_its_manifest()
    {
        using var data = new TestData();
        await AppService.RefreshAsync();
        var published = false;
        data.GitHub.BeforeAnswer = url =>
        {
            // the package (ThixClipSetup.exe, ThixClip-macOS-…) is replaced right when it is asked for, after its manifest was read
            if (!published && url.Contains("/release-channel/ThixClip", StringComparison.Ordinal))
            {
                published = true;
                data.GitHub.Versions[("thixclip", AppVersion.Release)] = "0.1.13-20261206";
            }
        };

        await AppService.InstallAsync("thixclip");

        Assert.Equal("0.1.13-20261206", AppService.Get("thixclip").Installed!.VersionText);
        Assert.Equal(2, data.GitHub.Requests.Count(url => url.Contains("/release-channel/ThixClip", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task A_package_without_a_checksum_is_never_installed()
    {
        using var data = new TestData();
        data.GitHub.OmitDigests = true;
        await AppService.RefreshAsync();

        var refused = await Assert.ThrowsAsync<BusinessException>(() => AppService.InstallAsync("thixnote"));
        Assert.Contains("keine Prüfsumme", refused.Message);
        Assert.DoesNotContain(data.GitHub.Requests, url => !url.EndsWith(".json", StringComparison.Ordinal) && url.Contains("/releases/download/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task One_action_per_app_at_a_time()
    {
        using var data = new TestData();
        await AppService.RefreshAsync();
        data.System.Hold = new TaskCompletionSource();
        var first = AppService.InstallAsync("thixclip");
        await WaitUntil(() => AppService.Get("thixclip").State == AppState.Installing && data.GitHub.Requests.Count >= 3);

        Assert.True(AppService.Get("thixclip").IsBusy);
        Assert.False(AppService.Get("thixclip").CanLaunch);
        var second = await Assert.ThrowsAsync<BusinessException>(() => AppService.InstallAsync("thixclip"));
        Assert.Contains("gerade geändert", second.Message);

        data.System.Hold.SetResult();
        await first;
        Assert.Equal(AppState.Installed, AppService.Get("thixclip").State);
    }

    [Fact]
    public async Task Removing_takes_the_app_away_and_starting_needs_it_installed()
    {
        using var data = new TestData();
        data.System.Add(AppCatalog.Find("thixclip")!, "0.1.12-20261115");
        await AppService.RefreshAsync();

        await AppService.LaunchAsync("thixclip");
        Assert.Equal(["thixclip"], data.System.Launched);

        await AppService.UninstallAsync("thixclip");
        Assert.False(AppService.Get("thixclip").IsInstalled);
        Assert.Contains("nicht installiert", (await Assert.ThrowsAsync<BusinessException>(() => AppService.LaunchAsync("thixclip"))).Message);
        Assert.Contains("nicht installiert", (await Assert.ThrowsAsync<BusinessException>(() => AppService.UninstallAsync("thixclip"))).Message);
    }

    [Fact]
    public async Task The_policy_DisableAppChanges_allows_starting_but_no_changes()
    {
        using var data = new TestData();
        data.System.Add(AppCatalog.Find("thixclip")!, "0.1.9-20261110");
        data.Policies.Add("DisableAppChanges");
        await AppService.RefreshAsync();

        Assert.Contains("DisableAppChanges", (await Assert.ThrowsAsync<BusinessException>(() => AppService.InstallAsync("thixnote"))).Message);
        Assert.Contains("DisableAppChanges", (await Assert.ThrowsAsync<BusinessException>(() => AppService.InstallAsync("thixclip"))).Message);
        Assert.Contains("DisableAppChanges", (await Assert.ThrowsAsync<BusinessException>(() => AppService.UninstallAsync("thixclip"))).Message);
        Assert.Contains("DisableAppChanges", (await Assert.ThrowsAsync<BusinessException>(() => AppService.UpdateAllAsync(quietOnly: true))).Message);
        await AppService.LaunchAsync("thixclip");
        Assert.Equal(["thixclip"], data.System.Launched);
        Assert.Equal("0.1.9-20261110", AppService.Get("thixclip").Installed!.VersionText);
    }

    [Fact]
    public async Task Updating_all_leaves_out_the_setups_that_ask_when_nobody_is_there()
    {
        using var data = new TestData();
        data.System.Add(AppCatalog.Find("thixclip")!, "0.1.9-20261110");
        data.System.Add(AppCatalog.Find("thixnote")!, "1.0.1-20261115");
        await AppService.RefreshAsync();

        var report = await AppService.UpdateAllAsync(quietOnly: true);
        Assert.Contains("ThixClip", report.Updated);
        Assert.Equal(AppCatalog.Find("thixnote")!.InstallsQuietly, report.Updated.Contains("ThixNote"));
        Assert.Empty(report.Failed);
        Assert.Equal("0.1.12-20261115", AppService.Get("thixclip").Installed!.VersionText);
    }

    [Fact]
    public async Task The_list_searches_filters_and_sorts()
    {
        using var data = new TestData();
        data.System.Add(AppCatalog.Find("thixnote")!, "1.0.1-20261115");
        await AppService.RefreshAsync();

        Assert.Equal(["KommasKorrektus", "ThixBar", "ThixBill", "ThixCalc", "ThixCalendar", "ThixCleaner", "ThixClip", "ThixContacts", "ThixData", "ThixDock", "ThixFlash", "ThixFred", "ThixGate", "ThixGlide", "ThixMail", "ThixNote", "ThixPaper", "ThixPdf", "ThixPhoto", "ThixScribe", "ThixSense", "ThixShot", "ThixShow", "ThixSpace", "ThixSync", "ThixTunnel", "ThixWrite"], Names(new AppQuery()));
        Assert.Equal(["ThixNote", "KommasKorrektus", "ThixBar", "ThixBill", "ThixCalc", "ThixCalendar", "ThixCleaner", "ThixClip", "ThixContacts", "ThixData", "ThixDock", "ThixFlash", "ThixFred", "ThixGate", "ThixGlide", "ThixMail", "ThixPaper", "ThixPdf", "ThixPhoto", "ThixScribe", "ThixSense", "ThixShot", "ThixShow", "ThixSpace", "ThixSync", "ThixTunnel", "ThixWrite"], Names(new AppQuery(Sort: AppSort.State)));
        Assert.Equal(["ThixNote"], Names(new AppQuery(Filter: AppFilter.Installed)));
        Assert.Equal(["ThixNote"], Names(new AppQuery(Filter: AppFilter.Updates)));
        Assert.Equal(["KommasKorrektus", "ThixBar", "ThixBill", "ThixCalc", "ThixCalendar", "ThixCleaner", "ThixClip", "ThixContacts", "ThixData", "ThixDock", "ThixFlash", "ThixFred", "ThixGate", "ThixGlide", "ThixMail", "ThixPaper", "ThixPdf", "ThixPhoto", "ThixScribe", "ThixSense", "ThixShot", "ThixShow", "ThixSpace", "ThixSync", "ThixTunnel", "ThixWrite"], Names(new AppQuery(Filter: AppFilter.NotInstalled)));
        // ThixDock opens a terminal in a container
        Assert.Equal(["ThixDock", "ThixFred", "ThixGate"], Names(new AppQuery("terminal")));
        Assert.Equal(["ThixShot"], Names(new AppQuery("screenshot")));
        // ThixDock reaches further engines over SSH, ThixFlash switches SSH on for a Raspberry Pi
        Assert.Equal(["ThixDock", "ThixFlash", "ThixGate", "ThixTunnel"], Names(new AppQuery("ssh")));
        Assert.Equal(["ThixGate"], Names(new AppQuery("remote desktop")));
        // ThixGate shares the clipboard with a remote desktop, ThixGlide takes it to the computer the mouse glides to
        Assert.Equal(["ThixClip", "ThixGate", "ThixGlide"], Names(new AppQuery("zwischenablage")));
        Assert.Equal(["ThixNote"], Names(new AppQuery("markdown")));
        Assert.Equal(["ThixDock"], Names(new AppQuery("docker")));
        Assert.Equal(["ThixDock"], Names(new AppQuery("compose")));
        Assert.Equal(["ThixScribe"], Names(new AppQuery("roman")));
        Assert.Equal(["ThixScribe"], Names(new AppQuery("normseite")));
        // ThixMail shows the calendar of the account too
        Assert.Equal(["ThixCalendar", "ThixMail"], Names(new AppQuery("kalender")));
        Assert.Equal(["ThixPaper", "ThixWrite"], Names(new AppQuery("dokument")));
        // ThixData keeps its records in tables too
        Assert.Equal(["ThixCalc", "ThixData"], Names(new AppQuery("tabellen")));
        Assert.Equal(["ThixShow"], Names(new AppQuery("präsentation")));
        Assert.Equal(["ThixShow"], Names(new AppQuery("powerpoint")));
        Assert.Equal(["ThixShow"], Names(new AppQuery("folien")));
        Assert.Equal(["ThixShow"], Names(new AppQuery("pptx")));
        Assert.Equal(["ThixContacts"], Names(new AppQuery("kontakte")));
        Assert.Equal(["ThixContacts"], Names(new AppQuery("adressbuch")));
        Assert.Equal(["ThixContacts"], Names(new AppQuery("vcard")));
        Assert.Equal(["ThixMail"], Names(new AppQuery("e-mail")));
        Assert.Equal(["ThixMail"], Names(new AppQuery("imap")));
        Assert.Equal(["ThixMail"], Names(new AppQuery("smtp")));
        Assert.Equal(["ThixCleaner"], Names(new AppQuery("cookies")));
        Assert.Equal(["ThixCleaner"], Names(new AppQuery("rückgängig")));
        Assert.Equal(["ThixBar"], Names(new AppQuery("UniFi")));
        Assert.Equal(["ThixBill"], Names(new AppQuery("ZUGFeRD")));
        Assert.Equal(["ThixData"], Names(new AppQuery("SQLite")));
        Assert.Equal(["ThixGlide"], Names(new AppQuery("Tastatur")));

        static List<string> Names(AppQuery query) => AppService.Query(query).Select(status => status.App.Name).ToList();
    }

    [Fact]
    public async Task Two_apps_of_one_repository_each_get_their_own_manifest_and_package()
    {
        using var data = new TestData();
        var write = OfficeApp("thixwrite", "ThixWrite");
        var calc = OfficeApp("thixcalc", "ThixCalc");
        var github = new SampleGitHub([write, calc]);
        github.Versions[("thixwrite", AppVersion.Release)] = "0.1.4-20261119";
        github.Versions[("thixcalc", AppVersion.Release)] = "0.2.7-20261118";
        github.Versions[("thixcalc", AppVersion.Nightly)] = "nightly-9-20261119";
        ReleaseFeed.HandlerForTests = github;

        var writeRelease = (await ReleaseFeed.LatestAsync(write, AppVersion.Release, "win-x64", CancellationToken.None))!;
        var calcRelease = (await ReleaseFeed.LatestAsync(calc, AppVersion.Release, "osx-arm64", CancellationToken.None))!;
        Assert.Equal("0.1.4-20261119", writeRelease.Version.Text);
        Assert.Equal("ThixWriteSetup.exe", writeRelease.PackageFile);
        Assert.Equal("https://github.com/Real-TTX/ThixOffice/releases/download/release-channel/ThixWriteSetup.exe", writeRelease.DownloadUrl);
        Assert.Equal("0.2.7-20261118", calcRelease.Version.Text);
        Assert.Equal("ThixCalc-macOS-arm64.zip", calcRelease.PackageFile);
        Assert.Contains(github.Requests, url => url.EndsWith("/release-channel/thixwrite-update.json", StringComparison.Ordinal));
        Assert.Contains(github.Requests, url => url.EndsWith("/release-channel/thixcalc-update.json", StringComparison.Ordinal));

        // the nightly of one app is not the nightly of the other
        Assert.Null(await ReleaseFeed.LatestAsync(write, AppVersion.Nightly, "win-x64", CancellationToken.None));
        Assert.Equal("nightly-9-20261119", (await ReleaseFeed.LatestAsync(calc, AppVersion.Nightly, "win-x64", CancellationToken.None))!.Version.Text);

        // each package is the one of its app, and its checksum fits
        foreach (var (app, release) in new[] { (write, writeRelease), (calc, calcRelease) })
        {
            var file = Path.Combine(data.Folder, release.PackageFile);
            await ReleaseFeed.DownloadAsync(release.DownloadUrl, file, release.Sha256!, null, CancellationToken.None);
            Assert.Equal((app.Id, release.Version.Text), SampleGitHub.ReadPackage(file));
        }
    }

    [Fact]
    public async Task An_app_with_single_releases_is_read_from_the_release_list_of_its_repository()
    {
        using var data = new TestData();
        var app = OfficeApp("thixwrite", "ThixWrite") with
        {
            Repository = "Real-TTX/ThixWrite",
            Feed = FeedKind.GitHubReleases,
            PackagePatterns = new Dictionary<string, string>
            {
                ["win-x64"] = @"^ThixWrite-Setup-.+-win-x64\.exe$",
                ["osx-arm64"] = @"^ThixWrite-.+-osx-arm64-portable\.zip$",
                ["osx-x64"] = @"^ThixWrite-.+-osx-x64-portable\.zip$",
            },
        };
        var github = new SampleGitHub([app]);
        github.Versions[("thixwrite", AppVersion.Release)] = "0.1.4-20261119";
        ReleaseFeed.HandlerForTests = github;

        var release = (await ReleaseFeed.LatestAsync(app, AppVersion.Release, "win-x64", CancellationToken.None))!;
        Assert.Equal("ThixWrite-Setup-0.1.4-20261119-win-x64.exe", release.PackageFile);
        Assert.Equal("https://github.com/Real-TTX/ThixWrite/releases/tag/v0.1.4-20261119", release.ReleasePage);

        var file = Path.Combine(data.Folder, release.PackageFile);
        await ReleaseFeed.DownloadAsync(release.DownloadUrl, file, release.Sha256!, null, CancellationToken.None);
        Assert.Equal(("thixwrite", "0.1.4-20261119"), SampleGitHub.ReadPackage(file));
    }

    [Fact]
    public void An_unknown_app_is_refused()
    {
        using var data = new TestData();
        Assert.Throws<BusinessException>(() => AppService.Get("thixunknown"));
    }

    /// <summary>An app of a suite that publishes several apps from one repository (ThixOffice), not in the catalog.</summary>
    private static ThixApp OfficeApp(string id, string name) => new()
    {
        Id = id,
        ShortName = id,
        Name = name,
        Tagline = name,
        Description = name,
        Icon = "file-text",
        Repository = "Real-TTX/ThixOffice",
        Feed = FeedKind.ChannelManifest,
        WindowsExecutable = name + ".exe",
        WindowsUninstallKey = name,
        WindowsQuietInstallArguments = "--update",
        MacBundleName = name + ".app",
    };

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var round = 0; round < 200 && !condition(); round++)
        {
            await Task.Delay(20);
        }

        Assert.True(condition(), "the condition was not met in time");
    }
}
