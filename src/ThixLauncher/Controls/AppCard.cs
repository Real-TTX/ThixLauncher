using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using MatDesktop;
using ThixLauncher.Core.Business;
using ThixLauncher.Core.Infrastructure;
using ThixLauncher.Core.Models;

namespace ThixLauncher.Controls;

/// <summary>Where a card stands: the library (the logo big on the tile) or the store (the app's first picture as the cover).</summary>
public enum AppCardMode
{
    Library,
    Store,
}

/// <summary>
/// One app of the library or the store, as a tile or as a row (<see cref="ShowView"/>), the same parts in both; the
/// <see cref="Mode"/> says where it stands.
/// <para>
/// The tile is a poster: the band fills it (class <c>app-band</c>, the page tints it with the state of the tile: at rest, under
/// the pointer, chosen). In the library the app's logo stands big on it; in the store the app's first picture from GitHub
/// (<see cref="AppPicture"/>) is the cover at its top, whole in its width, and fades (<see cref="FadePanel"/>) into the band. The
/// picture part (<see cref="PictureArea"/>, fixed height) STARTS an installed app with a click, like a launcher: under the pointer
/// a round play mark on a soft halo stands in its middle (the logo keeps its colours, a cover darkens; TileStyles.axaml) – also
/// while an update waits (that one is "Aktualisieren" below the list). While the app is busy the click only chooses the tile;
/// an installed app whose program file is missing says so in the picture's tool tip. In its top corners the state badge (left,
/// <see cref="StateBadge.OnPicture"/>, only where it says something: <see cref="ShowsBadge"/>) and small round buttons
/// (right): on a store tile the link to the app's page on thixapps.de (<see cref="ShareButton"/>), Info (the app's page, like Enter) and the star (<see cref="FavoriteRequested"/>); they show under the pointer and on
/// the chosen or focused tile (Tab reaches them: <see cref="MoveFocus"/>), the star always while the app is a favourite – in the
/// library at rest as the bare accent glyph. Only installed apps have a star.
/// The foot row of the picture holds, on one centre line, the logo in a ring (a cover), the round install button of an app not
/// installed yet (store) and, while the app is busy, the progress on a capsule. Under it the name and the line: the tagline in up
/// to two lines, while the app is busy what happens and the badge does not say (<see cref="Ui.BusyLine"/>). The app's features
/// (<see cref="FeatureChips"/>: Cloud, MCP) stand as small chips at the right of the name's line, clear of the corners (a row:
/// beside the name); with several features a tile shows only their icons, so the name keeps its line.
/// </para>
/// <para>
/// The row is the logo (a click starts, like the picture of a tile), the texts with the version, the action button only where
/// it is not "Öffnen" (Aktualisieren, Installieren: the logo starts), then the state, Info and the star at the right edge, so
/// the badges and stars of all rows stand in one column.
/// </para>
/// <para>
/// The small tile (<see cref="AppsView.SmallTiles"/>, the library only) is the logo with the name under it, many in a row like the
/// home screen of a phone: a click on the logo starts, a dot at its corner says an update waits (or the app is no longer granted), a
/// small star marks a favourite; no badge and no buttons – the name's tool tip says the rest.
/// </para>
/// A library card has a right-click menu (Starten, Aktualisieren, Details, the favourite, Deinstallieren; <see cref="FillMenu"/>),
/// in every view. The card is built once and shows each new state (<see cref="Show"/>); the version is the tool tip of the texts and, with the
/// state, the help text for screen readers.
/// </summary>
public sealed class AppCard : Decorator
{
    private const double TileLogoSize = 104;
    private const double CoverLogoSize = 44;
    private const double RowLogoSize = 60;
    private const double InstallSize = 46;
    private const double TileStartSize = 46;
    private const double RowStartSize = 26;

    /// <summary>A small tile (<see cref="AppsView.SmallTiles"/>): the logo, its picture part (room for the dot and the star at its corners) and the name's width.</summary>
    private const double IconLogoSize = 60;
    private const double IconArtWidth = 76;
    private const double IconArtHeight = 68;
    private const double IconStartSize = 30;
    internal const double IconNameWidth = 100;

    /// <summary>The dot of a small tile (an update waits, the app is no longer granted) and the star of a favourite, at the logo's corners.</summary>
    private const double AttentionSize = 16;
    private const double FavoriteMarkSize = 20;

    /// <summary>The play mark's soft halo: a blurred circle this much wider than the mark, in a panel with room for the blur.</summary>
    private const double HaloGrow = 16;
    private const double HaloRoom = 48;

    /// <summary>The small round buttons in the corner (a store tile's share, Info, the star).</summary>
    private const double ChipSize = 30;

    /// <summary>The height of the cover: a 16:10 picture in the tile's width, whole in its width (cut only at its foot).</summary>
    private const double CoverHeight = 168;

    /// <summary>
    /// The height of the picture part of a tile (logo or cover, badge, foot row); the texts fill the rest of the tile (AppTile in
    /// TileStyles.axaml: 280), so the names of all tiles stand on one line whether their tagline takes one line or two.
    /// </summary>
    internal const double ArtHeight = 206;

    /// <summary>The foot row of the picture: the logo ring of a cover, the install button or the progress, on one centre line.</summary>
    private const double FootHeight = 54;

    /// <summary>
    /// Where the big logo of a library tile stands: a little below the middle of the picture part, so the tile is not empty
    /// between logo and name (the plus of "Apps hinzufügen" stands there too). While the app is busy it stands
    /// <see cref="LogoLift"/> above the middle instead, clear of the progress in the foot row.
    /// </summary>
    internal static readonly Thickness LibraryLogoMargin = new(0, 12, 0, 0);

