using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.VisualTree;
using ThixLauncher.Controls;
using ThixLauncher.Core.Business;
using ThixLauncher.Core.Infrastructure;
using ThixLauncher.Core.Models;

namespace ThixLauncher.Pages;

/// <summary>
/// The library: the installed apps, as app tiles (the logo big), small tiles (icon and name, like a phone) or as a list (<see cref="View"/>, remembered in the
/// settings), the last tile "Apps hinzufügen" opens the store (<see cref="StoreRequested"/>). The toolbar beside the title (search,
/// filter "Alle installierten" / "Mit Update", sort, "Alle aktualisieren (n)" while updates wait) asks <see cref="AppService.Query"/>;
/// every card is built once and shows each new state (a running installation updates its card many times a second without
/// rebuilding the list). A click on an app's picture (the logo of a row), a double click or Space starts it, Info or Enter opens
/// its page, the star makes it a favourite (the title bar and the tray start the favourites); the actions below act on the
/// chosen app. On "Updates" a waiting update of ThixLauncher itself is shown above the apps (<see cref="LauncherUpdateRequested"/>).
/// </summary>
public partial class AppsPage : UserControl
{
    /// <summary>Below this width of the page the toolbar goes under the title.</summary>
    private const double WideHeaderWidth = 900;

    /// <summary>The margin of the page left and right (AppsPage.axaml).</summary>
    private const double PageMargin = 56;

    private static readonly FuncTemplate<Panel?> TilePanel = new(() => new WrapPanel());
    private static readonly FuncTemplate<Panel?> ListPanel = new(() => new StackPanel());

    private readonly ControlTheme _rowTheme;
    private readonly ControlTheme _tileTheme;
    private readonly ControlTheme _iconTheme;
    private readonly Dictionary<string, AppCard> _cards = new(StringComparer.OrdinalIgnoreCase);
    private readonly AddAppsCard _addCard;
    private bool _refreshPosted;
    private bool _isLoading;

    public AppsPage()
    {
        InitializeComponent();
        _rowTheme = AppList.ItemContainerTheme!;
        _tileTheme = this.TryFindResource("AppTile", out var tile) && tile is ControlTheme theme
            ? theme
            : throw new InvalidOperationException("The control theme AppTile is missing (Pages/TileStyles.axaml).");
        _iconTheme = this.TryFindResource("AppIcon", out var icon) && icon is ControlTheme iconTheme
            ? iconTheme
            : throw new InvalidOperationException("The control theme AppIcon is missing (Pages/TileStyles.axaml).");
        View = SettingsService.Get().AppsView;
        _addCard = new AddAppsCard(View);
        foreach (var app in AppService.Apps)
        {
            CardOf(app);
        }

        ShowView(View, remember: false);
        ToolTip.SetTip(RefreshButton, $"Nach Updates suchen ({Ui.CommandKey.Name}+R)");
        ToolTip.SetTip(UpdateAllButton, $"Jede installierte App mit Update auf den neuesten Stand bringen ({Ui.CommandKey.Name}+U)");
        SizeChanged += (_, e) => ArrangeHeader(e.NewSize.Width);

        _isLoading = true;
        FilterChoice.SelectedIndex = 0;
        SortChoice.SelectedIndex = 0;
        _isLoading = false;

        SearchBox.TextChanged += (_, _) => Refresh();
        FilterChoice.SelectionChanged += (_, _) => OnToolbarChanged();
        SortChoice.SelectionChanged += (_, _) => OnToolbarChanged();
        AppList.SelectionChanged += (_, _) => RefreshActions();
        AppList.DoubleTapped += OnListDoubleTapped;
        AppList.Tapped += (_, e) =>
        {
            if ((e.Source as Avalonia.Visual)?.FindAncestorOfType<AddAppsCard>(includeSelf: true) is not null)
            {
                StoreRequested?.Invoke(this, EventArgs.Empty);
            }
        };
        // The context key (or Shift+F10) on the chosen card opens its right-click menu.
        AppList.ContextRequested += OnListContextRequested;
        // The list takes Enter for itself (choosing): the details listen to handled keys too.
        AppList.AddHandler(KeyDownEvent, OnListKeyDown, Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);

        AppService.Changed += (_, _) => PostRefresh();
        AppService.AppsChanged += (_, _) => PostRefresh();
        SettingsService.Changed += (_, _) => PostRefresh();
        UpdateCoordinator.Checked += (_, _) => PostRefresh();
        Refresh();
        if (AppList.ItemCount > 0)
        {
            AppList.SelectedIndex = 0;
        }
    }

