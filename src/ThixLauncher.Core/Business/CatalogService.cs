using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MatCloud.Contract.Store;
using ThixLauncher.Core.Infrastructure;
using ThixLauncher.Core.Models;

namespace ThixLauncher.Core.Business;

/// <summary>Where the personal apps of the signed-in account stand.</summary>
public enum PersonalCatalogState
{
    /// <summary>Not signed in at MatCloud (or the cloud is switched off by policy).</summary>
    Off,

    /// <summary>The catalog is being fetched (or not yet fetched since the start).</summary>
    Loading,

    /// <summary>The store answered the catalog of the account.</summary>
    Ready,

    /// <summary>The MatCloud gives no ticket for the store (an older one, or it refuses).</summary>
    NotSupported,

    /// <summary>The store does not trust this MatCloud: nothing went to the store.</summary>
    IssuerUntrusted,

    /// <summary>MatCloud or the store did not answer (properly): the cache counts.</summary>
    Unavailable,
}

/// <summary>The personal apps as the settings page shows them: the state, how many the account has, when they were fetched, the sentence.</summary>
public sealed record PersonalCatalogStatus(PersonalCatalogState State, int Count, DateTimeOffset? FetchedAt, string Message);

/// <summary>
/// The personal apps of the account ThixLauncher is signed in with at MatCloud (docs/PERSONAL-APPS.md §3.1, §7.3, §7.5): with a ticket of
/// MatCloud – sent only to a store that trusts its issuer (the list of issuers, SHA-256 only, in memory for an hour) – it fetches the
/// catalog of the account from the store on thixapps.de, checks every entry (<see cref="PersonalAppRules"/>; a bad one is dropped alone),
/// keeps it with the logos in the data folder (personal-apps.json, personal-apps/&lt;id&gt;.png: no ticket, no token, no address) and tells
/// <see cref="Changed"/>. Two lists: <c>apps</c> (the latest catalog of the cache's account) and <c>retained</c> (entries that are no longer
/// in it but were installed); <see cref="KnownApps"/> is both, free of collisions with the built-in apps and the launcher. What is visible
/// and what access an app has (<see cref="AccessOf"/>) follows the table of §7.5; <see cref="AppService"/> filters with it. This class never
/// calls <see cref="AppService"/>: the installed state comes in as an argument (<see cref="ForgetUninstalled"/> after each detection).
/// The store also rules the BUILT-IN apps (§12): which of them it does not offer here – "hidden" of the account's catalog, or without it
/// GET /public (no ticket), kept in personal-apps.json and public-rules.json (<see cref="IsHidden"/>; an installed app stays shown).
/// Everything that touches the network or the disk runs on a worker thread.
/// </summary>
public static class CatalogService
{
    /// <summary>The cache in the data folder.</summary>
    public const string CacheFileName = "personal-apps.json";

    /// <summary>The folder of the logos in the data folder.</summary>
    public const string LogoFolderName = "personal-apps";

    /// <summary>The rules of the built-in apps for a launcher without sign-in (§12) in the data folder.</summary>
    public const string PublicRulesFileName = "public-rules.json";

    private const int CacheVersion = 1;

    private static readonly TimeSpan AutomaticInterval = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan IssuersMaxAge = TimeSpan.FromHours(1);

    private static readonly object Gate = new();
    private static readonly object FileGate = new();
    private static readonly HashSet<string> LoggedCollisions = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> NoLongerGranted = new(StringComparer.OrdinalIgnoreCase);

    private static Cache _cache = Cache.Empty;
    private static PublicRules _public = PublicRules.Empty;
    private static IReadOnlyList<ThixApp> _known = [];
    private static PersonalCatalogState? _outcome;
    private static string? _outcomeMessage;
    private static Task? _refresh;
    private static DateTimeOffset? _lastRun;
    private static (DateTimeOffset At, IReadOnlySet<string> Hashes)? _issuers;

    /// <summary>The personal apps or their state changed (any thread): <see cref="AppService"/> reconciles its list and raises <see cref="AppService.AppsChanged"/>.</summary>
    public static event EventHandler? Changed;

    /// <summary>The personal apps as the settings page shows them.</summary>
    public static PersonalCatalogStatus Status
    {
        get
        {
            lock (Gate)
            {
                var state = !IsSignedIn() ? PersonalCatalogState.Off
                    : _refresh is { IsCompleted: false } ? PersonalCatalogState.Loading
                    : _outcome ?? PersonalCatalogState.Loading;
                var current = IsCacheAccount();
                var count = current ? _known.Count(app => _cache.Apps.Any(entry => entry.App == app)) : 0;
                return new PersonalCatalogStatus(state, count, current ? _cache.FetchedAt : null, MessageOf(state, count));
            }
        }
    }