    /// <summary>The big logo above the middle of the picture part: clear of the foot row (the progress, a store tile's install button).</summary>
    private const double LogoLift = 24;

    private readonly AppLogo _logo;
    private readonly AppPicture _cover = new() { ShowsLogo = false, DecodeWidth = 560 };
    private readonly TextBlock _name = new() { FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _tagline = new() { TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _version = new() { FontSize = MatTokens.Type.FsSm, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly ProgressBar _progress = new() { Maximum = 1, IsVisible = false };
    private readonly Border _progressPlate = new() { VerticalAlignment = VerticalAlignment.Bottom };
    private readonly StateBadge _badge = new();
    private readonly FeatureChips _features = new();
    private readonly Button _action = new() { VerticalAlignment = VerticalAlignment.Center, MinWidth = 132 };
    private readonly IconLabel _actionLabel = new();
    private readonly Panel _installSlot = new() { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _install = new() { Width = InstallSize, Height = InstallSize, Padding = default };
    private readonly Button _info = new();
    private readonly Panel _shareSlot = new() { IsVisible = false };
    private readonly Button _share = new();
    private readonly Panel _starSlot = new();
    private readonly Button _star = new();
    private readonly MatIcon _starIcon = new() { Icon = "star", Size = 15, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _attention = new()
    {
        Width = AttentionSize,
        Height = AttentionSize,
        CornerRadius = new CornerRadius(AttentionSize / 2),
        BorderThickness = new Thickness(2),
        HorizontalAlignment = HorizontalAlignment.Right,
        VerticalAlignment = VerticalAlignment.Top,
        IsHitTestVisible = false,
        IsVisible = false,
    };

    private readonly Border _favoriteMark = new()
    {
        Width = FavoriteMarkSize,
        Height = FavoriteMarkSize,
        CornerRadius = new CornerRadius(FavoriteMarkSize / 2),
        BorderThickness = new Thickness(1),
        HorizontalAlignment = HorizontalAlignment.Right,
        VerticalAlignment = VerticalAlignment.Bottom,
        IsHitTestVisible = false,
        IsVisible = false,
        Child = new MatIcon { Icon = "star", IsFilled = true, Size = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
    };

    private Panel _pictureArea = new();
    private Panel? _tileMark;
    private Cursor? _hand;
    private StackPanel? _tileTexts;
    private bool _pictureClickStarted;

    public AppCard(ThixApp app, AppsView view, AppCardMode mode = AppCardMode.Library)
    {
        App = app;
        Mode = mode;
        ShowsCover = mode == AppCardMode.Store && app.Screenshots.Count > 0;
        _logo = new AppLogo { AppId = app.Id, FallbackIcon = app.Icon };
        // Class dark: in the dark theme the library's chips lift off the band with a light wash (TileStyles) – there no surface
        // token is lighter than the band under the pointer.
        ShowTheme();
        ActualThemeVariantChanged += (_, _) => ShowTheme();
        _cover.Show(app, ShowsCover ? app.Screenshots[0] : null);
        _cover.Classes.Add("tile-cover");
        _version.Use(TextBlock.ForegroundProperty, "Mat.TextFaint");
        _progress.Themed("MatProgress");
        _progressPlate.Classes.Add("progress-plate");
        _action.Content = _actionLabel;
        _action.Click += (_, e) => RaiseMainAction(e);

        _install.Themed("MatButton.Primary");
        _install.Classes.Add("tile-install");
        _install.Content = new MatIcon { Icon = "download", Size = 20, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _install.Click += (_, e) => RaiseMainAction(e);
        _installSlot.Children.Add(_install);

        _info.Classes.Add("tile-chip");
        _info.Content = new MatIcon { Icon = "info", Size = 16, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(_info, $"{app.Name}: Details (Enter)");
        AutomationProperties.SetName(_info, $"Details: {app.Name}");
        _info.Click += (_, e) =>
        {
            e.Handled = true;
            DetailsRequested?.Invoke(this, EventArgs.Empty);
        };

        _star.Classes.Add("tile-chip");
        _star.Classes.Add("tile-star");
        _star.Content = _starIcon;
        _star.Click += (_, e) =>
        {
            e.Handled = true;
            FavoriteRequested?.Invoke(this, !IsFavorite);
        };
        _starSlot.Children.Add(_star);

        // A store tile shares the app's page on thixapps.de (ShareFlyout) – only an app that has one (never a personal app).
        _share.Classes.Add("tile-chip");
        _share.Content = new MatIcon { Icon = "link", Size = 15, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(_share, $"{app.Name}: Teilen");
        AutomationProperties.SetName(_share, $"Teilen: {app.Name}");
        _share.Click += (_, e) =>
        {
            e.Handled = true;
            // The flyout opens from the chosen tile: a click on a chip does not choose it (the button took the press), and with the
            // pointer and the focus in the flyout neither :pointerover nor :focus-within would keep the chip – its anchor – shown.
            if (this.FindAncestorOfType<ListBoxItem>() is { } item)
            {
                item.IsSelected = true;
            }

            Share = new ShareFlyout(App);
            Share.ShowAt(_share);
        };
        _shareSlot.Children.Add(_share);
        _shareSlot.IsVisible = mode == AppCardMode.Store && StoreService.WebPageUrl(app) is not null;
        foreach (var chip in new[] { _info, _share, _star })
        {
            chip.Width = chip.Height = ChipSize;
            chip.Padding = default;
        }

        _attention.Classes.Add("icon-attention");
        _favoriteMark.Classes.Add("icon-favorite");

        _name.Text = app.Name;
        _tagline.Text = app.Tagline;
        _features.Show(app);
        AutomationProperties.SetName(this, app.Name);
        if (mode == AppCardMode.Library)
        {
            // The right click (and the context key of the chosen card, AppsPage) offers what the card's buttons and the actions below do.
            var menu = new ContextMenu();
            menu.Opening += (_, _) => FillMenu(menu);
            ContextMenu = menu;
        }

        ShowView(view);
    }

    /// <summary>The card asks for an action: Öffnen (the picture, a double click, Space), Installieren (the install button), the row's button.</summary>
    public event EventHandler<AppAction>? ActionRequested;

    /// <summary>Info was clicked: the app's page.</summary>
    public event EventHandler? DetailsRequested;

    /// <summary>
    /// The star was clicked: the app shall become a favourite (true) or stop being one. The page asks the business layer
    /// (<see cref="SettingsService.SetFavorite"/>) and shows a refusal in its InfoBar, then <see cref="ShowFavorite"/>.
    /// </summary>
    public event EventHandler<bool>? FavoriteRequested;

    public ThixApp App { get; }

    /// <summary>Library or store.</summary>
    public AppCardMode Mode { get; }

    /// <summary>The tile shows the app's first picture as its cover (the store); else the logo big (the library).</summary>
    public bool ShowsCover { get; }

    /// <summary>Tile, small tile or row.</summary>
    public AppsView View { get; private set; }

    /// <summary>A small tile shows its dot at the logo's corner: an update waits, or the app is no longer granted (the state is the tool tip).</summary>
    public bool HasAttentionDot => View == AppsView.SmallTiles && _attention.IsVisible;

    /// <summary>A small tile marks a favourite with a small star at the logo's corner (no button: the right click changes it).</summary>
    public bool HasFavoriteMark => View == AppsView.SmallTiles && _favoriteMark.IsVisible;

    /// <summary>The flyout last opened by a store tile's share chip or the right-click menu's "Teilen …" (tests).</summary>
    internal ShareFlyout? Share { get; private set; }

    /// <summary>The name of the card (a small tile cuts a long one; its tool tip says the whole).</summary>
    public TextBlock NameText => _name;

    /// <summary>The state shown now.</summary>
    public AppStatus? Status { get; private set; }

    /// <summary>The main action as shown now (<see cref="AppActions.Primary"/>).</summary>
    public AppButton MainAction { get; private set; } = new(null, "", "");

    /// <summary>The words of the main action (tests).</summary>
    public string ActionText => _actionLabel.Text;

    /// <summary>The row shows its action button at the right (not for "Öffnen": the logo starts the app).</summary>
    public bool HasActionButton => View == AppsView.List && _action.IsVisible;

    /// <summary>The full version line (a tile shows it as the tool tip of its texts).</summary>
    public string VersionText { get; private set; } = "";

    /// <summary>The second line of a tile: the tagline, or while the app is busy what happens (tests).</summary>
    public string TileLine => _tagline.Text ?? "";

    public StateBadge Badge => _badge;

    /// <summary>The chips of the app's features (Cloud, MCP; hidden when it has none).</summary>
    public FeatureChips Features => _features;

    /// <summary>The logo of the card (tests).</summary>
    public AppLogo Logo => _logo;

    /// <summary>
    /// True when the card shows its state badge: a row always does; a tile only where the state says something – the library
    /// holds installed apps (no "Installiert" there), the store marks the installed ones and not the many others ("Nicht
    /// verfügbar" stays).
    /// </summary>
    public bool ShowsBadge => View switch
    {
        AppsView.List => true,
        AppsView.Tiles => _badge.IsVisible,
        _ => false, // a small tile has its dot instead
    };

    /// <summary>The part that starts the app with a click: the picture of a tile, the logo of a row.</summary>
    public Control PictureArea => _pictureArea;

    /// <summary>A click on the picture starts the app now (installed, not busy, its program known).</summary>
    public bool CanStart => Status is { } status && AppActions.Start(status) is not null;

    /// <summary>The small round Info button (the app's page).</summary>
    public Button InfoButton => _info;

    /// <summary>The star (Zu Favoriten hinzufügen / Aus Favoriten entfernen).</summary>
    public Button FavoriteButton => _star;

    /// <summary>The card has a star: only installed apps, not on a small tile (there the right click changes it).</summary>
    public bool HasFavoriteButton => View != AppsView.SmallTiles && _starSlot.IsVisible;

    /// <summary>The round share button of a store tile (the link to the app's page on thixapps.de).</summary>
    public Button ShareButton => _share;

    /// <summary>The tile has a share button: the store, an app with a page on the website.</summary>
    public bool HasShareButton => View == AppsView.Tiles && _shareSlot.IsVisible;

    /// <summary>The app is a favourite (the star filled).</summary>
    public bool IsFavorite { get; private set; }

    /// <summary>The round install button of a store tile whose app is not installed yet.</summary>
    public Button InstallButton => _install;

    /// <summary>The tile has an install button (store, not installed, not busy, may be installed).</summary>
    public bool HasInstallButton => _installSlot.IsVisible;

    /// <summary>The progress shows (on the tile's capsule, under a row's texts) – while the app is busy (tests).</summary>
    public bool HasProgress => _progress.IsEffectivelyVisible;

    /// <summary>The cover of the tile (the first picture of the app; tests).</summary>
    public AppPicture Cover => _cover;

    /// <summary>
    /// What Space on the chosen card does: start an installed app (also while an update waits), install one that is not
    /// installed yet; false when there is nothing to do (busy, not available).
    /// </summary>
    public bool RunDefaultAction()
    {
        if (Status is not { } status)
        {
            return false;
        }

        var action = AppActions.Start(status)?.Action
                     ?? (!status.IsInstalled && MainAction.Action == AppAction.Install ? AppAction.Install : null);
        if (action is not { } chosen)
        {
            return false;
        }

        ActionRequested?.Invoke(this, chosen);
        return true;
    }

    /// <summary>
    /// Tab and Shift+Tab inside the chosen card: from its list item (<paramref name="item"/>) through its visible buttons (Info,
    /// the star, the install button of a tile or the action of a row) and back. False when the focus leaves the card – the list
    /// is one Tab stop (its items are chosen with the arrow keys), so the window's own Tab goes on from there.
    /// </summary>
    public bool MoveFocus(object? source, Control item, bool back)
    {
        var stops = TabStops();
        var index = source is Button button ? stops.IndexOf(button) : -1;
        if (!back)
        {
            var next = ReferenceEquals(source, item) ? 0 : index >= 0 ? index + 1 : -1;
            return next >= 0 && next < stops.Count && stops[next].Focus(NavigationMethod.Tab);
        }

        return index switch
        {
            < 0 => false,
            0 => item.Focus(NavigationMethod.Tab),
            _ => stops[index - 1].Focus(NavigationMethod.Tab),
        };
    }

    /// <summary>
    /// Tab or Shift+Tab pressed in a list of cards (the page listens with handled keys too): moves the focus within the card of
    /// the item it came from (<see cref="MoveFocus"/>). True when it did – the page marks the key handled.
    /// </summary>
    public static bool TabWithin(KeyEventArgs e)
    {
        if (e.Key != Key.Tab || (e.KeyModifiers & ~KeyModifiers.Shift) != KeyModifiers.None)
        {
            return false;
        }

        var item = (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true);
        return item?.Content is AppCard card && card.MoveFocus(e.Source, item, back: e.KeyModifiers.HasFlag(KeyModifiers.Shift));
    }

    /// <summary>The buttons of the card Tab reaches, in their order on the card (only the ones shown and enabled).</summary>
    private List<Button> TabStops()
    {
        Button[] buttons = View switch
        {
            AppsView.Tiles => [_share, _info, _star, _install],
            AppsView.List => [_info, _star, _action],
            _ => [], // a small tile has no buttons: Enter, Space and the right click
        };
        return buttons.Where(button => button.IsEffectivelyVisible && button.IsEffectivelyEnabled).ToList();
    }

    /// <summary>Lays the same parts out as a tile, a small tile or a row.</summary>
    public void ShowView(AppsView view)
    {
        View = view;
        foreach (var part in new Control[] { _logo, _cover, _name, _tagline, _version, _progress, _progressPlate, _badge, _features, _action, _installSlot, _shareSlot, _info, _starSlot, _attention, _favoriteMark })
        {
            Detach(part);
        }

        Child = view switch
        {
            AppsView.Tiles => BuildTile(),
            AppsView.SmallTiles => BuildSmallTile(),
            _ => BuildRow(),
        };
        _name.Classes.Set("icon-name", view == AppsView.SmallTiles);
        ShowTexts();
        ShowBadge();
        if (Status is { } status)
        {
            Show(status);
        }
    }

    public void Show(AppStatus status)
    {
        Status = status;
        MainAction = AppActions.Primary(status);
        VersionText = Ui.VersionLine(status);
        ShowTexts();
        _badge.Show(status);
        ShowBadge();

        // A small tile has no badge: a dot at the logo's corner, in the colour of the state, while it asks for attention.
        var attention = status.HasUpdate || Ui.IsNoLongerGranted(status);
        _attention.IsVisible = attention;
        if (attention)
        {
            _attention.Use(Border.BackgroundProperty, Ui.StateDotColor(status));
        }

        _progress.IsVisible = _progressPlate.IsVisible = status.IsBusy;
        _progress.IsIndeterminate = status.Progress?.Fraction is null;
        _progress.Value = status.Progress?.Fraction ?? 0;

        // The row's button: not for "Öffnen" – the logo starts the app –, for Aktualisieren, Installieren and what cannot act
        // (a disabled "Öffnen" stays: its tool tip says the program file is missing).
        _actionLabel.Icon = MainAction.Icon;
        _actionLabel.Text = MainAction.Text;
        _action.IsEnabled = MainAction.Action is not null;
        _action.IsVisible = MainAction.Action != AppAction.Open;
        ToolTip.SetTip(_action, MainAction.Tip);
        AutomationProperties.SetName(_action, $"{MainAction.Text}: {status.App.Name}");
        if (MainAction.Action is AppAction.Install or AppAction.Update)
        {
            _action.Themed("MatButton.Primary");
        }
        else
        {
            _action.ClearValue(ThemeProperty);
        }

        // The picture starts an installed app; the store's install button offers the others (one click, as ever).
        // An installed app that cannot start (its program file is missing) says why on its picture.
        var start = AppActions.Start(status);
        ShowCanStart(start is not null);
        ToolTip.SetTip(_pictureArea, start is not null
            ? $"{start.Tip} (Klick oder Leertaste)"
            : status is { IsInstalled: true, IsBusy: false } ? MainAction.Tip : null);
        PlaceTileLogo();
        _installSlot.IsVisible = Mode == AppCardMode.Store && !status.IsInstalled && MainAction.Action == AppAction.Install;
        var installName = $"{MainAction.Text}: {status.App.Name}";
        ToolTip.SetTip(_install, MainAction.Tip is { Length: > 0 } tip ? $"{installName} (Leertaste){Environment.NewLine}{tip}" : $"{installName} (Leertaste)");
        AutomationProperties.SetName(_install, installName);

        _starSlot.IsVisible = status.IsInstalled;
        ShowFavorite();

        // A screen reader hears what a tile shows only to the eye: the state (the library has no badge for "Installiert") and the version.
        AutomationProperties.SetHelpText(this, $"{Ui.StateText(status)} · {VersionText}{(IsFavorite ? " · Favorit" : "")}");
    }

    /// <summary>The star filled in the accent while the app is a favourite; the tool tip says what a click does.</summary>
    public void ShowFavorite()
    {
        IsFavorite = SettingsService.IsFavorite(App.Id);
        _favoriteMark.IsVisible = IsFavorite && Status is { IsInstalled: true };
        _star.Classes.Set("on", IsFavorite);
        _starIcon.IsFilled = IsFavorite;
        var tip = AppActions.FavoriteTip(IsFavorite);
        ToolTip.SetTip(_star, tip);
        AutomationProperties.SetName(_star, $"{tip}: {App.Name}");
    }

    /// <summary>
    /// The poster: the band fills the tile (the logo big, or the cover at the top fading into the band), the badge and the
    /// corner buttons at the top, the foot row of the picture (the logo ring of a cover, the install button or the progress),
    /// name and line under it. The picture part starts the app.
    /// </summary>
    private Border BuildTile()
    {
        var hasCover = ShowsCover;
        _name.ClearValue(MaxWidthProperty);
        _name.FontWeight = FontWeight.SemiBold;
        _progressPlate.ClearValue(Border.PaddingProperty);
        _name.FontSize = MatTokens.Type.FsLg;
        _tagline.FontSize = MatTokens.Type.FsSm;
        _tagline.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
        _tagline.TextWrapping = TextWrapping.Wrap;
        _tagline.TextTrimming = TextTrimming.WordEllipsis;
        _tagline.MaxLines = 2;
        _name.TextAlignment = _tagline.TextAlignment = TextAlignment.Left;
        _name.HorizontalAlignment = _tagline.HorizontalAlignment = HorizontalAlignment.Stretch;
        _logo.Size = hasCover ? CoverLogoSize : TileLogoSize;
        _logo.HorizontalAlignment = HorizontalAlignment.Center;
        _logo.VerticalAlignment = VerticalAlignment.Center;
        _badge.OnPicture = true;
        _badge.HorizontalAlignment = HorizontalAlignment.Left;
        _badge.VerticalAlignment = VerticalAlignment.Center;
        _badge.Margin = default;
        _features.IsOnBand = true; // the band takes the tile's state (AccentSoft when chosen): an opaque chip with a hairline reads on each
        _features.IsCompact = App.Features.Count > 1; // several chips with words would cut the name: icons only (the tool tip says what)
        _features.HorizontalAlignment = HorizontalAlignment.Right;
        _features.VerticalAlignment = VerticalAlignment.Center;
        _features.Margin = new Thickness(8, 0, 0, 0);

        // While the app is busy the progress runs on a capsule in the foot row (beside the logo ring of a cover, under the big
        // logo in the library).
        _progress.MaxWidth = double.PositiveInfinity;
        _progress.HorizontalAlignment = HorizontalAlignment.Stretch;
        _progress.VerticalAlignment = VerticalAlignment.Center;
        _progress.Margin = default;
        _progressPlate.Child = _progress;
        _progressPlate.HorizontalAlignment = HorizontalAlignment.Stretch;
        _progressPlate.VerticalAlignment = VerticalAlignment.Center;
        _progressPlate.Margin = hasCover ? new Thickness(12, 0, 0, 0) : new Thickness(42, 0, 42, 0);

        var foot = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            Height = FootHeight,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(14, 0, 14, 8),
        };
        var art = NewPictureArea();
        art.Height = ArtHeight;
        art.Classes.Add("tile-art");
        var mark = StartMark(TileStartSize, 18);
        _tileMark = null;
        if (hasCover)
        {
            _logo.Margin = default;
            _logo.Classes.Remove("tile-logo");
            var ring = new Border { Child = _logo, VerticalAlignment = VerticalAlignment.Center };
            ring.Classes.Add("logo-ring");
            foot.Children.Add(ring);

            // Under the pointer the cover darkens (fading out like the cover itself) and the play mark stands in its middle.
            var scrim = new Border { IsHitTestVisible = false };
            scrim.Classes.Add("start-scrim");
            art.Children.Add(new FadePanel { Height = CoverHeight, VerticalAlignment = VerticalAlignment.Top, FadeLength = 64, IsHitTestVisible = false, Children = { scrim } });
            mark.VerticalAlignment = VerticalAlignment.Top;
            mark.Height = CoverHeight;
        }
        else
        {
            // The logo keeps its colours under the pointer; the play mark stands on its middle (PlaceTileLogo).
            _logo.Classes.Add("tile-logo");
            art.Children.Add(_logo);
            _tileMark = mark;
            PlaceTileLogo();
        }

        foot.Children.AddRange([_progressPlate, _installSlot]);
        Grid.SetColumn(_progressPlate, 1);
        Grid.SetColumnSpan(_progressPlate, 2);
        Grid.SetColumn(_installSlot, 2);
        art.Children.AddRange([mark, foot, TopRow()]);

        // The feature chips stand at the right of the name's line, clear of the picture's corners (badge, Info, star); the
        // name takes the rest and is cut rather than wrapped, so every name stays on one line.
        var nameLine = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { _name, _features } };
        Grid.SetColumn(_features, 1);
        _tileTexts = new StackPanel { Margin = new Thickness(16, 0, 16, 14), Spacing = 1, VerticalAlignment = VerticalAlignment.Top, Children = { nameLine, _tagline } };
        var content = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Children = { art, _tileTexts } };
        Grid.SetRow(_tileTexts, 1);

        var poster = new Panel();
        if (hasCover)
        {
            // The cover is whole in its width and fades into the band (so the band's tint of the state runs on under it).
            _cover.Height = CoverHeight;
            _cover.VerticalAlignment = VerticalAlignment.Top;
            var shade = new Border { IsHitTestVisible = false };
            shade.Classes.Add("cover-shade");
            poster.Children.Add(new FadePanel { Height = CoverHeight, VerticalAlignment = VerticalAlignment.Top, FadeLength = 64, Children = { _cover, shade } });
        }

        // The ring of the chosen tile: the card's own line plus this one make the accent stand out on covers too.
        var selectionRing = new Border { IsHitTestVisible = false };
        selectionRing.Classes.Add("tile-ring");
        poster.Children.AddRange([content, selectionRing]);
        var radius = MatTokens.Size.RadiusLg - 1;
        selectionRing.CornerRadius = new CornerRadius(radius);
        var band = new Border { CornerRadius = new CornerRadius(radius), ClipToBounds = true, Child = poster };
        band.Classes.Add("app-band");
        band.Classes.Set("library", Mode == AppCardMode.Library);
        return band;
    }

    /// <summary>
    /// The big logo of a tile without a cover and its play mark: in the library a little below the middle of the picture part
    /// (<see cref="LibraryLogoMargin"/>), above it while the app is busy (the progress runs in the foot row) and in the store
    /// (the install button stands there).
    /// </summary>
    private void PlaceTileLogo()
    {
        if (_tileMark is null)
        {
            return;
        }

        var margin = Mode == AppCardMode.Library && Status is not { IsBusy: true } ? LibraryLogoMargin : new Thickness(0, 0, 0, LogoLift);
        _logo.Margin = _tileMark.Margin = margin;
    }

    /// <summary>The top of the picture: the badge at the left, share (store), Info and the star at the right – the badge gives way, it never runs under them.</summary>
    private Grid TopRow()
    {
        var corner = Corner();
        corner.Margin = new Thickness(8, 0, 0, 0);
        var top = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(10),
            MinHeight = ChipSize,
            Children = { _badge, corner },
        };
        Grid.SetColumn(_badge, 0); // the row set its own column
        Grid.SetColumn(corner, 1);
        return top;
    }

    /// <summary>
    /// Share (store tiles only), Info and the star side by side, the star outermost (a favourite's star stays there on its own). A row
    /// of the library has no share button, so its corner keeps the width of two.
    /// </summary>
    private StackPanel Corner() => new()
    {
        Orientation = Orientation.Horizontal,
        Spacing = 6,
        HorizontalAlignment = HorizontalAlignment.Right,
        VerticalAlignment = VerticalAlignment.Center,
        Children = { _shareSlot, _info, _starSlot },
    };

    /// <summary>The row: the logo (a click starts), the texts, the state, Info and the star, the action at the right.</summary>
    private Grid BuildRow()
    {
        _tileTexts = null;
        _tileMark = null;
        _logo.Size = RowLogoSize;
        _logo.Margin = default;
        _logo.HorizontalAlignment = HorizontalAlignment.Center;
        _logo.VerticalAlignment = VerticalAlignment.Center;
        _logo.Classes.Add("tile-logo");
        _name.ClearValue(MaxWidthProperty);
        _name.FontWeight = FontWeight.SemiBold;
        _name.FontSize = MatTokens.Type.FsLg;
        _tagline.ClearValue(TextBlock.FontSizeProperty);
        _tagline.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
        _tagline.TextWrapping = TextWrapping.NoWrap;
        _tagline.TextTrimming = TextTrimming.CharacterEllipsis;
        _tagline.MaxLines = 0;
        _name.TextAlignment = _tagline.TextAlignment = _version.TextAlignment = TextAlignment.Left;
        _version.TextWrapping = TextWrapping.NoWrap;
        _version.MaxLines = 1;
        _version.Margin = new Thickness(0, 2, 0, 0);
        _badge.OnPicture = false;
        _badge.HorizontalAlignment = HorizontalAlignment.Right;
        _badge.VerticalAlignment = VerticalAlignment.Center;
        _badge.Margin = new Thickness(16, 0, 12, 0);
        _features.IsOnBand = false;
        _features.IsCompact = false;
        _features.HorizontalAlignment = HorizontalAlignment.Left;
        _features.VerticalAlignment = VerticalAlignment.Center;
        _features.Margin = new Thickness(10, 0, 0, 0);
        _progress.MaxWidth = 360;
        _progress.HorizontalAlignment = HorizontalAlignment.Left;
        _progress.VerticalAlignment = VerticalAlignment.Top;
        _progress.Margin = new Thickness(0, 8, 0, 0);
        _action.HorizontalAlignment = HorizontalAlignment.Right;
        _action.Margin = new Thickness(16, 0, 0, 0); // the badge keeps 16 to its left: the same gap on both sides

        var logo = NewPictureArea();
        logo.Width = logo.Height = RowLogoSize;
        logo.Margin = new Thickness(0, 0, 16, 0);
        logo.VerticalAlignment = VerticalAlignment.Center;
        logo.Classes.Add("row-art");
        logo.Children.AddRange([_logo, StartMark(RowStartSize, 11)]);

        // The badge, Info and the star end at the row's right edge in every row: badges and stars of all rows stand in one
        // column. Info and the star keep their place while they are hidden, so the badge does not move when the pointer comes.
        // The action stands before the badge and takes room only where a row has one ("Öffnen": the logo starts).
        var corner = Corner();
        var cornerSlot = new Panel { Width = ChipSize * 2 + 6, VerticalAlignment = VerticalAlignment.Center, Children = { corner } };
        var actionSlot = new Panel { VerticalAlignment = VerticalAlignment.Center, Children = { _action } };
        // The name takes what it needs (cut when the row is narrow), the feature chips follow it.
        var nameLine = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), HorizontalAlignment = HorizontalAlignment.Left, Children = { _name, _features } };
        Grid.SetColumn(_features, 1);
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { nameLine, _tagline, _version, _progress } };
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto,Auto"), Children = { logo, texts, actionSlot, _badge, cornerSlot } };
        row.Classes.Set("library", Mode == AppCardMode.Library);
        Grid.SetColumn(texts, 1);
        Grid.SetColumn(actionSlot, 2);
        Grid.SetColumn(_badge, 3);
        Grid.SetColumn(cornerSlot, 4);
        return row;
    }

    /// <summary>
    /// The small tile, like an icon on the home screen of a phone: the logo (a click starts, the play mark on it under the pointer),
    /// at its corners the dot of the state (an update waits, no longer granted) and the star of a favourite, the name under it in
    /// one line. No badge, no buttons: the tool tip says state and version, the right click offers the rest. While the app is
    /// busy its progress runs on a small capsule over the logo's foot.
    /// </summary>
    private Panel BuildSmallTile()
    {
        _tileTexts = null;
        _tileMark = null;
        _logo.Size = IconLogoSize;
        _logo.Margin = default;
        _logo.HorizontalAlignment = HorizontalAlignment.Center;
        _logo.VerticalAlignment = VerticalAlignment.Center;
        _logo.Classes.Add("tile-logo");
        _name.FontSize = MatTokens.Type.FsSm;
        _name.FontWeight = FontWeight.Medium;
        _name.TextAlignment = TextAlignment.Center;
        _name.HorizontalAlignment = HorizontalAlignment.Center;
        _name.MaxWidth = IconNameWidth;

        _progress.MaxWidth = double.PositiveInfinity;
        _progress.HorizontalAlignment = HorizontalAlignment.Stretch;
        _progress.VerticalAlignment = VerticalAlignment.Center;
        _progress.Margin = default;
        _progressPlate.Child = _progress;
        _progressPlate.Padding = new Thickness(4, 3);
        _progressPlate.HorizontalAlignment = HorizontalAlignment.Stretch;
        _progressPlate.VerticalAlignment = VerticalAlignment.Bottom;
        _progressPlate.Margin = new Thickness(12, 0, 12, 2);

        var art = NewPictureArea();
        art.Width = IconArtWidth;
        art.Height = IconArtHeight;
        art.HorizontalAlignment = HorizontalAlignment.Center;
        art.Classes.Add("icon-art");
        art.Children.AddRange([_logo, StartMark(IconStartSize, 12), _progressPlate, _attention, _favoriteMark]);

        // The card fills its item (AppIcon stretches it) and takes the pointer everywhere: a right click beside a short name is
        // the card's too; only the logo starts.
        return new Panel
        {
            Background = Brushes.Transparent,
            Children =
            {
                new StackPanel
                {
                    Spacing = 6,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children = { art, _name },
                },
            },
        };
    }

    /// <summary>
    /// The right-click menu of a library card, as the app stands now: Starten, Aktualisieren while an update waits, Details, the
    /// favourite, and after a line Deinstallieren – each only where it applies, disabled where it cannot act now (busy, the
    /// organisation forbids changes).
    /// </summary>
    private void FillMenu(ContextMenu menu)
    {
        var items = new List<Control>();
        if (Status is not { } status)
        {
            menu.ItemsSource = items;
            return;
        }

        if (status.IsInstalled)
        {
            var start = AppActions.Start(status);
            items.Add(MenuItemOf("Starten", "play", start is not null, () => ActionRequested?.Invoke(this, AppAction.Open)));
        }

        if (MainAction.Action is AppAction.Update or AppAction.Install)
        {
            var action = MainAction.Action.Value;
            items.Add(MenuItemOf(MainAction.Text, MainAction.Icon, true, () => ActionRequested?.Invoke(this, action)));
        }

        items.Add(MenuItemOf("Details", "info", true, () => DetailsRequested?.Invoke(this, EventArgs.Empty)));
        if (status.IsInstalled)
        {
            var isFavorite = IsFavorite;
            items.Add(MenuItemOf(AppActions.FavoriteTip(isFavorite), "star", true, () => FavoriteRequested?.Invoke(this, !isFavorite)));
        }

        if (StoreService.WebPageUrl(App) is not null)
        {
            items.Add(MenuItemOf("Teilen …", "link", true, () =>
            {
                Share = new ShareFlyout(App);
                Share.ShowAt(this);
            }));
        }

        if (status.IsInstalled)
        {
            items.Add(new Separator());
            items.Add(MenuItemOf("Deinstallieren", "trash", AppActions.CanUninstall(status), () => ActionRequested?.Invoke(this, AppAction.Uninstall)));
        }

        menu.ItemsSource = items;
    }

    private static MenuItem MenuItemOf(string text, string icon, bool isEnabled, Action run)
    {
        var item = new MenuItem
        {
            Header = text,
            Icon = new MatIcon { Icon = icon, Size = 16 },
            IsEnabled = isEnabled,
        };
        item.Click += (_, e) =>
        {
            e.Handled = true;
            run();
        };
        return item;
    }

    /// <summary>The menu items of the right click as it would open now (tests): their words, disabled ones in brackets.</summary>
    internal IReadOnlyList<string> MenuTexts()
    {
        if (ContextMenu is not { } menu)
        {
            return [];
        }

        FillMenu(menu);
        return (menu.ItemsSource as IEnumerable<Control> ?? []).Select(item => item switch
        {
            MenuItem { IsEnabled: true } enabled => (string)enabled.Header!,
            MenuItem disabled => $"({disabled.Header})",
            _ => "-",
        }).ToList();
    }

    /// <summary>Runs the menu item with these words (tests).</summary>
    internal void ClickMenuItem(string text)
    {
        FillMenu(ContextMenu!);
        var item = ((IEnumerable<Control>)ContextMenu!.ItemsSource!).OfType<MenuItem>().Single(item => (string)item.Header! == text);
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    }

    private void ShowTheme() => Classes.Set("dark", ActualThemeVariant == ThemeVariant.Dark);

    /// <summary>A new picture part (the old one leaves with the old layout): a click starts the app, a double click there is the same click.</summary>
    private Panel NewPictureArea()
    {
        _pictureArea.Tapped -= OnPictureTapped;
        _pictureArea.DoubleTapped -= OnPictureDoubleTapped;
        _pictureArea = new Panel { Background = Brushes.Transparent };
        _pictureArea.Classes.Add("start-area");
        _pictureArea.Tapped += OnPictureTapped;
        _pictureArea.DoubleTapped += OnPictureDoubleTapped;
        ShowCanStart(Status is { } status && AppActions.Start(status) is not null);
        return _pictureArea;
    }

    /// <summary>The picture shows that a click starts the app (the play mark under the pointer, the hand) – only while it can.</summary>
    private void ShowCanStart(bool canStart)
    {
        if (_pictureArea.Classes.Contains("can-start") == canStart && (_pictureArea.Cursor is not null) == canStart)
        {
            return;
        }

        _pictureArea.Classes.Set("can-start", canStart);
        _pictureArea.Cursor = canStart ? _hand ??= new Cursor(StandardCursorType.Hand) : null;
    }

    /// <summary>
    /// The round play mark in the middle of the picture (shown under the pointer while the app can start): a raised chip of the
    /// card's colour with the accent glyph and a hairline, like Info and the star, on a soft blurred halo of the overlay token,
    /// so it reads on any logo or picture in both themes while the logo keeps its colours. Only the chip takes the pointer (it
    /// lightens under it); a click on it is a click on the picture.
    /// </summary>
    private static Panel StartMark(double size, double iconSize)
    {
        var halo = new Ellipse { Width = size + HaloGrow, Height = size + HaloGrow, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        halo.Use(Shape.FillProperty, "Mat.Overlay");
        var haloRoom = new Panel
        {
            Width = size + HaloRoom,
            Height = size + HaloRoom,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0.5,
            IsHitTestVisible = false,
            Effect = new BlurEffect { Radius = 10 },
            Children = { halo },
        };
        var dot = new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size / 2),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new MatIcon
            {
                Icon = "play",
                IsFilled = true,
                Size = iconSize,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(iconSize / 7, 0, 0, 0), // the weight of a triangle sits left
            },
        };
        dot.Classes.Add("start-dot");
        var mark = new Panel { Children = { haloRoom, dot } };
        mark.Classes.Add("start-mark");
        return mark;
    }

    /// <summary>A click on the picture starts the app (not a click on Info or the star); while it is busy the click only chooses the card.</summary>
    private void OnPictureTapped(object? sender, TappedEventArgs e)
    {
        _pictureClickStarted = false;
        if ((e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is not null || !StartFromPicture())
        {
            return;
        }

        _pictureClickStarted = true;
        e.Handled = true;
    }

    /// <summary>
    /// The second click of a double click on the picture: when the first one started the app, nothing more; when it could not
    /// (the app was still busy a moment ago) this click is the start.
    /// </summary>
    private void OnPictureDoubleTapped(object? sender, TappedEventArgs e)
    {
        if ((e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is not null)
        {
            return;
        }

        e.Handled = true;
        if (!_pictureClickStarted)
        {
            StartFromPicture();
        }

        _pictureClickStarted = false;
    }

    private bool StartFromPicture()
    {
        if (Status is not { } status || AppActions.Start(status) is null)
        {
            return false;
        }

        ActionRequested?.Invoke(this, AppAction.Open);
        return true;
    }

    /// <summary>The badge of a row always; of a tile only where the state says something (<see cref="ShowsBadge"/>).</summary>
    private void ShowBadge()
    {
        _badge.IsVisible = View == AppsView.List || (Status is { } status && status.State switch
        {
            _ when Ui.IsNoLongerGranted(status) => true,
            AppState.Installed => Mode == AppCardMode.Store,
            AppState.NotInstalled => status.Latest is null,
            _ => true,
        });
    }

    /// <summary>The version line of a row; a tile's second line (tagline, or what happens) and the version as its tool tip.</summary>
    private void ShowTexts()
    {
        if (Status is not { } status)
        {
            return;
        }

        _version.Text = VersionText;
        // A small tile shows only the name: the rest is its tool tip (the name may be cut there too).
        ToolTip.SetTip(_name, View == AppsView.SmallTiles
            ? $"{App.Name}{Environment.NewLine}{App.Tagline}{Environment.NewLine}{(status.IsBusy ? Ui.BusyLine(status) : Ui.StateText(status))} · {VersionText}"
            : null);
        if (_tileTexts is null)
        {
            _tagline.Text = App.Tagline;
            return;
        }

        _tagline.Text = status.IsBusy ? Ui.BusyLine(status) : App.Tagline;
        _tagline.Use(TextBlock.ForegroundProperty, status.IsBusy ? "Mat.AccentText" : "Mat.TextMuted");
        ToolTip.SetTip(_tileTexts, $"{App.Tagline}{Environment.NewLine}{VersionText}");
    }

    private void RaiseMainAction(RoutedEventArgs e)
    {
        e.Handled = true;
        if (MainAction.Action is { } action)
        {
            ActionRequested?.Invoke(this, action);
        }
    }

    private static void Detach(Control part)
    {
        switch (part.Parent)
        {
            case Panel panel:
                panel.Children.Remove(part);
                break;
            case Decorator decorator:
                decorator.Child = null;
                break;
        }
    }
}
