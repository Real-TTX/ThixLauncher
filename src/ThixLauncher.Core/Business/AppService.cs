using ThixLauncher.Core.Infrastructure;
using ThixLauncher.Core.Models;
using ThixLauncher.Core.Platform;

namespace ThixLauncher.Core.Business;

/// <summary>
/// The apps on this computer – the built-in ones of <see cref="AppCatalog"/> and the personal ones of the signed-in account
/// (<see cref="CatalogService"/>): what is installed (asked from the system), what their channel offers (read from GitHub, for a
/// personal app from the store on thixapps.de), and the actions – install, update, remove, start. Every action checks here what may
/// happen (policy, platform, state, the access to a personal app, a checksum for every package and the release signature of a personal
/// one), whatever the UI shows or hides. One action per app at a time; the state of each app is kept in memory and <see cref="Changed"/>
/// tells the UI (from any thread), <see cref="AppsChanged"/> when the list itself changed.
/// Everything that asks the system (registry, Windows Installer, files, processes) runs on a worker thread, never on the
/// caller's: the UI thread only reads the state kept here, and <see cref="Gate"/> is never held across a call to the system.
/// </summary>
public static class AppService
{
    private static readonly object Gate = new();
    private static readonly Dictionary<string, Entry> Entries = new(StringComparer.OrdinalIgnoreCase);
    private static Task? _refresh;
    private static Task? _detection;
    private static bool _hasDetected;
    private static bool _isUpdatingAll;
    private static bool _actionsPaused;
    private static IReadOnlyList<ThixApp> _lastApps = AppCatalog.Apps;

    private const string PausedMessage = "ThixLauncher wird gerade aktualisiert und startet gleich neu – bitte danach noch einmal.";

    /// <summary>Counts <see cref="ResetForTests"/>: a detection of an earlier test does not write into the next one.</summary>
    private static int _generation;

    static AppService() => CatalogService.Changed += (_, _) => OnCatalogChanged();

    /// <summary>Raised after every change of an app's state (any thread).</summary>
    public static event EventHandler? Changed;

    /// <summary>
    /// Raised when the set of <see cref="Apps"/> or an app in it changed (any thread): after a new catalog of personal apps, a sign-in or
    /// sign-out, or a detection that shows or hides a personal app. The pages reconcile their cards with it.
    /// </summary>
    public static event EventHandler? AppsChanged;

    /// <summary>
    /// The apps shown: the built-in apps the store does not hide here (or that are installed – docs/PERSONAL-APPS.md §12), then the visible
    /// personal ones (granted, or installed – <see cref="CatalogService.IsVisible"/>; those of the catalog first, then retained ones, each by id).
    /// </summary>
    public static IReadOnlyList<ThixApp> Apps
    {
        get
        {
            var known = CatalogService.KnownApps;
            if (known.Count == 0 && !CatalogService.HidesAny)
            {
                return AppCatalog.Apps;
            }

            HashSet<string> installed;
            lock (Gate)
            {
                installed = InstalledIdsUnderGate();
            }

            return [.. AppCatalog.Apps.Concat(known).Where(app => CatalogService.IsVisible(app, installed.Contains(app.Id)))];
        }
    }

    /// <summary>The app with this id: a built-in one or a personal one the launcher knows (also a hidden one: it can still be removed or started).</summary>
    public static ThixApp? Find(string appId) =>
        AppCatalog.Find(appId) ?? CatalogService.KnownApps.FirstOrDefault(app => string.Equals(app.Id, appId, StringComparison.OrdinalIgnoreCase));

    /// <summary>The launcher can install apps on this system (Windows, macOS).</summary>
    public static bool IsSupported => AppSystem.Current.IsSupported;

    /// <summary>When the feeds were read the last time (null: not yet).</summary>
    public static DateTimeOffset? LastRefresh { get; private set; }

    public static bool IsRefreshing
    {
        get
        {
            lock (Gate)
            {
                return _refresh is { IsCompleted: false };
            }
        }
    }

    /// <summary>
    /// The system was asked at least once what is installed. Before that every app looks not installed (the first look at the
    /// state starts the detection on a worker thread; the library says that it is searching).
    /// </summary>
    public static bool HasDetected
    {
        get
        {
            lock (Gate)
            {
                return _hasDetected;
            }
        }
    }

    /// <summary>"Alle aktualisieren" (or the automatic update) is running.</summary>
    public static bool IsUpdatingAll
    {
        get
        {
            lock (Gate)
            {
                return _isUpdatingAll;
            }
        }
    }

    /// <summary>
    /// ThixLauncher's own update ends this process, so it pauses the actions on the apps first – and only while none runs (an install,
    /// update or removal, "Alle aktualisieren"): an app's install is never cut off without a word (else the launcher ends during the app's
    /// download, comes back with its window, and the app is simply not there – no message, nothing in the log). From then on a new action is
    /// refused with a sentence the user sees until <see cref="ResumeActions"/> (the update did not start). False while an action runs.
    /// </summary>
    public static bool TryPauseActions()
    {
        lock (Gate)
        {
            if (_isUpdatingAll || Entries.Values.Any(entry => entry.Busy is not null))
            {
                return false;
            }

            _actionsPaused = true;
            return true;
        }
    }

