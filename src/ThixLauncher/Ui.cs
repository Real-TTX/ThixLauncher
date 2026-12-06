using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using ThixLauncher.Controls;
using ThixLauncher.Core.Infrastructure;
using ThixLauncher.Core.Models;

namespace ThixLauncher;

/// <summary>
/// Small helpers for code-built UI: the app icon and logos, the UI thread, opening addresses, texts of times, sizes and states.
/// Colours, sizes and named looks are MatDesktop's (<c>control.Use(property, "Mat.TextMuted")</c>,
/// <c>control.Themed("MatButton.Primary")</c>), icons are <c>MatIcon</c> with the name of the sprite.
/// </summary>
internal static class Ui
{
    private static readonly Dictionary<string, Bitmap?> AppLogos = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Task<Bitmap?>> PersonalLogos = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Task<Bitmap?>> Pictures = new(StringComparer.OrdinalIgnoreCase);
    private static WindowIcon? _appIcon;
    private static Bitmap? _logo;

    /// <summary>Tests: told when a logo of a personal app is decoded, on the thread that decodes it.</summary>
    internal static Action? LogoDecodeForTests { get; set; }

    // A new catalog may bring new logos: the decoded ones of the personal apps go (the cards with a new logo are rebuilt anyway).
    static Ui() => Core.Business.CatalogService.Changed += (_, _) => Post(PersonalLogos.Clear);

