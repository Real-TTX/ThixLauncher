using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.VisualTree;
using ThixLauncher.Controls;
using ThixLauncher.Core.Business;
using ThixLauncher.Core.Models;

namespace ThixLauncher.Pages;

/// <summary>
/// The store: every app of the catalog. One app big at the top (<see cref="StoreService.Featured"/> first – the first one not
/// installed –, ‹ › go through all), every app as a tile with its cover below. A click on a tile, its Info or Enter opens the
/// app's page (<see cref="DetailsRequested"/>); the picture of an installed app starts it (like the library), the round button of
/// one not installed yet installs it with one click (Space does the same on the chosen tile). Every card is built once and shows
/// each new state.
/// </summary>
public partial class StorePage : UserControl
{
    private readonly Dictionary<string, AppCard> _cards = new(StringComparer.OrdinalIgnoreCase);
    private string? _heroId;
    private ThixApp? _heroApp;
    private bool _refreshPosted;

    public StorePage()
    {
        InitializeComponent();
        AppList.ItemContainerTheme = this.TryFindResource("AppTile", out var tile) && tile is ControlTheme theme
            ? theme
            : throw new InvalidOperationException("The control theme AppTile is missing (Pages/TileStyles.axaml).");
        foreach (var app in AppService.Apps)
        {
            CardOf(app);
        }

        SearchBox.TextChanged += (_, _) => Refresh();
        AppList.Tapped += OnListTapped;
        AppList.AddHandler(KeyDownEvent, OnListKeyDown, RoutingStrategies.Bubble, handledEventsToo: true);
        HeroPictureFrame.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Left)
            {
                OpenHeroDetails();
            }
        };

        AppService.Changed += (_, _) => PostRefresh();
        AppService.AppsChanged += (_, _) => PostRefresh();
        SettingsService.Changed += (_, _) => PostRefresh();
        Refresh();
    }

    /// <summary>The page of an app was asked for (a tile, Enter, "Mehr erfahren", the big picture).</summary>
    public event EventHandler<string>? DetailsRequested;

    /// <summary>The tiles shown, in their order (tests).</summary>
    public IReadOnlyList<AppCard> Cards => AppList.ItemsSource?.OfType<AppCard>().ToList() ?? [];

    /// <summary>The app shown big (null: none, e.g. while searching).</summary>
    public string? HeroAppId => Hero.IsVisible ? _heroId : null;

    public void FocusSearch()
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    /// <summary>The keyboard goes to the tiles (arrows choose, Enter opens the app's page).</summary>
    public void FocusList()
    {
        if (AppList.SelectedItem is { } selected && AppList.ContainerFromItem(selected) is { } container)
        {
            container.Focus(NavigationMethod.Directional);
            return;
        }

        AppList.Focus();
    }

    /// <summary>Chooses the tile of an app (and scrolls to it); false when the search hides it.</summary>
    public bool Select(string appId)
    {
        if (!_cards.TryGetValue(appId, out var card) || !Cards.Contains(card))
        {
            return false;
        }

        AppList.SelectedItem = card;
        card.BringIntoView(); // the page scrolls, not the list
        return true;
    }

    /// <summary>Shows <paramref name="appId"/> big.</summary>
    public void ShowHero(string appId)
    {
        _heroId = appId;
        RefreshHero();
    }

    /// <summary>The next (or previous) app big, round the catalog.</summary>
    public void MoveHero(int step)
    {
        var all = AppService.All();
        if (all.Count == 0)
        {
            return;
        }

        var index = Math.Max(0, all.ToList().FindIndex(status => status.App.Id == _heroId));
        _heroId = all[((index + step) % all.Count + all.Count) % all.Count].App.Id;
        RefreshHero();
    }

    /// <summary>Asks the business layer for the apps that match the search and shows them.</summary>
    public void Refresh()
    {
        var search = (SearchBox.Text ?? "").Trim();
        var statuses = AppService.Query(new AppQuery(search, AppFilter.All, AppSort.Name));
        var cards = statuses.Select(status => CardOf(status.App)).ToList();
        foreach (var status in statuses)
        {
            CardOf(status.App).Show(status);
        }

        // cards of apps that went (a personal app no longer granted and not installed, a sign-out) go too
        var shown = AppService.Apps.Select(app => app.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var gone in _cards.Keys.Where(id => !shown.Contains(id)).ToList())
        {
            _cards.Remove(gone);
        }

        if (!cards.SequenceEqual(Cards))
        {
            // the chosen app stays chosen (also when its card was rebuilt); one that went gives way to the next card
            var selected = AppList.SelectedItem as AppCard;
            var index = AppList.SelectedIndex;
            AppList.ItemsSource = cards;
            AppList.SelectedItem = selected is null ? null
                : cards.FirstOrDefault(card => card.App.Id == selected.App.Id)
                  ?? (!shown.Contains(selected.App.Id) && cards.Count > 0 ? cards[Math.Clamp(index, 0, cards.Count - 1)] : null);
        }

        var all = AppService.All();
        var notInstalled = all.Count(status => !status.IsInstalled);
        SubtitleText.Text = $"{all.Count} Thix-Apps · {notInstalled} noch nicht installiert · direkt von GitHub, jedes Paket mit SHA-256 geprüft · Kanal {AppService.ChannelName}";
        SectionTitle.Text = search.Length > 0 ? $"Suche nach „{search}“" : "Alle Apps";
        SectionText.Text = search.Length > 0
            ? cards.Count == 1 ? "1 App" : $"{cards.Count} Apps"
            : "Klick auf eine App für Bilder, Änderungen und Details.";
        EmptyState.IsVisible = cards.Count == 0;
        EmptyText.Text = $"Keine App passt zu „{search}“.";

        Hero.IsVisible = search.Length == 0 && all.Count > 0;
        if (_heroId is not null && !shown.Contains(_heroId))
        {
            // the app shown big went: the featured one takes its place
            _heroId = null;
        }

        _heroId ??= StoreService.Featured(all)?.App.Id;
        RefreshHero();
    }

    private void RefreshHero()
    {
        if (_heroId is null || AppService.Find(_heroId) is null)
        {
            return;
        }

        var status = AppService.Get(_heroId);
        var app = status.App;
        var all = AppService.All();
        HeroEyebrow.Text = !status.IsInstalled && status.Latest is not null ? "NEU FÜR DICH" : status.HasUpdate ? "UPDATE VERFÜGBAR" : "AUS DEINER BIBLIOTHEK";
        if (!ReferenceEquals(app, _heroApp))
        {
            // another app, or the same with a new value (name, logo): the logo is set anew
            _heroApp = app;
            HeroPicture.Show(app, app.Screenshots.FirstOrDefault());
            HeroLogo.AppId = null;
        }

        HeroLogo.AppId = app.Id;
        HeroLogo.FallbackIcon = app.Icon;
        HeroMore.IsVisible = !app.IsPersonal;
        HeroShare.IsVisible = StoreService.WebPageUrl(app) is not null;
        HeroName.Text = app.Name;
        HeroFeatures.Show(app);
        HeroTagline.Text = app.Tagline;
        HeroDescription.Text = app.Description;
        HeroBadge.Show(status);
        HeroVersion.Text = Ui.ShortVersionLine(status);
        HeroProgress.IsVisible = status.IsBusy;
        HeroProgress.IsIndeterminate = status.Progress?.Fraction is null;
        HeroProgress.Value = status.Progress?.Fraction ?? 0;
        HeroPosition.Text = $"{all.ToList().FindIndex(each => each.App.Id == app.Id) + 1} / {all.Count}";

        var primary = AppActions.Primary(status);
        HeroActionLabel.Icon = primary.Icon;
        HeroActionLabel.Text = primary.Text;
        HeroAction.IsEnabled = primary.Action is not null;
        ToolTip.SetTip(HeroAction, primary.Tip);
        ToolTip.SetTip(HeroPictureFrame, $"{app.Name}: Bilder, Änderungen und Details");
    }

    /// <summary>The card of an app: the one built for it, or a new one when the app is new or its value changed (a bound logo is not set again).</summary>
    private AppCard CardOf(ThixApp app)
    {
        if (_cards.TryGetValue(app.Id, out var card) && ReferenceEquals(card.App, app))
        {
            return card;
        }

        card = new AppCard(app, AppsView.Tiles, AppCardMode.Store);
        var built = card;
        card.ActionRequested += async (_, action) => await RunAsync(action, built.Status!);
        card.DetailsRequested += (_, _) => DetailsRequested?.Invoke(this, app.Id);
        card.FavoriteRequested += (_, isFavorite) => SetFavorite(built, isFavorite);
        _cards[app.Id] = card;
        return card;
    }

    private void PostRefresh()
    {
        if (_refreshPosted)
        {
            return;
        }

        _refreshPosted = true;
        Ui.Post(() =>
        {
            _refreshPosted = false;
            Refresh();
        });
    }

    private async Task RunAsync(AppAction action, AppStatus status)
    {
        PageMessage.Hide();
        try
        {
            if (await AppActions.RunAsync(action, status, Ui.WindowOf(this)) is { } message)
            {
                Ui.ShowOutcome(PageMessage, AppActions.OutcomeTitle(action, status.App, failed: false), message, InfoSeverity.Success);
            }
        }
        catch (BusinessException exception)
        {
            Ui.ShowOutcome(PageMessage, AppActions.OutcomeTitle(action, status.App, failed: true), exception.Message, InfoSeverity.Error);
        }
    }

    /// <summary>The star of an installed app's tile: the business layer keeps the favourites; a refusal shows here.</summary>
    private void SetFavorite(AppCard card, bool isFavorite)
    {
        PageMessage.Hide();
        try
        {
            SettingsService.SetFavorite(card.App.Id, isFavorite);
        }
        catch (BusinessException exception)
        {
            PageMessage.Show(exception.Message, InfoSeverity.Error);
        }

        card.ShowFavorite();
    }

    /// <summary>
    /// A click on a tile opens the app's page – not a click on one of its buttons (they act) and not on the picture of an installed
    /// app (it started the app: the card handled the click).
    /// </summary>
    private void OnListTapped(object? sender, TappedEventArgs e)
    {
        var source = e.Source as Visual;
        if (source?.FindAncestorOfType<Button>(includeSelf: true) is not null)
        {
            return;
        }

        if (source?.FindAncestorOfType<AppCard>(includeSelf: true) is { } card)
        {
            DetailsRequested?.Invoke(this, card.App.Id);
        }
    }

    /// <summary>
    /// Enter opens the chosen app's page, Space starts an installed app or installs one that is not installed yet; Tab goes from
    /// the chosen tile through its buttons (Info, the star, the install button), then on out of the list.
    /// </summary>
    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (AppCard.TabWithin(e))
        {
            e.Handled = true;
            return;
        }

        if (e.KeyModifiers != KeyModifiers.None || AppList.SelectedItem is not AppCard card || (e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is not null)
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            DetailsRequested?.Invoke(this, card.App.Id);
            e.Handled = true;
        }
        else if (e.Key == Key.Space)
        {
            card.RunDefaultAction();
            e.Handled = true;
        }
    }

    private void OpenHeroDetails()
    {
        if (_heroId is not null)
        {
            DetailsRequested?.Invoke(this, _heroId);
        }
    }

    private async void OnHeroActionClick(object? sender, RoutedEventArgs e)
    {
        if (_heroId is not null && AppService.Get(_heroId) is { } status && AppActions.Primary(status).Action is { } action)
        {
            await RunAsync(action, status);
        }
    }

    private void OnHeroMoreClick(object? sender, RoutedEventArgs e) => OpenHeroDetails();

    /// <summary>The flyout of the last "Teilen" of the big app (tests).</summary>
    internal ShareFlyout? Share { get; private set; }

    private void OnHeroShareClick(object? sender, RoutedEventArgs e)
    {
        if (_heroApp is { } app && StoreService.WebPageUrl(app) is not null)
        {
            Share = new ShareFlyout(app);
            Share.ShowAt(HeroShare);
        }
    }

    private void OnPreviousClick(object? sender, RoutedEventArgs e) => MoveHero(-1);

    private void OnNextClick(object? sender, RoutedEventArgs e) => MoveHero(1);
}