    /// <summary>Lets actions on the apps run again after <see cref="TryPauseActions"/> (the update of the launcher did not start).</summary>
    public static void ResumeActions()
    {
        lock (Gate)
        {
            _actionsPaused = false;
        }
    }

    /// <summary>Throws while ThixLauncher's own update has paused the actions on the apps (<see cref="TryPauseActions"/>).</summary>
    public static void EnsureActionsAllowed()
    {
        lock (Gate)
        {
            if (_actionsPaused)
            {
                throw new BusinessException(PausedMessage);
            }
        }
    }

    /// <summary>
    /// "Alle aktualisieren" can be offered: an installed app has an update, none of them is being changed right now, the
    /// organisation allows changes and the system is supported.
    /// </summary>
    public static bool CanUpdateAll =>
        !AccessPolicy.AreAppChangesDisabled && IsSupported && !IsUpdatingAll && All().Any(status => status.HasUpdate && !status.IsBusy);

    /// <summary>"release" or "nightly": the channel of the apps (setting "Kanal").</summary>
    public static string Channel => SettingsService.Get().AppChannel == AppChannel.Nightly ? AppVersion.Nightly : AppVersion.Release;

    /// <summary>"Release" or "Nightly", for texts.</summary>
    public static string ChannelName => Channel == AppVersion.Nightly ? "Nightly" : "Release";

    /// <summary>The state of one app.</summary>
    public static AppStatus Get(string appId)
    {
        var app = Find(appId) ?? throw new BusinessException("Diese App gibt es nicht.");
        return StatusOf(app);
    }

    /// <summary>Every app shown (<see cref="Apps"/>) with its state, in the order of the catalog, the personal ones after it.</summary>
    public static IReadOnlyList<AppStatus> All() => Apps.Select(StatusOf).ToList();

    /// <summary>
    /// The favourite apps that are installed, in the order they were starred (<see cref="SettingsService.Favorites"/>): what the
    /// title bar and the tray offer to start. A favourite that is not installed is skipped and comes back with its installation.
    /// </summary>
    public static IReadOnlyList<AppStatus> InstalledFavorites() =>
        SettingsService.Favorites().Select(Get).Where(status => status.IsInstalled).ToList();

    /// <summary>The list of the toolbar: search over name, line and description, the filter and the order.</summary>
    public static IReadOnlyList<AppStatus> Query(AppQuery query)
    {
        var search = query.Search.Trim();
        var matches = All().Where(status => Fits(status, query.Filter) && (search.Length == 0 || Mentions(status.App, search)));
        return (query.Sort == AppSort.State
                ? matches.OrderBy(Rank).ThenBy(status => status.App.Name, StringComparer.CurrentCultureIgnoreCase)
                : matches.OrderBy(status => status.App.Name, StringComparer.CurrentCultureIgnoreCase))
            .ToList();
    }

    /// <summary>How many apps a filter shows (the counts of the menu and the filter).</summary>
    public static int Count(AppFilter filter) => All().Count(status => Fits(status, filter));

    /// <summary>
    /// Asks the system again what is installed (no network; on a worker thread – Windows Installer can wait while another
    /// installation runs): at the start and when the user may have installed or removed an app by hand. A detection that is
    /// running already is joined. Never throws.
    /// </summary>
    public static Task DetectInstalledAsync()
    {
        lock (Gate)
        {
            if (_detection is { IsCompleted: false } running)
            {
                return running;
            }

            var generation = _generation;
            var system = AppSystem.Current;
            _detection = Task.Run(() => DetectAll(system, generation));
            return _detection;
        }
    }

    /// <summary>
    /// What ThixLauncher is doing with the apps right now, in a few German lines (the hang report names it). Waits at most a
    /// moment for the state: a lock held longer than that is itself worth reporting.
    /// </summary>
    public static IReadOnlyList<string> DescribeActivity()
    {
        if (!Monitor.TryEnter(Gate, TimeSpan.FromMilliseconds(500)))
        {
            return ["Der Zustand der Apps ist gesperrt (ein Thread hält die Sperre länger als 0,5 Sekunden)."];
        }

        try
        {
            var lines = new List<string>();
            if (_refresh is { IsCompleted: false })
            {
                lines.Add("Die Apps werden gerade geprüft (Feeds und installierte Versionen).");
            }

            if (_detection is { IsCompleted: false })
            {
                lines.Add("Die installierten Apps werden gerade gesucht.");
            }

            if (_isUpdatingAll)
            {
                lines.Add("„Alle aktualisieren“ läuft.");
            }

            foreach (var (id, entry) in Entries.Where(pair => pair.Value.Busy is not null).OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                var step = entry.Progress is { } progress
                    ? $" – {progress.Step}{(progress.Fraction is { } fraction ? $" ({fraction * 100:0} %)" : "")}"
                    : "";
                lines.Add($"{id}: {entry.Busy}{step}");
            }

            if (lines.Count == 0)
            {
                lines.Add("Keine Aktion an den Apps.");
            }

            return lines;
        }
        finally
        {
            Monitor.Exit(Gate);
        }
    }

