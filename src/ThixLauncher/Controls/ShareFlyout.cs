using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using MatDesktop;
using ThixLauncher.Core.Business;
using ThixLauncher.Core.Models;

namespace ThixLauncher.Controls;

/// <summary>
/// "Teilen": the link to an app's page on the website (thixapps.de/apps/&lt;short name&gt;, <see cref="StoreService.WebPageUrl"/>) in a
/// small flyout – the address to select, "Link kopieren" (the clipboard) and "Im Browser öffnen". When it opens it asks the website
/// whether the page is there for everybody (<see cref="StoreService.CheckWebPageAsync"/>, on a worker): a page the store hides from
/// visitors (KommasKorrektus, only for granted accounts) is not offered – a link to it would end in "not found"; without a
/// connection the link is offered with that hint. Opened from the app's page, the store's big app, a store tile's link chip and a library card's right click.
/// Only for an app with a page (never a personal one).
/// </summary>
public sealed class ShareFlyout : Flyout
{
    private const double ContentWidth = 360;

    private readonly ThixApp _app;
    private readonly TextBox _address;
    private readonly TextBlock _hint;
    private readonly Button _copy;
    private readonly IconLabel _copyLabel;
    private readonly Button _open;
    private CancellationTokenSource? _checking;

    public ShareFlyout(ThixApp app)
    {
        _app = app;
        Url = StoreService.WebPageUrl(app) ?? throw new ArgumentException($"{app.Name} has no page on the website.", nameof(app));
        Placement = PlacementMode.BottomEdgeAlignedLeft;

        var title = new TextBlock { Text = $"{app.Name} teilen", FontWeight = FontWeight.SemiBold, FontSize = MatTokens.Type.FsLg };
        _address = new TextBox { Text = Url, IsReadOnly = true, Width = ContentWidth };
        AutomationProperties.SetName(_address, $"Link zur Seite von {app.Name}");
        _hint = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = ContentWidth, FontSize = MatTokens.Type.FsSm }
            .Use(TextBlock.ForegroundProperty, "Mat.TextMuted");

        _copyLabel = new IconLabel { Icon = "copy", Text = "Link kopieren" };
        _copy = new Button { Content = _copyLabel, Theme = Ui.Theme("MatButton.Primary") };
        _copy.Click += async (_, _) => await CopyAsync();
        _open = new Button { Content = new IconLabel { Icon = "external", Text = "Im Browser öffnen" } };
        _open.Click += (_, _) =>
        {
            Ui.OpenExternal(Url);
            Hide();
        };

        Content = new StackPanel
        {
            Spacing = 10,
            Margin = new Thickness(4),
            Children =
            {
                title,
                _address,
                _hint,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _copy, _open } },
            },
        };

        Opened += (_, _) => _ = CheckAsync();
        Closed += (_, _) => _checking?.Cancel();
    }

    /// <summary>The address shared: the app's page on the website.</summary>
    public string Url { get; }

    /// <summary>What the website said (None until asked).</summary>
    public WebPageState State { get; private set; } = WebPageState.None;

    /// <summary>The sentence under the address (tests).</summary>
    public string HintText => _hint.Text ?? "";

    /// <summary>The words of the copy button ("Link kopieren", "Kopiert"; tests).</summary>
    public string CopyText => _copyLabel.Text;

    /// <summary>"Im Browser öffnen" (tests).</summary>
    internal Button OpenButton => _open;

    /// <summary>The link can be copied and opened (not while the page is hidden from visitors).</summary>
    public bool CanShare => _copy.IsEnabled && _open.IsEnabled;

    /// <summary>Asks the website (also called when the flyout opens) and shows what it said.</summary>
    internal async Task CheckAsync()
    {
        _checking?.Cancel();
        var checking = _checking = new CancellationTokenSource();
        _copyLabel.Text = "Link kopieren";
        _copyLabel.Icon = "copy";
        _hint.Text = "Wird auf thixapps.de geprüft …";
        var state = await StoreService.CheckWebPageAsync(_app, checking.Token);
        if (checking.IsCancellationRequested)
        {
            return;
        }

        State = state;
        var canShare = state != WebPageState.NotPublic;
        // The address stays enabled (it is read-only): the flyout keeps an element to focus, so Escape still reaches the flyout
        // and not the main window (a focused control that is disabled hands the focus back to the window, whose Escape goes back or hides it).
        if (!canShare && (_copy.IsFocused || _open.IsFocused))
        {
            _address.Focus();
        }

        _copy.IsEnabled = _open.IsEnabled = canShare;
        _hint.Text = state switch
        {
            WebPageState.Public => $"Die Seite von {_app.Name} auf thixapps.de – jeder kann sie öffnen.",
            WebPageState.NotPublic => $"{_app.Name} hat keine öffentliche Seite: der Store zeigt die App nur den Konten, für die sie freigegeben ist.",
            _ => "thixapps.de ist gerade nicht erreichbar – der Link gilt, sobald die Seite wieder da ist.",
        };
    }

    /// <summary>Puts the link on the clipboard of the window the flyout belongs to; the button says "Kopiert".</summary>
    internal async Task CopyAsync()
    {
        if (TopLevel.GetTopLevel(Target)?.Clipboard is not { } clipboard)
        {
            return;
        }

        await clipboard.SetTextAsync(Url);
        _copyLabel.Text = "Kopiert";
        _copyLabel.Icon = "check";
    }
}
