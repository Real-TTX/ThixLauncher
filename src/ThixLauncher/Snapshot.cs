using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MatCloud.Contract;
using MatDesktop;
using ThixLauncher.Core.Business;
using ThixLauncher.Core.Infrastructure;
using ThixLauncher.Core.Models;
using ThixLauncher.Core.Platform;

namespace ThixLauncher;

/// <summary>
/// "ThixLauncher --snapshot &lt;folder&gt;": draws the windows of ThixLauncher into PNG files without a screen (Avalonia
/// headless with Skia, the real windows, themes and fonts of the machine), in light and dark – the pictures of the README
/// and of MatDesign. It works in a temporary data folder (Program sets it) with sample data only: GitHub in memory
/// (<see cref="SampleGitHub"/>; the pictures of the store are the real screenshots of the apps when their repositories lie next
/// to this one – ../ThixClip/docs/images … –, else plain sample pictures), a computer in memory with ThixClip 0.1.9 (a
/// favourite) and ThixFred 0.1.1 installed (<see cref="SampleAppSystem"/>), a pinned
/// clock, version 1.0.0 on the release channel and a fixed computer name, MatCloud in memory (<see cref="SampleCloud"/>). No app, registry value,
/// browser or network is touched.
/// </summary>
internal static class Snapshot
{
    public const string Argument = "--snapshot";

    public const string Version = "1.0.0";

    public const string Channel = "release";

    public const string MachineName = "ANNA-PC";

    /// <summary>"Now" in every picture (local time): Monday, 16 November 2026, 14:32.</summary>
    public static readonly DateTimeOffset Moment = new(new DateTime(2026, 11, 16, 14, 32, 0, DateTimeKind.Local));

    private const string ProgramFolder = @"C:\Users\Anna\AppData\Local\Programs\ThixLauncher";
    private const string DataFolder = @"C:\Users\Anna\AppData\Local\ThixLauncher";

    private static readonly string[] Themes = ["light", "dark"];

    /// <summary>The MatCloud in memory of the pictures (the sample store trusts its issuer).</summary>
    private static SampleCloud? _cloud;

    private static readonly string[] ThemedPictures =
    [
        "setup-welcome", "setup-options", "setup-progress", "setup-finish", "setup-update", "setup-uninstall",
        "main-apps", "main-apps-hover", "main-list", "main-list-hover", "main-apps-small", "main-apps-small-hover", "main-store", "main-installing", "main-store-tiles", "main-store-hover", "main-updating", "main-detail", "main-detail-changes", "main-settings", "main-settings-cloud-code", "main-settings-cloud", "main-store-personal", "main-detail-personal-revoked", "main-about", "main-folded", "dialog-install-options", "dialog-uninstall", "dialog-update-before-start", "toast",
    ];

    /// <summary>Every file a snapshot writes (the tray icons are the same in both themes).</summary>
    public static IReadOnlyList<string> FileNames { get; } =
    [
        .. ThemedPictures.SelectMany(name => Themes.Select(theme => $"{name}-{theme}.png")),
        "tray-icon-windows.png", "tray-icon-windows-updates.png", "tray-icon-macos.png", "tray-icon-macos-updates.png",
    ];