    /// <summary>
    /// Asks the system what is installed and GitHub what each channel offers (all apps at once). A refresh that is running
    /// already is joined, not started twice. A feed that cannot be read keeps its last answer and names the problem.
    /// </summary>
    public static Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        lock (Gate)
        {
            if (_refresh is { IsCompleted: false } running)
            {
                return running;
            }

            _refresh = Task.Run(() => RefreshAllAsync(cancellationToken), cancellationToken);
            return _refresh;
        }
    }

    /// <summary>
    /// What to ask before <see cref="InstallAsync"/> (SETUP-08): the install options of the newest build – the block
    /// "installer" of its manifest – that apply on this system, with their defaults. Null when there is nothing to ask: the app
    /// is installed (an update keeps its choices), its build has no such block (older builds, single GitHub releases), or
    /// nothing it offers applies here.
    /// </summary>
    public static InstallerConfig? InstallOptionsOf(string appId)
    {
        var status = Get(appId);
        return status is { IsInstalled: false, Latest.Installer: { } installer } ? AppInstallOptions.ForThisSystem(installer) : null;
    }

    /// <summary>
    /// Installs the newest build of the channel, or updates to it. Downloads the package, checks its SHA-256 and runs it.
    /// Apps whose setup asks open it, and this waits until the user closed it. A fresh install of an app that knows MatCloud takes the sign-in of
    /// the launcher along (<see cref="CloudService.HandOffAsync"/>; never in the way: without the cloud the app signs in by itself). Returns the
    /// account of MatCloud the app signs in with at its first start, or null.
    /// <paramref name="choices"/> are the answers to the install options of the app (<see cref="InstallOptionsOf"/>, SETUP-08): a
    /// first install passes them to the setup of the app, what is left open takes the default of the app; an update ignores
    /// them (the app keeps what it has), and so does an app without install options.
    /// Runs on a worker thread from the start (detection, download, the package check and the setup ask the system). Every refusal
    /// and failure is in the log with the sentence the user is shown – also the checks before the download.
    /// </summary>
    public static Task<string?> InstallAsync(string appId, InstallChoices? choices = null, CancellationToken cancellationToken = default) =>
        Task.Run(async () =>
        {
            try
            {
                return await InstallOnWorkerAsync(appId, choices, cancellationToken);
            }
            catch (BusinessException exception)
            {
                Log.Warning($"{appId} was not installed or updated: {exception.Message}");
                throw;
            }
        }, CancellationToken.None);

    /// <summary>Removes the app with its own uninstaller (the quiet one when it has one). Its user data stays. Runs on a worker thread.</summary>
    public static Task UninstallAsync(string appId, CancellationToken cancellationToken = default) =>
        Task.Run(() => UninstallOnWorkerAsync(appId, cancellationToken), CancellationToken.None);

    private static async Task<string?> InstallOnWorkerAsync(string appId, InstallChoices? choices, CancellationToken cancellationToken)
    {
        var app = Find(appId) ?? throw new BusinessException("Diese App gibt es nicht.");
        AccessPolicy.EnsureAppChangesAllowed();
        EnsureSupported();

        var installed = Detect(app);
        if (installed is null && CatalogService.IsHidden(app))
        {
            // a built-in app the store does not offer here (§12): one that is installed keeps its updates
            throw new BusinessException($"{app.Name} wird auf diesem System gerade nicht angeboten.");
        }

        // A personal app: only while it is granted, and always a fresh answer of the store with the short-lived address (never the one of a refresh).
        var latest = app.IsPersonal
            ? await FreshPersonalReleaseAsync(app, installed, cancellationToken)
            : await ReleaseToInstallAsync(app, cancellationToken);
        if (latest is null)
        {
            throw new BusinessException($"Für {app.Name} gibt es im Kanal {ChannelName} noch keinen Build für dieses System.");
        }
        if (installed?.Version is { } current && current.Channel == latest.Version.Channel && !latest.Version.IsNewerThan(current))
        {
            throw new BusinessException($"{app.Name} ist schon aktuell ({current.Text}).");
        }

        if (latest.Sha256 is not { Length: 64 })
        {
            throw new BusinessException($"Das Paket von {app.Name} hat keine Prüfsumme – es wird aus Sicherheitsgründen nicht installiert.");
        }

        var isUpdate = installed is not null;
        var setup = AppInstallOptions.SetupFor(app, latest.Installer, choices, isUpdate);
        Begin(app, isUpdate ? AppState.Updating : AppState.Installing, new AppProgress("Herunterladen", 0));
        var folder = Path.Combine(AppPaths.DownloadDirectory, app.Id);
        string? cloudAccount = null;
        try
        {
            Log.Info($"{(isUpdate ? "Updating" : "Installing")} {app.Id} {latest.Version.Text} ({latest.PackageFile})");
            var packageFile = Path.Combine(folder, latest.PackageFile);
            var downloadProgress = new Reporter<double>(fraction => Report(app, new AppProgress("Herunterladen", fraction)));
            if (app.IsPersonal)
            {
                try
                {
                    await StoreApi.DownloadAsync(latest.DownloadUrl, packageFile, latest.Sha256, latest.Size ?? 0, app.Name, downloadProgress, cancellationToken);
                }
                catch (DownloadException exception) when (exception.IsExpiredUrl)
                {
                    // the signed address ran out: once more with a fresh one from the store
                    Log.Warning($"The download address of {app.Id} answered {exception.StatusCode}: asking the store once more");
                    var again = await PersonalLatestAsync(app, Channel, forDownload: true, cancellationToken)
                                ?? throw new FeedException($"Für {app.Name} gibt es im Kanal {ChannelName} noch keinen Build für dieses System.");
                    if (again.Version.Text != latest.Version.Text || again.Sha256 != latest.Sha256 || again.PackageFile != latest.PackageFile)
                    {
                        throw new FeedException(StoreApi.NotMatching(app.Name));
                    }

                    await StoreApi.DownloadAsync(again.DownloadUrl, packageFile, again.Sha256!, again.Size ?? 0, app.Name, downloadProgress, cancellationToken);
                }
            }
            else
            {
                try
                {
                    await ReleaseFeed.DownloadAsync(latest.DownloadUrl, packageFile, latest.Sha256, downloadProgress, cancellationToken);
                }
                catch (ChecksumMismatchException) when (app.Feed == FeedKind.ChannelManifest)
                {
                    // A newer build replaced the package between its manifest and the download: once more with the manifest of that build.
                    var again = await ReadLatestAsync(app, cancellationToken);
                    if (again is not { Sha256.Length: 64 } || string.Equals(again.Sha256, latest.Sha256, StringComparison.OrdinalIgnoreCase))
                    {
                        throw; // the same build: the download is damaged
                    }

                    Log.Warning($"{app.Id} {latest.Version.Text} was replaced by {again.Version.Text} during the download: installing that one");
                    latest = again;
                    setup = AppInstallOptions.SetupFor(app, latest.Installer, choices, isUpdate);
                    packageFile = Path.Combine(folder, latest.PackageFile);
                    await ReleaseFeed.DownloadAsync(latest.DownloadUrl, packageFile, latest.Sha256!, downloadProgress, cancellationToken);
                }
            }

            if (!isUpdate && app.CloudApp is not null && CloudService.IsConnected)
            {
                Report(app, new AppProgress("Anmeldung bei der MatCloud"));
                cloudAccount = await CloudService.HandOffAsync(app, latest.Version.Text, cancellationToken);
            }

            await AppSystem.Current.InstallAsync(app, packageFile, installed, setup, new Reporter<string>(step => Report(app, new AppProgress(step))), cancellationToken);

            var now = Detect(app);
            SetInstalled(app, now);

            if (now is null)
            {
                CloudService.ForgetHandoff(app);
                throw new BusinessException(!OperatingSystem.IsWindows() || setup.WindowsQuiet
                    ? $"{app.Name} wurde nicht installiert. Details stehen im Protokoll."
                    : $"{app.Name} wurde nicht installiert – das Setup wurde abgebrochen.");
            }

            Log.Info($"{app.Id} is installed: {now.VersionText} in {now.Location}");
            return cloudAccount;
        }
        catch (Exception exception) when (exception is FeedException or AppSystemException or IOException or UnauthorizedAccessException)
        {
            Log.Error($"{(isUpdate ? "Update" : "Installation")} of {app.Id} failed", exception);
            // the app may be there all the same (macOS: copied, but its options refused): then it keeps the sign-in
            var now = Detect(app);
            SetInstalled(app, now);

            if (!isUpdate && now is null)
            {
                CloudService.ForgetHandoff(app);
            }

            throw new BusinessException(exception.Message);
        }
        finally
        {
            End(app);
            DeleteFolder(folder);
        }
    }

    private static async Task UninstallOnWorkerAsync(string appId, CancellationToken cancellationToken)
    {
        // every app that is installed can be removed – a personal one also when it is no longer granted or nobody can tell
        var app = Find(appId) ?? throw new BusinessException("Diese App gibt es nicht.");
        AccessPolicy.EnsureAppChangesAllowed();
        EnsureSupported();
        var installed = Detect(app) ?? throw new BusinessException($"{app.Name} ist nicht installiert.");

        Begin(app, AppState.Removing, new AppProgress($"{app.Name} wird entfernt"));
        try
        {
            Log.Info($"Removing {app.Id} {installed.VersionText} from {installed.Location}");
            await AppSystem.Current.UninstallAsync(app, installed, new Reporter<string>(step => Report(app, new AppProgress(step))), cancellationToken);

            var now = Detect(app);
            SetInstalled(app, now);

            if (now is not null)
            {
                throw new BusinessException($"{app.Name} ist noch installiert – die Deinstallation wurde abgebrochen.");
            }

            Log.Info($"{app.Id} was removed");
            CloudService.ForgetHandoff(app);
            if (app.IsPersonal)
            {
                ReportInstalledToCatalog();
            }
        }
        catch (Exception exception) when (exception is AppSystemException or IOException or UnauthorizedAccessException)
        {
            Log.Error($"Removing {app.Id} failed", exception);
            throw new BusinessException(exception.Message);
        }
        finally
        {
            End(app);
        }
    }

    /// <summary>
    /// Starts the installed app (a running one shows its window: every Thix app runs once per user). The start runs on a worker
    /// thread: Windows checks a freshly installed program inside CreateProcess, which can take seconds.
    /// </summary>
    public static async Task LaunchAsync(string appId)
    {
        var status = Get(appId);
        EnsureSupported();
        if (status.Installed is null)
        {
            throw new BusinessException($"{status.App.Name} ist nicht installiert.");
        }

        if (status.IsBusy)
        {
            throw new BusinessException($"{status.App.Name} wird gerade geändert – gleich noch einmal versuchen.");
        }

        if (status.Installed.Executable is null)
        {
            throw new BusinessException($"Die Programmdatei von {status.App.Name} wurde nicht gefunden. Eine neue Installation behebt das.");
        }

        try
        {
            var installed = status.Installed;
            await Task.Run(() => AppSystem.Current.Launch(status.App, installed));
            Log.Info($"Started {status.App.Id}");
        }
        catch (AppSystemException exception)
        {
            throw new BusinessException(exception.Message);
        }
    }

    /// <summary>
    /// Updates every app that has an update; <paramref name="quietOnly"/> leaves out apps whose setup asks (the automatic
    /// update runs without anybody at the computer). One after the other; an app that is being changed right now is left
    /// alone. Only one run at a time. Returns what was updated and what failed, with the reason.
    /// </summary>
    public static async Task<AppUpdateReport> UpdateAllAsync(bool quietOnly, CancellationToken cancellationToken = default)
    {
        AccessPolicy.EnsureAppChangesAllowed();
        EnsureSupported();
        lock (Gate)
        {
            if (_actionsPaused)
            {
                throw new BusinessException(PausedMessage);
            }

            if (_isUpdatingAll)
            {
                throw new BusinessException("Die Apps werden gerade aktualisiert – bitte warten, bis das fertig ist.");
            }

            _isUpdatingAll = true;
        }

        RaiseChanged();
        var report = new AppUpdateReport();
        try
        {
            foreach (var status in All().Where(status => status.HasUpdate && !status.IsBusy && (!quietOnly || status.App.InstallsQuietly)))
            {
                try
                {
                    await InstallAsync(status.App.Id, cancellationToken: cancellationToken);
                    report.Updated.Add(status.App.Name);
                }
                catch (BusinessException exception)
                {
                    report.Failed.Add((status.App.Name, exception.Message));
                }
            }
        }
        finally
        {
            lock (Gate)
            {
                _isUpdatingAll = false;
            }

            RaiseChanged();
        }

        return report;
    }

    /// <summary>Forgets every state (tests).</summary>
    internal static void ResetForTests()
    {
        lock (Gate)
        {
            Entries.Clear();
            _generation++;
            _refresh = null;
            _detection = null;
            _hasDetected = false;
            _isUpdatingAll = false;
            _actionsPaused = false;
            _lastApps = AppCatalog.Apps;
            LastRefresh = null;
        }

        StoreService.ResetForTests();
    }

    private static async Task RefreshAllAsync(CancellationToken cancellationToken)
    {
        var channel = Channel;
        var stamps = StampsNow();
        await Task.WhenAll(Everything().Select(async app =>
        {
            var installed = Detect(app);
            AppRelease? latest = null;
            string? error = null;
            try
            {
                // a personal app is asked only while it is granted (never "Update verfügbar" otherwise), without a download address
                latest = !app.IsPersonal ? await ReleaseFeed.LatestAsync(app, channel, UpdateService.PlatformKey, cancellationToken)
                    : CatalogService.AccessOf(app, installed is not null) == AppAccess.Granted ? await PersonalLatestAsync(app, channel, forDownload: false, cancellationToken)
                    : null;
            }
            catch (StoreAnswerException exception) when (exception is { Status: 404, Code: "app_not_available" })
            {
                // marked as no longer granted: no error, no update
            }
            catch (FeedException exception)
            {
                Log.Warning($"Feed of {app.Id} could not be read: {exception.Message} ({exception.InnerException?.Message})");
                error = exception.Message;
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                // one app whose answer the launcher did not expect never ends the refresh of the others (their updates, the notices)
                Log.Error($"Feed of {app.Id} failed unexpectedly", exception);
                error = $"Die Angaben zu {app.Name} konnten nicht gelesen werden.";
            }

            lock (Gate)
            {
                var entry = EntryOf(app);
                if (IsCurrent(app, entry, stamps))
                {
                    entry.Installed = installed;
                    entry.Detected = true;
                }

                if (error is null || entry.LatestChannel != channel)
                {
                    entry.Latest = latest;
                    entry.LatestChannel = channel;
                }

                entry.FeedError = error;
            }
        }));

        var current = false;
        lock (Gate)
        {
            current = stamps.Generation == _generation;
            _hasDetected |= current;
        }

        if (current)
        {
            ReportInstalledToCatalog();
        }

        LastRefresh = AppClock.Now;
        RaiseChanged();
    }

    /// <summary>Asks the system for every app (worker thread) and keeps what it said, unless an action changed the app meanwhile.</summary>
    private static void DetectAll(IAppSystem system, int generation)
    {
        try
        {
            if (DetectSome(Everything(), system, generation, isComplete: true))
            {
                ReportInstalledToCatalog();
            }

            RaiseChanged();
        }
        catch (Exception exception)
        {
            // a fire-and-forget task: whatever went wrong goes into the log, the state keeps what it knew
            Log.Error("Detecting the installed apps failed", exception);
        }
    }

    /// <summary>Asks the system for <paramref name="apps"/> and keeps it; false when a reset of the tests came in between.</summary>
    private static bool DetectSome(IReadOnlyList<ThixApp> apps, IAppSystem system, int generation, bool isComplete)
    {
        var stamps = StampsNow();
        var found = apps.Select(app => (App: app, Installed: Detect(app, system))).ToList();
        lock (Gate)
        {
            if (generation != _generation)
            {
                return false;
            }

            foreach (var (app, installed) in found)
            {
                var entry = EntryOf(app);
                if (IsCurrent(app, entry, stamps))
                {
                    entry.Installed = installed;
                    entry.Detected = true;
                }
            }

            _hasDetected |= isComplete;
        }

        return true;
    }

    /// <summary>
    /// The personal apps changed (a catalog, the cache, a sign-in or sign-out): apps the launcher has not looked for yet are detected on a
    /// worker thread (a cached app installed before a restart shows again), and the pages hear of it.
    /// </summary>
    private static void OnCatalogChanged()
    {
        List<ThixApp> undetected;
        int generation;
        lock (Gate)
        {
            generation = _generation;
            undetected = CatalogService.KnownApps.Where(app => !Entries.TryGetValue(app.Id, out var entry) || !entry.Detected).ToList();
        }

        if (undetected.Count > 0)
        {
            var system = AppSystem.Current;
            _ = Task.Run(() =>
            {
                try
                {
                    if (DetectSome(undetected, system, generation, isComplete: false) && HasDetected)
                    {
                        ReportInstalledToCatalog();
                    }

                    RaiseChanged();
                }
                catch (Exception exception)
                {
                    Log.Error("Detecting the personal apps failed", exception);
                }
            });
        }

        RaiseChanged();
    }

    /// <summary>After a detection: the catalog keeps a retained personal app only while it is installed (never under <see cref="Gate"/>).</summary>
    private static void ReportInstalledToCatalog()
    {
        HashSet<string> installed;
        lock (Gate)
        {
            if (!_hasDetected)
            {
                return;
            }

            installed = InstalledIdsUnderGate();
        }

        CatalogService.ForgetUninstalled(installed);
    }

    /// <summary>Every app the launcher may find on this computer: the built-in ones and every personal one it knows (also hidden ones).</summary>
    private static IReadOnlyList<ThixApp> Everything()
    {
        var known = CatalogService.KnownApps;
        return known.Count == 0 ? AppCatalog.Apps : [.. AppCatalog.Apps, .. known];
    }

    /// <summary>The ids of the installed apps (under <see cref="Gate"/>).</summary>
    private static HashSet<string> InstalledIdsUnderGate() =>
        Entries.Where(pair => pair.Value.Installed is not null).Select(pair => pair.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The newest build of a personal app from the store, with a ticket that may go there (<see cref="CatalogService.TrustedTicketAsync"/>):
    /// a refused ticket is replaced once; the answer app_not_available marks the app as no longer granted at once; a redirect drops the ticket.
    /// </summary>
    private static async Task<AppRelease?> PersonalLatestAsync(ThixApp app, string channel, bool forDownload, CancellationToken cancellationToken)
    {
        // the platform the store knows (Windows on ARM takes the x64 build, like the launcher itself)
        var platform = PersonalAppRules.StorePlatform ?? throw new FeedException(PersonalAppRules.NoPlatformMessage);
        for (var attempt = 0; ; attempt++)
        {
            var answer = await CatalogService.TrustedTicketAsync(cancellationToken);
            if (answer.Ticket is null)
            {
                throw new FeedException(answer.Problem == PersonalCatalogState.Off
                    ? $"Für {app.Name} bitte zuerst bei der MatCloud anmelden."
                    : StoreApi.Unreachable(app.Name));
            }

            try
            {
                return await ReleaseFeed.LatestAsync(app, channel, platform, cancellationToken, answer.Ticket, forDownload);
            }
            catch (StoreAnswerException exception) when (exception.IsTicketRefused && attempt == 0)
            {
                Log.Warning($"The store refused the ticket for {app.Id} ({exception.Code}): asking MatCloud for a new one");
                CloudService.ForgetStoreTicket();
            }
            catch (StoreAnswerException exception)
            {
                if (exception is { Status: 404, Code: "app_not_available" })
                {
                    CatalogService.MarkNoLongerGranted(app.Id);
                }
                else if (exception is { Status: 403, Code: "issuer_untrusted" })
                {
                    CatalogService.ForgetIssuers();
                }

                if (exception.IsRedirect || exception.IsTicketRefused)
                {
                    CloudService.ForgetStoreTicket();
                }

                throw;
            }
        }
    }

    /// <summary>
    /// The build to install of a personal app: first its access (granted to the signed-in account), then a fresh answer of the store with the
    /// download address (signature, file name and address checked by <see cref="ReleaseFeed"/>).
    /// </summary>
    private static async Task<AppRelease?> FreshPersonalReleaseAsync(ThixApp app, InstalledApp? installed, CancellationToken cancellationToken)
    {
        switch (CatalogService.AccessOf(app, installed is not null))
        {
            case AppAccess.Granted:
                break;
            case AppAccess.NoLongerGranted:
                throw new BusinessException($"{app.Name} ist für dein Konto nicht mehr freigegeben.");
            default:
                throw new BusinessException(CloudService.IsConnected && !AccessPolicy.IsCloudDisabled
                    ? StoreApi.Unreachable(app.Name)
                    : $"Für {app.Name} bitte zuerst bei der MatCloud anmelden.");
        }

        var channel = Channel;
        try
        {
            var latest = await PersonalLatestAsync(app, channel, forDownload: true, cancellationToken);
            lock (Gate)
            {
                var entry = EntryOf(app);
                entry.Latest = latest;
                entry.LatestChannel = channel;
                entry.FeedError = null;
            }

            return latest;
        }
        catch (FeedException exception)
        {
            throw new BusinessException(exception.Message);
        }
    }

    /// <summary>The installation an action found afterwards; a detection that started before it does not overwrite it.</summary>
    private static void SetInstalled(ThixApp app, InstalledApp? installed)
    {
        lock (Gate)
        {
            var entry = EntryOf(app);
            entry.Installed = installed;
            entry.Detected = true;
            entry.Stamp++;
        }
    }

    private static Stamps StampsNow()
    {
        lock (Gate)
        {
            return new Stamps(_generation, Entries.ToDictionary(pair => pair.Key, pair => pair.Value.Stamp, StringComparer.OrdinalIgnoreCase));
        }
    }

    /// <summary>A detection may write the app's state: no action changed it since the detection began, and none runs now (under <see cref="Gate"/>).</summary>
    private static bool IsCurrent(ThixApp app, Entry entry, Stamps stamps) =>
        stamps.Generation == _generation && entry.Busy is null && entry.Stamp == stamps.ByApp.GetValueOrDefault(app.Id);

    /// <summary>
    /// The build an install or update downloads. A rolling channel (<see cref="FeedKind.ChannelManifest"/>) puts every build under the same
    /// address and replaces the package there, so its manifest is read again right before: the answer of the last refresh may be hours old
    /// and name the build before – whose checksum no longer matches the package (ThixGlide, 6 December 2026: every install "beschädigt" until the
    /// next refresh). A manifest that cannot be read now leaves the last answer; single GitHub releases never change.
    /// </summary>
    private static async Task<AppRelease?> ReleaseToInstallAsync(ThixApp app, CancellationToken cancellationToken)
    {
        var known = LatestOf(app);
        if (known is null || app.Feed != FeedKind.ChannelManifest)
        {
            return known ?? await ReadLatestAsync(app, cancellationToken);
        }

        try
        {
            return await ReadLatestAsync(app, cancellationToken);
        }
        catch (BusinessException exception)
        {
            Log.Warning($"The manifest of {app.Id} could not be read again ({exception.Message}): installing {known.Version.Text} as read before");
            return known;
        }
    }

    private static async Task<AppRelease?> ReadLatestAsync(ThixApp app, CancellationToken cancellationToken)
    {
        var channel = Channel;
        try
        {
            var latest = await ReleaseFeed.LatestAsync(app, channel, UpdateService.PlatformKey, cancellationToken);
            lock (Gate)
            {
                var entry = EntryOf(app);
                entry.Latest = latest;
                entry.LatestChannel = channel;
                entry.FeedError = null;
            }

            return latest;
        }
        catch (FeedException exception)
        {
            throw new BusinessException(exception.Message);
        }
    }

    /// <summary>
    /// The state kept in memory – never a question to the system (this runs on the UI thread). The first look before any
    /// detection starts one on a worker thread; until it is done the app counts as not installed.
    /// </summary>
    private static AppStatus StatusOf(ThixApp app)
    {
        var channel = Channel;
        bool startDetection;
        InstalledApp? installed;
        AppRelease? latest;
        AppState? busy;
        string? feedError;
        AppProgress? progress;
        lock (Gate)
        {
            startDetection = !_hasDetected && _detection is null && _refresh is not { IsCompleted: false };
            var entry = EntryOf(app);
            installed = entry.Installed;
            latest = entry.LatestChannel == channel ? entry.Latest : null;
            busy = entry.Busy;
            feedError = entry.FeedError;
            progress = entry.Progress;
        }

        // a personal app that is not granted (any more, or right now) offers no build: never "Update verfügbar", never "Installieren"
        var access = CatalogService.AccessOf(app, installed is not null);
        if (access is AppAccess.NoLongerGranted or AppAccess.Unverified)
        {
            latest = null;
            feedError = null;
        }

        var status = new AppStatus(app, installed, latest, busy ?? StateOf(installed, latest), feedError, progress, access);
        if (startDetection)
        {
            _ = DetectInstalledAsync();
        }

        return status;
    }

    private static AppState StateOf(InstalledApp? installed, AppRelease? latest)
    {
        if (installed is null)
        {
            return AppState.NotInstalled;
        }

        return latest is not null && installed.Version is { } current && latest.Version.IsNewerThan(current)
            ? AppState.UpdateAvailable
            : AppState.Installed;
    }

    private static AppRelease? LatestOf(ThixApp app)
    {
        lock (Gate)
        {
            var entry = EntryOf(app);
            return entry.LatestChannel == Channel ? entry.Latest : null;
        }
    }

    private static InstalledApp? Detect(ThixApp app, IAppSystem? system = null)
    {
        try
        {
            return (system ?? AppSystem.Current).Detect(app);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Log.Warning($"Could not detect {app.Id}: {exception.Message}");
            return null;
        }
    }

    private static void EnsureSupported()
    {
        if (!AppSystem.Current.IsSupported)
        {
            throw new BusinessException("Auf diesem System kann ThixLauncher keine Apps installieren (nur Windows und macOS).");
        }
    }

    /// <summary>Marks the app as busy; a second action on the same app is refused.</summary>
    private static void Begin(ThixApp app, AppState state, AppProgress progress)
    {
        lock (Gate)
        {
            if (_actionsPaused)
            {
                throw new BusinessException(PausedMessage);
            }

            var entry = EntryOf(app);
            if (entry.Busy is not null)
            {
                throw new BusinessException($"{app.Name} wird gerade geändert – bitte warten, bis das fertig ist.");
            }

            entry.Busy = state;
            entry.Progress = progress;
        }

        RaiseChanged();
    }

    private static void Report(ThixApp app, AppProgress progress)
    {
        lock (Gate)
        {
            EntryOf(app).Progress = progress;
        }

        RaiseChanged();
    }

    private static void End(ThixApp app)
    {
        lock (Gate)
        {
            var entry = EntryOf(app);
            entry.Busy = null;
            entry.Progress = null;
        }

        RaiseChanged();
    }

    private static Entry EntryOf(ThixApp app)
    {
        if (!Entries.TryGetValue(app.Id, out var entry))
        {
            entry = new Entry();
            Entries[app.Id] = entry;
        }

        return entry;
    }

    private static bool Fits(AppStatus status, AppFilter filter) => filter switch
    {
        AppFilter.Installed => status.IsInstalled,
        AppFilter.Updates => status.HasUpdate || status.State == AppState.Updating,
        AppFilter.NotInstalled => !status.IsInstalled,
        _ => true,
    };

    private static bool Mentions(ThixApp app, string search) =>
        app.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase) ||
        app.Tagline.Contains(search, StringComparison.CurrentCultureIgnoreCase) ||
        app.Description.Contains(search, StringComparison.CurrentCultureIgnoreCase);

    /// <summary>What needs attention first: updates and running actions, then installed apps, then the rest.</summary>
    private static int Rank(AppStatus status) => status.State switch
    {
        AppState.UpdateAvailable or AppState.Installing or AppState.Updating or AppState.Removing => 0,
        AppState.Installed => 1,
        _ => 2,
    };

    /// <summary>Tells the UI: every change of a state, and – when the list itself changed (a personal app came, went or changed) – <see cref="AppsChanged"/>.</summary>
    private static void RaiseChanged()
    {
        var apps = Apps;
        bool listChanged;
        lock (Gate)
        {
            listChanged = !apps.SequenceEqual(_lastApps, ReferenceEqualityComparer.Instance);
            if (listChanged)
            {
                _lastApps = apps;
            }
        }

        if (listChanged)
        {
            AppsChanged?.Invoke(null, EventArgs.Empty);
        }

        Changed?.Invoke(null, EventArgs.Empty);
    }

    private static void DeleteFolder(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.Warning($"Could not delete {folder}: {exception.Message}");
        }
    }

    private sealed class Entry
    {
        public InstalledApp? Installed { get; set; }

        public AppRelease? Latest { get; set; }

        /// <summary>The channel <see cref="Latest"/> was read for: after a change of the setting it does not count.</summary>
        public string? LatestChannel { get; set; }

        public string? FeedError { get; set; }

        public AppState? Busy { get; set; }

        public AppProgress? Progress { get; set; }

        /// <summary>Counts the installations an action set (<see cref="SetInstalled"/>).</summary>
        public int Stamp { get; set; }

        /// <summary>The system was asked for this app at least once (a personal app the catalog brings later is looked for then).</summary>
        public bool Detected { get; set; }
    }

    /// <summary>The generation and each app's <see cref="Entry.Stamp"/> when a detection began.</summary>
    private sealed record Stamps(int Generation, Dictionary<string, int> ByApp);

    /// <summary>Reports straight away on the thread that reports (Progress&lt;T&gt; would post to the UI thread of the caller).</summary>
    private sealed class Reporter<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}

/// <summary>What "Alle aktualisieren" did.</summary>
public sealed class AppUpdateReport
{
    public List<string> Updated { get; } = [];

    public List<(string App, string Reason)> Failed { get; } = [];
}
