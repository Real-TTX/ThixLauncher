using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using MatDesktop;

namespace ThixLauncher.Controls;

/// <summary>
/// The logo of an app of the catalog at a size (its own tile, Assets/apps/&lt;id&gt;.png). An app without a logo gets a tile in
/// the accent tint with its icon of the sprite. Several on one page are independent (no shared state).
/// </summary>
public sealed class AppLogo : Decorator
{
    public static readonly StyledProperty<string?> AppIdProperty = AvaloniaProperty.Register<AppLogo, string?>(nameof(AppId));

    public static readonly StyledProperty<string?> FallbackIconProperty = AvaloniaProperty.Register<AppLogo, string?>(nameof(FallbackIcon), "apps");

    public static readonly StyledProperty<double> SizeProperty = AvaloniaProperty.Register<AppLogo, double>(nameof(Size), 56);

    static AppLogo()
    {
        AppIdProperty.Changed.AddClassHandler<AppLogo>((logo, _) => logo.Refresh());
        FallbackIconProperty.Changed.AddClassHandler<AppLogo>((logo, _) => logo.Refresh());
        SizeProperty.Changed.AddClassHandler<AppLogo>((logo, _) => logo.Refresh());
    }

    public AppLogo()
    {
        VerticalAlignment = VerticalAlignment.Center;
        Refresh();
    }

    /// <summary>The id of the app in the catalog ("thixclip").</summary>
    public string? AppId
    {
        get => GetValue(AppIdProperty);
        set => SetValue(AppIdProperty, value);
    }

    /// <summary>The icon of the sprite when the app has no logo.</summary>
    public string? FallbackIcon
    {
        get => GetValue(FallbackIconProperty);
        set => SetValue(FallbackIconProperty, value);
    }

    public double Size
    {
        get => GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    /// <summary>The logo is a picture (not the tile with the icon) – tests.</summary>
    public bool ShowsPicture => Child is Image;

    private void Refresh()
    {
        Width = Height = Size;
        if ((AppId is null ? null : Ui.AppLogo(AppId)) is { } logo)
        {
            ShowPicture(logo);
            return;
        }

        // An icon the sprite does not know (a personal app may name any) is the tile with "apps".
        var icon = FallbackIcon is { Length: > 0 } name && MatIcon.Find(name) is not null ? name : "apps";
        Child = new Border
        {
            CornerRadius = new CornerRadius(Size * 0.23),
            Child = new MatIcon { Icon = icon, Size = Size * 0.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
                .Use(MatIcon.ForegroundProperty, "Mat.AccentText"),
        }.Use(Border.BackgroundProperty, "Mat.AccentSoft");

        // A personal app: its logo from the store is decoded in the background; until then the icon stands.
        if (AppId is { } appId && Ui.PersonalLogoAsync(appId) is { } loading)
        {
            if (loading.IsCompletedSuccessfully)
            {
                if (loading.Result is { } ready)
                {
                    ShowPicture(ready);
                }

                return;
            }

            _ = ShowWhenLoadedAsync(appId, loading);
        }
    }

    private async Task ShowWhenLoadedAsync(string appId, Task<Avalonia.Media.Imaging.Bitmap?> loading)
    {
        var bitmap = await loading;
        if (bitmap is not null && AppId == appId)
        {
            ShowPicture(bitmap);
        }
    }

    private void ShowPicture(Avalonia.Media.Imaging.Bitmap logo)
    {
        var image = new Image { Source = logo, Width = Size, Height = Size };
        RenderOptions.SetBitmapInterpolationMode(image, Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality);
        Child = image;
    }
}
