using ThixLauncher.Core.Models;

namespace ThixLauncher.Core.Platform;

/// <summary>The part of the registry a Windows uninstall entry is looked for in.</summary>
internal enum UninstallHive
{
    /// <summary>HKCU: a per-user installation.</summary>
    CurrentUser,

    /// <summary>HKLM: a machine-wide installation.</summary>
    LocalMachine,
}

/// <summary>
/// What the platforms read from an installation, as plain text rules (no system calls, so every platform can test them):
/// the program file of a Windows uninstall entry, the version of a macOS app bundle, and which installation belongs to an app – a
/// personal app only under HKCU, never through Windows Installer, and only as the bundle with its own identifier, which is also the only
/// bundle the launcher ever puts in place or overwrites for it (docs/PERSONAL-APPS.md §7.6). <see cref="WindowsAppSystem"/>,
/// <see cref="MacAppSystem"/> and <see cref="SampleAppSystem"/> ask these same rules.
/// </summary>
internal static class InstallInfo
{
    private static readonly UninstallHive[] PerUserOnly = [UninstallHive.CurrentUser];
    private static readonly UninstallHive[] BothHives = [UninstallHive.CurrentUser, UninstallHive.LocalMachine];

    /// <summary>Where the uninstall entry of <paramref name="app"/> is looked for, in this order: a personal app only under HKCU.</summary>
    public static IReadOnlyList<UninstallHive> UninstallHives(ThixApp app) => app.IsPersonal ? PerUserOnly : BothHives;

    /// <summary>The app is found and installed through Windows Installer (its MSI upgrade code): never a personal app.</summary>
    public static bool UsesWindowsInstaller(ThixApp app) => app.WindowsMsiUpgradeCode.HasValue && !app.IsPersonal;

    /// <summary>
    /// The bundle with this Info.plist (<paramref name="info"/>) is the app's own: every bundle of the right name for a built-in app; for a
    /// personal app only one whose CFBundleIdentifier is its <see cref="ThixApp.MacBundleId"/>.
    /// </summary>
    public static bool IsOwnBundle(ThixApp app, IReadOnlyDictionary<string, string> info) =>
        !app.IsPersonal ||
        app.MacBundleId is { Length: > 0 } bundleId && info.TryGetValue("CFBundleIdentifier", out var identifier) && identifier == bundleId;

    /// <summary>
    /// Before a bundle is put in place: the unpacked one (<paramref name="newInfo"/>) must be the app's own, and on a first install a bundle
    /// already at the target (<paramref name="existingInfo"/>, null: none) too – the launcher never replaces another app unasked. Throws
    /// <see cref="AppSystemException"/>.
    /// </summary>
    public static void CheckBundles(ThixApp app, IReadOnlyDictionary<string, string> newInfo, IReadOnlyDictionary<string, string>? existingInfo)
    {
        if (!IsOwnBundle(app, newInfo))
        {
            throw new AppSystemException($"Das Paket von {app.Name} enthält eine andere App (Bundle-ID passt nicht).");
        }

        if (existingInfo is not null && !IsOwnBundle(app, existingInfo))
        {
            throw new AppSystemException($"Am Ziel liegt schon eine andere App namens {app.MacBundleName}. {app.Name} wird nicht installiert, " +
                                         "damit sie nicht ersetzt wird.");
        }
    }

    /// <summary>The DisplayIcon of an uninstall entry ("C:\…\ThixClip.exe,0" or "\"C:\…\ThixNote.exe\"") → the path of the file.</summary>
    public static string? DisplayIconPath(string? displayIcon)
    {
        var value = displayIcon?.Trim();
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        var comma = value.LastIndexOf(',');
        if (comma > 0 && int.TryParse(value[(comma + 1)..], out _))
        {
            value = value[..comma];
        }

        return value.Trim().Trim('"');
    }

    /// <summary>The version a bundle shows: "ThixClip 0.1.9-20261115" (CFBundleGetInfoString) or CFBundleShortVersionString.</summary>
    public static string? BundleVersion(ThixApp app, IReadOnlyDictionary<string, string> info)
    {
        var prefix = app.Name + " ";
        if (info.TryGetValue("CFBundleGetInfoString", out var infoString) && infoString.StartsWith(prefix, StringComparison.Ordinal) &&
            AppVersion.Parse(infoString[prefix.Length..]) is not null)
        {
            return infoString[prefix.Length..];
        }

        return info.GetValueOrDefault("CFBundleShortVersionString");
    }
}