    /// <summary>"Details" was asked for an app (Enter, Info on its card, the button below).</summary>
    public event EventHandler<string>? DetailsRequested;

    /// <summary>"Apps hinzufügen" was chosen: the store.</summary>
    public event EventHandler? StoreRequested;

    /// <summary>"ThixLauncher aktualisieren" was chosen (Einstellungen › Updates installs it).</summary>
    public event EventHandler? LauncherUpdateRequested;

    /// <summary>The filter changed (the menu marks its item).</summary>
    public event EventHandler<AppFilter>? FilterChanged;

    /// <summary>Installed (every installed app) or Updates (those with an update).</summary>
    public AppFilter Filter => FilterChoice.SelectedIndex == 1 ? AppFilter.Updates : AppFilter.Installed;

    /// <summary>The chosen app (null: none).</summary>
    public AppStatus? Selected => (AppList.SelectedItem as AppCard)?.Status;

    /// <summary>The cards shown, in their order (tests).</summary>
    public IReadOnlyList<AppCard> Cards => AppList.ItemsSource?.OfType<AppCard>().ToList() ?? [];

    /// <summary>The last tile "Apps hinzufügen" (shown with every installed app, not with the filter "Mit Update" or a search).</summary>
    public AddAppsCard AddCard => _addCard;

    /// <summary>True when the last tile "Apps hinzufügen" is shown.</summary>
    public bool ShowsAddCard => AppList.ItemsSource?.OfType<AddAppsCard>().Any() == true;

    /// <summary>Big tiles, small tiles or list.</summary>
    public AppsView View { get; private set; }

    public void SetFilter(AppFilter filter) => FilterChoice.SelectedIndex = filter == AppFilter.Updates ? 1 : 0;

    /// <summary>Shows the apps as big tiles, small tiles or a list (the chosen app stays chosen) and remembers it.</summary>
    public void ShowView(AppsView view, bool remember = true)
    {
        View = view;
        TilesButton.Classes.Set("current", view == AppsView.Tiles);
        SmallTilesButton.Classes.Set("current", view == AppsView.SmallTiles);
        ListButton.Classes.Set("current", view == AppsView.List);
        foreach (var card in _cards.Values)
        {
            card.ShowView(view);
        }

        _addCard.ShowView(view);

        // New containers for the new look: the list lets go of its items and takes them again.
        var selected = AppList.SelectedItem;
        var items = AppList.ItemsSource;
        AppList.ItemsSource = null;
        AppList.ItemContainerTheme = view switch
        {
            AppsView.Tiles => _tileTheme,
            AppsView.SmallTiles => _iconTheme,
            _ => _rowTheme,
        };
        AppList.ItemsPanel = view == AppsView.List ? ListPanel : TilePanel;
        AppList.ItemsSource = items;
        AppList.SelectedItem = selected;
        if (remember)
        {
            SettingsService.Remember(current => current with { AppsView = view });
        }
    }

    /// <summary>The keyboard goes to the chosen app of the list (arrows choose, Enter opens the details).</summary>
    public void FocusList()
    {
        if (AppList.SelectedItem is { } selected && AppList.ContainerFromItem(selected) is { } container)
        {
            container.Focus(NavigationMethod.Directional);
            return;
        }

        AppList.Focus();
    }

    public void FocusSearch()
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    /// <summary>Chooses the app (and scrolls to it); false when the filter hides it.</summary>
    public bool Select(string appId)
    {
        if (!_cards.TryGetValue(appId, out var row) || !Cards.Contains(row))
        {
            return false;
        }

        AppList.SelectedItem = row;
        AppList.ScrollIntoView(row);
        return true;
    }

    /// <summary>Shows a message above the toolbar (the result of an action from elsewhere, e.g. the tray).</summary>
    public void ShowMessage(string message, InfoSeverity severity) => PageMessage.Show(message, severity);

    /// <summary>"Nach Updates suchen": reads every feed again.</summary>
    public async Task CheckForUpdatesAsync()
    {
        RefreshButton.IsEnabled = false;
        PageMessage.Hide();
        try
        {
            await AppCoordinator.RefreshAsync(automatic: false);
            var updates = AppService.Count(AppFilter.Updates);
            var errors = AppService.All().Where(status => status.FeedError is not null).Select(status => $"{status.App.Name}: {status.FeedError}").ToList();
            if (errors.Count > 0)
            {
                PageMessage.Show(string.Join(Environment.NewLine, errors), InfoSeverity.Warning);
            }
            else
            {
                PageMessage.Show(updates switch
                {
                    0 => "Alle installierten Apps sind aktuell.",
                    1 => "Für eine App gibt es ein Update.",
                    _ => $"Für {updates} Apps gibt es Updates.",
                }, updates > 0 ? InfoSeverity.Success : InfoSeverity.Info);
            }
        }
        finally
        {
            RefreshButton.IsEnabled = true;
        }
    }