    /// <summary>Every valid cached personal app (apps, then retained, each by id), free of collisions with the built-in apps and the launcher.</summary>
    public static IReadOnlyList<ThixApp> KnownApps
    {
        get
        {
            lock (Gate)
            {
                return _known;
            }
        }
    }

    /// <summary>The folder of the logos.</summary>
    internal static string LogoFolder => Path.Combine(AppPaths.DataDirectory, LogoFolderName);

    private static string CacheFile => Path.Combine(AppPaths.DataDirectory, CacheFileName);

    /// <summary>Tests: told at every access to the disk ("read", "write", "logos") on the thread that does it.</summary>
    internal static Action<string>? DiskAccessForTests { get; set; }

    /// <summary>
    /// Why the launcher shows <paramref name="app"/> (§7.5): <see cref="AppAccess.Public"/> for a built-in one; a personal one of the latest
    /// catalog of the signed-in account is <see cref="AppAccess.Granted"/> (also while the store is not reached); one that is no longer in
    /// it is <see cref="AppAccess.NoLongerGranted"/>; everything else (signed out, another account, an untrusted or older MatCloud, the store
    /// not reached for a retained one) is <see cref="AppAccess.Unverified"/>.
    /// </summary>
    public static AppAccess AccessOf(ThixApp app, bool installed)
    {
        if (!app.IsPersonal)
        {
            return AppAccess.Public;
        }

        lock (Gate)
        {
            var current = IsCacheAccount();
            var trusted = _outcome is not (PersonalCatalogState.IssuerUntrusted or PersonalCatalogState.NotSupported);
            if (current && trusted && _cache.Apps.Any(entry => entry.App.Id == app.Id))
            {
                return NoLongerGranted.Contains(app.Id) ? AppAccess.NoLongerGranted : AppAccess.Granted;
            }

            return current && _outcome == PersonalCatalogState.Ready ? AppAccess.NoLongerGranted : AppAccess.Unverified;
        }
    }

    /// <summary>
    /// The app is shown: an installed one always; a built-in one unless the store hides it here (<see cref="IsHidden"/>, §12); a personal one
    /// when it is granted (§7.5).
    /// </summary>
    public static bool IsVisible(ThixApp app, bool installed) =>
        installed || (app.IsPersonal ? AccessOf(app, installed) == AppAccess.Granted : !IsHidden(app));

    /// <summary>
    /// The store does not want this BUILT-IN app offered on this system (§12): the rules of the latest catalog of the signed-in account while
    /// it is the account of the cache, else the rules for a launcher without sign-in (both kept on disk; none yet = nothing hidden). Never a
    /// personal app. An installed app is shown anyway (<see cref="IsVisible"/>).
    /// </summary>
    public static bool IsHidden(ThixApp app)
    {
        if (app.IsPersonal)
        {
            return false;
        }

        lock (Gate)
        {
            return ActiveHidden().Contains(app.Id);
        }
    }

    /// <summary>The store hides at least one built-in app right now (<see cref="AppService"/> keeps its short way otherwise).</summary>
    public static bool HidesAny
    {
        get
        {
            lock (Gate)
            {
                return ActiveHidden().Count > 0;
            }
        }
    }

    /// <summary>The logo of a personal app kept in the data folder, or null (none, or not a personal app).</summary>
    public static string? LogoFile(string appId)
    {
        lock (Gate)
        {
            return _known.FirstOrDefault(app => string.Equals(app.Id, appId, StringComparison.OrdinalIgnoreCase)) is { LogoSha256: not null } app
                ? Path.Combine(LogoFolder, app.Id + ".png")
                : null;
        }
    }

    /// <summary>The SHA-256 of the logo of a personal app (the key of the UI's logo cache), or null.</summary>
    public static string? LogoSha256(string appId)
    {
        lock (Gate)
        {
            return _known.FirstOrDefault(app => string.Equals(app.Id, appId, StringComparison.OrdinalIgnoreCase))?.LogoSha256;
        }
    }

    /// <summary>
    /// Fetches the catalog of the signed-in account (worker thread; one at a time – a running one is joined; never throws). Not signed in, or
    /// the catalog did not come: only the rules of the built-in apps for a launcher without sign-in are asked (GET /public, no ticket, §12).
    /// An automatic call runs at most every 5 minutes, <paramref name="manual"/> ("Nach Updates suchen", "Jetzt abrufen", a sign-in) always.
    /// </summary>
    public static Task RefreshAsync(bool manual = false, CancellationToken ct = default)
    {
        lock (Gate)
        {
            if (_refresh is { IsCompleted: false } running)
            {
                return running;
            }

            if (!IsSignedIn())
            {
                _outcome = PersonalCatalogState.Off;
                _outcomeMessage = null;
            }

            if (manual || _lastRun is not { } last || AppClock.UtcNow - last >= AutomaticInterval)
            {
                if (manual)
                {
                    // "Jetzt abrufen" after the owner trusted this MatCloud: the list of issuers is asked again (it is small and not personal)
                    _issuers = null;
                }

                _lastRun = AppClock.UtcNow;
                _refresh = Task.Run(() => RunAsync(ct), CancellationToken.None);
                RaiseChangedLater();
                return _refresh;
            }
        }

        RaiseChanged();
        return Task.CompletedTask;
    }

