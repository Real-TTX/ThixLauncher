using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using MatDesktop;
using ThixLauncher.Core.Models;

namespace ThixLauncher.Controls;

/// <summary>
/// One app of the library or the store, as a tile or as a row (<see cref="ShowView"/>), the same parts in both.
/// <para>
/// The tile is a poster: the band fills it (class <c>app-band</c>, the page tints it with the state of the tile: at rest, under
/// the pointer, chosen). In the library the app's logo stands big on it; in the store (<see cref="ShowsCover"/>) the app's first
/// picture from GitHub (<see cref="AppPicture"/>) is the cover at its top, whole in its width, and fades (<see cref="FadePanel"/>)
/// into the band. The picture part has a fixed height; its foot row holds, on one centre line, the logo in a ring (a cover), the
/// round play button at the right and, while the app is busy, the progress on a capsule. Under it the name and the line: the
/// tagline in up to two lines, while the app is busy what happens and the badge does not say ("Herunterladen · 42 %",
/// <see cref="Ui.BusyLine"/>). The state is a badge in the top left corner (<see cref="StateBadge.OnPicture"/>), only where it
/// says something (<see cref="ShowsBadge"/>); the app's features (<see cref="FeatureChips"/>: Cloud, MCP) sit as chips in the
/// top right corner (a row: beside the name). The play button runs the main action (Öffnen, Installieren, Aktualisieren –
/// <see cref="AppActions.Primary"/>); it shows under the pointer and on the chosen or focused tile (TileStyles.axaml), the
/// keyboard runs it with Space on the chosen tile (<see cref="RunMainAction"/>, the pages), and it is not there at all while the
/// app is busy or cannot act. The version is the tool tip of the texts and, with the state, the help text for screen readers.
/// </para>
/// <para>The row is logo, texts with the version, the state and the action button at the right.</para>
/// The card is built once and shows each new state (<see cref="Show"/>).
/// </summary>
public sealed class AppCard : Decorator
{
    private const double TileLogoSize = 96;
    private const double CoverLogoSize = 44;
    private const double RowLogoSize = 60;
    private const double PlaySize = 46;

    /// <summary>The height of the cover: a 16:10 picture in the tile's width, whole in its width (cut only at its foot).</summary>
    private const double CoverHeight = 168;

    /// <summary>
    /// The height of the picture part of a tile (logo or cover, badge, foot row); the texts fill the rest of the tile (AppTile in
    /// TileStyles.axaml: 280), so the names of all tiles stand on one line whether their tagline takes one line or two.
    /// </summary>
    internal const double ArtHeight = 206;

    /// <summary>The foot row of the picture: the logo ring of a cover, the play button or the progress, on one centre line.</summary>
    private const double FootHeight = 54;

