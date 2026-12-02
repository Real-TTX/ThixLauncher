using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using MatDesktop;
using ThixLauncher.Core.Models;

namespace ThixLauncher.Controls;

/// <summary>
/// The state of an app as a small pill, the words of <see cref="Ui.StateText"/>. On a page it is a tint of the state (installed
/// green, update amber, working blue, else grey). On a picture (<see cref="OnPicture"/>: the band of a tile) it is a solid pill of
/// the card's colour with a dot of the state, so it reads on any cover; a waiting update names its version there ("Update auf
/// 0.1.12": the tile has no version line) and a busy state drops its "…" ("Wird installiert": a small pill would read as cut off). Colours come from MatDesktop's theme and follow light and dark.
/// </summary>
public sealed class StateBadge : Border
{
    private readonly TextBlock _text = new() { FontSize = MatTokens.Type.FsXs, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Ellipse _dot = new() { Width = 7, Height = 7, VerticalAlignment = VerticalAlignment.Center, IsVisible = false, Margin = new Thickness(0, 0, 6, 0) };
    private AppStatus? _status;
    private bool _onPicture;

    public StateBadge()
    {
        Padding = new Thickness(10, 3);
        CornerRadius = new CornerRadius(MatTokens.Size.RadiusPill);
        VerticalAlignment = VerticalAlignment.Center;
        HorizontalAlignment = HorizontalAlignment.Left;
        // A dock panel, not a stack: where the badge must give way (beside the buttons of a tile) its words end in "…".
        DockPanel.SetDock(_dot, Dock.Left);
        Child = new DockPanel { Children = { _dot, _text } };
    }

    /// <summary>The words shown (tests).</summary>
    public string? Text => _text.Text;

    /// <summary>The badge lies on a picture (a tile): a solid pill with a dot of the state instead of a tint.</summary>
    public bool OnPicture
    {
        get => _onPicture;
        set
        {
            _onPicture = value;
            Refresh();
        }
    }

    public void Show(AppStatus status)
    {
        _status = status;
        Refresh();
    }

    private void Refresh()
    {
        if (_status is not { } status)
        {
            return;
        }

        _dot.IsVisible = _onPicture;
        if (_onPicture)
        {
            _text.Text = status.State == AppState.UpdateAvailable && Ui.ShortVersion(status.Latest?.Version.Text) is { Length: > 0 } latest
                ? $"Update auf {latest}"
                : Ui.StateTextOnPicture(status);
            Padding = new Thickness(8, 3, 10, 3);
            BorderThickness = new Thickness(1);
            this.Use(BackgroundProperty, "Mat.Surface");
            this.Use(BorderBrushProperty, "Mat.Border");
            _dot.Use(Shape.FillProperty, Ui.StateDotColor(status));
            _text.Use(TextBlock.ForegroundProperty, "Mat.Text");
            return;
        }

        var (background, foreground) = Ui.StateColors(status);
        _text.Text = Ui.StateText(status);
        Padding = new Thickness(10, 3);
        BorderThickness = default;
        this.Use(BackgroundProperty, background);
        ClearValue(BorderBrushProperty);
        _text.Use(TextBlock.ForegroundProperty, foreground);
    }
}
