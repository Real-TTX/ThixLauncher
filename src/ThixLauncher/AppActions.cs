using Avalonia.Controls;
using ThixLauncher.Core.Business;
using ThixLauncher.Core.Infrastructure;
using ThixLauncher.Core.Models;
using ThixLauncher.Dialogs;

namespace ThixLauncher;

/// <summary>What a button does with an app.</summary>
public enum AppAction
{
    Open,
    Install,
    Update,
    Uninstall,
}

/// <summary>A button for an app: what it does, its words and its icon (Action null: shown, but disabled).</summary>
public sealed record AppButton(AppAction? Action, string Text, string Icon, string? Tip = null);

/// <summary>
/// The actions on an app as the list, the detail page and the tray offer them – one place for their words, icons, the
/// install options before a first install (<see cref="InstallOptionsDialog"/>) and the question before removing. What may happen is decided by the business layer (<see cref="AppService"/>); its refusal comes
/// back as a <see cref="BusinessException"/> for the page to show.
/// </summary>
internal static class AppActions
{
    /// <summary>The main action of an app: Aktualisieren, Öffnen, Installieren – or a disabled word while it cannot act.</summary>
    public static AppButton Primary(AppStatus status)
    {
        if (status.IsBusy)
        {
            return new AppButton(null, "Bitte warten …", "clock");
        }

        var locked = AccessPolicy.AreAppChangesDisabled;
        return status.State switch
        {
            AppState.UpdateAvailable when !locked => new AppButton(AppAction.Update, "Aktualisieren", "download", $"Auf {status.Latest?.Version.Text} aktualisieren"),
            AppState.UpdateAvailable or AppState.Installed => status.CanLaunch
                ? new AppButton(AppAction.Open, "Öffnen", "play", $"{status.App.Name} starten")
                : new AppButton(null, "Öffnen", "play", "Die Programmdatei wurde nicht gefunden."),
            _ when status.Latest is null => new AppButton(null, "Nicht verfügbar", "x-circle", status.FeedError ?? "Für dieses System gibt es noch keinen Build."),
            _ when locked => new AppButton(null, "Installieren", "download", "Von deiner Organisation festgelegt"),
            _ => new AppButton(AppAction.Install, "Installieren", "download", status.App.InstallsQuietly ? null : "Das Setup der App öffnet sich und fragt nach den Optionen."),
        };
    }

    /// <summary>The second action of an installed app with an update: Öffnen (null: none).</summary>
    public static AppButton? Secondary(AppStatus status) =>
        status is { State: AppState.UpdateAvailable, CanLaunch: true } && !AccessPolicy.AreAppChangesDisabled
            ? new AppButton(AppAction.Open, "Öffnen", "play", $"{status.App.Name} starten")
            : null;

    /// <summary>
    /// Starting the installed version – the click on the picture of a tile or the logo of a row, a double click, Space, the
    /// favourites in the title bar and the tray; also while an update waits (that one is "Aktualisieren"). Null while the app
    /// is not installed, busy or its program file is missing.
    /// </summary>
    public static AppButton? Start(AppStatus status) =>
        status.CanLaunch ? new AppButton(AppAction.Open, "Starten", "play", $"{status.App.Name} starten") : null;

    /// <summary>The title of an action's outcome when it comes as a notification (<see cref="Ui.ShowOutcome"/>): "ThixPaper nicht installiert".</summary>
    public static string OutcomeTitle(AppAction action, ThixApp app, bool failed) => (action, failed) switch
    {
        (AppAction.Install, false) => $"{app.Name} installiert",
        (AppAction.Install, true) => $"{app.Name} nicht installiert",
        (AppAction.Update, false) => $"{app.Name} aktualisiert",
        (AppAction.Update, true) => $"{app.Name} nicht aktualisiert",
        (AppAction.Uninstall, false) => $"{app.Name} entfernt",
        (AppAction.Uninstall, true) => $"{app.Name} nicht entfernt",
        (_, false) => $"{app.Name} gestartet",
        _ => $"{app.Name} nicht gestartet",
    };

    /// <summary>The words of the star: "Zu Favoriten hinzufügen" or "Aus Favoriten entfernen".</summary>
    public static string FavoriteTip(bool isFavorite) => isFavorite ? "Aus Favoriten entfernen" : "Zu Favoriten hinzufügen";

    /// <summary>Deinstallieren is offered for installed apps that are not busy (disabled under the policy).</summary>
    public static bool CanUninstall(AppStatus status) => status.IsInstalled && !status.IsBusy && !AccessPolicy.AreAppChangesDisabled && AppService.IsSupported;