    /// <summary>The store answered a release with JSON {"error":"app_not_available"}: the app counts as no longer granted until the next catalog.</summary>
    public static void MarkNoLongerGranted(string appId)
    {
        lock (Gate)
        {
            if (!_cache.Apps.Any(entry => string.Equals(entry.App.Id, appId, StringComparison.OrdinalIgnoreCase)) || !NoLongerGranted.Add(appId))
            {
                return;
            }
        }

        Log.Info($"The store says {appId} is no longer granted to this account");
        RaiseChanged();
    }

    /// <summary>
    /// After each detection (<see cref="AppService"/>): the ids of every installed app. Retained entries that are not installed drop out – an
    /// entry that left the catalog is kept only while it is installed (the detection after every catalog tells). Runs on the caller's
    /// thread – a worker.
    /// </summary>
    public static void ForgetUninstalled(IReadOnlySet<string> installedIds)
    {
        bool changed;
        lock (Gate)
        {
            var keep = _cache.Retained.Where(entry => installedIds.Contains(entry.App.Id)).ToList();
            changed = keep.Count != _cache.Retained.Count;
            if (changed)
            {
                _cache = _cache with { Retained = keep };
                RebuildKnown();
            }
        }

        if (changed)
        {
            Save();
            RaiseChanged();
        }
    }

    /// <summary>Reads the cache at the start, before the first detection (worker thread). An unreadable file counts as empty.</summary>
    public static Task LoadCacheAsync() => Task.Run(() =>
    {
        var cache = ReadCache();
        var rules = ReadPublicRules();
        lock (Gate)
        {
            _cache = Clean(cache);
            _public = rules;
            RebuildKnown();
        }

        RaiseChanged();
    });

    /// <summary>
    /// A ticket of MatCloud that may go to the store: the store's list of issuers names the SHA-256 of its issuer. Otherwise none, and why:
    /// not signed in, an older MatCloud, an issuer the store does not trust (nothing is sent to the store then), or no answer.
    /// </summary>
    internal static async Task<StoreTicketAnswer> TrustedTicketAsync(CancellationToken ct)
    {
        var answer = await CloudService.RequestStoreTicketAsync(ct);
        if (answer.Ticket is not { } ticket)
        {
            if (answer.Problem is PersonalCatalogState.NotSupported)
            {
                SetOutcome(PersonalCatalogState.NotSupported, null);
            }

            return answer;
        }

        IReadOnlySet<string> hashes;
        try
        {
            hashes = await IssuersAsync(ct);
        }
        catch (StoreAnswerException exception)
        {
            Log.Warning($"The store's list of issuers: {exception.Message} ({exception.Status} {exception.Code})");
            return new StoreTicketAnswer(null, PersonalCatalogState.Unavailable,
                exception.Code == "store_not_configured" ? "Persönliche Apps sind im Store noch nicht eingerichtet." : null);
        }

        if (!hashes.Contains(Sha256(ticket.Issuer.TrimEnd('/'))))
        {
            Log.Warning("The store does not trust the issuer of this MatCloud: no ticket goes to the store");
            ForgetIssuers(); // asked again next time: the owner may trust it any moment
            SetOutcome(PersonalCatalogState.IssuerUntrusted, null);
            return new StoreTicketAnswer(null, PersonalCatalogState.IssuerUntrusted);
        }

        return answer;
    }

    /// <summary>The store refused the issuer after all (403 issuer_untrusted): the list is asked again the next time.</summary>
    internal static void ForgetIssuers()
    {
        lock (Gate)
        {
            _issuers = null;
        }
    }

    /// <summary>Forgets everything kept in memory (tests).</summary>
    internal static void ResetForTests()
    {
        lock (Gate)
        {
            _cache = Cache.Empty;
            _public = PublicRules.Empty;
            _known = [];
            _outcome = null;
            _outcomeMessage = null;
            _refresh = null;
            _lastRun = null;
            _issuers = null;
            NoLongerGranted.Clear();
            LoggedCollisions.Clear();
        }
    }

