using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Controls.Shapes;
using Avalonia.Threading;
using MatDesktop;
using ThixLauncher.Controls;
using ThixLauncher.Core.Business;
using ThixLauncher.Core.Infrastructure;
using ThixLauncher.Core.Models;
using ThixLauncher.Pages;

namespace ThixLauncher;

/// <summary>
/// The main window: MatDesktop's chrome (MatTitleBar, DESK-03; MatNav, DESK-04, folds to a rail of 68 px) around the pages
/// (the library = the installed apps, the store = every app, the page of one app, settings, about). The favourite apps that are
/// installed sit in the title bar to start them with one click, in the order they were starred (<see cref="AppService.InstalledFavorites"/>;
/// no favourite – no strip); the foot of the menu shows the state of MatCloud like every Thix app (a click
/// opens Einstellungen › Cloud). Keyboard: Ctrl/Cmd+1 library, +2 store, +3 updates, +F search, +R or F5 look
/// for updates, +, settings, +B fold the menu, Enter the page of the chosen app, Esc back (from an app's page to where it was
/// opened, from any other page to the library) or hide the window.
/// Close, Esc and Alt+F4 hide the window; only "Beenden" ends ThixLauncher (DESK-06).
/// </summary>
public partial class MainWindow : MatWindow
{
    private readonly AppsPage _apps = new();
    private readonly StorePage _store = new();
    private readonly Lazy<AppDetailPage> _detail;
    private readonly Lazy<SettingsPage> _settings = new(() => new SettingsPage());
    private readonly Lazy<AboutPage> _about = new(() => new AboutPage());
    private readonly MatNavItem _navLibrary;
    private readonly MatNavItem _navStore;
    private readonly MatNavItem _navUpdates;
    private readonly MatNavItem _navSettings;
    private readonly Ellipse _cloudDot = new() { Width = 8, Height = 8, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, -2, -1) };
    private readonly TextBlock _cloudText = new() { FontSize = MatTokens.Type.FsSm, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 170 };
    private readonly Button _cloudStatus;
    private bool _refreshPosted;
    private bool _detailFromStore;
    private List<ThixApp> _favoriteApps = [];

    public MainWindow()
    {
        InitializeComponent();
        UseOwnTitleBar();
        var settings = SettingsService.Get();
        // where it was; outside the screens connected now centred in its default size, maximised again on its screen (MatDesktop)
        var defaults = new AppSettings();
        RestorePlacement(
            new MatWindowPlacement(settings.WindowX, settings.WindowY, settings.WindowWidth, settings.WindowHeight, MatWindowPlacement.ParseMode(settings.WindowMode)),
            new Size(defaults.WindowWidth, defaults.WindowHeight));

        TitleBar.Logo = Ui.Logo;
        TitleBar.CloseRequested += (_, e) =>
        {
            e.Handled = true;
            CloseToTrayOrExit();
        };

        var command = Ui.CommandKey.Name;
        _navLibrary = new MatNavItem("apps", "Bibliothek", $"{command}+1") { IsCurrent = true };
        _navStore = new MatNavItem("store", "Store", $"{command}+2");
        _navUpdates = new MatNavItem("download", "Updates", $"{command}+3");
        _navSettings = new MatNavItem("settings", "Einstellungen", $"{command}+,");
        Sidebar.Items.AddRange([_navLibrary, _navStore, _navUpdates]);
        Sidebar.Settings = _navSettings;
        Sidebar.Version = AppInfo.Version;
        Sidebar.Channel = AppInfo.Channel;
        Sidebar.TitleBar = TitleBar;
        Sidebar.IsFolded = settings.IsSidebarCollapsed;
        Sidebar.FoldShortcut = $"{command}+B";
        Sidebar.ItemInvoked += (_, item) => OnNavInvoked(item);
        Sidebar.AboutRequested += (_, _) => ShowAbout();
        Sidebar.UpdateRequested += (_, _) => ShowSettings(SettingsPage.UpdatesTab);
        Sidebar.FoldChanged += (_, folded) =>
        {
            SettingsService.Remember(current => current with { IsSidebarCollapsed = folded });
            RefreshCloudStatus();
        };
        _cloudStatus = NewCloudStatusButton();
        Sidebar.Foot = new StackPanel { Spacing = 10, Margin = new Thickness(0, 12, 0, 10), Children = { _cloudStatus } };

        _detail = new Lazy<AppDetailPage>(() =>
        {
            var page = new AppDetailPage();
            page.BackRequested += (_, _) => GoBackFromDetails();
            return page;
        });
        _apps.DetailsRequested += (_, appId) => ShowDetails(appId);
        _apps.StoreRequested += (_, _) => ShowStore();
        _apps.LauncherUpdateRequested += (_, _) => ShowSettings(SettingsPage.UpdatesTab);
        _store.DetailsRequested += (_, appId) => ShowDetails(appId);
        _apps.FilterChanged += (_, filter) => Sidebar.Select(NavItemOf(filter));
        PageHost.Content = _apps;

        PlacementChanged += (_, placement) => SettingsService.Remember(current => current with
        {
            WindowX = placement.X,
            WindowY = placement.Y,
            WindowWidth = placement.Width,
            WindowHeight = placement.Height,
            WindowMode = placement.Mode.ToString(),
        });

        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
        AppService.Changed += (_, _) => PostRefresh();
        UpdateCoordinator.Checked += (_, _) => Ui.Post(RefreshChrome);
        CloudService.StatusChanged += (_, _) => Ui.Post(RefreshCloudStatus);
        SettingsService.Changed += (_, _) =>
        {
            Ui.Post(RefreshCloudStatus);
            PostRefresh(); // a star set or taken away (the library, an app's page)
        };
        RefreshChrome();
        RefreshCloudStatus();
    }

    /// <summary>The state of MatCloud at the foot of the menu (tests).</summary>
    public Button CloudStatusButton => _cloudStatus;

    /// <summary>The text of the cloud state (hidden while the menu is folded; tests).</summary>
    public TextBlock CloudText => _cloudText;

    /// <summary>Set by App when the application ends: then the window really closes.</summary>
    public bool IsExiting { get; set; }

    /// <summary>The library: the installed apps (the start page).</summary>
    public AppsPage Apps => _apps;

    /// <summary>The store: every app.</summary>
    public StorePage Store => _store;

    /// <summary>The page of one app (built when it is first shown).</summary>
    public AppDetailPage Detail => _detail.Value;

    /// <summary>The buttons of the installed favourites in the title bar, in their order (tests).</summary>
    public IReadOnlyList<Button> FavoriteButtons => Favorites.Children.OfType<Button>().ToList();

    /// <summary>The strip of the favourites is shown (there is an installed favourite).</summary>
    public bool ShowsFavorites => FavoritesStrip.IsVisible;

    public bool IsSidebarCollapsed => Sidebar.IsFolded;

    /// <summary>The version at the foot of the menu (<c>Version 1.0.0 · release</c>, SETUP-07): it opens About.</summary>
    public Button VersionButton => Sidebar.VersionButton;

    public void ToggleSidebar() => Sidebar.IsFolded = !Sidebar.IsFolded;

    /// <summary>"Alle aktualisieren" (Ctrl/Cmd+U, the tray): the page "Updates", then every update one after the other.</summary>
    public void UpdateAllApps()
    {
        ShowApps(AppFilter.Updates);
        _ = _apps.UpdateAllAsync();
    }

    /// <summary>Shows the window (tray, second start, Dock) and brings it to the front.</summary>
    public void ShowWindow()
    {
        TrayBehavior.ApplyDock(windowShown: true);
        BringToFront();
        _ = AppService.DetectInstalledAsync(); // an app installed or removed by hand meanwhile (on a worker thread)
    }

    /// <summary>
    /// Raised when closing the window should end ThixLauncher ("Anwendung ins Tray minimieren" is off); App ends it. Tests listen here
    /// instead of ending the test host.
    /// </summary>
    public event EventHandler? ExitRequested;

    /// <summary>
    /// The X, Alt+F4 and Cmd+W: into the tray when "Anwendung ins Tray minimieren" is on (DESK-06; macOS: out of the Dock as well), else
    /// ThixLauncher ends.
    /// </summary>
    public void CloseToTrayOrExit()
    {
        if (!TrayBehavior.MinimizeToTray)
        {
            ExitRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        Hide();
        TrayBehavior.ApplyDock(windowShown: false);
    }

    /// <summary>The library with a filter (Installed – every installed app – or Updates); optionally an app chosen.</summary>
    public void ShowApps(AppFilter? filter = null, string? select = null)
    {
        if (filter is { } chosen)
        {
            _apps.SetFilter(chosen);
        }

        PageHost.Content = _apps;
        Sidebar.Select(NavItemOf(_apps.Filter));
        if (select is not null)
        {
            _apps.Select(select);
        }

        Dispatcher.UIThread.Post(_apps.FocusList, DispatcherPriority.Background);
    }

    /// <summary>The store; optionally an app chosen.</summary>
    public void ShowStore(string? select = null)
    {
        PageHost.Content = _store;
        Sidebar.Select(_navStore);
        if (select is not null)
        {
            _store.Select(select);
        }

        Dispatcher.UIThread.Post(_store.FocusList, DispatcherPriority.Background);
    }

    /// <summary>The page of one app; "Zurück" goes to the page it was opened from (the store or the library).</summary>
    public void ShowDetails(string appId)
    {
        if (PageHost.Content != Detail)
        {
            _detailFromStore = PageHost.Content == _store;
        }

        Detail.BackText = _detailFromStore ? "Store" : _apps.Filter == AppFilter.Updates ? "Updates" : "Bibliothek";
        Detail.Show(appId);
        PageHost.Content = Detail;
    }

    public void ShowSettings(string? tab = null)
    {
        _settings.Value.SelectTab(tab ?? SettingsPage.GeneralTab);
        PageHost.Content = _settings.Value;
        Sidebar.Select(_navSettings);
    }

    public void ShowAbout()
    {
        PageHost.Content = _about.Value;
        Sidebar.Select(null);
    }

    /// <inheritdoc />
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        // DESK-06: closing hides; ThixLauncher keeps running in the tray / menu bar – unless "Anwendung ins Tray minimieren" is off: then it ends.
        if (!IsExiting)
        {
            e.Cancel = true;
            CloseToTrayOrExit();
        }

        base.OnClosing(e);
    }

    private MatNavItem NavItemOf(AppFilter filter) => filter == AppFilter.Updates ? _navUpdates : _navLibrary;

    private void OnNavInvoked(MatNavItem item)
    {
        if (item == _navSettings)
        {
            ShowSettings();
            return;
        }

        if (item == _navStore)
        {
            ShowStore();
            return;
        }

        ShowApps(item == _navUpdates ? AppFilter.Updates : AppFilter.Installed);
    }

    /// <summary>From an app's page back to where it was opened, with the app chosen.</summary>
    private void GoBackFromDetails()
    {
        var appId = Detail.AppId;
        if (_detailFromStore)
        {
            ShowStore(appId);
            return;
        }

        ShowApps(null, appId);
    }

    private Button NewCloudStatusButton()
    {
        var button = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(8, 0),
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 9,
                Children = { new Panel { Children = { new MatIcon { Icon = "cloud", Size = 18 }, _cloudDot } }, _cloudText },
            },
        }.Themed("MatButton.Ghost");
        button.Click += (_, _) => ShowSettings(SettingsPage.CloudTab);
        return button;
    }

    /// <summary>The cloud state in the menu: a word, a dot in the colour of the state, the account; folded only the icon with the dot.</summary>
    private void RefreshCloudStatus()
    {
        var cloud = SettingsService.Get().Cloud;
        var status = CloudService.Status;
        _cloudStatus.IsVisible = !AccessPolicy.IsCloudDisabled;
        (_cloudText.Text, var dot) = status.State switch
        {
            CloudState.Online => ($"Verbunden · {cloud.UserName}", "Mat.Success"),
            CloudState.Connecting => ("Verbinde …", "Mat.Accent"),
            CloudState.Offline => ("Cloud nicht erreichbar", "Mat.Warning"),
            CloudState.SignedOut => ("Abgemeldet – neu anmelden", "Mat.Danger"),
            _ => cloud.IsConnected ? ("Cloud verbunden", "Mat.Success") : ("Mit Cloud verbinden", (string?)null),
        };
        _cloudDot.IsVisible = dot is not null;
        if (dot is not null)
        {
            _cloudDot.Use(Shape.FillProperty, dot);
        }

        var folded = Sidebar.IsFolded;
        _cloudText.IsVisible = !folded;
        _cloudStatus.HorizontalContentAlignment = folded ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        var tip = status.Message.Length > 0 ? status.Message : _cloudText.Text;
        ToolTip.SetTip(_cloudStatus, folded && tip != _cloudText.Text ? $"{_cloudText.Text}\n{tip}" : tip);
        AutomationProperties.SetName(_cloudStatus, _cloudText.Text);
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
            RefreshChrome();
        });
    }

    /// <summary>The installed favourites in the title bar, the number of updates in the menu, a waiting update of ThixLauncher at its foot.</summary>
    private void RefreshChrome()
    {
        var all = AppService.All();
        var updates = all.Count(status => status.HasUpdate);
        _navUpdates.Label = updates > 0 ? $"Updates ({updates})" : "Updates";
        Sidebar.UpdateVersion = UpdateService.LastResult is { IsUpdateAvailable: true, Manifest: { } manifest } ? manifest.Version : null;

        // rebuilt when the favourites or one of their apps changed (a personal app with a new name or logo: a bound logo is not set again)
        var favorites = AppService.InstalledFavorites();
        if (!_favoriteApps.SequenceEqual(favorites.Select(status => status.App), ReferenceEqualityComparer.Instance))
        {
            _favoriteApps = favorites.Select(status => status.App).ToList();
            Favorites.Children.Clear();
            foreach (var status in favorites)
            {
                Favorites.Children.Add(FavoriteButton(status.App));
            }
        }

        foreach (var button in Favorites.Children.OfType<Button>())
        {
            var status = favorites.First(each => each.App.Id == (string)button.Tag!);
            button.IsEnabled = status.CanLaunch;
        }

        FavoritesStrip.IsVisible = favorites.Count > 0;
    }

    private Button FavoriteButton(ThixApp app)
    {
        var button = new Button
        {
            Tag = app.Id,
            Theme = Ui.Theme("MatButton.Ghost"),
            Content = new AppLogo { AppId = app.Id, FallbackIcon = app.Icon, Size = 28 },
        };
        button.Classes.Add("favorite-app");
        ToolTip.SetTip(button, $"{app.Name} starten");
        AutomationProperties.SetName(button, $"{app.Name} starten");
        button.Click += async (_, _) =>
        {
            try
            {
                // asks first while an update waits, like every start
                if (await AppActions.StartAsync(AppService.Get(app.Id), this) is { } message && ReferenceEquals(PageHost.Content, _apps))
                {
                    _apps.ShowMessage(message, InfoSeverity.Success); // on another page the app that opens says it
                }
            }
            catch (BusinessException exception)
            {
                ShowApps(AppFilter.Installed, app.Id);
                _apps.ShowMessage(exception.Message, InfoSeverity.Error);
            }
        };
        return button;
    }

    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        var command = Ui.CommandKey.Modifier;
        if (e.KeyModifiers == command)
        {
            switch (e.Key)
            {
                case Key.D1:
                    ShowApps(AppFilter.Installed);
                    e.Handled = true;
                    return;
                case Key.D2:
                    ShowStore();
                    e.Handled = true;
                    return;
                case Key.D3:
                    ShowApps(AppFilter.Updates);
                    e.Handled = true;
                    return;
                case Key.F:
                    // The store searches every app, the library the installed ones (after the focus Show… gives the list).
                    if (PageHost.Content == _store || (PageHost.Content == Detail && _detailFromStore))
                    {
                        ShowStore();
                        Dispatcher.UIThread.Post(_store.FocusSearch, DispatcherPriority.Background);
                    }
                    else
                    {
                        ShowApps();
                        Dispatcher.UIThread.Post(_apps.FocusSearch, DispatcherPriority.Background);
                    }

                    e.Handled = true;
                    return;
                case Key.R:
                    ShowApps();
                    _ = _apps.CheckForUpdatesAsync();
                    e.Handled = true;
                    return;
                case Key.U:
                    UpdateAllApps();
                    e.Handled = true;
                    return;
                case Key.OemComma:
                    ShowSettings();
                    e.Handled = true;
                    return;
                case Key.B:
                    ToggleSidebar();
                    e.Handled = true;
                    return;
            }
        }

        if (e.KeyModifiers == KeyModifiers.None && e.Key == Key.F5)
        {
            ShowApps();
            _ = _apps.CheckForUpdatesAsync();
            e.Handled = true;
            return;
        }

        if (e.KeyModifiers == KeyModifiers.None && e.Key == Key.Escape)
        {
            if (PageHost.Content == _apps && _apps.SearchBox.IsFocused && !string.IsNullOrEmpty(_apps.SearchBox.Text))
            {
                _apps.SearchBox.Text = "";
            }
            else if (PageHost.Content == _store && _store.SearchBox.IsFocused && !string.IsNullOrEmpty(_store.SearchBox.Text))
            {
                _store.SearchBox.Text = "";
            }
            else if (PageHost.Content is AppDetailPage)
            {
                GoBackFromDetails();
            }
            else if (PageHost.Content != _apps)
            {
                ShowApps();
            }
            else if (TrayBehavior.MinimizeToTray)
            {
                CloseToTrayOrExit(); // into the tray; without the tray Esc never ends ThixLauncher
            }

            e.Handled = true;
        }
    }
}
