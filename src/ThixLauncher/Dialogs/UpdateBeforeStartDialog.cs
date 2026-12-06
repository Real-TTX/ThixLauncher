using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using MatDesktop;
using ThixLauncher.Controls;
using ThixLauncher.Core.Business;
using ThixLauncher.Core.Models;

namespace ThixLauncher.Dialogs;

/// <summary>What the user chose before starting an app whose update waits.</summary>
public enum UpdateBeforeStartChoice
{
    /// <summary>Nothing: the app does not start (Abbrechen, Esc, the window closed).</summary>
    Cancel,

    /// <summary>"Aktualisieren und starten": the update first, then the new version starts.</summary>
    UpdateAndStart,

    /// <summary>"Ohne Update starten": the installed version starts, the update keeps waiting.</summary>
    StartWithoutUpdate,
}

/// <summary>
/// The question before starting an installed app whose update waits (<see cref="AppActions.StartAsync"/>): the app's logo, the versions,
/// "Aktualisieren und starten" (the default), "Ohne Update starten", "Abbrechen" (Esc) – from positive to negative – and "Nicht mehr
/// fragen" (not under LockConfiguration; on again in Einstellungen › Apps).
/// </summary>
public sealed class UpdateBeforeStartDialog : MatWindow
{
    private readonly CheckBox _dontAskAgain;
    private readonly Button _update;
    private readonly Button _startNow;

    private UpdateBeforeStartDialog(AppStatus status)
    {
        var app = status.App;
        Title = $"Update für {app.Name}";
        Width = 630; // the three buttons in one row
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        this.Use(BackgroundProperty, "Mat.Surface");

        var latest = Ui.ShortVersion(status.Latest?.Version.Text) is { Length: > 0 } version ? version : status.Latest?.Version.Text;
        var installed = Ui.ShortVersion(status.Installed?.VersionText) is { Length: > 0 } current ? current : status.Installed?.VersionText;
        MessageText = $"{app.Name} {latest} ist bereit, installiert ist {installed}. Möchtest du vor dem Start aktualisieren?"
                      + (app.InstallsQuietly ? "" : " Dabei öffnet sich das Setup der App.");

        _update = new Button
        {
            Content = new IconLabel { Icon = "download", Text = "Aktualisieren und starten" },
            IsDefault = true,
            Theme = Ui.Theme("MatButton.Primary"),
        };
        _update.Click += (_, _) => Choose(UpdateBeforeStartChoice.UpdateAndStart);
        _startNow = new Button { Content = new IconLabel { Icon = "play", Text = "Ohne Update starten" } };
        _startNow.Click += (_, _) => Choose(UpdateBeforeStartChoice.StartWithoutUpdate);
        var cancel = new Button { Content = new IconLabel { Icon = "x", Text = "Abbrechen" }, IsCancel = true };
        cancel.Click += (_, _) => Choose(UpdateBeforeStartChoice.Cancel);

        _dontAskAgain = new CheckBox
        {
            Content = "Nicht mehr fragen",
            IsVisible = !AccessPolicy.IsConfigurationLocked,
            Margin = new Thickness(0, 0, 0, 18),
        };
        ToolTip.SetTip(_dontAskAgain, "Wieder einschalten: Einstellungen › Apps › Vor dem Start nach Updates fragen");

        var heading = new TextBlock
        {
            Text = $"Update für {app.Name} verfügbar",
            FontSize = MatTokens.Type.FsLg,
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var logo = new AppLogo { AppId = app.Id, FallbackIcon = app.Icon, Size = 40 };
        AutomationProperties.SetName(logo, app.Name);
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12), Children = { logo, heading } };
        DockPanel.SetDock(logo, Dock.Left);
        logo.Margin = new Thickness(0, 0, 14, 0);

        var text = new SelectableTextBlock { Text = MessageText, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14) }
            .Use(SelectableTextBlock.ForegroundProperty, "Mat.TextMuted");

        Content = new StackPanel
        {
            Margin = new Thickness(24, 22),
            Children = { head, text, _dontAskAgain, new ActionBar { Children = { _update, _startNow, cancel } } },
        };
        Opened += (_, _) => _update.Focus();
    }

    /// <summary>What was chosen (Cancel until a button was pressed).</summary>
    public UpdateBeforeStartChoice Choice { get; private set; } = UpdateBeforeStartChoice.Cancel;

    /// <summary>"Nicht mehr fragen" was ticked when the user chose to start.</summary>
    public bool DontAskAgain => _dontAskAgain.IsVisible && _dontAskAgain.IsChecked == true;

    /// <summary>The sentence of the dialog (tests, snapshots).</summary>
    public string MessageText { get; }

    /// <summary>"Nicht mehr fragen" (tests).</summary>
    internal CheckBox DontAskAgainBox => _dontAskAgain;

    /// <summary>Presses a button as the user would (tests).</summary>
    internal void Choose(UpdateBeforeStartChoice choice)
    {
        Choice = choice;
        Close();
    }

    /// <summary>The questions open now, one per app (the UI thread only): a second start of the same app brings its question to the front.</summary>
    private static readonly Dictionary<string, UpdateBeforeStartDialog> Asking = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Asks before starting <paramref name="status"/>'s app; on the owner, or – from the tray without the window – as a window of its own.
    /// Null when its question is open already (started from the tray and the window at once): that one comes to the front and answers.
    /// </summary>
    public static async Task<UpdateBeforeStartDialog?> AskAsync(Window? owner, AppStatus status)
    {
        if (Asking.TryGetValue(status.App.Id, out var asking))
        {
            asking.Activate();
            return null;
        }

        var dialog = new UpdateBeforeStartDialog(status);
        Asking[status.App.Id] = dialog;
        try
        {
            await DialogHost.ShowAsync(dialog, owner);
        }
        finally
        {
            Asking.Remove(status.App.Id);
        }

        return dialog;
    }
}