    private static async Task RunAsync(CancellationToken ct)
    {
        PersonalCatalogState state;
        string? message = null;
        try
        {
            (state, message) = IsSignedIn() ? await FetchAsync(ct) : (PersonalCatalogState.Off, null);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            Log.Error("Fetching the personal apps failed", exception);
            state = PersonalCatalogState.Unavailable;
        }
        catch (OperationCanceledException)
        {
            state = PersonalCatalogState.Unavailable;
        }

        SetOutcome(state, message, raise: false);
        if (state != PersonalCatalogState.Ready)
        {
            // without the account's catalog the rules for a launcher without sign-in count (§12)
            await RefreshPublicRulesAsync(ct);
        }

        RaiseChanged();
    }

    /// <summary>
    /// The rules of the built-in apps for a launcher without sign-in (GET /public: no ticket, nothing personal, §12), kept in
    /// public-rules.json. A store that does not answer (or an older one without the route) leaves the kept rules as they are. Never throws.
    /// </summary>
    private static async Task RefreshPublicRulesAsync(CancellationToken ct)
    {
        if (PersonalAppRules.StorePlatform is not { } platform)
        {
            return;
        }

        try
        {
            var hidden = await StoreApi.PublicHiddenAsync(platform, ct);
            lock (Gate)
            {
                _public = new PublicRules(platform, AppClock.UtcNow, hidden);
            }

            SavePublicRules();
            if (hidden.Count > 0)
            {
                Log.Info($"The store hides {hidden.Count} built-in app(s) from a launcher without sign-in: {string.Join(", ", hidden.Order(StringComparer.Ordinal))}");
            }
        }
        catch (StoreAnswerException exception)
        {
            Log.Warning($"The rules of the built-in apps: {exception.Message} ({exception.Status} {exception.Code}) – the kept ones count");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
    }

    private static async Task<(PersonalCatalogState State, string? Message)> FetchAsync(CancellationToken ct)
    {
        var cloud = SettingsService.Get().Cloud;
        if (PersonalAppRules.StorePlatform is not { } platform)
        {
            return (PersonalCatalogState.Unavailable, PersonalAppRules.NoPlatformMessage);
        }

        JsonDocument? document = null;
        IReadOnlyDictionary<string, string> knownLogos = new Dictionary<string, string>();
        for (var attempt = 0; document is null; attempt++)
        {
            var answer = await TrustedTicketAsync(ct);
            if (answer.Ticket is not { } ticket)
            {
                return (answer.Problem, answer.Message);
            }

            try
            {
                knownLogos = await Task.Run(KnownLogos, ct);
                document = await StoreApi.CatalogAsync(ticket.Ticket, platform, AppInfo.Version, knownLogos, ct);
            }
            catch (StoreAnswerException exception) when (exception.IsTicketRefused && attempt == 0)
            {
                Log.Warning($"The store refused the ticket ({exception.Code}): asking MatCloud for a new one");
                CloudService.ForgetStoreTicket();
            }
            catch (StoreAnswerException exception)
            {
                return Failed(exception);
            }
        }

        using (document)
        {
            if (!TryReadCatalog(document.RootElement, knownLogos, out var accountKey, out var accountName, out var entries) ||
                StoreApi.ReadHidden(document.RootElement) is not { } hidden)
            {
                Log.Warning("The store answered a catalog of the wrong form");
                return (PersonalCatalogState.Unavailable, null);
            }

            var now = SettingsService.Get().Cloud;
            if (now.ServerUrl != cloud.ServerUrl || now.DeviceId != cloud.DeviceId || !IsSignedIn())
            {
                // signed out or in again while the catalog came: it belongs to nobody now
                return (IsSignedIn() ? PersonalCatalogState.Unavailable : PersonalCatalogState.Off, null);
            }

            // the new logos are on disk before anybody hears of their SHA-256 (the UI decodes what the cache names)
            WriteLogos(entries);
            Merge(cloud.ServerUrl, cloud.DeviceId, accountKey, accountName, entries, hidden);
        }

        Save();
        Log.Info($"Personal apps: {KnownApps.Count} known");
        return (PersonalCatalogState.Ready, null);
    }

    /// <summary>What an error of the store means for the catalog (§7.3); the cache counts on.</summary>
    private static (PersonalCatalogState State, string? Message) Failed(StoreAnswerException exception)
    {
        if (exception.IsRedirect || exception.IsTicketRefused)
        {
            // the ticket went to a host that wanted to send it on, or was refused twice: it is not used again
            CloudService.ForgetStoreTicket();
        }

        switch (exception)
        {
            case { Status: 403, Code: "issuer_untrusted" }:
                ForgetIssuers();
                return (PersonalCatalogState.IssuerUntrusted, null);
            case { Status: 503, Code: "store_not_configured" }:
                return (PersonalCatalogState.Unavailable, "Persönliche Apps sind im Store noch nicht eingerichtet.");
            case { Status: 413 }:
                Log.Warning("The store found the request of the catalog too large – a fault of the launcher");
                return (PersonalCatalogState.Unavailable, null);
            case { Status: 400, Code: "bad_platform" }:
                Log.Warning($"The store does not know the platform {PersonalAppRules.StorePlatform} ({UpdateService.PlatformKey})");
                return (PersonalCatalogState.Unavailable, PersonalAppRules.NoPlatformMessage);
            default:
                Log.Warning($"The catalog of the store: {exception.Message} ({exception.Status} {exception.Code})");
                return (PersonalCatalogState.Unavailable, null);
        }
    }

    /// <summary>
    /// The list of issuers of the store, in memory for an hour; asked again after an error, on a manual refresh and after it did not name the
    /// issuer of this MatCloud (or the store refused it with 403 issuer_untrusted).
    /// </summary>
    private static async Task<IReadOnlySet<string>> IssuersAsync(CancellationToken ct)
    {
        lock (Gate)
        {
            if (_issuers is { } held && AppClock.UtcNow - held.At < IssuersMaxAge)
            {
                return held.Hashes;
            }
        }

        var hashes = await StoreApi.IssuersAsync(ct);
        lock (Gate)
        {
            _issuers = (AppClock.UtcNow, hashes);
        }

        return hashes;
    }

    /// <summary>
    /// The account and the entries of a catalog: an answer of the wrong form as a whole is false; a bad entry is dropped alone. A logo may be
    /// left out only for an app <paramref name="knownLogos"/> named in the request.
    /// </summary>
    private static bool TryReadCatalog(JsonElement root, IReadOnlyDictionary<string, string> knownLogos, out string accountKey, out string accountName,
        out List<PersonalAppEntry> entries)
    {
        accountKey = "";
        accountName = "";
        entries = [];
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("account", out var account) || account.ValueKind != JsonValueKind.Object ||
            StoreApi.StringOf(account, "key") is not { } key || !StoreApi.IsSha256(key) ||
            !root.TryGetProperty("apps", out var apps) || apps.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        accountKey = key;
        accountName = new string((StoreApi.StringOf(account, "name") ?? "").Where(c => !char.IsControl(c)).Take(100).ToArray()).Trim();
        foreach (var element in apps.EnumerateArray().Take(PersonalAppRules.MaxApps))
        {
            if (PersonalAppRules.Read(element, fromCache: false, knownLogos, out var problem) is not { } entry)
            {
                Log.Warning($"Personal app {SafeId(element)} dropped: field {problem}");
                continue;
            }

            if (entries.Any(other => other.App.Id == entry.App.Id))
            {
                Log.Warning($"Personal app {entry.App.Id} dropped: named twice");
                continue;
            }

            entries.Add(entry);
        }

        return true;
    }

    /// <summary>
    /// A fresh catalog of the account (§7.5): a cache of another account moves all its apps to retained; an app that left the catalog stays
    /// retained only while installed; an app back in the catalog leaves retained; an unchanged entry keeps its instance. <paramref name="hidden"/>:
    /// the built-in apps the store does not offer this account here (§12).
    /// </summary>
    private static void Merge(string serverUrl, long deviceId, string accountKey, string accountName, List<PersonalAppEntry> entries,
        IReadOnlySet<string> hidden)
    {
        lock (Gate)
        {
            var old = _cache;
            var sameAccount = old.ServerUrl == serverUrl && old.DeviceId == deviceId && old.AccountKey == accountKey;
            var previous = old.Apps.Concat(old.Retained).GroupBy(entry => entry.App.Id, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.First());
            var ids = entries.Select(entry => entry.App.Id).ToHashSet(StringComparer.Ordinal);
            var apps = entries
                .Select(entry => previous.TryGetValue(entry.App.Id, out var before) && before.Canonical == entry.Canonical
                    ? before with { LogoPng = null }
                    : entry with { LogoPng = null })
                .ToList();

            if (!sameAccount && old.Apps.Count > 0)
            {
                Log.Info("The catalog is of another account than the cache: its apps are kept only while installed");
            }

            // an app that left the catalog (or every app of another account's cache) is retained; the detection that follows every
            // catalog (AppService.RefreshAsync → ForgetUninstalled) keeps it only while it is installed – it is never shown otherwise
            var retained = old.Retained.Where(entry => !ids.Contains(entry.App.Id))
                .Concat(old.Apps.Where(entry => !ids.Contains(entry.App.Id)))
                .GroupBy(entry => entry.App.Id, StringComparer.Ordinal)
                .Select(group => group.First())
                .ToList();

            _cache = Clean(new Cache(serverUrl, deviceId, accountKey, accountName, AppClock.UtcNow, apps, retained, hidden));
            NoLongerGranted.Clear();
            RebuildKnown();
        }
    }

    /// <summary>
    /// The cache without the entries the launcher never takes: a reserved value or a collision with a built-in app or an app before it
    /// (apps first, then retained, each by id; §7.5). Under <see cref="Gate"/>.
    /// </summary>
    private static Cache Clean(Cache cache)
    {
        var earlier = new List<ThixApp>(Business.AppCatalog.Apps);
        List<PersonalAppEntry> Keep(IEnumerable<PersonalAppEntry> entries)
        {
            var kept = new List<PersonalAppEntry>();
            foreach (var entry in entries.OrderBy(entry => entry.App.Id, StringComparer.Ordinal))
            {
                var field = PersonalAppRules.IsReserved(entry.App) ? "reserved" : PersonalAppRules.CollisionWith(entry.App, earlier);
                if (field is not null)
                {
                    if (LoggedCollisions.Add(entry.App.Id))
                    {
                        Log.Warning($"Personal app {entry.App.Id} dropped: {field} collides with another app");
                    }

                    continue;
                }

                earlier.Add(entry.App);
                kept.Add(entry);
            }

            return kept;
        }

        var apps = Keep(cache.Apps);
        var retained = Keep(cache.Retained);
        return cache with { Apps = apps, Retained = retained };
    }

    /// <summary>The known apps after a change of the cache (under <see cref="Gate"/>).</summary>
    private static void RebuildKnown() => _known = _cache.Apps.Concat(_cache.Retained).Select(entry => entry.App).ToList();

    /// <summary>
    /// Signed in at MatCloud as the account of the cache: the same cloud and the same device (every sign-in is a new device), and the cache
    /// holds a catalog of that sign-in. Under <see cref="Gate"/>.
    /// </summary>
    private static bool IsCacheAccount()
    {
        var cloud = SettingsService.Get().Cloud;
        return IsSignedIn() && _cache.AccountKey.Length > 0 && _cache.ServerUrl == cloud.ServerUrl && _cache.DeviceId == cloud.DeviceId;
    }

    private static bool IsSignedIn() => SettingsService.Get().Cloud.IsConnected && !AccessPolicy.IsCloudDisabled;

    private static void SetOutcome(PersonalCatalogState state, string? message, bool raise = true)
    {
        bool changed;
        lock (Gate)
        {
            changed = _outcome != state || _outcomeMessage != message;
            _outcome = state;
            _outcomeMessage = message;
        }

        if (changed && raise)
        {
            RaiseChanged();
        }
    }

    private static string MessageOf(PersonalCatalogState state, int count) => state switch
    {
        PersonalCatalogState.Off => "Melde dich an, um Apps zu sehen, die für dein Konto freigegeben sind.",
        PersonalCatalogState.Loading => "Persönliche Apps werden abgerufen …",
        PersonalCatalogState.Ready when count == 1 => "1 persönliche App für dein Konto freigegeben.",
        PersonalCatalogState.Ready when count > 1 => $"{count} persönliche Apps für dein Konto freigegeben.",
        PersonalCatalogState.Ready => "Für dein Konto sind noch keine persönlichen Apps freigegeben.",
        PersonalCatalogState.NotSupported => "Diese MatCloud kennt persönliche Apps noch nicht.",
        PersonalCatalogState.IssuerUntrusted => "Diese MatCloud ist für persönliche Apps nicht freigeschaltet.",
        _ => _outcomeMessage ?? "Der Store ist gerade nicht erreichbar.",
    };

    /// <summary>
    /// id → SHA-256 of the logos the launcher has on disk that match their entry (worker thread) – only of the latest catalog of the cache and
    /// only while signed in as its account: a request never names the apps of another account (or the retained ones of an earlier one).
    /// </summary>
    private static Dictionary<string, string> KnownLogos()
    {
        DiskAccessForTests?.Invoke("logos");
        List<ThixApp> apps;
        lock (Gate)
        {
            apps = IsCacheAccount()
                ? _cache.Apps.Select(entry => entry.App).Where(app => app.LogoSha256 is not null).ToList()
                : [];
        }

        var known = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var app in apps)
        {
            try
            {
                var path = Path.Combine(LogoFolder, app.Id + ".png");
                if (File.Exists(path) && PersonalAppRules.Sha256Of(File.ReadAllBytes(path)) == app.LogoSha256)
                {
                    known[app.Id] = app.LogoSha256!;
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Log.Warning($"Logo of {app.Id}: {exception.Message}");
            }
        }

        return known;
    }

    /// <summary>Writes the cache and the logos of the newest state (atomically, a temporary file and a move); logos without an entry go.</summary>
    private static void Save()
    {
        DiskAccessForTests?.Invoke("write");
        lock (FileGate)
        {
            Cache cache;
            lock (Gate)
            {
                cache = _cache;
            }

            try
            {
                Directory.CreateDirectory(LogoFolder);
                var all = cache.Apps.Concat(cache.Retained).ToList();
                var keep = all.Where(entry => entry.App.LogoSha256 is not null).Select(entry => entry.App.Id + ".png").ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var file in Directory.GetFiles(LogoFolder))
                {
                    if (!keep.Contains(Path.GetFileName(file)))
                    {
                        File.Delete(file);
                    }
                }

                WriteAtomically(CacheFile, Serialize(cache));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Log.Warning($"The cache of the personal apps could not be written: {exception.Message}");
            }
        }
    }