    /// <summary>The command: sets Avalonia up headless, draws every picture into the folder, ends with 0 (all written) or 1.</summary>
    public static int Run(string[] args)
    {
        var index = Array.IndexOf(args, Argument);
        if (index + 1 >= args.Length || args[index + 1].StartsWith("--", StringComparison.Ordinal))
        {
            Console.Error.WriteLine($"Usage: ThixLauncher {Argument} <folder>");
            return 2;
        }

        var folder = Path.GetFullPath(args[index + 1]);
        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .SetupWithoutStarting();
        AvaloniaSynchronizationContext.InstallIfNeeded();

        int exitCode;
        try
        {
            var report = Render(folder);
            foreach (var file in report.Written)
            {
                Console.WriteLine($"written  {Path.Combine(folder, file)}");
            }

            foreach (var (file, reason) in report.Skipped)
            {
                Console.WriteLine($"skipped  {file}: {reason}");
            }

            exitCode = report.Written.Count + report.Skipped.Count == FileNames.Count ? 0 : 1;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Snapshot failed: {exception}");
            exitCode = 1;
        }

        try
        {
            Directory.Delete(AppPaths.DataDirectory, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }

        return exitCode;
    }

    /// <summary>The files of one theme's pass (<see cref="Render"/> with <c>onlyTheme</c>): its pictures, and the tray icons with the light one.</summary>
    public static IReadOnlyList<string> FileNamesOf(string theme) =>
        FileNames.Where(name => name.EndsWith($"-{theme}.png", StringComparison.Ordinal) || (theme == "light" && name.StartsWith("tray-icon-", StringComparison.Ordinal))).ToList();

    /// <summary>
    /// Draws every picture into <paramref name="folder"/> (Avalonia must run headless, the data folder must be a fresh one:
    /// the command and the UI tests take care of both). Existing files of the same names are replaced. With
    /// <paramref name="onlyTheme"/> only that theme's pictures (the tray icons with "light"): the UI tests draw one theme per test,
    /// so each stays well inside CI's limit for a single test on the slowest runner.
    /// </summary>
    public static SnapshotReport Render(string folder, string? onlyTheme = null)
    {
        Directory.CreateDirectory(folder);
        _step = "before the first picture";
        var report = new SnapshotReport();
        var previousTheme = Application.Current!.RequestedThemeVariant;
        var system = new SampleAppSystem();
        using (Isolate(system, folder))
        {
            foreach (var theme in Themes.Where(theme => onlyTheme is null || theme == onlyTheme))
            {
                Application.Current.RequestedThemeVariant = theme == "dark" ? ThemeVariant.Dark : ThemeVariant.Light;
                ResetSample(system);
                RenderSetup(folder, theme, report);
                RenderMainWindow(folder, theme, report, system);
                ResetSample(system); // the small tiles installed more apps
                RenderToast(folder, theme, report);
            }

            if (onlyTheme is null or "light")
            {
                RenderTrayIcons(folder, report);
            }
        }

        Application.Current.RequestedThemeVariant = previousTheme;
        return report;
    }

    /// <summary>
    /// The sample state: ThixClip 0.1.9 installed (0.1.12 waits) and a favourite (in the title bar), ThixFred 0.1.1 installed, the
    /// rest not installed, the feeds read; not signed in, no personal apps (a fresh store in memory, no cache).
    /// </summary>
    private static void ResetSample(SampleAppSystem system)
    {
        system.Installed.Clear();
        system.Add(AppCatalog.Find("thixclip")!, "0.1.9-20261110");
        system.Add(AppCatalog.Find("thixfred")!, "0.1.1-20261117");
        StoreApi.HandlerForTests = new SampleStore(_cloud!);
        CatalogService.ResetForTests();
        TryDelete(Path.Combine(AppPaths.DataDirectory, CatalogService.CacheFileName));
        SettingsService.SetFavorite("thixfred", false);
        SettingsService.SetFavorite("thixclip", true);
        AppService.ResetForTests();
        Wait(AppService.RefreshAsync());
    }

    /// <summary>
    /// The library as small tiles (<c>main-apps-small</c>), last in the main window's pass: the view is made for many apps, so for
    /// this picture ten more are installed in their newest version (only ThixClip's update waits: its dot), ThixClip chosen and a
    /// favourite (its star); then <c>main-apps-small-hover</c> with the pointer on ThixFred's logo (the play mark). The caller resets
    /// the sample afterwards.
    /// </summary>
    private static void RenderSmallTiles(MainWindow window, string folder, string theme, SnapshotReport report, SampleAppSystem system)
    {
        string[] more = ["thixnote", "thixcalendar", "thixsync", "thixpdf", "thixshot", "thixtunnel", "thixcleaner", "thixgate", "thixscribe", "thixdock"];
        foreach (var id in more)
        {
            var latest = AppService.Get(id).Latest?.Version.Text ?? "1.0.0-20261116";
            lock (system.Installed)
            {
                system.Add(AppCatalog.Find(id)!, latest);
            }
        }

        Wait(AppService.RefreshAsync());
        window.ShowApps(AppFilter.Installed, "thixclip");
        window.Apps.ShowView(AppsView.SmallTiles, remember: false);
        window.Apps.Select("thixclip");
        window.FocusManager?.ClearFocus(); // the earlier pictures of this window left the keyboard's focus ring on a card
        Settle(window, waitLonger: true);
        Save(window, folder, $"main-apps-small-{theme}.png", report);

        var fred = window.Apps.Cards.Single(card => card.App.Id == "thixfred");
        PointAt(window, fred.PictureArea);
        ToolTip.SetIsOpen(fred.PictureArea, false); // the play mark shows the hover, not the tool tip over the next names
        Settle(window);
        Save(window, folder, $"main-apps-small-hover-{theme}.png", report);
        window.MouseMove(new Point(window.Width - 200, 30));
    }

    /// <summary>
    /// Signed in as Anna with the personal apps of the sample store: ThixLab granted and not installed, ThixBeta installed and then taken away
    /// (the store page, the page of ThixBeta, the card of Einstellungen › Cloud).
    /// </summary>
    private static void ShowPersonalApps()
    {
        var store = (SampleStore)StoreApi.HandlerForTests!;
        Wait(CatalogService.RefreshAsync(manual: true));
        Wait(AppService.RefreshAsync());
        Wait(AppService.InstallAsync("thixbeta"));
        store.Revoke("thixbeta");
        Wait(CatalogService.RefreshAsync(manual: true));
        Wait(AppService.RefreshAsync());
    }

    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void RenderSetup(string folder, string theme, SnapshotReport report)
    {
        foreach (var page in Enum.GetValues<SetupSnapshotPage>())
        {
            var name = $"setup-{page.ToString().ToLowerInvariant()}";
            if (!OperatingSystem.IsWindows())
            {
                report.Skipped.Add(($"{name}-{theme}.png", "the setup assistant exists on Windows only (macOS: the app bundle and the dmg)"));
                continue;
            }

            RenderSetupPage(folder, $"{name}-{theme}.png", page, report);
        }
    }

    /// <summary>One page of the setup with fixed values: nothing is installed, removed or asked from the system.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void RenderSetupPage(string folder, string file, SetupSnapshotPage page, SnapshotReport report)
    {
        var installed = page == SetupSnapshotPage.Update ? "0.9.0" : Version;
        var hold = new TaskCompletionSource();
        var window = Setup.ThixLauncherSetup.Create(page == SetupSnapshotPage.Uninstall, page == SetupSnapshotPage.Update, installed, ProgramFolder, async run =>
        {
            if (page != SetupSnapshotPage.Progress)
            {
                return;
            }

            run.Progress.Report(new MatSetupReport($"Installiere ThixLauncher nach {ProgramFolder}", MatSetupStepState.Done));
            run.Progress.Report(new MatSetupReport("Programmdatei kopiert", MatSetupStepState.Done));
            run.Progress.Report(new MatSetupReport("Startmenü-Eintrag angelegt", MatSetupStepState.Done));
            run.Progress.Report(new MatSetupReport("Autostart bei der Windows-Anmeldung eingerichtet", MatSetupStepState.Running, 65));
            await hold.Task;
        });
        window.Show();
        Settle(window);
        if (page == SetupSnapshotPage.Options)
        {
            window.GoTo(MatSetupStepKind.Options);
        }
        else if (page is SetupSnapshotPage.Progress or SetupSnapshotPage.Finish)
        {
            _ = window.RunAsync();
        }

        Settle(window);
        Save(window, folder, file, report);
        hold.TrySetResult();
        Settle(window);
        window.Close();
    }

    private static void RenderMainWindow(string folder, string theme, SnapshotReport report, SampleAppSystem system)
    {
        var window = new MainWindow();
        window.ShowWindow();
        window.Width = 1180;
        window.Height = 760;
        Settle(window, waitLonger: true);

        // The library: the installed apps as app tiles, "Apps hinzufügen" last; then the same as a list.
        window.Apps.ShowView(AppsView.Tiles, remember: false);
        window.Apps.Select("thixclip");
        SettlePictures(window);
        Save(window, folder, $"main-apps-{theme}.png", report);

        // The pointer on ThixClip's picture (the play mark in its middle, Info and its star in the corner beside the badge),
        // ThixFred chosen (its Info and its empty star).
        window.Apps.Select("thixfred");
        var clip = window.Apps.Cards.Single(card => card.App.Id == "thixclip");
        PointAt(window, clip.PictureArea);
        Save(window, folder, $"main-apps-hover-{theme}.png", report);
        window.MouseMove(new Point(window.Width - 200, 30)); // the pointer leaves the pages: an empty spot of the title bar
        window.Apps.Select("thixclip");
        Settle(window, waitLonger: true);

        window.Apps.ShowView(AppsView.List, remember: false);
        Settle(window, waitLonger: true);
        Save(window, folder, $"main-list-{theme}.png", report);

        // The list with the pointer on ThixClip's logo (the small play mark, Info and its star), ThixFred chosen.
        window.Apps.Select("thixfred");
        PointAt(window, clip.PictureArea);
        Save(window, folder, $"main-list-hover-{theme}.png", report);
        window.MouseMove(new Point(window.Width - 200, 30));
        window.Apps.Select("thixclip");
        window.Apps.ShowView(AppsView.Tiles, remember: false);
        Settle(window);

        // The store: ThixCalc big (the first app not installed), every app below.
        window.ShowStore();
        SettlePictures(window);
        Save(window, folder, $"main-store-{theme}.png", report);

        // The install options of ThixNote (SETUP-08) before its first install; closed again without installing.
        var asking = AppActions.RunAsync(AppAction.Install, AppService.Get("thixnote"), window);
        Settle(window);
        var options = window.OwnedWindows.OfType<Dialogs.InstallOptionsDialog>().Single();
        Settle(options, waitLonger: true);
        Save(options, folder, $"dialog-install-options-{theme}.png", report);
        options.Close();
        Wait(asking);
        Settle(window);

        // ThixNote while it installs, big in the store: its download held at a fixed share (a moving bar would be caught anywhere).
        var github = (SampleGitHub)ReleaseFeed.HandlerForTests!;
        github.HoldDownloads = new TaskCompletionSource();
        var installing = AppService.InstallAsync("thixnote");
        SettleUntil(window, () => AppService.Get("thixnote").Progress?.Fraction > 0);
        window.Store.ShowHero("thixnote");
        SettlePictures(window);
        Save(window, folder, $"main-installing-{theme}.png", report);

        // The tiles of the store further down: ThixNote installing on its tile, ThixFred chosen with Info and its star.
        window.Store.Select("thixnote");
        Settle(window, waitLonger: true);
        window.Store.Select("thixfred");
        SettlePictures(window);
        Save(window, folder, $"main-store-tiles-{theme}.png", report);

        // The same tiles with the pointer on ThixFred's cover (installed: the play mark in its middle) and ThixDock chosen (not
        // installed: its round install button).
        window.Store.Select("thixdock");
        PointAt(window, window.Store.Cards.Single(card => card.App.Id == "thixfred").PictureArea);
        SettlePictures(window);
        Save(window, folder, $"main-store-hover-{theme}.png", report);
        window.MouseMove(new Point(window.Width - 200, 30));
        window.Store.Select("thixfred");
        Settle(window, waitLonger: true);

        // The library while ThixClip updates (ThixFred chosen with Info and its star); the update is called off again.
        using (var cancel = new CancellationTokenSource())
        {
            var updating = AppService.InstallAsync("thixclip", cancellationToken: cancel.Token);
            SettleUntil(window, () => AppService.Get("thixclip").Progress?.Fraction > 0);
            window.ShowApps(AppFilter.Installed, "thixfred");
            Settle(window, waitLonger: true);
            Save(window, folder, $"main-updating-{theme}.png", report);
            cancel.Cancel();
            try
            {
                Wait(updating);
            }
            catch (OperationCanceledException)
            {
            }
        }

        github.HoldDownloads.TrySetResult();
        Wait(installing);
        github.HoldDownloads = null;
        Settle(window);
        window.ShowStore();
        window.Store.ShowHero("thixcalc");

        // The page of ThixClip opened from the store: its pictures, then its changes on GitHub.
        window.ShowDetails("thixclip");
        SettlePictures(window);
        Save(window, folder, $"main-detail-{theme}.png", report);
        window.Detail.SelectChangesTab();
        Settle(window, waitLonger: true);
        window.Detail.Tabs.BringIntoView();
        Settle(window, waitLonger: true);
        Save(window, folder, $"main-detail-changes-{theme}.png", report);

        window.ShowSettings(Pages.SettingsPage.AppsTab);
        Settle(window);
        Save(window, folder, $"main-settings-{theme}.png", report);

        // Einstellungen › Cloud: the code waiting for the browser, then signed in at the sample cloud.
        window.ShowSettings(Pages.SettingsPage.CloudTab);
        var settings = (Pages.SettingsPage)window.PageHost.Content!;
        settings.ServerUrlBox.Text = SampleCloud.Address;
        settings.ShowBrowserCode(new DeviceLinkStart(SampleCloud.Code, $"{SampleCloud.Address}{CloudContract.ConnectPage}?code={SampleCloud.Code}", "sample", 600, 2));
        Settle(window);
        Save(window, folder, $"main-settings-cloud-code-{theme}.png", report);
        settings.ShowSignInWay(password: false);
        Wait(CloudService.ConnectAsync(SampleCloud.Address, SampleCloud.UserName, SampleCloud.Password, MachineName));
        ShowPersonalApps();
        Settle(window, waitLonger: true);
        Save(window, folder, $"main-settings-cloud-{theme}.png", report);

        // The personal apps: ThixLab big in the store (its logo, no pictures), ThixBeta – taken away – on its tile and on its page.
        window.ShowStore();
        window.Store.ShowHero("thixlab");
        window.Store.Select("thixbeta");
        SettlePictures(window);
        window.Store.Scroller.Offset = default; // the top: ThixLab big, the first tiles (ThixBeta) under it
        Settle(window, waitLonger: true);
        Save(window, folder, $"main-store-personal-{theme}.png", report);
        window.ShowDetails("thixbeta");
        Settle(window, waitLonger: true);
        Save(window, folder, $"main-detail-personal-revoked-{theme}.png", report);

        // back to the sample state: ThixBeta removed, signed out
        Wait(AppService.UninstallAsync("thixbeta"));
        Wait(CloudService.DisconnectAsync());
        Wait(CatalogService.RefreshAsync(manual: true));
        Settle(window);

        // The about page tells this machine's system and folder: the pictures show a typical installation instead.
        window.ShowAbout();
        var about = (Pages.AboutPage)window.PageHost.Content!;
        about.SystemText.Text = OperatingSystem.IsMacOS()
            ? $"macOS 15.5 ({UpdateService.PlatformKey}), .NET 10.0.0"
            : $"Microsoft Windows 10.0.26100 ({UpdateService.PlatformKey}), .NET 10.0.0";
        about.DataText.Text = OperatingSystem.IsMacOS() ? "/Users/anna/Library/Application Support/ThixLauncher" : DataFolder;
        Settle(window);
        Save(window, folder, $"main-about-{theme}.png", report);

        window.ShowApps(AppFilter.Installed, "thixclip");
        window.ToggleSidebar();
        Settle(window, waitLonger: true);
        Save(window, folder, $"main-folded-{theme}.png", report);
        window.ToggleSidebar();
        Settle(window);

        // The question before removing an app.
        _ = AppActions.RunAsync(AppAction.Uninstall, AppService.Get("thixclip"), window);
        Settle(window);
        var dialog = window.OwnedWindows.OfType<Dialogs.ConfirmDialog>().Single();
        Settle(dialog);
        Save(dialog, folder, $"dialog-uninstall-{theme}.png", report);
        dialog.Close();
        Settle(window);

        // The question before starting an app whose update waits (ThixClip 0.1.9, 0.1.12 waiting); cancelled, nothing starts.
        _ = AppActions.StartAsync(AppService.Get("thixclip"), window);
        Settle(window);
        var question = window.OwnedWindows.OfType<Dialogs.UpdateBeforeStartDialog>().Single();
        Settle(question);
        Save(question, folder, $"dialog-update-before-start-{theme}.png", report);
        question.Close();
        Settle(window);

        RenderSmallTiles(window, folder, theme, report, system);
        window.IsExiting = true;
        window.Close();
    }

    private static void RenderToast(string folder, string theme, SnapshotReport report)
    {
        var toast = MatNotification.Show("Update verfügbar", "ThixClip 0.1.12-20261115 – im Launcher installieren.");
        Settle(toast);
        Save(toast, folder, $"toast-{theme}.png", report);
        toast.Close();
        Settle(toast);
    }

    /// <summary>The tray / menu bar icons at 64 px as MatDesktop draws them (TRAY-02): running green, updates waiting amber.</summary>
    private static void RenderTrayIcons(string folder, SnapshotReport report)
    {
        foreach (var (template, platform) in new[] { (false, "windows"), (true, "macos") })
        {
            foreach (var updates in new[] { 0, 1 })
            {
                var name = updates > 0 ? $"tray-icon-{platform}-updates.png" : $"tray-icon-{platform}.png";
                using var mark = Tray.TrayIcon.Mark(template);
                File.WriteAllBytes(Path.Combine(folder, name), MatTrayIcons.Png(mark, Tray.TrayIcon.StateFor(updates), template));
                report.Written.Add(name);
            }
        }
    }

    /// <summary>The longest a step of the business layer may take in a snapshot (the slowest CI runner needs a few seconds).</summary>
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(60);

    /// <summary>Where the snapshot is: the last picture saved (named when a step does not end).</summary>
    private static string _step = "before the first picture";

    /// <summary>
    /// Waits for work of the business layer while the dispatcher runs (its continuations may need the UI thread) – at most
    /// <see cref="WaitLimit"/>: a step that never ends fails with its line instead of holding the run until CI stops it unnamed.
    /// </summary>
    private static void Wait(Task task, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
    {
        var until = DateTime.UtcNow + WaitLimit;
        while (!task.IsCompleted)
        {
            if (DateTime.UtcNow > until)
            {
                throw new TimeoutException($"The snapshot waited {WaitLimit.TotalSeconds:0} s at Snapshot.cs line {line} ({_step}).");
            }

            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }

        task.GetAwaiter().GetResult();
    }

    /// <summary>The pointer on the middle of <paramref name="control"/> (its hover state), settled with the transitions run out.</summary>
    private static void PointAt(Window window, Control control)
    {
        window.UpdateLayout();
        window.MouseMove(control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window) ?? default);
        Settle(window, waitLonger: true);
    }

    /// <summary>Settles until every picture of the store on the window is shown (they load and decode in the background), at most 5 s.</summary>
    private static void SettlePictures(Window window)
    {
        var until = DateTime.UtcNow.AddSeconds(5);
        do
        {
            Settle(window, waitLonger: true);
        }
        while (DateTime.UtcNow < until && window.GetVisualDescendants().OfType<Controls.AppPicture>()
                   .Any(picture => picture.IsEffectivelyVisible && picture.Picture is not null && !picture.HasPicture));
    }

    /// <summary>Settles until <paramref name="condition"/> holds (work of the business layer on a worker), at most 5 s.</summary>
    private static void SettleUntil(Window window, Func<bool> condition)
    {
        var until = DateTime.UtcNow.AddSeconds(5);
        while (!condition() && DateTime.UtcNow < until)
        {
            Settle(window);
        }

        Settle(window);
    }

    /// <summary>Lets the dispatcher, the layout and the render timer run; longer for images and animations.</summary>
    private static void Settle(TopLevel topLevel, bool waitLonger = false)
    {
        for (var round = 0; round < (waitLonger ? 40 : 8); round++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Thread.Sleep(waitLonger ? 40 : 15);
        }

        Dispatcher.UIThread.RunJobs();
        topLevel.UpdateLayout();
    }

    private static void Save(TopLevel topLevel, string folder, string name, SnapshotReport report)
    {
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        var frame = topLevel.CaptureRenderedFrame() ?? throw new InvalidOperationException($"{name}: no frame was rendered");
        frame.Save(Path.Combine(folder, name));
        report.Written.Add(name);
        _step = $"after {name}";
    }

    /// <summary>Pins clock, version and computer name, and puts GitHub, the computer, policies and autostart in memory.</summary>
    private static IDisposable Isolate(SampleAppSystem system, string folder)
    {
        AppClock.Pin(Moment);
        AppInfo.Pin(Version, Channel, buildNumber: 0, MachineName);
        AutostartService.UseInMemoryEntry(true);
        AccessPolicy.UsePolicyReaderForTests(_ => false);
        AppSystem.UseForTests(system);
        var github = SampleGitHub.WithSampleReleases();
        github.PublishedAt = Moment.AddDays(-1);
        github.Pictures = PicturesNextTo(folder);
        ReleaseFeed.HandlerForTests = github;
        var cloud = new SampleCloud();
        _cloud = cloud;
        CloudService.HandlerForTests = () => cloud;
        CloudService.ResetForTests();
        TokenStore.UseMemoryForTests(true);
        CloudHandoff.Folder = Path.Combine(AppPaths.DataDirectory, "handoff");
        StoreApi.HandlerForTests = new SampleStore(cloud);
        ReleaseSignature.KeysForTests = SampleStore.ReleaseKeys;
        CatalogService.ResetForTests();
        Ui.OpenExternalForTests = _ => { };
        return new Restore(() =>
        {
            Ui.OpenExternalForTests = null;
            CatalogService.ResetForTests();
            ReleaseSignature.KeysForTests = null;
            StoreApi.HandlerForTests = null;
            _cloud = null;
            CloudHandoff.Folder = CloudHandoff.DefaultFolder();
            TokenStore.UseMemoryForTests(false);
            CloudService.ResetForTests();
            CloudService.HandlerForTests = null;
            ReleaseFeed.HandlerForTests = null;
            AppSystem.UseForTests(null);
            AppService.ResetForTests();
            AccessPolicy.UsePolicyReaderForTests(null);
            AutostartService.UseInMemoryEntry(null);
            AppInfo.Pin(null);
            AppClock.Pin(null);
        });
    }

    /// <summary>
    /// The pictures of the store for the snapshots: the real ones of an app when its repository lies in a folder above
    /// <paramref name="folder"/> (…/Development/ThixClip/docs/images), else a plain sample picture for each light one of the catalog.
    /// </summary>
    private static Func<ThixApp, string, byte[]?> PicturesNextTo(string folder)
    {
        return (app, file) =>
        {
            var repository = app.Repository.Split('/')[^1];
            for (var directory = new DirectoryInfo(folder); directory is not null; directory = directory.Parent)
            {
                var path = Path.Combine(directory.FullName, repository, app.ScreenshotFolder, file);
                if (File.Exists(path))
                {
                    return File.ReadAllBytes(path);
                }
            }

            return app.Screenshots.Any(picture => picture.File == file) ? SamplePicture.Png(app.Id + file) : null;
        };
    }

    private sealed class Restore(Action restore) : IDisposable
    {
        public void Dispose() => restore();
    }
}

/// <summary>What a snapshot wrote (file names) and what it left out, with the reason.</summary>
internal sealed class SnapshotReport
{
    public List<string> Written { get; } = [];

    public List<(string File, string Reason)> Skipped { get; } = [];
}

/// <summary>The pages of the setup that "ThixLauncher --snapshot" draws (setup-welcome ... setup-uninstall).</summary>
internal enum SetupSnapshotPage
{
    Welcome,
    Options,
    Progress,
    Finish,
    Update,
    Uninstall,
}
