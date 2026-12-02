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
        return Save(current =>
        {
            var next = change(current) with { Cloud = current.Cloud, FavoriteApps = current.FavoriteApps };
            Validate(next);
            if (next.AppChannel != current.AppChannel)
            {
                Log.Info($"Channel of the apps: {next.AppChannel}");
            }

            return next;
        });
    }

    /// <summary>Things the app remembers by itself (window size, folded menu, tiles or list): no configuration lock.</summary>
    public static AppSettings Remember(Func<AppSettings, AppSettings> change) =>
        Save(current =>
        {
            var next = change(current);
            return current with
            {
                WindowWidth = Math.Clamp(next.WindowWidth, 640, 4000),
                WindowHeight = Math.Clamp(next.WindowHeight, 420, 3000),
                IsSidebarCollapsed = next.IsSidebarCollapsed,
                AppsView = Enum.IsDefined(next.AppsView) ? next.AppsView : AppsView.Tiles,
            };
        });

    /// <summary>The favourite apps in their order (ids of the catalog only: an app no longer in the catalog is left out).</summary>
    public static IReadOnlyList<string> Favorites() => Known(Get().FavoriteApps);

    /// <summary>True when the app is a favourite (installed or not).</summary>
    public static bool IsFavorite(string appId) => Favorites().Contains(appId, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Stars an app (it goes to the end of the favourites) or takes the star away; a second call with the same value changes
    /// nothing. The favourites are a personal view choice like the window size or the tiles: the configuration lock
    /// (<see cref="AccessPolicy.IsConfigurationLocked"/>) does not hold them. An app that is not in the catalog is refused.
    /// </summary>
    public static AppSettings SetFavorite(string appId, bool isFavorite)
    {
        var app = AppCatalog.Find(appId)
                  ?? throw new BusinessException("Diese App gibt es im Katalog nicht.", nameof(AppSettings.FavoriteApps));
        if (IsFavorite(app.Id) == isFavorite)
        {
            return Get();
        }

        try
        {
            return Save(settings =>
            {
                var favorites = Known(settings.FavoriteApps).Where(id => !string.Equals(id, app.Id, StringComparison.OrdinalIgnoreCase)).ToList();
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

    /// <summary>The ids of the catalog among <paramref name="ids"/>, each once, in their order (spelled as the catalog spells them).</summary>
    private static List<string> Known(IEnumerable<string>? ids) =>
        (ids ?? []).Select(AppCatalog.Find).OfType<ThixApp>().Select(app => app.Id).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private static void Validate(AppSettings settings)
    {
        if (!Enum.IsDefined(settings.Theme))
        {
            throw new BusinessException("Dieses Erscheinungsbild gibt es nicht.", nameof(AppSettings.Theme));
        }

        if (!Enum.IsDefined(settings.AppChannel))
        {
            throw new BusinessException("Diesen Kanal gibt es nicht.", nameof(AppSettings.AppChannel));
        }

        if (settings.InstallUpdatesAutomatically && AccessPolicy.AreUpdatesDisabled)
        {
            throw new BusinessException("Updates wurden von einem Administrator deaktiviert (Richtlinie DisableUpdates).", nameof(AppSettings.InstallUpdatesAutomatically));
        }

        if (settings.UpdateAppsAutomatically && AccessPolicy.AreAppChangesDisabled)
        {
            throw new BusinessException("Apps dürfen auf diesem Computer nicht geändert werden (Richtlinie DisableAppChanges).", nameof(AppSettings.UpdateAppsAutomatically));
        }
    }
}