    /// <summary>The logos a catalog brought (worker thread); a logo that cannot be written now is sent again by the next catalog.</summary>
    private static void WriteLogos(IEnumerable<PersonalAppEntry> entries)
    {
        lock (FileGate)
        {
            DiskAccessForTests?.Invoke("write");
            foreach (var entry in entries.Where(entry => entry.LogoPng is not null))
            {
                try
                {
                    Directory.CreateDirectory(LogoFolder);
                    WriteAtomically(Path.Combine(LogoFolder, entry.App.Id + ".png"), entry.LogoPng!);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    Log.Warning($"The logo of {entry.App.Id} could not be written: {exception.Message}");
                }
            }
        }
    }

    private static byte[] Serialize(Cache cache)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", CacheVersion);
            writer.WriteString("serverUrl", cache.ServerUrl);
            writer.WriteNumber("deviceId", cache.DeviceId);
            writer.WriteString("accountKey", cache.AccountKey);
            writer.WriteString("accountName", cache.AccountName);
            WriteTime(writer, "fetchedAt", cache.FetchedAt);
            WriteHidden(writer, cache.Hidden);
            foreach (var (name, entries) in new[] { ("apps", cache.Apps), ("retained", cache.Retained) })
            {
                writer.WriteStartArray(name);
                foreach (var entry in entries)
                {
                    PersonalAppRules.Write(writer, entry);
                }

                writer.WriteEndArray();
            }

