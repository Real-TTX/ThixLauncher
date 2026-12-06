using ThixLauncher.Core.Infrastructure;
using ThixLauncher.Core.Models;

namespace ThixLauncher.Core.Business;

/// <summary>
/// Reading and changing the settings of this computer. Every change is checked here (values, policy) before it is saved;
/// the UI only offers. <see cref="Changed"/> tells the app (theme, channel, updates) what is new.
/// </summary>
public static class SettingsService
{
    /// <summary>Raised after every saved change (any thread).</summary>
    public static event EventHandler<AppSettings>? Changed;

    public static AppSettings Get() => SettingsStore.Read();

    /// <summary>Changes settings the user chooses (not locked by a policy, valid values only).</summary>
    public static AppSettings Update(Func<AppSettings, AppSettings> change)
    {
        AccessPolicy.EnsureConfigurationEditable();

        // Built from the settings as the store holds them under its lock: a favourite or the cloud saved meanwhile on another
        // thread is kept (neither is the user's choice on the settings page).
        try
        {
            return Save(current =>
            {
                var next = change(current) with { Cloud = current.Cloud, FavoriteApps = current.FavoriteApps };
                Validate(next, current);
                if (next.AppChannel != current.AppChannel)
                {
                    Log.Info($"Channel of the apps: {next.AppChannel}");
                }

                return next;
            });
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // settings.json held by another program (a sync tool, a virus scanner): the settings stay as they were, the page says so
            Log.Warning($"Settings not saved: {exception.Message}");
            throw new BusinessException("Die Einstellung konnte nicht gespeichert werden.");
        }
    }

    /// <summary>The modes of the main window that are remembered (MatDesktop's MatWindowMode): never minimised.</summary>
    private static readonly HashSet<string> WindowModes = new(StringComparer.Ordinal) { "Normal", "Maximized", "FullScreen" };

    /// <summary>Things the app remembers by itself (window place, size and mode, folded menu, tiles or list): no configuration lock.</summary>
    public static AppSettings Remember(Func<AppSettings, AppSettings> change) =>
        Save(current =>
        {
            var next = change(current);
            return current with
            {
                WindowWidth = Math.Clamp(next.WindowWidth, 640, 4000),
                WindowHeight = Math.Clamp(next.WindowHeight, 420, 3000),
                WindowX = next.WindowX,
                WindowY = next.WindowY,
                WindowMode = WindowModes.Contains(next.WindowMode) ? next.WindowMode : "Normal",
                IsSidebarCollapsed = next.IsSidebarCollapsed,
                AppsView = Enum.IsDefined(next.AppsView) ? next.AppsView : AppsView.Tiles,
            };
        });

    /// <summary>
    /// The favourite apps in their order: the ids the launcher knows now (<see cref="AppService.Find"/>: a built-in app or a personal one of
    /// the account's catalog). An id it does not know is left out here but stays in settings.json (<see cref="Kept"/>): a personal app's
    /// star survives a start before the catalog was read, a sign-out and a passing revocation.
    /// </summary>
    public static IReadOnlyList<string> Favorites() => Known(Get().FavoriteApps);

    /// <summary>True when the app is a favourite (installed or not).</summary>
    public static bool IsFavorite(string appId) => Favorites().Contains(appId, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Stars an app (it goes to the end of the favourites) or takes the star away; a second call with the same value changes
    /// nothing. The favourites are a personal view choice like the window size or the tiles: the configuration lock
    /// (<see cref="AccessPolicy.IsConfigurationLocked"/>) does not hold them. An app the launcher does not know (neither built in nor
    /// a personal app of the account) is refused.
    /// </summary>
    public static AppSettings SetFavorite(string appId, bool isFavorite)
    {
        var app = AppService.Find(appId)
                  ?? throw new BusinessException("Diese App gibt es im Katalog nicht.", nameof(AppSettings.FavoriteApps));
        if (IsFavorite(app.Id) == isFavorite)
        {
            return Get();
        }

        try
        {
            return Save(settings =>
            {
                var favorites = Kept(settings.FavoriteApps).Where(id => !string.Equals(id, app.Id, StringComparison.OrdinalIgnoreCase)).ToList();
                if (isFavorite)
                {
                    favorites.Add(app.Id);
                }

                return settings with { FavoriteApps = favorites };
            });
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // settings.json held by another program (a sync tool, a virus scanner): the star stays as it was, the page says so
            Log.Warning($"Favourite of {app.Id} not saved: {exception.Message}");
            throw new BusinessException("Der Favorit konnte nicht gespeichert werden.", nameof(AppSettings.FavoriteApps));
        }
    }

    /// <summary>The connection to MatCloud (only <see cref="CloudService"/>: it comes from the sign-in, not from a choice of the user).</summary>
    internal static AppSettings UpdateCloud(Func<CloudSettings, CloudSettings> change) =>
        Save(settings => settings with { Cloud = change(settings.Cloud) });

    private static AppSettings Save(Func<AppSettings, AppSettings> change)
    {
        var saved = SettingsStore.Update(change);
        Changed?.Invoke(null, saved);
        return saved;
    }

    /// <summary>The ids the launcher knows among <paramref name="ids"/>, each once, in their order (spelled as the app spells its id).</summary>
    private static List<string> Known(IEnumerable<string>? ids) =>
        (ids ?? []).Select(AppService.Find).OfType<ThixApp>().Select(app => app.Id).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>
    /// What settings.json keeps of <paramref name="ids"/>, each once, in their order: every id the launcher knows, and every other id of the
    /// form of an app id (a personal app whose catalog is not read now) – anything else (empty, too long, odd characters) goes.
    /// </summary>
    private static List<string> Kept(IEnumerable<string>? ids) =>
        (ids ?? []).Select(id => AppService.Find(id)?.Id ?? (id is { Length: >= 2 and <= 32 } && id.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9')) ? id : null))
            .OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>
    /// Checks the settings to save. A policy refuses only what is turned ON now: a value set before the policy came stays and does not
    /// block saving another setting (the policy itself stops what it holds).
    /// </summary>
    private static void Validate(AppSettings settings, AppSettings current)
    {
        if (!Enum.IsDefined(settings.Theme))
        {
            throw new BusinessException("Dieses Erscheinungsbild gibt es nicht.", nameof(AppSettings.Theme));
        }

        if (!Enum.IsDefined(settings.AppChannel))
        {
            throw new BusinessException("Diesen Kanal gibt es nicht.", nameof(AppSettings.AppChannel));
        }

        if (settings.InstallUpdatesAutomatically && !current.InstallUpdatesAutomatically && AccessPolicy.AreUpdatesDisabled)
        {
            throw new BusinessException("Updates wurden von einem Administrator deaktiviert (Richtlinie DisableUpdates).", nameof(AppSettings.InstallUpdatesAutomatically));
        }

        if (settings.UpdateAppsAutomatically && !current.UpdateAppsAutomatically && AccessPolicy.AreAppChangesDisabled)
        {
            throw new BusinessException("Apps dürfen auf diesem Computer nicht geändert werden (Richtlinie DisableAppChanges).", nameof(AppSettings.UpdateAppsAutomatically));
        }
    }
}
