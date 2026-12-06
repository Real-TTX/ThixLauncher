using System.Security.Cryptography;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MatDesktop;
using ThixLauncher.Core.Business;
using ThixLauncher.Core.Models;
using ThixLauncher.Pages;

[assembly: AvaloniaTestApplication(typeof(ThixLauncher.Tests.UiTestApp))]

namespace ThixLauncher.Tests;

/// <summary>The real app (App.axaml, MatDesktop's theme, the pages) rendered headless with Skia: real pixels, no screen needed.</summary>
public static class UiTestApp
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

/// <summary>
/// The main window driven like a user would (mouse and keyboard), and the pictures of every window in light and dark
/// (set THIXLAUNCHER_SCREENSHOTS to a folder to keep them; docs/images has the ones of the README).
/// </summary>
public sealed class UiTests
{
    private static readonly string? ShotFolder = Environment.GetEnvironmentVariable("THIXLAUNCHER_SCREENSHOTS");

    private static KeyModifiers Command => OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;

    private static RawInputModifiers RawCommand => OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;

    [AvaloniaFact]
    public async Task The_store_shows_every_app_and_the_library_the_installed_ones()
    {
        using var data = new TestData();
        data.System.Add(AppCatalog.Find("thixclip")!, "0.1.9-20261110");
        await AppService.RefreshAsync();
        var window = Open();

        // the library is the start page: the installed apps, "Apps hinzufügen" last
        Assert.Same(window.Apps, window.PageHost.Content);
        Assert.Equal(["ThixClip"], window.Apps.Cards.Select(card => card.App.Name));
        Assert.True(window.Apps.ShowsAddCard);
        Assert.StartsWith("1 App installiert · 1 Update · Kanal Release · geprüft Heute, ", window.Apps.SubtitleText.Text);

        // the store: every app with its state and action
        window.ShowStore();
        Settle(window);
        var rows = window.Store.Cards;
        Assert.Equal(["KommasKorrektus", "ThixBar", "ThixBill", "ThixCalc", "ThixCalendar", "ThixCleaner", "ThixClip", "ThixContacts", "ThixData", "ThixDock", "ThixFlash", "ThixFred", "ThixGate", "ThixGlide", "ThixMail", "ThixNote", "ThixPaper", "ThixPdf", "ThixPhoto", "ThixScribe", "ThixSense", "ThixShot", "ThixShow", "ThixSpace", "ThixSync", "ThixTunnel", "ThixWrite"], rows.Select(row => row.App.Name));
        var clip = rows[6];
        Assert.Equal("Aktualisieren", clip.ActionText);
        Assert.Equal("Update auf 0.1.12", clip.Badge.Text); // a tile names the waiting version on its badge
        Assert.Contains("Installiert: 0.1.9-20261110 · Neu: 0.1.12-20261115", clip.VersionText);
        var calc = rows[1];
        Assert.Equal("Installieren", calc.ActionText);
        Assert.False(calc.ShowsBadge); // a store tile leaves "Nicht installiert" out; a screen reader hears it
        Assert.StartsWith("Nicht installiert · Version 0.1.", Avalonia.Automation.AutomationProperties.GetHelpText(calc));

        // installed is not yet a favourite: the title bar has no strip; starred, the app sits there and starts with one click
        Assert.False(window.ShowsFavorites);
        Assert.Empty(window.FavoriteButtons);
        SettingsService.SetFavorite("thixclip", true);
        Settle(window);
        Assert.True(window.ShowsFavorites);
        var favorite = Assert.Single(window.FavoriteButtons);
        Assert.Equal("ThixClip starten", ToolTip.GetTip(favorite));
        favorite.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        (await UpdateQuestion(window)).Choose(Dialogs.UpdateBeforeStartChoice.StartWithoutUpdate); // its update waits: asked first
        await WaitUntil(window, () => data.System.Launched.Count == 1); // the start runs on a worker thread
        Assert.Equal(["thixclip"], data.System.Launched);

        Assert.StartsWith("27 Thix-Apps · 26 noch nicht installiert", window.Store.SubtitleText.Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Installing_from_the_store_updates_the_tile_and_the_library()
    {
        using var data = new TestData();
        await AppService.RefreshAsync();
        var window = Open();
        Assert.Empty(window.Apps.Cards);
        var note = window.Store.Cards.Single(row => row.App.Id == "thixnote");

        // ThixNote offers install options (SETUP-08): they are asked first, set to its defaults
        var install = AppActions.RunAsync(AppAction.Install, note.Status!, window);
        Settle(window);
        var options = window.OwnedWindows.OfType<Dialogs.InstallOptionsDialog>().Single();
        Assert.True(options.Switches["type:.md"].IsChecked);
        Assert.False(options.Switches["type:.txt"].IsChecked);
        Assert.False(options.Switches["autostart"].IsChecked);
        options.Switches["autostart"].IsChecked = true;
        options.Switches["type:.txt"].IsChecked = true;
        options.InstallButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

        await WaitUntil(window, () => install.IsCompleted);
        Assert.Equal("ThixNote 1.1.1-20261116 ist installiert.", await install);
        Settle(window);
        Assert.Contains("--autostart=yes", data.System.Setups.Single().Setup.WindowsArguments);
        Assert.Contains("--file-types=.md,.txt", data.System.Setups.Single().Setup.WindowsArguments);

        Assert.Equal("Öffnen", note.ActionText);
        Assert.Equal("Installiert", note.Badge.Text);
        Assert.Empty(window.FavoriteButtons); // a new app is no favourite by itself
        Assert.Equal(["ThixNote"], window.Apps.Cards.Select(card => card.App.Name));
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_launchers_own_update_waits_for_an_open_question_and_a_running_install_and_then_refuses_new_ones()
    {
        using var data = new TestData();
        await AppService.RefreshAsync();
        var window = Open();
        try
        {
            // ThixNote's install options are open: the update waits for the answer
            var asking = AppActions.RunAsync(AppAction.Install, AppService.Get("thixnote"), window);
            Settle(window);
            var options = window.OwnedWindows.OfType<Dialogs.InstallOptionsDialog>().Single();
            var pausing = UpdateCoordinator.PauseAppActionsAsync();
            await Task.Delay(1500);
            Settle(window);
            Assert.False(pausing.IsCompleted);

            // answered, ThixNote installs: the update still waits – until it is installed
            data.System.Hold = new TaskCompletionSource();
            options.InstallButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(window, () => AppService.Get("thixnote").IsBusy);
            await Task.Delay(1500);
            Settle(window);
            Assert.False(pausing.IsCompleted);
            data.System.Hold.TrySetResult();
            Assert.Equal("ThixNote 1.1.1-20261116 ist installiert.", await asking);
            await WaitUntil(window, () => pausing.IsCompleted);

            // paused: a new install says so at once, before any question
            var refused = await Assert.ThrowsAsync<BusinessException>(() => AppActions.RunAsync(AppAction.Install, AppService.Get("thixcalc"), window));
            Assert.StartsWith("ThixLauncher wird gerade aktualisiert", refused.Message);
            Settle(window);
            Assert.Empty(window.OwnedWindows.OfType<Dialogs.InstallOptionsDialog>());
            window.Close();
        }
        finally
        {
            AppService.ResumeActions();
        }
    }

    [AvaloniaFact]
    public async Task A_failed_install_is_said_where_it_can_be_seen_above_the_store_and_as_a_notification_once_its_page_is_gone()
    {
        using var data = new TestData();
        await AppService.RefreshAsync();
        var notified = new List<(string Title, string Text)>();
        App.NotifiedForTests = (title, text) => notified.Add((title, text));
        try
        {
            var window = Open();
            window.ShowStore();
            Settle(window);
            var store = window.Store;
            data.GitHub.BreakChecksums = true;

            // the install button of a tile far down, the store scrolled to its end: the message stands above the scrolling part, in sight
            store.Scroller.Offset = new Vector(0, store.Scroller.Extent.Height);
            Settle(window);
            Assert.True(store.Scroller.Offset.Y > 300);
            var calc = store.Cards.Single(card => card.App.Id == "thixcalc");
            Assert.True(store.Select("thixcalc"));
            Settle(window);
            calc.InstallButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(window, () => store.PageMessage.IsVisible);
            Settle(window);
            Assert.Contains("Prüfsumme", store.PageMessage.Text);
            var top = store.PageMessage.TranslatePoint(new Point(0, 0), window)!.Value.Y;
            Assert.InRange(top, 0, window.Bounds.Height - store.PageMessage.Bounds.Height);
            Assert.True(store.Scroller.Offset.Y > 300); // the tiles stay where they were
            Assert.Empty(notified); // seen on its page: no notification as well

            // gone to the library while it downloads: the failure comes as a notification, and the store keeps it for the way back
            data.GitHub.HoldDownloads = new TaskCompletionSource();
            calc.InstallButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(window, () => AppService.Get("thixcalc").IsBusy);
            Assert.False(store.PageMessage.IsVisible); // a new action hides the last word
            window.ShowApps();
            Settle(window);
            data.GitHub.HoldDownloads.TrySetResult();
            await WaitUntil(window, () => notified.Count == 1);
            Assert.Equal("ThixCalc nicht installiert", notified[0].Title);
            Assert.Contains("Prüfsumme", notified[0].Text);
            Assert.False(AppService.Get("thixcalc").IsInstalled);
            window.ShowStore();
            Settle(window);
            Assert.Contains("Prüfsumme", store.PageMessage.Text);
            Assert.True(store.PageMessage.IsEffectivelyVisible);
            window.Close();
        }
        finally
        {
            App.NotifiedForTests = null;
        }
    }

    [AvaloniaFact]
    public async Task Cancelling_the_install_options_installs_nothing_and_an_app_without_them_asks_nothing()
    {
        using var data = new TestData();
        await AppService.RefreshAsync();
        var window = Open();

        var cancelled = AppActions.RunAsync(AppAction.Install, AppService.Get("thixnote"), window);
        Settle(window);
        var options = window.OwnedWindows.OfType<Dialogs.InstallOptionsDialog>().Single();
        Assert.Equal(OperatingSystem.IsWindows(), options.Switches.ContainsKey("shortcut"));
        options.Close();
        Assert.Null(await cancelled);
        Assert.False(AppService.Get("thixnote").IsInstalled);
        Assert.Empty(data.System.Setups);

        // ThixClip's build has no install options: it installs straight away, the old way
        var install = AppActions.RunAsync(AppAction.Install, AppService.Get("thixclip"), window);
        await WaitUntil(window, () => install.IsCompleted);
        Assert.Empty(window.OwnedWindows.OfType<Dialogs.InstallOptionsDialog>());
        Assert.True(AppService.Get("thixclip").IsInstalled);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Alle_aktualisieren_updates_every_app_with_an_update_and_then_goes_away()
    {
        using var data = new TestData();
        data.System.Add(AppCatalog.Find("thixclip")!, "0.1.9-20261110");
        data.System.Add(AppCatalog.Find("thixnote")!, "1.0.1-20261115");
        await AppService.RefreshAsync();
        var window = Open();

        // the library offers it beside the search while updates wait
        var button = window.Apps.UpdateAllButton;
        var waiting = AppService.All().Count(status => status.HasUpdate);
        Assert.Equal(2, waiting);
        Assert.True(button.IsVisible);
        Assert.True(button.IsEnabled);
        Assert.Equal($"Alle aktualisieren ({waiting})", window.Apps.UpdateAllLabel.Text);

        // Ctrl/Cmd+U: the page "Updates", every update one after the other – no dialog, also not for ThixNote's options
        window.KeyPressQwerty(PhysicalKey.U, RawCommand);
        Settle(window);
        Assert.Equal(AppFilter.Updates, window.Apps.Filter);
        await WaitUntil(window, () => !AppService.IsUpdatingAll && AppService.All().All(status => !status.HasUpdate));
        Settle(window);
        Assert.Empty(window.OwnedWindows.OfType<Dialogs.InstallOptionsDialog>());
        Assert.Equal("0.1.12-20261115", AppService.Get("thixclip").Installed!.VersionText);
        Assert.Equal("1.1.1-20261116", AppService.Get("thixnote").Installed!.VersionText);
        Assert.Equal(2, data.System.Setups.Count);
        Assert.Contains("Apps wurden aktualisiert: ", window.Apps.PageMessage.Text);
        Assert.Contains("ThixClip", window.Apps.PageMessage.Text);
        Assert.Contains("ThixNote", window.Apps.PageMessage.Text);

        // nothing left to update: the button goes away, the page says so
        Assert.False(button.IsVisible);
        Assert.Empty(window.Apps.Cards);
        Assert.Equal("Alles aktuell – keine Updates.", window.Apps.EmptyText.Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Keyboard_goes_through_library_store_and_updates_opens_pages_and_goes_back()
    {
        using var data = new TestData();
        data.System.Add(AppCatalog.Find("thixnote")!, "1.1.1-20261116");
        await AppService.RefreshAsync();
        var window = Open();

        // Ctrl/Cmd+1: the library, the installed apps only
        window.KeyPressQwerty(PhysicalKey.Digit1, RawCommand);
        Settle(window);
        Assert.Equal(AppFilter.Installed, window.Apps.Filter);
        Assert.Equal(["ThixNote"], window.Apps.Cards.Select(row => row.App.Name));
        Assert.Equal("Bibliothek", window.Apps.TitleText.Text);

        // Enter on the library: the page of the chosen app ("Bibliothek" back); Esc: back with the app still chosen
        window.Apps.Select("thixnote");
        window.Apps.FocusList();
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Settle(window);
        var detail = Assert.IsType<AppDetailPage>(window.PageHost.Content);
        Assert.Equal("thixnote", detail.AppId);
        Assert.Equal("ThixNote", detail.NameText.Text);
        Assert.Equal("Bibliothek", detail.BackText);
        Assert.Equal("1.1.1-20261116", detail.InstalledText.Text);
        Assert.True(detail.UninstallButton.IsVisible);

        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Settle(window);
        Assert.Same(window.Apps, window.PageHost.Content);
        Assert.Equal("thixnote", window.Apps.Selected?.App.Id);

        // Ctrl/Cmd+3: the updates – none
        window.KeyPressQwerty(PhysicalKey.Digit3, RawCommand);
        Settle(window);
        Assert.Equal("Updates", window.Apps.TitleText.Text);
        Assert.Empty(window.Apps.Cards);
        Assert.False(window.Apps.ShowsAddCard);

        // Ctrl/Cmd+2: the store; Enter on a tile opens its page ("Store" back), Esc goes back to the store
        window.KeyPressQwerty(PhysicalKey.Digit2, RawCommand);
        Settle(window);
        Assert.Same(window.Store, window.PageHost.Content);
        window.Store.Select("thixclip");
        window.Store.FocusList();
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Settle(window);
        Assert.Equal("thixclip", Assert.IsType<AppDetailPage>(window.PageHost.Content).AppId);
        Assert.Equal("Store", window.Detail.BackText);
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Settle(window);
        Assert.Same(window.Store, window.PageHost.Content);

        // Ctrl/Cmd+F in the store searches every app; in the library only the installed ones
        window.KeyPressQwerty(PhysicalKey.F, RawCommand);
        Settle(window);
        window.KeyTextInput("clip");
        Settle(window);
        Assert.Equal(["ThixClip"], window.Store.Cards.Select(row => row.App.Name));
        Assert.Null(window.Store.HeroAppId);

        window.KeyPressQwerty(PhysicalKey.Digit1, RawCommand);
        window.KeyPressQwerty(PhysicalKey.F, RawCommand);
        Settle(window);
        window.KeyTextInput("clip");
        Settle(window);
        Assert.Empty(window.Apps.Cards);
        Assert.Contains("im Store gibt es alle Apps", window.Apps.EmptyText.Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_add_tile_of_the_library_opens_the_store()
    {
        using var data = new TestData();
        await AppService.RefreshAsync();
        var window = Open();

        // nothing installed yet: the library is only the add tile
        Assert.Empty(window.Apps.Cards);
        Assert.True(window.Apps.ShowsAddCard);
        window.Apps.AppList.SelectedItem = window.Apps.AddCard;
        Settle(window);
        Assert.False(window.Apps.Actions.IsVisible);
        window.Apps.AppList.ContainerFromItem(window.Apps.AddCard)!.Focus();
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Settle(window);
        Assert.Same(window.Store, window.PageHost.Content);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_store_shows_one_app_big_and_the_page_of_an_app_its_pictures_and_changes_from_GitHub()
    {
        using var data = new TestData();
        data.System.Add(AppCatalog.Find("thixcalc")!, "0.1.1-20261119");
        await AppService.RefreshAsync();
        var window = Open();
        window.ShowStore();
        Settle(window);

        // the first app not installed is big; ‹ › go round the catalog
        Assert.Equal("kommaskorrektus", window.Store.HeroAppId);
        window.Store.MoveHero(1);
        Assert.Equal("thixbar", window.Store.HeroAppId);
        window.Store.MoveHero(-3);
        Assert.Equal("thixtunnel", window.Store.HeroAppId);

        // every tile gets its cover from the app's repository
        var clip = window.Store.Cards.Single(card => card.App.Id == "thixclip");
        await WaitUntil(window, () => clip.Cover.HasPicture);
        Assert.Contains("https://raw.githubusercontent.com/Real-TTX/ThixClip/main/docs/images/main-history-light.png", data.GitHub.Requests);

        // the page of an app: a small picture per screenshot, a click shows it big; the changes of its repository
        window.ShowDetails("thixclip");
        Settle(window);
        var detail = window.Detail;
        Assert.Equal(AppCatalog.Find("thixclip")!.Screenshots.Count, detail.ThumbnailButtons.Count);
        await WaitUntil(window, () => detail.BigPicture.HasPicture);
        Assert.Equal("main-history-light.png", detail.BigPicture.Picture?.File);
        detail.ThumbnailButtons[2].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Settle(window);
        Assert.Equal(AppCatalog.Find("thixclip")!.Screenshots[2], detail.BigPicture.Picture);
        Assert.Contains("Bild 3 von 4", detail.CaptionText.Text);
        Assert.Contains("current", detail.ThumbnailButtons[2].Classes);

        await WaitUntil(window, () => detail.ChangeTitles.Count > 0);
        Assert.Equal(data.GitHub.Commits.Select(commit => commit.Message.Split('\n')[0]), detail.ChangeTitles);
        Assert.Contains("https://github.com/Real-TTX/ThixClip/commits/main.atom", data.GitHub.Requests);
        window.ShowDetails("thixshot");
        Settle(window);
        Assert.Equal("–", window.Detail.PublishedText.Text);
        await WaitUntil(window, () => window.Detail.BigPicture.Picture?.File == "aufnahmestudio.png" && window.Detail.BigPicture.HasPicture);
        Assert.Contains("https://raw.githubusercontent.com/Real-TTX/ThixShot/main/docs/aufnahmestudio.png", data.GitHub.Requests);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_store_and_the_page_of_an_app_show_its_features_as_chips()
    {
        using var data = new TestData();
        await AppService.RefreshAsync();
        var window = Open();
        window.ShowStore();
        Settle(window);
        const string cloud = "Synchronisiert über MatCloud auf allen Geräten";

        // a tile: the chip on its band with what it means as the tool tip; an app without features shows none
        var clip = window.Store.Cards.Single(card => card.App.Id == "thixclip");
        Assert.Equal(["Cloud"], clip.Features.Texts);
        Assert.True(clip.Features.IsEffectivelyVisible);
        Assert.True(clip.Features.Bounds.Width > 0);
        var chipTop = clip.Features.TranslatePoint(default, clip)!.Value.Y;
        var pictureBottom = clip.PictureArea.TranslatePoint(new Point(0, clip.PictureArea.Bounds.Height), clip)!.Value.Y;
        Assert.True(chipTop >= pictureBottom, "the feature chips stand on the name's line under the picture, clear of Info and the star");
        Assert.False(clip.Features.IsCompact);
        Assert.Equal(cloud, ToolTip.GetTip(clip.Features.Chips[0]));
        Assert.Equal($"Cloud: {cloud}", Avalonia.Automation.AutomationProperties.GetName(clip.Features.Chips[0]));
        Assert.False(window.Store.Cards.Single(card => card.App.Id == "thixtunnel").Features.IsVisible);

        // the row of the list shows the same chip beside the name
        clip.ShowView(AppsView.List);
        Settle(window);
        Assert.True(clip.Features.IsEffectivelyVisible);
        clip.ShowView(AppsView.Tiles);

        // the big app of the store
        window.Store.ShowHero("thixclip");
        Assert.Equal(["Cloud"], window.Store.HeroFeatures.Texts);
        Assert.True(window.Store.HeroFeatures.IsVisible);
        window.Store.ShowHero("thixtunnel");
        Assert.False(window.Store.HeroFeatures.IsVisible);

        // the page of an app: the chip beside the name, the feature with its meaning among the facts
        window.ShowDetails("thixclip");
        Settle(window);
        Assert.Equal(["Cloud"], window.Detail.Features.Texts);
        Assert.True(window.Detail.Features.IsEffectivelyVisible);
        Assert.True(window.Detail.FeaturesText.IsVisible);
        Assert.Equal($"Cloud: {cloud}", window.Detail.FeaturesText.Text);
        window.ShowDetails("thixtunnel");
        Settle(window);
        Assert.False(window.Detail.Features.IsVisible);
        Assert.False(window.Detail.FeaturesLabel.IsVisible);

        // MCP gets a chip of its own after Cloud
        var chips = new Controls.FeatureChips();
        chips.Show(AppCatalog.Find("thixtunnel")! with { Features = [AppFeature.Cloud, AppFeature.Mcp] });
        Assert.Equal(["Cloud", "MCP"], chips.Texts);
        Assert.Equal("KI-Assistenten können die App über das Model Context Protocol nutzen", ToolTip.GetTip(chips.Chips[1]));
        window.Close();
    }

    [AvaloniaFact]
    public void A_tile_with_several_features_shows_their_icons_and_keeps_the_name_whole()
    {
        using var data = new TestData();
        var app = AppCatalog.Find("thixcontacts")! with { Features = [AppFeature.Cloud, AppFeature.Mcp] };
        var card = new Controls.AppCard(app, AppsView.Tiles, Controls.AppCardMode.Store) { Width = 264 };
        var window = new Window { Width = 600, Height = 500, Content = card };
        window.Show();
        Settle(window);

        // icons only, each still saying what it means
        Assert.True(card.Features.IsCompact);
        Assert.Equal(2, card.Features.Chips.Count);
        Assert.All(card.Features.Chips, chip => Assert.IsType<MatDesktop.MatIcon>(chip.Child));
        Assert.Equal("MCP: KI-Assistenten können die App über das Model Context Protocol nutzen", Avalonia.Automation.AutomationProperties.GetName(card.Features.Chips[1]));

        // the name has the room it needs: not cut
        var name = card.GetVisualDescendants().OfType<TextBlock>().First(text => text.Text == app.Name);
        var whole = new TextBlock { Text = name.Text, FontSize = name.FontSize, FontWeight = name.FontWeight, FontFamily = name.FontFamily };
        whole.Measure(Size.Infinity);
        Assert.True(name.Bounds.Width >= whole.DesiredSize.Width - 0.5, $"the name is cut: {name.Bounds.Width} < {whole.DesiredSize.Width}");

        // the row shows the words again
        card.ShowView(AppsView.List);
        Settle(window);
        Assert.False(card.Features.IsCompact);
        Assert.IsNotType<MatDesktop.MatIcon>(card.Features.Chips[0].Child);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_apps_switch_between_tiles_and_list_and_the_choice_stays()
    {
        using var data = new TestData();
        data.System.Add(AppCatalog.Find("thixclip")!, "0.1.9-20261110");
        await AppService.RefreshAsync();
        var window = Open();

        // tiles first, like a launcher; a tile names the versions short
        Assert.Equal(AppsView.Tiles, window.Apps.View);
        Assert.All(window.Apps.Cards, card => Assert.Equal(AppsView.Tiles, card.View));
        Assert.Equal("0.1.9 → 0.1.12", Ui.ShortVersionLine(AppService.Get("thixclip")));

        // while an action runs the line keeps the version: the badge and the bar say what happens (a step was cut off there)
        var clip = AppService.Get("thixclip");
        var updating = clip with { State = AppState.Updating, Progress = new AppProgress("ThixClip wird aktualisiert") };
        Assert.Equal("0.1.9 → 0.1.12", Ui.ShortVersionLine(updating));
        Assert.Equal(Ui.VersionLine(clip), Ui.VersionLine(updating));
        Assert.Equal("Version 0.1.9", Ui.ShortVersionLine(clip with { State = AppState.Removing, Progress = new AppProgress("ThixClip wird entfernt") }));
        var note = AppService.Get("thixnote");
        var installing = note with { State = AppState.Installing, Progress = new AppProgress("Herunterladen", 0.4) };
        Assert.Equal(Ui.ShortVersionLine(note), Ui.ShortVersionLine(installing));
        Assert.Equal(Ui.VersionLine(note), Ui.VersionLine(installing));
        Assert.DoesNotContain("Herunterladen", Ui.VersionLine(installing));
        Assert.True(window.Apps.Select("thixclip"));

        window.Apps.ListButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Settle(window);
        Assert.Equal(AppsView.List, window.Apps.View);
        Assert.All(window.Apps.Cards, card => Assert.Equal(AppsView.List, card.View));
        Assert.Equal(AppsView.List, window.Apps.AddCard.View);
        Assert.Single(window.Apps.Cards);
        Assert.Equal("thixclip", window.Apps.Selected?.App.Id);
        Assert.Equal(AppsView.List, SettingsService.Get().AppsView);
        window.Close();

        // the next window opens with the list
        var again = Open();
        Assert.Equal(AppsView.List, again.Apps.View);
        again.Apps.TilesButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Settle(again);
        Assert.Equal(AppsView.Tiles, SettingsService.Get().AppsView);
        again.Close();
    }

    [AvaloniaFact]
    public async Task The_small_tiles_show_icon_and_name_a_dot_for_an_update_a_star_for_a_favourite_and_a_click_starts()
    {
        using var data = new TestData();
        data.System.Add(AppCatalog.Find("thixclip")!, "0.1.9-20261110");
        data.System.Add(AppCatalog.Find("thixfred")!, "0.1.1-20261117");
        await AppService.RefreshAsync();
        SettingsService.SetFavorite("thixfred", true);
        var window = Open();

        window.Apps.SmallTilesButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Settle(window);
        Assert.Equal(AppsView.SmallTiles, window.Apps.View);
        Assert.Equal(AppsView.SmallTiles, SettingsService.Get().AppsView);
        Assert.All(window.Apps.Cards, card => Assert.Equal(AppsView.SmallTiles, card.View));
        Assert.Equal(AppsView.SmallTiles, window.Apps.AddCard.View);
        Assert.True(window.Apps.ShowsAddCard);
        Assert.Contains("current", window.Apps.SmallTilesButton.Classes);
        Assert.DoesNotContain("current", window.Apps.TilesButton.Classes);

        // the icon and the name only: no badge, no buttons; the dot says an update waits, the star marks the favourite
        var clip = window.Apps.Cards.Single(card => card.App.Id == "thixclip");
        var fred = window.Apps.Cards.Single(card => card.App.Id == "thixfred");
        Assert.False(clip.ShowsBadge);
        Assert.False(clip.HasFavoriteButton);
        Assert.DoesNotContain(clip.GetVisualDescendants(), visual => visual is Button); // no Info, no star, no action
        Assert.True(clip.HasAttentionDot);
        Assert.False(fred.HasAttentionDot);
        Assert.False(clip.HasFavoriteMark);
        Assert.True(fred.HasFavoriteMark);
        Assert.True(clip.NameText.IsEffectivelyVisible);
        Assert.Equal("ThixClip", clip.NameText.Text);
        Assert.Contains("Update verfügbar", ToolTip.GetTip(clip.NameText) as string);
        Assert.True(clip.Bounds.Width <= 120, $"a small tile is small ({clip.Bounds.Width})");

        // a click on the icon starts, like the picture of a big tile; Tab has no buttons to go through
        Assert.True(clip.CanStart);
        Click(window, clip.PictureArea);
        (await UpdateQuestion(window)).Choose(Dialogs.UpdateBeforeStartChoice.StartWithoutUpdate); // its update waits: asked first
        await WaitUntil(window, () => data.System.Launched.Count == 1);
        Assert.Equal(["thixclip"], data.System.Launched);
        Assert.Equal("thixclip", window.Apps.Selected?.App.Id);

        // the next window opens with the small tiles; the dot goes when the update is installed
        window.Close();
        var again = Open();
        Assert.Equal(AppsView.SmallTiles, again.Apps.View);
        await AppService.InstallAsync("thixclip");
        Settle(again);
        Assert.False(again.Apps.Cards.Single(card => card.App.Id == "thixclip").HasAttentionDot);
        again.Close();
    }

    [AvaloniaFact]
    public async Task The_right_click_menu_of_a_library_card_lists_its_actions_in_every_view_and_on_a_small_tile_stars_starts_opens_asks_before_removing_and_updates()
    {
        using var data = new TestData();
        data.System.Add(AppCatalog.Find("thixclip")!, "0.1.9-20261110");
        data.System.Add(AppCatalog.Find("thixfred")!, "0.1.1-20261117");
        await AppService.RefreshAsync();
        var window = Open();

        foreach (var view in new[] { AppsView.Tiles, AppsView.SmallTiles, AppsView.List })
        {
            window.Apps.ShowView(view, remember: false);
            Settle(window);
            var clip = window.Apps.Cards.Single(card => card.App.Id == "thixclip");
            var fred = window.Apps.Cards.Single(card => card.App.Id == "thixfred");
            Assert.NotNull(clip.ContextMenu);
            Assert.Equal(["Starten", "Aktualisieren", "Details", "Zu Favoriten hinzufügen", "Teilen …", "-", "Deinstallieren"], clip.MenuTexts());
            Assert.Equal(["Starten", "Details", "Zu Favoriten hinzufügen", "Teilen …", "-", "Deinstallieren"], fred.MenuTexts());
        }

        // the store's cards have none: their buttons say it all
        Assert.Null(new Controls.AppCard(AppCatalog.Find("thixnote")!, AppsView.Tiles, Controls.AppCardMode.Store).ContextMenu);

        // the rest on the small tiles
        window.Apps.ShowView(AppsView.SmallTiles, remember: false);
        Settle(window);
        var card = window.Apps.Cards.Single(card => card.App.Id == "thixfred");
        card.ClickMenuItem("Zu Favoriten hinzufügen");
        Settle(window);
        Assert.True(SettingsService.IsFavorite("thixfred"));
        Assert.True(card.IsFavorite && card.HasFavoriteMark);
        Assert.Contains("Aus Favoriten entfernen", card.MenuTexts());

        card.ClickMenuItem("Starten");
        await WaitUntil(window, () => data.System.Launched.Count == 1);
        Assert.Equal(["thixfred"], data.System.Launched);

        card.ClickMenuItem("Details");
        Settle(window);
        Assert.Equal("thixfred", Assert.IsType<AppDetailPage>(window.PageHost.Content).AppId);
        window.ShowApps();
        Settle(window);

        // Deinstallieren asks first, like the button below; cancelled, the app stays
        card.ClickMenuItem("Deinstallieren");
        Settle(window);
        var dialog = window.OwnedWindows.OfType<Dialogs.ConfirmDialog>().Single();
        dialog.Close();
        Settle(window);
        Assert.True(AppService.Get("thixfred").IsInstalled);

        // Aktualisieren updates; while the app is busy it cannot start or be removed from the menu
        var clipCard = window.Apps.Cards.Single(card => card.App.Id == "thixclip");
        var github = data.GitHub;
        github.HoldDownloads = new TaskCompletionSource();
        try
        {
            clipCard.ClickMenuItem("Aktualisieren");
            await WaitUntil(window, () => clipCard.Status?.IsBusy == true); // the page shows each new state a moment later
            Assert.Contains("(Starten)", clipCard.MenuTexts());
            Assert.Contains("(Deinstallieren)", clipCard.MenuTexts());
        }
        finally
        {
            github.HoldDownloads.TrySetResult();
        }

        await WaitUntil(window, () => clipCard.Status is { IsBusy: false, HasUpdate: false });
        Assert.Equal("0.1.12-20261115", AppService.Get("thixclip").Installed!.VersionText);
        Assert.DoesNotContain("Aktualisieren", clipCard.MenuTexts());
        window.Close();
    }

    [AvaloniaFact]
    public async Task Teilen_on_the_app_page_the_store_and_the_right_click_gives_the_link_to_copy_or_open_but_not_for_a_hidden_page()
    {
        using var data = new TestData();
        data.System.Add(AppCatalog.Find("thixclip")!, "0.1.9-20261110");
        data.System.Add(AppCatalog.Find("thixfred")!, "0.1.1-20261117");
        await AppService.RefreshAsync();
        var opened = new List<string>();
        Ui.OpenExternalForTests = opened.Add;
        try
        {
            var window = Open();

            // the app's page: the flyout with the link, checked on the website; copied, then opened in the browser
            window.ShowDetails("thixclip");
            Settle(window);
            Assert.True(window.Detail.ShareButton.IsVisible);
            window.Detail.ShareButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Settle(window);
            var share = window.Detail.Share!;
            Assert.True(share.IsOpen);
            Assert.Equal("https://thixapps.de/apps/clip", share.Url);
            await WaitUntil(window, () => share.State == Core.Business.WebPageState.Public);
            Assert.True(share.CanShare);
            Assert.Contains("jeder kann sie öffnen", share.HintText);
            await share.CopyAsync();
            Assert.Equal("https://thixapps.de/apps/clip", await Avalonia.Input.Platform.ClipboardExtensions.TryGetTextAsync(window.Clipboard!));
            Assert.Equal("Kopiert", share.CopyText);
            share.OpenButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Settle(window);
            Assert.Equal(["https://thixapps.de/apps/clip"], opened);
            Assert.False(share.IsOpen);

            // the store's big app has it too
            window.ShowStore();
            window.Store.ShowHero("thixnote");
            Settle(window);
            Assert.True(window.Store.HeroShare.IsVisible);
            window.Store.HeroShare.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Settle(window);
            Assert.Equal("https://thixapps.de/apps/note", window.Store.Share!.Url);
            window.Store.Share.Hide();

            // every store tile has the round link chip beside Info (first in the Tab order of its buttons); a library tile has none
            var noteTile = window.Store.Cards.Single(card => card.App.Id == "thixnote");
            Assert.True(noteTile.HasShareButton);
            Assert.Equal("Teilen: ThixNote", Avalonia.Automation.AutomationProperties.GetName(noteTile.ShareButton));
            Assert.All(window.Store.Cards, card => Assert.True(card.HasShareButton));
            Assert.True(window.Store.Select("thixfred")); // ThixNote's tile not chosen: the chip's click chooses it, so its chips stay
            Settle(window);
            noteTile.ShareButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Settle(window);
            Assert.True(noteTile.Share!.IsOpen);
            Assert.True(noteTile.FindAncestorOfType<ListBoxItem>()!.IsSelected);
            Assert.True(noteTile.ShareButton.IsEffectivelyVisible);
            Assert.Equal("https://thixapps.de/apps/note", noteTile.Share.Url);
            noteTile.Share.Hide();
            Assert.True(window.Store.Select("thixnote"));
            Settle(window);
            var noteItem = noteTile.FindAncestorOfType<ListBoxItem>()!;
            Assert.True(noteTile.MoveFocus(noteItem, noteItem, back: false));
            Assert.True(noteTile.ShareButton.IsFocused);

            // the right click in the library; a page the store hides from visitors is not offered (a link would end in "not found")
            data.Store.PublicHidden.Add("thixfred");
            window.ShowApps();
            Settle(window);
            var fred = window.Apps.Cards.Single(card => card.App.Id == "thixfred");
            Assert.False(fred.HasShareButton); // the library's tiles share through the right click
            fred.ClickMenuItem("Teilen …");
            Settle(window);
            await WaitUntil(window, () => fred.Share?.State == Core.Business.WebPageState.NotPublic);
            Assert.False(fred.Share!.CanShare);
            Assert.Contains("keine öffentliche Seite", fred.Share.HintText);
            fred.Share.Hide();
            window.Close();
        }
        finally
        {
            Ui.OpenExternalForTests = null;
        }
    }

    [AvaloniaFact]
    public async Task The_context_key_and_a_right_click_beside_the_icon_open_the_menu_of_that_app_filled_as_it_stands_now()
    {
        using var data = new TestData();
        data.System.Add(AppCatalog.Find("thixclip")!, "0.1.9-20261110");
        data.System.Add(AppCatalog.Find("thixfred")!, "0.1.1-20261117");
        await AppService.RefreshAsync();
        var window = Open();
        window.Apps.ShowView(AppsView.SmallTiles, remember: false);
        Assert.True(window.Apps.Select("thixfred"));
        Settle(window);
        var fred = window.Apps.Cards.Single(card => card.App.Id == "thixfred");
        var item = fred.FindAncestorOfType<ListBoxItem>()!;

        // the context key on the chosen item (focus on the item, not on the card): the card's menu opens, filled now
        item.RaiseEvent(new ContextRequestedEventArgs());
        Settle(window);
        Assert.True(fred.ContextMenu!.IsOpen);
        var texts = ((IEnumerable<Control>)fred.ContextMenu.ItemsSource!).OfType<MenuItem>().Select(menuItem => (string)menuItem.Header!).ToList();
        Assert.Equal(["Starten", "Details", "Zu Favoriten hinzufügen", "Teilen …", "Deinstallieren"], texts);
        fred.ContextMenu.Close();
        Settle(window);

        // the star changed elsewhere: the next menu says so (filled again, not the old list)
        SettingsService.SetFavorite("thixfred", true);
        Settle(window);
        item.RaiseEvent(new ContextRequestedEventArgs());
        Settle(window);
        Assert.Contains(((IEnumerable<Control>)fred.ContextMenu.ItemsSource!).OfType<MenuItem>(), menuItem => (string)menuItem.Header! == "Aus Favoriten entfernen");
        fred.ContextMenu.Close();

        // the small tile's card fills its item: a point beside a short name is the card's
        Assert.Equal(item.Bounds.Width - item.Padding.Left - item.Padding.Right - item.BorderThickness.Left - item.BorderThickness.Right, fred.Bounds.Width, 1);
        Assert.IsAssignableFrom<Avalonia.Media.IBrush>(((Panel)fred.Child!).Background);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_click_on_the_picture_of_a_library_tile_starts_the_app_and_its_state_shows_as_a_badge_only_where_it_says_something()
    {
        using var data = new TestData();
        data.System.Add(AppCatalog.Find("thixclip")!, "0.1.9-20261110");
        data.System.Add(AppCatalog.Find("thixfred")!, "0.1.1-20261117");
        await AppService.RefreshAsync();
        var window = Open();

        // the library holds installed apps: an update is a badge with its version, "Installiert" is not; the busy line is the tagline
        var libraryClip = window.Apps.Cards.Single(card => card.App.Id == "thixclip");
        var libraryFred = window.Apps.Cards.Single(card => card.App.Id == "thixfred");
        Assert.True(libraryClip.ShowsBadge);
        Assert.Equal("Update auf 0.1.12", libraryClip.Badge.Text);
        Assert.False(libraryFred.ShowsBadge);
        Assert.Equal(libraryFred.App.Tagline, libraryFred.TileLine);
        Assert.Equal("Installiert · Version 0.1.1-20261117", Avalonia.Automation.AutomationProperties.GetHelpText(libraryFred));
        Assert.False(libraryFred.HasProgress);

        // no round button at the edge of the picture in the library: the picture itself starts – also while an update waits
        Assert.False(libraryClip.HasInstallButton);
        Assert.False(libraryFred.HasInstallButton);
        Assert.True(libraryClip.CanStart);
        Assert.True(libraryFred.CanStart);
        Assert.Equal("ThixFred starten (Klick oder Leertaste)", ToolTip.GetTip(libraryFred.PictureArea));
        Assert.NotNull(libraryFred.PictureArea.Cursor);

        Click(window, libraryClip.PictureArea);
        (await UpdateQuestion(window)).Choose(Dialogs.UpdateBeforeStartChoice.StartWithoutUpdate); // its update waits: asked first
        await WaitUntil(window, () => data.System.Launched.Count == 1); // the start runs on a worker thread
        Assert.Equal(["thixclip"], data.System.Launched);
        Assert.Equal("0.1.9-20261110", AppService.Get("thixclip").Installed!.VersionText); // the installed version: the update waits
        Assert.Equal("thixclip", window.Apps.Selected?.App.Id);
        Assert.Same(window.Apps, window.PageHost.Content);

        // a click on the name only chooses the tile
        Click(window, libraryFred, new Point(60, libraryFred.Bounds.Height - 40));
        Assert.Equal("thixfred", window.Apps.Selected?.App.Id);
        Assert.Single(data.System.Launched);

        // the keyboard: Space starts the chosen app, Enter stays its page
        window.Apps.FocusList();
        window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        await WaitUntil(window, () => data.System.Launched.Count == 2);
        Assert.Equal(["thixclip", "thixfred"], data.System.Launched);

        // a double click anywhere on the tile starts it once – on the picture the first click did already
        DoubleClick(window, libraryFred, new Point(60, libraryFred.Bounds.Height - 40));
        await WaitUntil(window, () => data.System.Launched.Count == 3);
        DoubleClick(window, libraryFred.PictureArea);
        await WaitUntil(window, () => data.System.Launched.Count == 4);
        Settle(window);
        await Task.Delay(50);
        Settle(window);
        Assert.Equal(["thixclip", "thixfred", "thixfred", "thixfred"], data.System.Launched);
        Assert.Same(window.Apps, window.PageHost.Content);
        window.Close();
    }

    [AvaloniaFact]
    public async Task While_an_app_is_busy_a_click_on_its_picture_only_chooses_it()
    {
        using var data = new TestData();
        data.System.Add(AppCatalog.Find("thixclip")!, "0.1.9-20261110");
        data.System.Add(AppCatalog.Find("thixfred")!, "0.1.1-20261117");
        await AppService.RefreshAsync();
        var window = Open();
        var clip = window.Apps.Cards.Single(card => card.App.Id == "thixclip");
        window.Apps.Select("thixfred");

        data.System.Hold = new TaskCompletionSource();
        var updating = AppService.InstallAsync("thixclip");
        await WaitUntil(window, () => AppService.Get("thixclip").IsBusy);
        Settle(window);
        Assert.False(clip.CanStart);
        Assert.True(clip.HasProgress);
        Assert.Null(ToolTip.GetTip(clip.PictureArea));

        Click(window, clip.PictureArea);
        Assert.Equal("thixclip", window.Apps.Selected?.App.Id);
        window.Apps.FocusList();
        window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Settle(window);
        await Task.Delay(50);
        Settle(window);
        Assert.Empty(data.System.Launched);

        data.System.Hold.TrySetResult();
        await WaitUntil(window, () => updating.IsCompleted);
        Settle(window);
        Assert.True(clip.CanStart);
        Click(window, clip.PictureArea);
        await WaitUntil(window, () => data.System.Launched.Count == 1);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Info_opens_the_app_s_page_and_the_star_makes_it_a_favourite_that_stays()
    {
        using var data = new TestData();
        data.System.Add(AppCatalog.Find("thixclip")!, "0.1.9-20261110");
        data.System.Add(AppCatalog.Find("thixfred")!, "0.1.1-20261117");
        await AppService.RefreshAsync();
        var window = Open();
        var clip = window.Apps.Cards.Single(card => card.App.Id == "thixclip");
        var fred = window.Apps.Cards.Single(card => card.App.Id == "thixfred");

        // Info and the star show on the chosen tile (and under the pointer), not on the others: no hidden buttons
        Assert.True(window.Apps.Select("thixclip"));
        Settle(window);
        Assert.True(clip.InfoButton.IsEffectivelyVisible);
        Assert.True(clip.FavoriteButton.IsEffectivelyVisible);
        Assert.False(fred.InfoButton.IsEffectivelyVisible);
        Assert.False(fred.FavoriteButton.IsEffectivelyVisible);
        Assert.Equal("Details: ThixClip", Avalonia.Automation.AutomationProperties.GetName(clip.InfoButton));
        Assert.Equal("Zu Favoriten hinzufügen: ThixClip", Avalonia.Automation.AutomationProperties.GetName(clip.FavoriteButton));
        Assert.Equal("Zu Favoriten hinzufügen", ToolTip.GetTip(clip.FavoriteButton));

        // Info: the app's page, back to the library
        clip.InfoButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Settle(window);
        Assert.Equal("thixclip", Assert.IsType<AppDetailPage>(window.PageHost.Content).AppId);
        Assert.Equal("Bibliothek", window.Detail.BackText);
        Assert.Empty(data.System.Launched);
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Settle(window);
        Assert.Same(window.Apps, window.PageHost.Content);

        // the star: ThixFred becomes a favourite – the title bar has it, and its star stays when another tile is chosen
        Assert.True(window.Apps.Select("thixfred"));
        Settle(window);
        Click(window, fred.FavoriteButton);
        Assert.True(fred.IsFavorite);
        Assert.True(SettingsService.IsFavorite("thixfred"));
        Assert.Equal("Aus Favoriten entfernen", ToolTip.GetTip(fred.FavoriteButton));
        Assert.Empty(data.System.Launched); // the star is no click on the picture
        Assert.Equal(["thixfred"], window.FavoriteButtons.Select(button => button.Tag));
        Assert.True(window.Apps.Select("thixclip"));
        window.MouseMove(new Point(window.Width - 200, 30)); // the pointer leaves the tile, the focus goes with the choice
        window.Apps.FocusList();
        Settle(window);
        Assert.True(fred.FavoriteButton.IsEffectivelyVisible);
        Assert.False(fred.InfoButton.IsEffectivelyVisible);
        window.Close();

        // a new window (a new start) knows it; the app's page takes the star away again
        var again = Open();
        var fredAgain = again.Apps.Cards.Single(card => card.App.Id == "thixfred");
        Assert.True(fredAgain.IsFavorite);
        Assert.True(fredAgain.FavoriteButton.IsEffectivelyVisible);
        Assert.Equal(["thixfred"], again.FavoriteButtons.Select(button => button.Tag));
        again.ShowDetails("thixfred");
        Settle(again);
        Assert.True(again.Detail.FavoriteButton.IsVisible);
        Assert.Equal("Favorit", again.Detail.FavoriteLabel.Text);
        Assert.Contains("on", again.Detail.FavoriteButton.Classes);
        again.Detail.FavoriteButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Settle(again);
        Assert.False(SettingsService.IsFavorite("thixfred"));
        Assert.Equal("Zu Favoriten", again.Detail.FavoriteLabel.Text);
        Assert.False(again.ShowsFavorites);
        Assert.Empty(again.FavoriteButtons);
        Assert.False(fredAgain.IsFavorite);

        // an app that is not installed has no star on its page
        again.ShowDetails("thixnote");
        Settle(again);
        Assert.False(again.Detail.FavoriteButton.IsVisible);
        again.Close();
    }

    [AvaloniaFact]
    public async Task Tab_reaches_the_buttons_of_the_chosen_tile_in_the_library_and_the_store()
    {
        using var data = new TestData();
        data.System.Add(AppCatalog.Find("thixclip")!, "0.1.9-20261110");
        data.System.Add(AppCatalog.Find("thixfred")!, "0.1.1-20261117");
        await AppService.RefreshAsync();
        var window = Open();
        var fred = window.Apps.Cards.Single(card => card.App.Id == "thixfred");
        Assert.True(window.Apps.Select("thixfred"));
        window.Apps.FocusList();
        Settle(window);
        var item = Assert.IsType<ListBoxItem>(Focused(window));
        Assert.Same(fred, item.Content);

        // Tab: Info, then the star; Space on the star makes ThixFred a favourite (and starts nothing)
        window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
        Settle(window);
        Assert.Same(fred.InfoButton, Focused(window));
        window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
        Settle(window);
        Assert.Same(fred.FavoriteButton, Focused(window));
        window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None); // a button clicks when Space comes up
        Settle(window);
        Assert.True(SettingsService.IsFavorite("thixfred"));
        Assert.True(fred.IsFavorite);
        Assert.Empty(data.System.Launched);

        // Shift+Tab goes back: Info, the tile; Enter on Info opens the page like Enter on the tile
        window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.Shift);
        Settle(window);
        Assert.Same(fred.InfoButton, Focused(window));
        window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.Shift);
        Settle(window);
        Assert.Same(item, Focused(window));
        window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
        Settle(window);
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Settle(window);
        Assert.Equal("thixfred", Assert.IsType<AppDetailPage>(window.PageHost.Content).AppId);

        // the store: an app not installed has Teilen, Info and its install button, no star; an installed one Teilen, Info and the star
        window.ShowStore();
        Settle(window);
        var note = window.Store.Cards.Single(card => card.App.Id == "thixnote");
        Assert.True(window.Store.Select("thixnote"));
        window.Store.FocusList();
        Settle(window);
        window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
        Settle(window);
        Assert.Same(note.ShareButton, Focused(window));
        window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
        Settle(window);
        Assert.Same(note.InfoButton, Focused(window));
        window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
        Settle(window);
        Assert.Same(note.InstallButton, Focused(window));

        var storeFred = window.Store.Cards.Single(card => card.App.Id == "thixfred");
        Assert.True(window.Store.Select("thixfred"));
        window.Store.FocusList();
        Settle(window);
        window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
        window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
        window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
        Settle(window);
        Assert.Same(storeFred.FavoriteButton, Focused(window));
        window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None); // a button clicks when Space comes up
        Settle(window);
        Assert.False(SettingsService.IsFavorite("thixfred"));
        Assert.Empty(data.System.Launched);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Two_windows_share_the_favourites_and_the_policy_still_lets_the_picture_start()
    {
        using var data = new TestData();
        data.System.Add(AppCatalog.Find("thixclip")!, "0.1.9-20261110");
        data.System.Add(AppCatalog.Find("thixfred")!, "0.1.1-20261117");
        await AppService.RefreshAsync();
        var a = Open();
        var b = Open();

        // a star set in one window shows in the other at once: its tile and its title bar (no state of one window is shared)
        var clipB = b.Apps.Cards.Single(card => card.App.Id == "thixclip");
        Assert.True(b.Apps.Select("thixclip"));
        Settle(b);
        Click(b, clipB.FavoriteButton);
        Settle(a);
        Settle(b);
        Assert.True(a.Apps.Cards.Single(card => card.App.Id == "thixclip").IsFavorite);
        Assert.False(a.Apps.Cards.Single(card => card.App.Id == "thixfred").IsFavorite);
        Assert.Equal(["thixclip"], a.FavoriteButtons.Select(button => button.Tag));
        Assert.Equal(["thixclip"], b.FavoriteButtons.Select(button => button.Tag));

        // each window starts from its own picture
        Click(a, a.Apps.Cards.Single(card => card.App.Id == "thixfred").PictureArea);
        await WaitUntil(a, () => data.System.Launched.Count == 1);
        Click(b, clipB.PictureArea);
        (await UpdateQuestion(b)).Choose(Dialogs.UpdateBeforeStartChoice.StartWithoutUpdate); // on the window it was started from
        Assert.Empty(a.OwnedWindows);
        await WaitUntil(b, () => data.System.Launched.Count == 2);
        Assert.Equal(["thixfred", "thixclip"], data.System.Launched);
        b.Close();
        a.Close();
    }

    [AvaloniaFact]
    public async Task An_installed_app_without_its_program_file_says_so_and_starts_nothing()
    {
        using var data = new TestData();
        data.System.Add(AppCatalog.Find("thixfred")!, "0.1.1-20261117");
        data.System.Installed["thixfred"] = data.System.Installed["thixfred"] with { Executable = null };
        await AppService.RefreshAsync();
        var window = Open();
        var fred = window.Apps.Cards.Single(card => card.App.Id == "thixfred");

        Assert.False(fred.CanStart);
        Assert.Null(fred.PictureArea.Cursor);
        Assert.Contains("Programmdatei", ToolTip.GetTip(fred.PictureArea) as string);
        Click(window, fred.PictureArea);
        Settle(window);
        await Task.Delay(50);
        Settle(window);
        Assert.Empty(data.System.Launched);
        Assert.Equal("thixfred", window.Apps.Selected?.App.Id);

        // the row keeps its disabled "Öffnen" with the reason
        window.Apps.ShowView(AppsView.List, remember: false);
        Settle(window);
        Assert.True(fred.HasActionButton);
        Assert.Equal("Öffnen", fred.ActionText);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_title_bar_and_the_tray_offer_the_installed_favourites_in_their_order()
    {
        using var data = new TestData();
        data.System.Add(AppCatalog.Find("thixclip")!, "0.1.9-20261110");
        data.System.Add(AppCatalog.Find("thixfred")!, "0.1.1-20261117");
        data.System.Add(AppCatalog.Find("thixcalc")!, "0.1.1-20261119");
        await AppService.RefreshAsync();
        var window = Open();

        // no favourite: no strip, no start item in the tray – the tray still counts the installed apps
        Assert.False(window.ShowsFavorites);
        Assert.Empty(Tray.TrayIcon.StartItems());

        // the order they were starred in; a favourite that is not installed is skipped
        SettingsService.SetFavorite("thixfred", true);
        SettingsService.SetFavorite("thixnote", true);
        SettingsService.SetFavorite("thixclip", true);
        Settle(window);
        Assert.True(window.ShowsFavorites);
        Assert.Equal(["thixfred", "thixclip"], window.FavoriteButtons.Select(button => button.Tag));
        Assert.Equal(["ThixFred starten", "ThixClip starten"], window.FavoriteButtons.Select(button => ToolTip.GetTip(button)));
        Assert.Equal([new Tray.TrayStartItem("thixfred", "ThixFred starten", true), new Tray.TrayStartItem("thixclip", "ThixClip starten", true)], Tray.TrayIcon.StartItems());

        // one click on a favourite starts – while its update waits it asks first, "Ohne Update starten" starts the installed version
        Click(window, window.FavoriteButtons[1]);
        (await UpdateQuestion(window)).Choose(Dialogs.UpdateBeforeStartChoice.StartWithoutUpdate);
        await WaitUntil(window, () => data.System.Launched.Count == 1);
        Assert.Equal(["thixclip"], data.System.Launched);
        Assert.Equal("0.1.9-20261110", AppService.Get("thixclip").Installed!.VersionText);

        // while the app updates its button and its tray item are off
        data.System.Hold = new TaskCompletionSource();
        var updating = AppService.InstallAsync("thixclip");
        await WaitUntil(window, () => AppService.Get("thixclip").IsBusy);
        Settle(window);
        Assert.False(window.FavoriteButtons[1].IsEnabled);
        Assert.True(window.FavoriteButtons[0].IsEnabled);
        Assert.False(Tray.TrayIcon.StartItems()[1].IsEnabled);
        data.System.Hold.TrySetResult();
        await updating;
        data.System.Hold = null;
        Settle(window);
        Assert.True(window.FavoriteButtons[1].IsEnabled);

        // removed, the app leaves the strip and keeps its star; installed again it comes back at its place
        await AppService.UninstallAsync("thixfred");
        Settle(window);
        Assert.Equal(["thixclip"], window.FavoriteButtons.Select(button => button.Tag));
        Assert.Equal(["thixclip"], Tray.TrayIcon.StartItems().Select(item => item.AppId));
        await AppService.InstallAsync("thixfred");
        Settle(window);
        Assert.Equal(["thixfred", "thixclip"], window.FavoriteButtons.Select(button => button.Tag));

        // the star taken away from every one: the strip goes
        SettingsService.SetFavorite("thixfred", false);
        SettingsService.SetFavorite("thixclip", false);
        Settle(window);
        Assert.False(window.ShowsFavorites);
        Assert.Empty(window.FavoriteButtons);
        Assert.Empty(Tray.TrayIcon.StartItems());
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_store_tile_installs_with_one_click_and_an_installed_one_starts_from_its_picture()
    {
        using var data = new TestData();
        data.System.Add(AppCatalog.Find("thixclip")!, "0.1.9-20261110");
        data.System.Add(AppCatalog.Find("thixfred")!, "0.1.1-20261117");
        await AppService.RefreshAsync();
        var window = Open();
        window.ShowStore();
        Settle(window);
        var store = window.Store.Cards;

        // the store marks the installed apps and leaves the others plain; one not installed has the round install button and no star
        var fred = store.Single(card => card.App.Id == "thixfred");
        Assert.True(fred.ShowsBadge);
        Assert.False(fred.HasInstallButton);
        Assert.True(fred.HasFavoriteButton);
        var clip = store.Single(card => card.App.Id == "thixclip");
        Assert.False(clip.HasInstallButton); // its update is "Aktualisieren" on its page and in the library
        var note = store.Single(card => card.App.Id == "thixnote");
        Assert.False(note.ShowsBadge);
        Assert.Equal("Nicht installiert", note.Badge.Text);
        Assert.True(note.HasInstallButton);
        Assert.False(note.HasFavoriteButton);
        Assert.False(note.CanStart);
        Assert.Equal("Installieren: ThixNote", Avalonia.Automation.AutomationProperties.GetName(note.InstallButton));

        // an app whose setup asks says so on the install button
        foreach (var card in store.Where(card => card.MainAction.Action == AppAction.Install))
        {
            Assert.True(card.HasInstallButton);
            Assert.Equal(!card.App.InstallsQuietly, ToolTip.GetTip(card.InstallButton) is string tip && tip.Contains("Das Setup der App öffnet sich", StringComparison.Ordinal));
        }

        // an installed app starts from its picture (the store stays); a click on its name opens its page
        Assert.True(window.Store.Select("thixfred"));
        Settle(window);
        Click(window, fred.PictureArea);
        await WaitUntil(window, () => data.System.Launched.Count == 1);
        Assert.Equal(["thixfred"], data.System.Launched);
        Assert.Same(window.Store, window.PageHost.Content);
        Click(window, fred, new Point(60, fred.Bounds.Height - 40));
        Assert.Equal("thixfred", Assert.IsType<AppDetailPage>(window.PageHost.Content).AppId);
        window.ShowStore();
        Settle(window);

        // ThixClip's update waits: its picture asks, and "Ohne Update starten" starts the installed version, the store stays
        Assert.True(window.Store.Select("thixclip"));
        Settle(window);
        Click(window, clip.PictureArea);
        (await UpdateQuestion(window)).Choose(Dialogs.UpdateBeforeStartChoice.StartWithoutUpdate);
        await WaitUntil(window, () => data.System.Launched.Count == 2);
        Assert.Equal(["thixfred", "thixclip"], data.System.Launched);
        Assert.Equal("0.1.9-20261110", AppService.Get("thixclip").Installed!.VersionText);
        Assert.Same(window.Store, window.PageHost.Content);

        // Space on an installed app's tile starts it; Info on one not installed opens its page
        Assert.True(window.Store.Select("thixfred"));
        window.Store.FocusList();
        window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        await WaitUntil(window, () => data.System.Launched.Count == 3);
        Assert.Same(window.Store, window.PageHost.Content);
        note.InfoButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Settle(window);
        Assert.Equal("thixnote", Assert.IsType<AppDetailPage>(window.PageHost.Content).AppId);
        window.ShowStore();
        Settle(window);

        // one click on the install button installs; while busy the tile shows it as a badge, says what the badge does not, shows the progress and offers nothing to click
        data.System.Hold = new TaskCompletionSource();
        var calc = store.Single(card => card.App.Id == "thixcalc");
        Assert.True(window.Store.Select("thixcalc"));
        Settle(window);
        Assert.True(calc.InstallButton.IsEffectivelyVisible);
        calc.InstallButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await WaitUntil(window, () => AppService.Get("thixcalc").IsBusy);
        // held in its setup (the download is over): before that the line rightly says "Herunterladen · x %"
        await WaitUntil(window, () => { lock (data.System.Setups) { return data.System.Setups.Any(setup => setup.AppId == "thixcalc"); } });
        Settle(window);
        await WaitUntil(window, () => calc.TileLine.StartsWith("Version 0.1.", StringComparison.Ordinal));
        Assert.True(calc.ShowsBadge);
        Assert.Equal("Wird installiert", calc.Badge.Text); // no "…" on the small pill
        Assert.NotEqual(calc.App.Tagline, calc.TileLine);
        Assert.DoesNotContain("wird installiert", calc.TileLine, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("Version 0.1.", calc.TileLine); // the setup step only repeats the badge: the version instead
        Assert.True(calc.HasProgress);
        Assert.False(calc.HasInstallButton);
        Assert.False(calc.InstallButton.IsEffectivelyVisible);
        window.Store.FocusList();
        window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None); // nothing to run while busy
        Settle(window);
        Assert.Same(window.Store, window.PageHost.Content);
        Click(window, calc.PictureArea); // the picture of a busy app is a click on the tile: its page, no start
        Assert.Equal("thixcalc", Assert.IsType<AppDetailPage>(window.PageHost.Content).AppId);
        Assert.Equal(3, data.System.Launched.Count);
        window.ShowStore();
        Settle(window);
        data.System.Hold.TrySetResult();
        await WaitUntil(window, () => !AppService.Get("thixcalc").IsBusy);
        Settle(window);
        Assert.True(AppService.Get("thixcalc").IsInstalled);
        Assert.False(calc.HasProgress);
        Assert.False(calc.HasInstallButton);
        Assert.True(calc.CanStart);
        Assert.True(calc.HasFavoriteButton);
        Assert.Equal(calc.App.Tagline, calc.TileLine);
        Assert.Single(data.System.Setups);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_row_of_the_list_starts_its_app_from_the_logo_and_offers_no_second_Oeffnen()
    {
        using var data = new TestData();
        data.System.Add(AppCatalog.Find("thixclip")!, "0.1.9-20261110");
        data.System.Add(AppCatalog.Find("thixfred")!, "0.1.1-20261117");
        await AppService.RefreshAsync();
        var window = Open();
        window.Apps.ShowView(AppsView.List, remember: false);
        Settle(window);
        var clip = window.Apps.Cards.Single(card => card.App.Id == "thixclip");
        var fred = window.Apps.Cards.Single(card => card.App.Id == "thixfred");

        // the rows name every state in its words; the button at the right only where it is not "Öffnen"
        Assert.True(fred.ShowsBadge);
        Assert.Equal("Installiert", fred.Badge.Text);
        Assert.Equal("Update verfügbar", clip.Badge.Text);
        Assert.False(fred.HasActionButton);
        Assert.True(clip.HasActionButton);
        Assert.Equal("Aktualisieren", clip.ActionText);

        // the logo starts; Info and the star are there on the chosen row
        Click(window, fred.PictureArea);
        await WaitUntil(window, () => data.System.Launched.Count == 1);
        Assert.Equal(["thixfred"], data.System.Launched);
        Assert.Equal("thixfred", window.Apps.Selected?.App.Id);
        Assert.True(fred.InfoButton.IsEffectivelyVisible);
        Click(window, fred.FavoriteButton);
        Assert.True(SettingsService.IsFavorite("thixfred"));

        // back to tiles: the same parts, the badge where it says something
        window.Apps.ShowView(AppsView.Tiles, remember: false);
        Settle(window);
        Assert.False(fred.ShowsBadge);
        Assert.Equal("Update auf 0.1.12", clip.Badge.Text);
        Assert.True(fred.IsFavorite);
        Click(window, fred.PictureArea);
        await WaitUntil(window, () => data.System.Launched.Count == 2);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Removing_asks_first_and_keeps_the_app_when_cancelled()
    {
        using var data = new TestData();
        data.System.Add(AppCatalog.Find("thixclip")!, "0.1.12-20261115");
        await AppService.RefreshAsync();
        var window = Open();

        var cancelled = AppActions.RunAsync(AppAction.Uninstall, AppService.Get("thixclip"), window);
        Settle(window);
        var dialog = window.OwnedWindows.OfType<Dialogs.ConfirmDialog>().Single();
        dialog.Close();
        Assert.Null(await cancelled);
        Assert.True(AppService.Get("thixclip").IsInstalled);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Starting_an_app_whose_update_waits_asks_first_to_update_and_start_to_start_without_or_to_cancel()
    {
        using var data = new TestData();
        data.System.Add(AppCatalog.Find("thixclip")!, "0.1.9-20261110");
        data.System.Add(AppCatalog.Find("thixfred")!, "0.1.1-20261117");
        await AppService.RefreshAsync();
        var window = Open();
        var clip = window.Apps.Cards.Single(card => card.App.Id == "thixclip");
        var fred = window.Apps.Cards.Single(card => card.App.Id == "thixfred");

        // an app without an update starts at once
        Click(window, fred.PictureArea);
        await WaitUntil(window, () => data.System.Launched.Count == 1);
        Assert.Empty(window.OwnedWindows.OfType<Dialogs.UpdateBeforeStartDialog>());

        // ThixClip's update waits: the question names both versions; Abbrechen starts nothing
        Click(window, clip.PictureArea);
        var question = await UpdateQuestion(window);
        Assert.Equal("ThixClip 0.1.12 ist bereit, installiert ist 0.1.9. Möchtest du vor dem Start aktualisieren?", question.MessageText);
        Assert.True(question.DontAskAgainBox.IsVisible);
        question.Choose(Dialogs.UpdateBeforeStartChoice.Cancel);
        Settle(window);
        await Task.Delay(50);
        Settle(window);
        Assert.Equal(["thixfred"], data.System.Launched);

        // Space on the chosen tile asks too (a second click on the picture now would be a double click); Esc is Abbrechen
        window.Apps.FocusList();
        window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        question = await UpdateQuestion(window);
        question.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        await WaitUntil(window, () => !window.OwnedWindows.OfType<Dialogs.UpdateBeforeStartDialog>().Any());
        Assert.Equal(Dialogs.UpdateBeforeStartChoice.Cancel, question.Choice);
        Assert.Single(data.System.Launched);

        // "Öffnen" beside "Aktualisieren" below the list is that choice already: it starts without asking
        window.Apps.Select("thixclip");
        Settle(window);
        window.Apps.SecondaryButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await WaitUntil(window, () => data.System.Launched.Count == 2);
        Assert.Empty(window.OwnedWindows.OfType<Dialogs.UpdateBeforeStartDialog>());
        Assert.Equal("0.1.9-20261110", AppService.Get("thixclip").Installed!.VersionText);

        // Aktualisieren und starten: the update first, then the new version starts
        Click(window, clip.PictureArea, new Point(24, 24));
        (await UpdateQuestion(window)).Choose(Dialogs.UpdateBeforeStartChoice.UpdateAndStart);
        await WaitUntil(window, () => data.System.Launched.Count == 3);
        Assert.Equal(["thixfred", "thixclip", "thixclip"], data.System.Launched);
        Assert.Equal("0.1.12-20261115", AppService.Get("thixclip").Installed!.VersionText);
        Assert.Contains(data.System.Setups, setup => setup.AppId == "thixclip");
        await WaitUntil(window, () => window.Apps.PageMessage.Text is not null);
        Assert.Equal("ThixClip wurde auf 0.1.12-20261115 aktualisiert und gestartet.", window.Apps.PageMessage.Text);
        Assert.True(SettingsService.Get().AskForUpdateBeforeStart); // asked, not turned off

        // up to date it starts at once again
        await WaitUntil(window, () => clip.Status is { HasUpdate: false, IsBusy: false });
        Click(window, clip.PictureArea);
        await WaitUntil(window, () => data.System.Launched.Count == 4);
        Assert.Empty(window.OwnedWindows.OfType<Dialogs.UpdateBeforeStartDialog>());
        window.Close();
    }

    [AvaloniaFact]
    public async Task Nicht_mehr_fragen_turns_the_question_before_the_start_off_and_Einstellungen_Apps_turns_it_on_again()
    {
        using var data = new TestData();
        data.System.Add(AppCatalog.Find("thixclip")!, "0.1.9-20261110");
        await AppService.RefreshAsync();
        var window = Open();
        var clip = window.Apps.Cards.Single(card => card.App.Id == "thixclip");

        // under LockConfiguration the choice cannot be saved: no "Nicht mehr fragen"
        data.Policies.Add("LockConfiguration");
        Click(window, clip.PictureArea);
        var question = await UpdateQuestion(window);
        Assert.False(question.DontAskAgainBox.IsVisible);
        question.Choose(Dialogs.UpdateBeforeStartChoice.Cancel);
        Settle(window);
        data.Policies.Remove("LockConfiguration");

        // ticked, the start goes on and the next one does not ask (Space: a second click on the picture now would be a double click) –
        // also under DisableUpdates, which holds the launcher's own updates (on by default) and not this choice
        data.Policies.Add("DisableUpdates");
        Assert.True(SettingsService.Get().InstallUpdatesAutomatically);
        window.Apps.FocusList();
        window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        question = await UpdateQuestion(window);
        question.DontAskAgainBox.IsChecked = true;
        question.Choose(Dialogs.UpdateBeforeStartChoice.StartWithoutUpdate);
        await WaitUntil(window, () => data.System.Launched.Count == 1);
        Assert.False(SettingsService.Get().AskForUpdateBeforeStart);
        data.Policies.Remove("DisableUpdates");
        Assert.True(AppService.Get("thixclip").HasUpdate);

        Click(window, clip.PictureArea, new Point(24, 24));
        await WaitUntil(window, () => data.System.Launched.Count == 2);
        Assert.Empty(window.OwnedWindows.OfType<Dialogs.UpdateBeforeStartDialog>());

        // Einstellungen › Apps shows it off and turns it on again
        window.ShowSettings(SettingsPage.AppsTab);
        Settle(window);
        var page = (SettingsPage)window.PageHost.Content!;
        Assert.False(page.AskBeforeStartSwitch.IsChecked);
        Assert.True(page.AskBeforeStartSwitch.IsEnabled);
        page.AskBeforeStartSwitch.IsChecked = true;
        Settle(window);
        Assert.True(SettingsService.Get().AskForUpdateBeforeStart);

        window.ShowApps();
        Settle(window);
        clip = window.Apps.Cards.Single(card => card.App.Id == "thixclip");
        Click(window, clip.PictureArea);
        question = await UpdateQuestion(window);

        // a second start of the same app while its question is open (the tray and the window) asks nothing more: the open one answers
        Assert.Null(await AppActions.StartAsync(AppService.Get("thixclip"), window));
        Assert.Single(window.OwnedWindows.OfType<Dialogs.UpdateBeforeStartDialog>());
        Assert.Equal(2, data.System.Launched.Count);

        // updated while the question was open: "Aktualisieren und starten" just starts the new version
        await AppService.InstallAsync("thixclip");
        question.Choose(Dialogs.UpdateBeforeStartChoice.UpdateAndStart);
        await WaitUntil(window, () => data.System.Launched.Count == 3);
        Assert.Equal("0.1.12-20261115", AppService.Get("thixclip").Installed!.VersionText);
        Assert.False(window.Apps.PageMessage.IsVisible); // no error
        window.Close();
    }

    [AvaloniaFact]
    public async Task Under_the_policy_the_buttons_that_change_apps_are_off()
    {
        using var data = new TestData();
        data.System.Add(AppCatalog.Find("thixclip")!, "0.1.9-20261110");
        data.Policies.Add("DisableAppChanges");
        await AppService.RefreshAsync();
        var window = Open();

        var rows = window.Store.Cards;
        Assert.Equal("Öffnen", rows.Single(row => row.App.Id == "thixclip").ActionText);
        Assert.Null(rows.Single(row => row.App.Id == "thixnote").MainAction.Action);
        window.Apps.Select("thixclip");
        Settle(window);
        Assert.False(window.Apps.UninstallButton.IsEnabled);

        // starting is no change: the picture still starts the app – without asking about the update it may not install; the store offers
        // no install button
        var clip = window.Apps.Cards.Single(card => card.App.Id == "thixclip");
        Assert.True(clip.CanStart);
        Assert.True(AppService.Get("thixclip").HasUpdate);
        Click(window, clip.PictureArea);
        await WaitUntil(window, () => data.System.Launched.Count == 1);
        Assert.Empty(window.OwnedWindows.OfType<Dialogs.UpdateBeforeStartDialog>());
        Assert.False(window.Store.Cards.Single(card => card.App.Id == "thixnote").HasInstallButton);
        window.Close();
    }

    /// <summary>One theme per test: each pass stays well inside CI's limit for a single test (4 minutes) on the slowest runner.</summary>
    [AvaloniaTheory]
    [InlineData("light")]
    [InlineData("dark")]
    public void Pictures_of_every_window(string theme)
    {
        var folder = ShotFolder ?? Path.Combine(Path.GetTempPath(), "thixlauncher-shots", Guid.NewGuid().ToString("N"));
        using var data = new TestData();
        var report = Snapshot.Render(folder, onlyTheme: theme);

        foreach (var file in report.Written)
        {
            Assert.True(new FileInfo(Path.Combine(folder, file)).Length > 1000, file);
        }

        Assert.Equal(Snapshot.FileNamesOf(theme).Order(), report.Written.Concat(report.Skipped.Select(skipped => skipped.File)).Order());
        Assert.Equal(Snapshot.FileNames.Count, Snapshot.FileNamesOf("light").Count + Snapshot.FileNamesOf("dark").Count);
        if (ShotFolder is null)
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [AvaloniaFact]
    public void The_window_starts_where_it_was_and_centred_in_its_default_size_when_that_is_off_the_screens()
    {
        using var data = new TestData();
        var probe = new MainWindow();
        var screen = probe.ScreenAreas().Single(area => area.IsPrimary);
        probe.Close();

        // on the screen: where it was, and a move, a resize and maximising are remembered
        SettingsService.Remember(settings => settings with { WindowX = screen.X + 30, WindowY = screen.Y + 20, WindowWidth = 900, WindowHeight = 600 });
        var window = Open();
        Assert.Equal(new PixelPoint(screen.X + 30, screen.Y + 20), window.Position);
        Assert.Equal((900d, 600d), (window.Width, window.Height));

        window.Position = new PixelPoint(screen.X + 50, screen.Y + 40);
        window.Width = 1000;
        Settle(window);
        window.CapturePlacement();
        window.WindowState = WindowState.Maximized;
        Settle(window);
        window.CapturePlacement();
        var saved = SettingsService.Get();
        Assert.Equal((screen.X + 50, screen.Y + 40, 1000d, 600d, "Maximized"), (saved.WindowX, saved.WindowY, saved.WindowWidth, saved.WindowHeight, saved.WindowMode));
        window.Close();

        // on a screen that is gone: maximised again, its normal bounds the default size centred on the primary screen
        SettingsService.Remember(settings => settings with { WindowX = screen.Right + 4000, WindowY = screen.Y, WindowWidth = 2400, WindowHeight = 1500 });
        var again = new MainWindow();
        var defaults = new AppSettings();
        var height = Math.Min(defaults.WindowHeight, screen.Height / screen.Scaling);
        Assert.Equal(WindowState.Maximized, again.WindowState);
        Assert.Equal((defaults.WindowWidth, height), (again.Width, again.Height));
        Assert.True(MatWindowPlacement.IsVisible(again.Position.X, again.Position.Y, again.Width, again.Height, [screen]));

        // normal and off the screens: centred in the default size
        SettingsService.Remember(settings => settings with { WindowMode = "Normal" });
        var normal = new MainWindow();
        Assert.Equal(WindowState.Normal, normal.WindowState);
        Assert.Equal((defaults.WindowWidth, height), (normal.Width, normal.Height));
        Assert.Equal(screen.X + ((screen.Width - (int)Math.Round(defaults.WindowWidth * screen.Scaling)) / 2), normal.Position.X);
        again.Close();
        normal.Close();
    }

    [Fact]
    public void The_copy_of_MatDesktop_is_unchanged()
    {
        var folder = Path.Combine(Repository.Root, "src", "ThixLauncher", "MatDesktop");
        var all = File.ReadAllLines(Path.Combine(folder, "matdesktop.version"));
        Assert.StartsWith("MatDesktop ", all[0]);
        var lines = all.Skip(1).Where(line => line.Length > 0).ToList();
        Assert.NotEmpty(lines);
        foreach (var line in lines)
        {
            var hash = line[..64];
            var file = line[66..];
            // Git may check the files out with CRLF (core.autocrlf): the hash is of the text with LF, as MatDesign copied it.
            var text = File.ReadAllText(Path.Combine(folder, file)).Replace("\r\n", "\n", StringComparison.Ordinal);
            var actual = Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));
            Assert.True(hash == actual, $"MatDesktop/{file} was edited: change it in MatDesign and copy it again (tools/matdesktop-copy.js).");
        }
    }

    [Fact]
    public void The_copy_of_the_MatCloud_contract_is_unchanged()
    {
        var folder = Path.Combine(Repository.Root, "src", "ThixLauncher.Core", "MatCloud");
        var all = File.ReadAllLines(Path.Combine(folder, "matcloud.version"));
        Assert.StartsWith("MatCloud.Contract ", all[0]);
        var lines = all.Skip(1).Where(line => line.Length > 0).ToList();
        Assert.NotEmpty(lines);
        foreach (var line in lines)
        {
            var hash = line[..64];
            var file = line[66..];
            var text = File.ReadAllText(Path.Combine(folder, file)).Replace("\r\n", "\n", StringComparison.Ordinal);
            var actual = Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));
            Assert.True(hash == actual, $"MatCloud/{file} was edited: change it in MatCloud and copy it again (node ../MatCloud/tools/contract-copy.js src/ThixLauncher.Core).");
        }
    }

    [AvaloniaFact]
    public async Task The_cloud_tab_signs_in_in_the_browser_and_shows_the_account_also_at_the_foot_of_the_menu()
    {
        using var data = new TestData();
        var opened = new List<string>();
        Ui.OpenExternalForTests = opened.Add;
        try
        {
            var window = Open();
            Assert.Equal("Mit Cloud verbinden", window.CloudText.Text);
            window.CloudStatusButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Settle(window);
            var page = (SettingsPage)window.PageHost.Content!;
            Assert.True(page.CloudLogin.IsVisible);
            Assert.False(page.CloudConnected.IsVisible);
            Assert.Equal(Core.Infrastructure.AppInfo.MachineName, page.DeviceNameBox.Text);

            page.ServerUrlBox.Text = "cloud.example.com";
            page.BrowserConnectButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(window, () => page.BrowserCode.IsVisible);
            Assert.Equal(Core.Infrastructure.SampleCloud.Code, page.BrowserCodeText.Text);
            Assert.Equal(["https://cloud.example.com/Connect?code=ACDE-FGHJ"], opened);

            data.Cloud.ApproveLink();
            await WaitUntil(window, () => page.CloudConnected.IsVisible);
            Assert.False(page.CloudLogin.IsVisible);
            Assert.Equal("Anna Beispiel (anna)", page.CloudAccountText.Text);
            Assert.Equal("Verbunden", page.CloudStateText.Text);
            await WaitUntil(window, () => window.CloudText.Text == "Verbunden · anna");
            window.ToggleSidebar();
            Settle(window);
            Assert.False(window.CloudText.IsVisible);
            Assert.True(window.CloudStatusButton.IsVisible);
            Assert.True(page.ConnectAppsSwitch.IsChecked);

            page.ConnectAppsSwitch.IsChecked = false;
            Assert.False(SettingsService.Get().ConnectInstalledApps);
            window.Close();
        }
        finally
        {
            Ui.OpenExternalForTests = null;
        }
    }

    [AvaloniaFact]
    public async Task Personal_apps_come_into_the_store_at_run_time_change_their_cards_and_go_again()
    {
        using var data = new TestData();
        await AppService.RefreshAsync();
        var window = Open();
        window.ShowStore();
        Settle(window);
        Assert.Equal(AppCatalog.Apps.Count, window.Store.Cards.Count);

        // the sign-in brings ThixLab and ThixBeta into the open store
        await FetchPersonalAppsAsync(signIn: true);
        await WaitUntil(window, () => window.Store.Cards.Any(card => card.App.Id == "thixlab") && window.Store.Cards.Any(card => card.App.Id == "thixbeta"));
        var lab = window.Store.Cards.Single(card => card.App.Id == "thixlab");
        Assert.False(lab.ShowsCover); // no pictures: the logo stands on the tile
        await WaitUntil(window, () => lab.ActionText == "Installieren");
        await WaitUntil(window, () => window.Store.Cards.Single(card => card.App.Id == "thixlab").Logo.ShowsPicture);
        Assert.False(window.Store.Cards.Single(card => card.App.Id == "thixbeta").Logo.ShowsPicture); // ThixBeta has no logo: its icon

        // a new name and a new logo build the card anew
        data.Store.App("thixlab").Name = "ThixLab Neu";
        data.Store.App("thixlab").LogoPng = Core.Infrastructure.SamplePicture.Logo("neu", 96);
        data.Store.App("thixlab").UpdatedAt = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
        await FetchPersonalAppsAsync();
        await WaitUntil(window, () => window.Store.Cards.Any(card => card.App.Name == "ThixLab Neu"));
        var renamed = window.Store.Cards.Single(card => card.App.Id == "thixlab");
        Assert.NotSame(lab, renamed);
        Assert.NotEqual(lab.App.LogoSha256, renamed.App.LogoSha256);
        await WaitUntil(window, () => window.Store.Cards.Single(card => card.App.Id == "thixlab").Logo.ShowsPicture);

        // taken away and not installed: the card goes
        data.Store.Revoke("thixbeta");
        await FetchPersonalAppsAsync();
        await WaitUntil(window, () => window.Store.Cards.All(card => card.App.Id != "thixbeta"));

        // the page of an app that goes back to where it was opened
        window.ShowDetails("thixlab");
        Settle(window);
        Assert.True(window.Detail.ShowsPersonalChip);
        Assert.False(window.Detail.ShowsChangesTab);
        Assert.Equal("Persönliche App über thixapps.de", window.Detail.SourceText.Text);
        Assert.False(window.Detail.ProjectButton.IsVisible);
        data.Store.Revoke("thixlab");
        await FetchPersonalAppsAsync();
        await WaitUntil(window, () => window.PageHost.Content == window.Store);
        await WaitUntil(window, () => window.Store.Cards.Count == AppCatalog.Apps.Count);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_withdrawn_installed_app_says_so_on_its_tile_its_row_and_its_page()
    {
        using var data = new TestData();
        await FetchPersonalAppsAsync(signIn: true);
        await AppService.InstallAsync("thixbeta");
        data.Store.Revoke("thixbeta");
        await FetchPersonalAppsAsync();
        var window = Open();

        var tile = window.Apps.Cards.Single(card => card.App.Id == "thixbeta");
        Assert.True(tile.ShowsBadge); // also in the library
        Assert.Equal("Nicht mehr freigegeben", tile.Badge.Text);
        Assert.Equal("Öffnen", tile.ActionText);
        window.Apps.ShowView(AppsView.List, remember: false);
        Settle(window);
        Assert.Equal("Nicht mehr freigegeben", window.Apps.Cards.Single(card => card.App.Id == "thixbeta").Badge.Text);

        window.ShowDetails("thixbeta");
        Settle(window);
        Assert.Equal("ThixBeta ist für dein Konto nicht mehr freigegeben. Die App bleibt installiert und lässt sich öffnen und entfernen, bekommt aber keine Updates mehr.",
            window.Detail.AccessText);
        Assert.True(window.Detail.UninstallButton.IsEnabled);

        // signed out: nobody can tell – updates after the sign-in
        await CloudService.DisconnectAsync();
        await FetchPersonalAppsAsync();
        await WaitUntil(window, () => window.Detail.AccessText == "Updates für ThixBeta gibt es nach der Anmeldung bei der MatCloud.");
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_cloud_tab_tells_where_the_personal_apps_stand()
    {
        using var data = new TestData();
        var window = Open();
        window.ShowSettings(SettingsPage.CloudTab);
        Settle(window);
        var page = (SettingsPage)window.PageHost.Content!;
        Assert.Equal("Melde dich an, um Apps zu sehen, die für dein Konto freigegeben sind.", page.PersonalAppsStatusText);
        Assert.False(page.FetchPersonalAppsButton.IsVisible);

        await FetchPersonalAppsAsync(signIn: true);
        await WaitUntil(window, () => page.PersonalAppsStatusText == "2 persönliche Apps für dein Konto freigegeben.");
        Assert.True(page.FetchPersonalAppsButton.IsVisible);
        Assert.Equal("Jetzt abrufen", Avalonia.Automation.AutomationProperties.GetName(page.FetchPersonalAppsButton));

        data.Store.IsReachable = false;
        page.FetchPersonalAppsButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await WaitUntil(window, () => page.PersonalAppsStatusText.StartsWith("Der Store ist gerade nicht erreichbar. Zuletzt abgerufen: ", StringComparison.Ordinal));

        data.Store.IsReachable = true;
        data.Cloud.UntrustedIssuer = true;
        Core.Business.CloudService.ForgetStoreTicket();
        await FetchPersonalAppsAsync();
        await WaitUntil(window, () => page.PersonalAppsStatusText == "Diese MatCloud ist für persönliche Apps nicht freigeschaltet.");
        Assert.StartsWith("MatCloud.Contract 1.22.0 ", File.ReadLines(Path.Combine(Repository.Root, "src", "ThixLauncher.Core", "MatCloud", "matcloud.version")).First());
        window.Close();
    }

    /// <summary>What the coordinator does after a sign-in and with "Jetzt abrufen": the catalog, then the apps.</summary>
    private static async Task FetchPersonalAppsAsync(bool signIn = false)
    {
        if (signIn)
        {
            await CloudService.ConnectAsync(Core.Infrastructure.SampleCloud.Address, Core.Infrastructure.SampleCloud.UserName, Core.Infrastructure.SampleCloud.Password, "ANNA-PC");
        }

        await CatalogService.RefreshAsync(manual: true);
        await AppService.RefreshAsync();
    }

    /// <summary>A click of the mouse like a user's (press and release on the window: selection, gestures and buttons all see it).</summary>
    private static void Click(Window window, Control control, Point? at = null)
    {
        var point = PointOn(window, control, at);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Settle(window);
    }

    private static void DoubleClick(Window window, Control control, Point? at = null)
    {
        var point = PointOn(window, control, at);
        for (var click = 0; click < 2; click++)
        {
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
        }

        Settle(window);
    }

    private static object? Focused(Window window) => window.FocusManager?.GetFocusedElement();

    private static Point PointOn(Window window, Control control, Point? at)
    {
        window.UpdateLayout();
        return control.TranslatePoint(at ?? new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)
               ?? throw new InvalidOperationException($"{control} is not on the window");
    }

    /// <summary>The question before starting an app whose update waits, once it is open on the window.</summary>
    private static async Task<Dialogs.UpdateBeforeStartDialog> UpdateQuestion(Window window)
    {
        await WaitUntil(window, () => window.OwnedWindows.OfType<Dialogs.UpdateBeforeStartDialog>().Any());
        var dialog = window.OwnedWindows.OfType<Dialogs.UpdateBeforeStartDialog>().Single();
        Settle(dialog);
        return dialog;
    }

    private static MainWindow Open()
    {
        var window = new MainWindow();
        window.ShowWindow();
        Settle(window);
        return window;
    }

    private static void Settle(Window window)
    {
        for (var round = 0; round < 6; round++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }

        window.UpdateLayout();
    }

    private static async Task WaitUntil(Window window, Func<bool> condition)
    {
        for (var round = 0; round < 300 && !condition(); round++)
        {
            Settle(window);
            await Task.Delay(10);
        }

        Assert.True(condition(), "the condition was not met in time");
    }
}

/// <summary>The folder of the repository (the tests run from bin/…).</summary>
internal static class Repository
{
    public static string Root
    {
        get
        {
            var folder = new DirectoryInfo(AppContext.BaseDirectory);
            while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "ThixLauncher.slnx")))
            {
                folder = folder.Parent;
            }

            return folder?.FullName ?? throw new InvalidOperationException("ThixLauncher.slnx not found above " + AppContext.BaseDirectory);
        }
    }
}