    private readonly bool _isStoreTile;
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
    private readonly Panel _playSlot = new() { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
    private readonly Button _play = new() { Width = PlaySize, Height = PlaySize, Padding = default };
    private readonly MatIcon _playIcon = new() { Size = 20, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private StackPanel? _tileTexts;

    public AppCard(ThixApp app, AppsView view, bool showsCover = false)
    {
        App = app;
        _isStoreTile = showsCover;
        ShowsCover = showsCover && app.Screenshots.Count > 0;
        _logo = new AppLogo { AppId = app.Id, FallbackIcon = app.Icon };
        _cover.Show(app, ShowsCover ? app.Screenshots[0] : null);
        _cover.Classes.Add("tile-cover");
        _version.Use(TextBlock.ForegroundProperty, "Mat.TextFaint");
        _progress.Themed("MatProgress");
        _progressPlate.Classes.Add("progress-plate");
        _action.Content = _actionLabel;
        _action.Click += (_, e) => RaiseMainAction(e);
        _play.Themed("MatButton.Primary");
        _play.Classes.Add("tile-play");
        _play.Content = _playIcon;
        _play.Click += (_, e) => RaiseMainAction(e);
        _playSlot.Children.Add(_play);

        _name.Text = app.Name;
        _tagline.Text = app.Tagline;
        _features.Show(app);
        AutomationProperties.SetName(this, app.Name);
        ShowView(view);
    }

    /// <summary>The main action of the card was clicked (the play button of a tile, the button of a row).</summary>
    public event EventHandler<AppAction>? ActionRequested;

    public ThixApp App { get; }

    /// <summary>The tile shows the app's first picture as its cover (the store); else the logo big (the library).</summary>
    public bool ShowsCover { get; }

    /// <summary>Tile or row.</summary>
    public AppsView View { get; private set; }

    /// <summary>The state shown now.</summary>
    public AppStatus? Status { get; private set; }

    /// <summary>The main action as shown now.</summary>
    public AppButton MainAction { get; private set; } = new(null, "", "");

    /// <summary>The words of the main action (tests).</summary>
    public string ActionText => _actionLabel.Text;

    /// <summary>The full version line (a tile shows it as the tool tip of its texts).</summary>
    public string VersionText { get; private set; } = "";

    /// <summary>The second line of a tile: the tagline, or while the app is busy what happens (tests).</summary>
    public string TileLine => _tagline.Text ?? "";

    public StateBadge Badge => _badge;

    /// <summary>The chips of the app's features (Cloud, MCP; hidden when it has none).</summary>
    public FeatureChips Features => _features;

    /// <summary>
    /// True when the card shows its state badge: a row always does; a tile only where the state says something – the library
    /// holds installed apps (no "Installiert" there), the store marks the installed ones and not the many others ("Nicht
    /// verfügbar" stays).
    /// </summary>
    public bool ShowsBadge => View == AppsView.List || _badge.IsVisible;

    /// <summary>The round play button of the tile (it runs <see cref="MainAction"/>).</summary>
    public Button PlayButton => _play;

    /// <summary>The tile has a play button: there is a main action and the app is not busy (shown under the pointer, chosen, focused).</summary>
    public bool HasPlayButton => _playSlot.IsVisible;

    /// <summary>The progress shows (on the tile's capsule, under a row's texts) – while the app is busy (tests).</summary>
    public bool HasProgress => _progress.IsEffectivelyVisible;

    /// <summary>
    /// Runs the main action as the play button does (the keyboard: Space on the chosen tile); false when there is none – the app
    /// is busy or cannot act.
    /// </summary>
    public bool RunMainAction()
    {
        if (MainAction.Action is not { } action)
        {
            return false;
        }

        ActionRequested?.Invoke(this, action);
        return true;
    }

    /// <summary>The cover of the tile (the first picture of the app; tests).</summary>
    public AppPicture Cover => _cover;

    /// <summary>Lays the same parts out as a tile or as a row.</summary>
    public void ShowView(AppsView view)
    {
        View = view;
        foreach (var part in new Control[] { _logo, _cover, _name, _tagline, _version, _progress, _progressPlate, _badge, _features, _action, _playSlot })
        {
            Detach(part);
        }

        Child = view == AppsView.Tiles ? BuildTile() : BuildRow();
        ShowTexts();
        ShowBadge();
    }

    public void Show(AppStatus status)
    {
        Status = status;
        MainAction = AppActions.Primary(status);
        VersionText = Ui.VersionLine(status);
        ShowTexts();
        _badge.Show(status);
        ShowBadge();
        _progress.IsVisible = _progressPlate.IsVisible = status.IsBusy;
        _progress.IsIndeterminate = status.Progress?.Fraction is null;
        _progress.Value = status.Progress?.Fraction ?? 0;

        _actionLabel.Icon = MainAction.Icon;
        _actionLabel.Text = MainAction.Text;
        _action.IsEnabled = MainAction.Action is not null;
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

        // The play button: only while there is something to run; "play" stands filled, like a play button, and a little
        // right of its box's middle (the weight of a triangle sits left).
        var name = $"{MainAction.Text}: {status.App.Name}";
        var isPlay = MainAction.Icon == "play";
        _playSlot.IsVisible = MainAction.Action is not null;
        _playIcon.Icon = MainAction.Icon;
        _playIcon.IsFilled = isPlay;
        _playIcon.Size = isPlay ? 18 : 20;
        _playIcon.Margin = isPlay ? new Thickness(3, 0, 0, 0) : default;
        var keyed = $"{name} (Leertaste)";
        ToolTip.SetTip(_play, MainAction.Action == AppAction.Install && MainAction.Tip is { Length: > 0 } tip ? $"{keyed}{Environment.NewLine}{tip}" : keyed);
        AutomationProperties.SetName(_play, name);

        // A screen reader hears what a tile shows only to the eye: the state (the library has no badge for "Installiert") and the version.
        AutomationProperties.SetHelpText(this, $"{Ui.StateText(status)} · {VersionText}");
    }

    /// <summary>
    /// The poster: the band fills the tile (the logo big, or the cover at the top fading into the band), the badge top left, the
    /// foot row of the picture (the logo ring of a cover, the play button or the progress), name and line under it.
    /// </summary>
    private Border BuildTile()
    {
        var hasCover = ShowsCover;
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
        _badge.VerticalAlignment = VerticalAlignment.Top;
        _badge.Margin = new Thickness(10);
        _features.IsOnPicture = true;
        _features.HorizontalAlignment = HorizontalAlignment.Right;
        _features.VerticalAlignment = VerticalAlignment.Top;
        _features.Margin = new Thickness(10);
        _playSlot.Margin = default;
        _playSlot.VerticalAlignment = VerticalAlignment.Center;

        // While the app is busy the progress runs on a capsule in the foot row, where the play button stands (beside the logo
        // ring of a cover, under the big logo in the library).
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
        var art = new Panel { Height = ArtHeight };
        if (hasCover)
        {
            _logo.Margin = default;
            _logo.Classes.Remove("tile-logo");
            var ring = new Border { Child = _logo, VerticalAlignment = VerticalAlignment.Center };
            ring.Classes.Add("logo-ring");
            foot.Children.Add(ring);
        }
        else
        {
            // The big logo stands a little above the middle: clear of the foot row with the play button.
            _logo.Margin = new Thickness(0, 0, 0, 24);
            _logo.Classes.Add("tile-logo");
            art.Children.Add(_logo);
        }

        foot.Children.AddRange([_progressPlate, _playSlot]);
        Grid.SetColumn(_progressPlate, 1);
        Grid.SetColumnSpan(_progressPlate, 2);
        Grid.SetColumn(_playSlot, 2);
        art.Children.AddRange([foot, _badge, _features]);

        _tileTexts = new StackPanel { Margin = new Thickness(16, 0, 16, 14), Spacing = 1, VerticalAlignment = VerticalAlignment.Top, Children = { _name, _tagline } };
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
        return band;
    }

    /// <summary>The row: logo, the texts, the state and the action at the right.</summary>
    private Grid BuildRow()
    {
        _tileTexts = null;
        _logo.Size = RowLogoSize;
        _logo.Margin = new Thickness(0, 0, 16, 0);
        _logo.HorizontalAlignment = HorizontalAlignment.Left;
        _logo.VerticalAlignment = VerticalAlignment.Center;
        _logo.Classes.Remove("tile-logo");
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
        _badge.HorizontalAlignment = HorizontalAlignment.Left;
        _badge.VerticalAlignment = VerticalAlignment.Center;
        _badge.Margin = new Thickness(16, 0, 16, 0);
        _features.IsOnPicture = false;
        _features.HorizontalAlignment = HorizontalAlignment.Left;
        _features.VerticalAlignment = VerticalAlignment.Center;
        _features.Margin = new Thickness(10, 0, 0, 0);
        _progress.MaxWidth = 360;
        _progress.HorizontalAlignment = HorizontalAlignment.Left;
        _progress.VerticalAlignment = VerticalAlignment.Top;
        _progress.Margin = new Thickness(0, 8, 0, 0);
        _action.HorizontalAlignment = HorizontalAlignment.Right;
        _action.Margin = default;

        // The name takes what it needs (cut when the row is narrow), the chips follow it.
        var nameLine = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), HorizontalAlignment = HorizontalAlignment.Left, Children = { _name, _features } };
        Grid.SetColumn(_features, 1);
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { nameLine, _tagline, _version, _progress } };
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), Children = { _logo, texts, _badge, _action } };
        Grid.SetRow(texts, 0);
        Grid.SetRow(_action, 0);
        Grid.SetColumn(texts, 1);
        Grid.SetColumn(_badge, 2);
        Grid.SetColumn(_action, 3);
        return row;
    }

    /// <summary>The badge of a row always; of a tile only where the state says something (<see cref="ShowsBadge"/>).</summary>
    private void ShowBadge()
    {
        _badge.IsVisible = View == AppsView.List || (Status is { } status && status.State switch
        {
            AppState.Installed => _isStoreTile,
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
        if (_tileTexts is null)
        {
            _tagline.Text = App.Tagline;
            return;
        }

        _tagline.Text = status.IsBusy ? Ui.BusyLine(status) : App.Tagline;
        _tagline.Use(TextBlock.ForegroundProperty, status.IsBusy ? "Mat.AccentText" : "Mat.TextMuted");
        ToolTip.SetTip(_tileTexts, $"{App.Tagline}{Environment.NewLine}{VersionText}");
    }

    private void RaiseMainAction(Avalonia.Interactivity.RoutedEventArgs e)
    {
        e.Handled = true;
        RunMainAction();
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
