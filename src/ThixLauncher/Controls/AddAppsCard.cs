using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using MatDesktop;
using ThixLauncher.Core.Models;

namespace ThixLauncher.Controls;

/// <summary>
/// The last tile (or row) of the library: "Apps hinzufügen" – a click, Enter or a double click opens the store. It is a poster
/// like an app's tile (the same size, the band fills it, the texts at the foot) with a big round plus instead of a logo; the plus
/// turns to the accent under the pointer (TileStyles.axaml).
/// </summary>
public sealed class AddAppsCard : Decorator
{
    /// <summary>The whole sentence: the line of the row, the tool tip of the tile (whose line is short).</summary>
    private const string LongLine = "Alle Thix-Apps im Store – mit einem Klick installiert";

    public AddAppsCard(AppsView view)
    {
        AutomationProperties.SetName(this, "Apps hinzufügen");
        ToolTip.SetTip(this, LongLine);
        ShowView(view);
    }

    public AppsView View { get; private set; }

    public void ShowView(AppsView view)
    {
        View = view;
        var title = new TextBlock { Text = "Apps hinzufügen", FontWeight = FontWeight.SemiBold, FontSize = MatTokens.Type.FsLg, TextTrimming = TextTrimming.CharacterEllipsis };
        if (view == AppsView.Tiles)
        {
            var line = new TextBlock { Text = "Alle Thix-Apps im Store", FontSize = MatTokens.Type.FsSm, TextTrimming = TextTrimming.CharacterEllipsis }
                .Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
            // The plus where an app's logo stands (the picture part of AppCard, the logo a little below its middle).
            var plus = Plus(80, 30);
            plus.Margin = AppCard.LibraryLogoMargin;
            var art = new Panel { Height = AppCard.ArtHeight, Children = { plus } };
            var texts = new StackPanel { Margin = new Thickness(16, 0, 16, 14), Spacing = 1, VerticalAlignment = VerticalAlignment.Top, Children = { title, line } };
            var content = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Children = { art, texts } };
            Grid.SetRow(texts, 1);
            var radius = MatTokens.Size.RadiusLg - 1;
            var ring = new Border { CornerRadius = new CornerRadius(radius), IsHitTestVisible = false };
            ring.Classes.Add("tile-ring");
            var band = new Border { CornerRadius = new CornerRadius(radius), ClipToBounds = true, Child = new Panel { Children = { content, ring } } };
            band.Classes.Add("app-band");
            Child = band;
            return;
        }

        if (view == AppsView.SmallTiles)
        {
            // A small tile like the apps' own: the plus where their logo stands, the short name under it.
            var iconPlus = Plus(52, 22);
            var iconArt = new Panel { Width = 76, Height = 68, HorizontalAlignment = HorizontalAlignment.Center, Children = { iconPlus } };
            var iconName = new TextBlock
            {
                Text = "Hinzufügen",
                FontSize = MatTokens.Type.FsSm,
                FontWeight = FontWeight.Medium,
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                MaxWidth = AppCard.IconNameWidth,
                TextTrimming = TextTrimming.CharacterEllipsis,
            }.Use(TextBlock.ForegroundProperty, "Mat.AccentText");
            var icon = new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Children = { iconArt, iconName } };
            Child = new Panel { Background = Brushes.Transparent, Children = { icon } }; // the whole small tile takes the click
            return;
        }

        var rowLine = new TextBlock { Text = LongLine, TextWrapping = TextWrapping.Wrap }
            .Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
        var rowPlus = Plus(60, 26);
        rowPlus.Margin = new Thickness(0, 0, 16, 0);
        var rowTexts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title, rowLine } };
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Children = { rowPlus, rowTexts } };
        Grid.SetColumn(rowTexts, 1);
        Child = row;
    }

    /// <summary>A round plus in the tint of the accent (class <c>add-plus</c>: the accent under the pointer).</summary>
    private static Border Plus(double size, double iconSize)
    {
        var plus = new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size / 2),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new MatIcon { Icon = "plus", Size = iconSize, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        plus.Classes.Add("add-plus");
        return plus;
    }
}