    /// <summary>
    /// The logo of a personal app (the PNG of the store kept by <see cref="Core.Business.CatalogService.LogoFile"/>), decoded in the background
    /// and kept under its id and SHA-256 – never a missing one, so a logo that arrives later is shown. Null when the app has no logo (or is no
    /// personal app). UI thread.
    /// </summary>
    public static Task<Bitmap?>? PersonalLogoAsync(string appId)
    {
        if (Core.Business.CatalogService.LogoSha256(appId) is not { } sha256 || Core.Business.CatalogService.LogoFile(appId) is not { } path)
        {
            return null;
        }

        var key = $"{appId}|{sha256}";
        if (PersonalLogos.TryGetValue(key, out var loading))
        {
            return loading;
        }

        loading = Task.Run(() =>
        {
            LogoDecodeForTests?.Invoke();
            try
            {
                // shared for delete: a new logo of the next catalog may replace the file meanwhile
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                return (Bitmap?)new Bitmap(stream);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
            {
                Log.Warning($"Logo of {appId}: {exception.Message}");
                return null;
            }
        });
        PersonalLogos[key] = loading;
        _ = loading.ContinueWith(done =>
        {
            if (done.Result is null)
            {
                Post(() =>
                {
                    if (PersonalLogos.TryGetValue(key, out var held) && held == done)
                    {
                        PersonalLogos.Remove(key);
                    }
                });
            }
        }, TaskScheduler.Default);
        return loading;
    }

    /// <summary>The icon of every window of ThixLauncher (the task bar, Alt+Tab): MatThemeOptions.Icon gives it to every MatWindow.</summary>
    public static WindowIcon AppIcon => _appIcon ??= new WindowIcon(AssetLoader.Open(new Uri("avares://ThixLauncher/Assets/thixlauncher.ico")));

    /// <summary>The logo (the mark of the launcher), for the title bar and the header of the setup.</summary>
    public static Bitmap Logo => _logo ??= new Bitmap(AssetLoader.Open(new Uri("avares://ThixLauncher/Assets/logo-256.png")));

    /// <summary>The logo of an app of the catalog (Assets/apps/&lt;id&gt;.png), or null when there is none.</summary>
    public static Bitmap? AppLogo(string appId)
    {
        if (AppLogos.TryGetValue(appId, out var cached))
        {
            return cached;
        }

        var uri = new Uri($"avares://ThixLauncher/Assets/apps/{appId}.png");
        var logo = AssetLoader.Exists(uri) ? new Bitmap(AssetLoader.Open(uri)) : null;
        AppLogos[appId] = logo;
        return logo;
    }

    /// <summary>
    /// A picture of the store (a file <see cref="Core.Business.StoreService"/> keeps), decoded in the background to
    /// <paramref name="width"/> pixels; kept while the file is unchanged. Null when the file is no picture.
    /// </summary>
    public static Task<Bitmap?> PictureAsync(string path, int width)
    {
        var key = $"{path}|{width}|{File.GetLastWriteTimeUtc(path).Ticks}";
        if (!Pictures.TryGetValue(key, out var picture))
        {
            picture = Task.Run(() =>
            {
                try
                {
                    using var stream = File.OpenRead(path);
                    return (Bitmap?)Bitmap.DecodeToWidth(stream, width, BitmapInterpolationMode.HighQuality);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
                {
                    Log.Warning($"Picture {path}: {exception.Message}");
                    return null;
                }
            });
            Pictures[key] = picture;
        }

        return picture;
    }

    /// <summary>
    /// A named look of MatDesktop (a control theme such as "MatButton.Primary" or "MatCardRow") for an object initializer;
    /// anywhere else <c>control.Themed(key)</c>. A control theme is the same in light and dark.
    /// </summary>
    public static ControlTheme Theme(string key) =>
        Application.Current!.TryGetResource(key, null, out var value) && value is ControlTheme theme
            ? theme
            : throw new InvalidOperationException($"The control theme {key} is missing (MatDesktop/Themes/Controls.axaml).");

    /// <summary>Runs the action on the UI thread (events of the business layer come from any thread).</summary>
    public static void Post(Action action) => Dispatcher.UIThread.Post(action);

    /// <summary>The window that hosts a control (null while it is not shown).</summary>
    public static Window? WindowOf(Control control) => TopLevel.GetTopLevel(control) as Window;

    /// <summary>Whether a control can be seen now: shown on its page, the page in a window that is open and not minimised.</summary>
    public static bool IsOnScreen(Control control) =>
        control.IsEffectivelyVisible && WindowOf(control) is { IsVisible: true } window && window.WindowState != WindowState.Minimized;

    /// <summary>
    /// The outcome of an action on an app in the InfoBar of the page it was started on, scrolled into view – and when that page is no
    /// longer on the screen (another page was opened or the window went to the tray while the app installed) as a notification too
    /// (<paramref name="title"/>: <see cref="AppActions.OutcomeTitle"/>): an install never ends without a word the user can see.
    /// </summary>
    public static void ShowOutcome(InfoBar bar, string title, string message, InfoSeverity severity)
    {
        bar.Show(message, severity);
        if (IsOnScreen(bar))
        {
            Dispatcher.UIThread.Post(() => bar.BringIntoView(), DispatcherPriority.Loaded);
            return;
        }

        Log.Info($"Shown as a notification, its page is not on the screen: {title}");
        (Application.Current as App)?.Notify(title, message, isWarning: severity is InfoSeverity.Error or InfoSeverity.Warning);
    }

    /// <summary>Ctrl on Windows, Cmd on macOS: the modifier of the app's own shortcuts.</summary>
    public static KeyModifiersName CommandKey => OperatingSystem.IsMacOS() ? new("⌘", Avalonia.Input.KeyModifiers.Meta) : new("Strg", Avalonia.Input.KeyModifiers.Control);

    /// <summary>Tests and snapshots never open a browser: they get the address instead.</summary>
    internal static Action<string>? OpenExternalForTests { get; set; }

    /// <summary>Opens a web address or a folder with the program the system uses for it (browser, Explorer, Finder).</summary>
    public static void OpenExternal(string pathOrUrl)
    {
        if (OpenExternalForTests is { } open)
        {
            open(pathOrUrl);
            return;
        }

        try
        {
            var startInfo = OperatingSystem.IsMacOS()
                ? new System.Diagnostics.ProcessStartInfo("open") { ArgumentList = { pathOrUrl }, UseShellExecute = false }
                : OperatingSystem.IsLinux()
                    ? new System.Diagnostics.ProcessStartInfo("xdg-open") { ArgumentList = { pathOrUrl }, UseShellExecute = false }
                    : new System.Diagnostics.ProcessStartInfo(pathOrUrl) { UseShellExecute = true };
            System.Diagnostics.Process.Start(startInfo)?.Dispose();
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Warning($"Could not open {pathOrUrl}: {exception.Message}");
        }
    }

    /// <summary>"Heute, 13:47", "Gestern, 09:12" or "12.11.2026, 13:47".</summary>
    public static string FormatDateTime(DateTimeOffset value)
    {
        var local = value.ToLocalTime();
        if (local.Date == AppClock.Today)
        {
            return $"Heute, {local:HH:mm}";
        }

        return local.Date == AppClock.Today.AddDays(-1) ? $"Gestern, {local:HH:mm}" : local.ToString("dd.MM.yyyy, HH:mm");
    }

    /// <summary>"12.11.2026".</summary>
    public static string FormatDate(DateTimeOffset value) => value.ToLocalTime().ToString("dd.MM.yyyy");

    public static string FormatBytes(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0} KB",
        _ => $"{bytes / 1024.0 / 1024.0:0.0} MB",
    };

    /// <summary>The state of an app in words ("Installiert", "Update verfügbar", "Nicht mehr freigegeben" …).</summary>
    public static string StateText(AppStatus status) => status.State switch
    {
        AppState.Installing => "Wird installiert …",
        AppState.Updating => "Wird aktualisiert …",
        AppState.Removing => "Wird entfernt …",
        _ when IsNoLongerGranted(status) => "Nicht mehr freigegeben",
        AppState.UpdateAvailable => "Update verfügbar",
        AppState.Installed => "Installiert",
        _ when status.Latest is null => "Nicht verfügbar",
        _ => "Nicht installiert",
    };

    /// <summary>A personal app the account no longer has (it stays, without updates): its badge says so everywhere, also in the library.</summary>
    public static bool IsNoLongerGranted(AppStatus status) => status.Access == AppAccess.NoLongerGranted && !status.IsBusy;

    /// <summary>The look of the state: the brush of its badge and its text (MatDesktop's state colours).</summary>
    public static (string Background, string Foreground) StateColors(AppStatus status) => status.State switch
    {
        _ when IsNoLongerGranted(status) => ("Mat.WarningBg", "Mat.WarningText"),
        AppState.UpdateAvailable => ("Mat.WarningBg", "Mat.WarningText"),
        AppState.Installed => ("Mat.SuccessBg", "Mat.SuccessText"),
        AppState.Installing or AppState.Updating or AppState.Removing => ("Mat.InfoBg", "Mat.InfoText"),
        _ => ("Mat.Surface3", "Mat.TextMuted"),
    };

    /// <summary>The colour of the state as a dot (the badge on a tile's picture): amber, green, blue, else grey.</summary>
    public static string StateDotColor(AppStatus status) => status.State switch
    {
        _ when IsNoLongerGranted(status) => "Mat.Warning",
        AppState.UpdateAvailable => "Mat.Warning",
        AppState.Installed => "Mat.Success",
        AppState.Installing or AppState.Updating or AppState.Removing => "Mat.Info",
        _ => "Mat.TextFaint",
    };

    /// <summary>
    /// What a busy app is doing, short, without the words of its badge (the line of a tile, under the badge "Wird installiert"):
    /// the step with its share ("Herunterladen · 42 %"), a step of its own ("Paket entpacken", "Das Setup von ThixNote ist
    /// geöffnet …"); a step that only repeats the state ("ThixNote wird installiert") gives way to the versions ("0.1.9 → 0.1.12",
    /// "Version 1.1.1 · 12 MB").
    /// </summary>
    public static string BusyLine(AppStatus status) => status.Progress switch
    {
        { Fraction: { } fraction } progress => $"{progress.Step} · {fraction * 100:0} %",
        { Step.Length: > 0 } progress when !progress.Step.StartsWith($"{status.App.Name} wird ", StringComparison.Ordinal) => progress.Step,
        _ => ShortVersionLine(status),
    };

    /// <summary>The state on a tile's picture: the words of <see cref="StateText"/> without the trailing "…" (a short pill would read as cut off).</summary>
    public static string StateTextOnPicture(AppStatus status) => StateText(status).TrimEnd('…', ' ');

    /// <summary>
    /// The line under the name: "Installiert: 0.1.9 · Neu: 0.1.12" and the like. While an action runs it keeps the version: the
    /// state badge and the progress bar say what happens.
    /// </summary>
    public static string VersionLine(AppStatus status)
    {
        var installed = status.Installed?.VersionText;
        var latest = status.Latest?.Version.Text;
        return status.State switch
        {
            AppState.UpdateAvailable or AppState.Updating when installed is not null && latest is not null => $"Installiert: {installed} · Neu: {latest}",
            AppState.Installed or AppState.Removing or AppState.Updating => installed is null ? "Installiert" : $"Version {installed}",
            _ when latest is not null => $"Version {latest}" + (status.Latest!.Size is { } size ? $" · {FormatBytes(size)}" : ""),
            _ when status.FeedError is not null => status.FeedError,
            _ => "Für dieses System gibt es noch keinen Build.",
        };
    }

    /// <summary>The short line of a tile: "0.1.9 → 0.1.12", "Version 1.1.1 · 12 MB" (the versions without their build date).</summary>
    public static string ShortVersionLine(AppStatus status)
    {
        var installed = WithoutDate(status.Installed?.VersionText);
        var latest = WithoutDate(status.Latest?.Version.Text);
        if (installed is null && latest is null)
        {
            return VersionLine(status);
        }

        return status.State switch
        {
            AppState.UpdateAvailable or AppState.Updating when installed is not null && latest is not null => $"{installed} → {latest}",
            AppState.Installed or AppState.Removing or AppState.Updating => installed is null ? "Installiert" : $"Version {installed}",
            _ when latest is null => VersionLine(status),
            _ => $"Version {latest}" + (status.Latest!.Size is { } size ? $" · {FormatBytes(size)}" : ""),
        };
    }

    /// <summary>A version without its build date: "0.1.12-20261115" → "0.1.12" (the badge of a tile); "" for none.</summary>
    public static string ShortVersion(string? version) => WithoutDate(version) ?? "";

    /// <summary>"0.1.12-20261115" → "0.1.12", "nightly-43-20261116" → "nightly-43".</summary>
    private static string? WithoutDate(string? version) =>
        version is { Length: > 9 } && version[^9] == '-' && version[^8..].All(char.IsAsciiDigit) ? version[..^9] : version;
}

/// <summary>The name and the modifier of the command key of the platform.</summary>
internal sealed record KeyModifiersName(string Name, Avalonia.Input.KeyModifiers Modifier);