            writer.WriteEndObject();
        }

        return stream.ToArray();
    }

    /// <summary>The cache file; every entry checked again (§6). Unreadable = empty.</summary>
    private static Cache ReadCache()
    {
        DiskAccessForTests?.Invoke("read");
        try
        {
            if (!File.Exists(CacheFile))
            {
                return Cache.Empty;
            }

            using var document = JsonDocument.Parse(File.ReadAllBytes(CacheFile));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number ||
                version.GetInt32() != CacheVersion || !root.TryGetProperty("deviceId", out var device) || device.ValueKind != JsonValueKind.Number)
            {
                return Cache.Empty;
            }

            var accountKey = StoreApi.StringOf(root, "accountKey") ?? "";
            return new Cache(
                StoreApi.StringOf(root, "serverUrl") ?? "",
                device.GetInt64(),
                StoreApi.IsSha256(accountKey) ? accountKey : "",
                StoreApi.StringOf(root, "accountName") ?? "",
                StoreApi.ParseTime(StoreApi.StringOf(root, "fetchedAt")),
                Entries(root, "apps"),
                Entries(root, "retained"),
                StoreApi.ReadHidden(root) ?? new HashSet<string>(StringComparer.Ordinal));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or FormatException or InvalidOperationException)
        {
            Log.Warning($"The cache of the personal apps is unreadable ({exception.Message}): it counts as empty");
            return Cache.Empty;
        }

        static List<PersonalAppEntry> Entries(JsonElement root, string name)
        {
            var entries = new List<PersonalAppEntry>();
            if (!root.TryGetProperty(name, out var list) || list.ValueKind != JsonValueKind.Array)
            {
                return entries;
            }

            foreach (var element in list.EnumerateArray().Take(PersonalAppRules.MaxApps))
            {
                if (PersonalAppRules.Read(element, fromCache: true, null, out var problem) is { } entry && entries.All(other => other.App.Id != entry.App.Id))
                {
                    entries.Add(entry);
                }
                else
                {
                    Log.Warning($"Cached personal app {SafeId(element)} dropped: field {problem ?? "id"}");
                }
            }

            return entries;
        }
    }

    private static void WriteAtomically(string path, byte[] bytes)
    {
        var temporary = path + ".tmp";
        File.WriteAllBytes(temporary, bytes);
        File.Move(temporary, path, overwrite: true);
    }

    /// <summary>The id of an entry for a log line: only when it has the form of an id.</summary>
    private static string SafeId(JsonElement element)
    {
        var id = StoreApi.StringOf(element, "id");
        return id is { Length: > 0 and <= 32 } && id.All(char.IsAsciiLetterOrDigit) ? id : "(without a valid id)";
    }

    private static string Sha256(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static void RaiseChanged() => Changed?.Invoke(null, EventArgs.Empty);

    /// <summary>Raises <see cref="Changed"/> outside the caller's lock (the state "Loading").</summary>
    private static void RaiseChangedLater() => _ = Task.Run(RaiseChanged);

    /// <summary>
    /// The cache of one account: who (cloud, device, account key), when, the apps of its latest catalog and the retained ones, and the
    /// built-in apps its latest catalog hides (§12).
    /// </summary>
    private sealed record Cache(
        string ServerUrl,
        long DeviceId,
        string AccountKey,
        string AccountName,
        DateTimeOffset? FetchedAt,
        IReadOnlyList<PersonalAppEntry> Apps,
        IReadOnlyList<PersonalAppEntry> Retained,
        IReadOnlySet<string> Hidden)
    {
        public static Cache Empty { get; } = new("", 0, "", "", null, [], [], new HashSet<string>(StringComparer.Ordinal));
    }

    /// <summary>The rules of the built-in apps for a launcher without sign-in (§12): for which platform, when, the ids it hides.</summary>
    private sealed record PublicRules(string Platform, DateTimeOffset? FetchedAt, IReadOnlySet<string> Hidden)
    {
        public static PublicRules Empty { get; } = new("", null, new HashSet<string>(StringComparer.Ordinal));
    }

    /// <summary>
    /// The built-in apps hidden right now (under <see cref="Gate"/>): those of the latest catalog while signed in as the account of the cache
    /// (the store trusting this MatCloud), else those for a launcher without sign-in, when they are for this platform.
    /// </summary>
    private static IReadOnlySet<string> ActiveHidden()
    {
        if (IsCacheAccount() && _cache.FetchedAt is not null && _outcome is not (PersonalCatalogState.IssuerUntrusted or PersonalCatalogState.NotSupported))
        {
            return _cache.Hidden;
        }

        return _public.Platform == PersonalAppRules.StorePlatform ? _public.Hidden : PublicRules.Empty.Hidden;
    }

    private static string PublicRulesFile => Path.Combine(AppPaths.DataDirectory, PublicRulesFileName);

    /// <summary>Writes public-rules.json (atomically). Not written = asked again at the next start.</summary>
    private static void SavePublicRules()
    {
        DiskAccessForTests?.Invoke("write");
        lock (FileGate)
        {
            PublicRules rules;
            lock (Gate)
            {
                rules = _public;
            }

            try
            {
                using var stream = new MemoryStream();
                using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("version", CacheVersion);
                    writer.WriteString("platform", rules.Platform);
                    WriteTime(writer, "fetchedAt", rules.FetchedAt);
                    WriteHidden(writer, rules.Hidden);
                    writer.WriteEndObject();
                }

                WriteAtomically(PublicRulesFile, stream.ToArray());
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Log.Warning($"The rules of the built-in apps could not be written: {exception.Message}");
            }
        }
    }

    /// <summary>public-rules.json; unreadable or of another version = none.</summary>
    private static PublicRules ReadPublicRules()
    {
        DiskAccessForTests?.Invoke("read");
        try
        {
            if (!File.Exists(PublicRulesFile))
            {
                return PublicRules.Empty;
            }

            using var document = JsonDocument.Parse(File.ReadAllBytes(PublicRulesFile));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number ||
                version.GetInt32() != CacheVersion || StoreApi.ReadHidden(root) is not { } hidden)
            {
                return PublicRules.Empty;
            }

            return new PublicRules(StoreApi.StringOf(root, "platform") ?? "", StoreApi.ParseTime(StoreApi.StringOf(root, "fetchedAt")), hidden);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or FormatException or InvalidOperationException)
        {
            Log.Warning($"The rules of the built-in apps are unreadable ({exception.Message}): none count");
            return PublicRules.Empty;
        }
    }

    private static void WriteTime(Utf8JsonWriter writer, string name, DateTimeOffset? time)
    {
        if (time is { } value)
        {
            writer.WriteString(name, value.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture));
        }
        else
        {
            writer.WriteNull(name);
        }
    }

    private static void WriteHidden(Utf8JsonWriter writer, IReadOnlySet<string> hidden)
    {
        writer.WriteStartArray("hidden");
        foreach (var id in hidden.Order(StringComparer.Ordinal))
        {
            writer.WriteStringValue(id);
        }

        writer.WriteEndArray();
    }
}