    /// <summary>
    /// Whether starting the app asks about its waiting update first (<see cref="StartAsync"/>): an update waits, nothing runs on the app,
    /// the policy lets apps change and the user did not turn the question off (Einstellungen › Apps).
    /// </summary>
    public static bool AsksForUpdateBeforeStart(AppStatus status) =>
        status is { HasUpdate: true, IsBusy: false } && !AccessPolicy.AreAppChangesDisabled && AppService.IsSupported
        && SettingsService.Get().AskForUpdateBeforeStart;

    /// <summary>
    /// Starts an installed app – every way of starting (tiles, rows, the menu, Space, the favourites in the title bar, the tray) comes
    /// here. While an update waits it asks first (<see cref="UpdateBeforeStartDialog"/>, unless <paramref name="askForUpdate"/> is false:
    /// the "Öffnen" beside "Aktualisieren" is that choice already): updated first, it then starts the new version. Returns the sentence of
    /// what happened (null: started as it was, or cancelled); throws <see cref="BusinessException"/> when the update or the start failed –
    /// after a failed update nothing starts.
    /// </summary>
    public static async Task<string?> StartAsync(AppStatus status, Window? owner, bool askForUpdate = true)
    {
        status = AppService.Get(status.App.Id); // a card's status may be a moment old
        var app = status.App;
        if (askForUpdate && AsksForUpdateBeforeStart(status))
        {
            // null: the question for this app is open already (another start of it, e.g. the tray and the window) – it was brought to the front
            var dialog = await UpdateBeforeStartDialog.AskAsync(owner, status);
            if (dialog is null || dialog.Choice == UpdateBeforeStartChoice.Cancel)
            {
                return null;
            }

            if (dialog.DontAskAgain)
            {
                try
                {
                    SettingsService.Update(settings => settings with { AskForUpdateBeforeStart = false });
                }
                catch (BusinessException exception)
                {
                    // the choice to start stands: not asking again is only a wish – it is asked again next time
                    Log.Warning($"\"Nicht mehr fragen\" not saved: {exception.Message}");
                }
            }

            // what happened while the question was open (an update from the tray or the window): updated already, it just starts
            if (dialog.Choice == UpdateBeforeStartChoice.UpdateAndStart && AppService.Get(app.Id).HasUpdate)
            {
                await AppService.InstallAsync(app.Id, null);
                await AppService.LaunchAsync(app.Id);
                return $"{app.Name} wurde auf {AppService.Get(app.Id).Installed?.VersionText} aktualisiert und gestartet.";
            }
        }

        await AppService.LaunchAsync(app.Id);
        return null;
    }

    /// <summary>
    /// Runs the action; returns the sentence of what happened (null: nothing to say, e.g. after a start, or the user did not confirm).
    /// Throws <see cref="BusinessException"/> when the business layer refuses or the action failed. <paramref name="askForUpdate"/>: see
    /// <see cref="StartAsync"/>.
    /// </summary>
    public static async Task<string?> RunAsync(AppAction action, AppStatus status, Window? owner, bool askForUpdate = true)
    {
        var app = status.App;
        switch (action)
        {
            case AppAction.Open:
                return await StartAsync(status, owner, askForUpdate);

            case AppAction.Install:
            case AppAction.Update:
                AppService.EnsureActionsAllowed(); // ThixLauncher's own update is about to end it: said now, not after the questions
                // a first install of an app that offers install options (SETUP-08) asks them first
                InstallChoices? choices = null;
                if (action == AppAction.Install && AppService.InstallOptionsOf(app.Id) is { } offered)
                {
                    choices = await InstallOptionsDialog.AskAsync(owner, app, offered);
                    if (choices is null)
                    {
                        return null;
                    }
                }

                var cloudAccount = await AppService.InstallAsync(app.Id, choices);
                var now = AppService.Get(app.Id);
                if (action == AppAction.Update)
                {
                    return $"{app.Name} wurde auf {now.Installed?.VersionText} aktualisiert.";
                }

                return cloudAccount is null
                    ? $"{app.Name} {now.Installed?.VersionText} ist installiert."
                    : $"{app.Name} {now.Installed?.VersionText} ist installiert und meldet sich beim ersten Start bei der MatCloud an ({cloudAccount}).";

            case AppAction.Uninstall:
                AppService.EnsureActionsAllowed();
                if (!await ConfirmDialog.AskAsync(owner, $"{app.Name} deinstallieren?",
                        $"{app.Name} wird von diesem Computer entfernt. Deine Daten und Einstellungen der App bleiben erhalten – eine spätere Installation findet sie wieder.",
                        "Deinstallieren", isDestructive: true))
                {
                    return null;
                }

                await AppService.UninstallAsync(app.Id);
                return $"{app.Name} wurde entfernt.";

            default:
                return null;
        }
    }
}