    /// <summary>
    /// "Alle aktualisieren": every installed app with an update, one after the other (their cards show the progress); the
    /// result above the apps – what was updated, what failed and why.
    /// </summary>
    public async Task UpdateAllAsync()
    {
        if (!AppService.CanUpdateAll)
        {
            return;
        }

        PageMessage.Hide();
        try
        {
            var report = await AppService.UpdateAllAsync(quietOnly: false);
            if (report.Failed.Count > 0)
            {
                var lines = report.Failed.Select(failed => $"{failed.App}: {failed.Reason}").ToList();
                if (report.Updated.Count > 0)
                {
                    lines.Insert(0, $"Aktualisiert: {string.Join(", ", report.Updated)}.");
                }

                PageMessage.Show(string.Join(Environment.NewLine, lines), InfoSeverity.Warning);
            }
            else if (report.Updated.Count > 0)
            {
                PageMessage.Show(report.Updated.Count == 1
                    ? $"{report.Updated[0]} wurde aktualisiert."
                    : $"{report.Updated.Count} Apps wurden aktualisiert: {string.Join(", ", report.Updated)}.", InfoSeverity.Success);
            }
            else
            {
                PageMessage.Show("Alle installierten Apps sind aktuell.", InfoSeverity.Info);
            }
        }
        catch (BusinessException exception)
        {
            PageMessage.Show(exception.Message, InfoSeverity.Error);
        }
    }

    /// <summary>Asks the business layer for the list of the toolbar and shows it; the chosen app stays chosen.</summary>
    public void Refresh()
    {
        var selected = AppList.SelectedItem as Control;
        var search = (SearchBox.Text ?? "").Trim();
        var statuses = AppService.Query(new AppQuery(search, Filter, (AppSort)Math.Max(0, SortChoice.SelectedIndex)));
        var rows = statuses.Select(status => (Control)CardOf(status.App)).ToList();
        if (Filter == AppFilter.Installed && search.Length == 0)
        {
            rows.Add(_addCard);
        }

        foreach (var status in statuses)
        {
            CardOf(status.App).Show(status);
        }

        // cards of apps that went (a personal app removed or no longer shown) go too
        var shown = AppService.Apps.Select(app => app.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var gone in _cards.Keys.Where(id => !shown.Contains(id)).ToList())
        {
            _cards.Remove(gone);
        }

        if (!rows.SequenceEqual(AppList.ItemsSource?.OfType<Control>() ?? []))
        {
            // the chosen app stays chosen (also when its card was rebuilt), else the first
            var selectedId = (selected as AppCard)?.App.Id;
            AppList.ItemsSource = rows;
            AppList.SelectedItem = selected is not null && rows.Contains(selected) ? selected
                : rows.OfType<AppCard>().FirstOrDefault(card => card.App.Id == selectedId) ?? rows.FirstOrDefault();
        }

        EmptyState.IsVisible = rows.Count == 0;
        EmptyText.Text = search.Length > 0
            ? $"Keine installierte App passt zu „{search}“ – im Store gibt es alle Apps."
            : !AppService.HasDetected ? "Die installierten Apps werden gesucht …"
            : Filter == AppFilter.Updates ? "Alles aktuell – keine Updates." : "Noch keine App installiert.";
        RefreshSubtitle();
        RefreshUpdates();
        RefreshActions();
        ArrangeHeader(Bounds.Width);
    }

    /// <summary>"Alle aktualisieren (n)" while updates wait; on "Updates" the waiting update of ThixLauncher.</summary>
    private void RefreshUpdates()
    {
        var updates = AppService.All().Count(status => status.HasUpdate);
        UpdateAllButton.IsVisible = updates > 0 && !AccessPolicy.AreAppChangesDisabled && AppService.IsSupported;
        UpdateAllButton.IsEnabled = AppService.CanUpdateAll;
        UpdateAllLabel.Text = AppService.IsUpdatingAll ? "Wird aktualisiert …" : $"Alle aktualisieren ({updates})";

        var launcher = UpdateService.LastResult is { IsUpdateAvailable: true, Manifest: { } manifest } ? manifest : null;
        LauncherUpdate.IsVisible = Filter == AppFilter.Updates && launcher is not null;
        if (launcher is not null)
        {
            LauncherUpdateText.Text = $"ThixLauncher {launcher.Version} ist verfügbar (installiert: {AppInfo.Version}).";
        }
    }

    private void OnToolbarChanged()
    {
        if (_isLoading)
        {
            return;
        }

        Refresh();
        FilterChanged?.Invoke(this, Filter);
    }

    /// <summary>The card of an app: the one built for it, or a new one when the app is new or its value changed (a bound logo is not set again).</summary>
    private AppCard CardOf(ThixApp app)
    {
        if (_cards.TryGetValue(app.Id, out var card) && ReferenceEquals(card.App, app))
        {
            return card;
        }

        card = new AppCard(app, View);
        var built = card;
        card.ActionRequested += async (_, action) => await RunAsync(action, built.Status!);
        card.DetailsRequested += (_, _) =>
        {
            Select(app.Id);
            DetailsRequested?.Invoke(this, app.Id);
        };
        card.FavoriteRequested += (_, isFavorite) => SetFavorite(built, isFavorite);
        _cards[app.Id] = card;
        return card;
    }

    /// <summary>A burst of changes (progress of a download) is one refresh.</summary>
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

    private void RefreshSubtitle()
    {
        var all = AppService.All();
        var installed = all.Count(status => status.IsInstalled);
        var updates = all.Count(status => status.HasUpdate);
        var parts = new List<string> { installed == 1 ? "1 App installiert" : $"{installed} Apps installiert" };
        if (updates > 0)
        {
            parts.Add(updates == 1 ? "1 Update" : $"{updates} Updates");
        }

        parts.Add($"Kanal {AppService.ChannelName}");
        parts.Add(AppService.IsRefreshing ? "wird geprüft …"
            : AppService.LastRefresh is { } last ? $"geprüft {Ui.FormatDateTime(last)}" : "noch nicht geprüft");
        SubtitleText.Text = string.Join(" · ", parts);
        TitleText.Text = Filter == AppFilter.Updates ? "Updates" : "Bibliothek";
    }

    /// <summary>The actions below the list follow the chosen app.</summary>
    private void RefreshActions()
    {
        var status = Selected;
        Actions.IsVisible = status is not null;
        if (status is null)
        {
            return;
        }

        var primary = AppActions.Primary(status);
        PrimaryLabel.Icon = primary.Icon;
        PrimaryLabel.Text = primary.Text;
        PrimaryButton.IsEnabled = primary.Action is not null;
        ToolTip.SetTip(PrimaryButton, primary.Tip);

        var secondary = AppActions.Secondary(status);
        SecondaryButton.IsVisible = secondary is not null;
        if (secondary is not null)
        {
            SecondaryLabel.Icon = secondary.Icon;
            SecondaryLabel.Text = secondary.Text;
        }

        UninstallButton.IsVisible = status.IsInstalled;
        UninstallButton.IsEnabled = AppActions.CanUninstall(status);
        ToolTip.SetTip(UninstallButton, AccessPolicy.AreAppChangesDisabled ? "Von deiner Organisation festgelegt" : $"{status.App.Name} entfernen – deine Daten bleiben");
    }

    private async Task RunAsync(AppAction action, AppStatus status, bool askForUpdate = true)
    {
        PageMessage.Hide();
        Select(status.App.Id);
        try
        {
            if (await AppActions.RunAsync(action, status, Ui.WindowOf(this), askForUpdate) is { } message)
            {
                Ui.ShowOutcome(PageMessage, AppActions.OutcomeTitle(action, status.App, failed: false), message, InfoSeverity.Success);
            }
        }
        catch (BusinessException exception)
        {
            Ui.ShowOutcome(PageMessage, AppActions.OutcomeTitle(action, status.App, failed: true), exception.Message, InfoSeverity.Error);
        }
    }

    /// <summary>The star of a card: the business layer keeps the favourites (a new one goes to the end); a refusal shows here.</summary>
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

    private void OpenDetails()
    {
        if (Selected is { } status)
        {
            DetailsRequested?.Invoke(this, status.App.Id);
        }
    }

    /// <summary>A double click on a card starts its app (on its picture the first click did already: AppCard); not on its buttons.</summary>
    private void OnListDoubleTapped(object? sender, TappedEventArgs e)
    {
        var source = e.Source as Avalonia.Visual;
        if (source?.FindAncestorOfType<Button>(includeSelf: true) is null && source?.FindAncestorOfType<AppCard>(includeSelf: true) is { } card)
        {
            card.RunDefaultAction();
            e.Handled = true;
        }
    }

    /// <summary>
    /// Enter opens the chosen app's page, Space starts it (like a click on its picture); both open the store on "Apps hinzufügen".
    /// Tab goes from the chosen card through its buttons (Info, the star, a row's action), then on out of the list.
    /// </summary>
    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (AppCard.TabWithin(e))
        {
            e.Handled = true;
            return;
        }

        if (e.Key is not (Key.Enter or Key.Space) || e.KeyModifiers != KeyModifiers.None || (e.Source as Avalonia.Visual)?.FindAncestorOfType<Button>(includeSelf: true) is not null)
        {
            return;
        }

        if (AppList.SelectedItem is AddAppsCard)
        {
            StoreRequested?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Space)
        {
            if (AppList.SelectedItem is AppCard card)
            {
                card.RunDefaultAction();
                e.Handled = true;
            }

            return;
        }

        OpenDetails();
        e.Handled = true;
    }

    private async void OnRefreshClick(object? sender, RoutedEventArgs e) => await CheckForUpdatesAsync();

    private async void OnUpdateAllClick(object? sender, RoutedEventArgs e) => await UpdateAllAsync();

    private void OnLauncherUpdateClick(object? sender, RoutedEventArgs e) => LauncherUpdateRequested?.Invoke(this, EventArgs.Empty);

    private async void OnPrimaryClick(object? sender, RoutedEventArgs e)
    {
        if (Selected is { } status && AppActions.Primary(status).Action is { } action)
        {
            await RunAsync(action, status);
        }
    }

    private async void OnSecondaryClick(object? sender, RoutedEventArgs e)
    {
        if (Selected is { } status && AppActions.Secondary(status)?.Action is { } action)
        {
            await RunAsync(action, status, askForUpdate: false); // "Öffnen" beside "Aktualisieren": the choice is made
        }
    }

    private void OnDetailsClick(object? sender, RoutedEventArgs e) => OpenDetails();

    private void OnTilesClick(object? sender, RoutedEventArgs e) => ShowView(AppsView.Tiles);

    private void OnSmallTilesClick(object? sender, RoutedEventArgs e) => ShowView(AppsView.SmallTiles);

    private void OnListClick(object? sender, RoutedEventArgs e) => ShowView(AppsView.List);

    /// <summary>
    /// A menu asked for on the list outside a card's own parts (a right click on its card opens the card's menu itself): the
    /// context key or Shift+F10 on the chosen item, or a right click on an item's edge, opens the menu of that item's card. The
    /// request is raised again on the card, so Avalonia's own path fills it (Opening → AppCard.FillMenu – ContextMenu.Open would
    /// not) and places it at the card. A right click on empty space opens nothing.
    /// </summary>
    private void OnListContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        var source = e.Source as Avalonia.Visual;
        if (e.Handled || source?.FindAncestorOfType<AppCard>(includeSelf: true) is not null)
        {
            return;
        }

        var fromKeyboard = !e.TryGetPosition(null, out _);
        var item = source?.FindAncestorOfType<ListBoxItem>(includeSelf: true);
        var card = item?.Content as AppCard ?? (fromKeyboard ? AppList.SelectedItem as AppCard : null);
        if (card?.ContextMenu is null)
        {
            return;
        }

        e.Handled = true;
        card.RaiseEvent(new ContextRequestedEventArgs());
    }

    /// <summary>
    /// The toolbar beside the title while title and toolbar fit in one line (and the page is at least <see cref="WideHeaderWidth"/>
    /// wide), under the title (left) otherwise – "Alle aktualisieren" makes the toolbar wider while updates wait.
    /// </summary>
    private void ArrangeHeader(double width)
    {
        if (width <= 0)
        {
            return;
        }

        Toolbar.Measure(Avalonia.Size.Infinity);
        TitleText.Measure(Avalonia.Size.Infinity);
        var oneLine = TitleText.DesiredSize.Width + Toolbar.DesiredSize.Width + PageMargin;
        var isWide = width >= Math.Max(WideHeaderWidth, oneLine);
        Grid.SetRow(Toolbar, isWide ? 0 : 2);
        Grid.SetColumn(Toolbar, isWide ? 1 : 0);
        Grid.SetColumnSpan(Toolbar, isWide ? 1 : 2);
        Toolbar.HorizontalAlignment = isWide ? Avalonia.Layout.HorizontalAlignment.Right : Avalonia.Layout.HorizontalAlignment.Left;
        Toolbar.Margin = isWide ? default : new Avalonia.Thickness(0, 14, 0, 0);
    }

    private async void OnUninstallClick(object? sender, RoutedEventArgs e)
    {
        if (Selected is { } status)
        {
            await RunAsync(AppAction.Uninstall, status);
        }
    }
}
