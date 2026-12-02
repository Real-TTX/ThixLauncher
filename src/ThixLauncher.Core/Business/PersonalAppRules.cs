using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using MatCloud.Contract;
using ThixLauncher.Core.Infrastructure;
using ThixLauncher.Core.Models;

namespace ThixLauncher.Core.Business;

/// <summary>A personal app as the catalog of the store (or the cache) names it, checked: the app, when it changed, a new logo and its canonical JSON.</summary>
/// <param name="Canonical">The entry as the cache writes it (fixed order, no logo bytes): two entries with the same text are the same app.</param>
internal sealed record PersonalAppEntry(ThixApp App, DateTimeOffset UpdatedAt, byte[]? LogoPng, string Canonical);

/// <summary>
/// The rules for every field of a personal app (docs/PERSONAL-APPS.md §6 – the store checks the same when it saves): a catalog entry that
/// breaks one is dropped alone (a log line with the id and the field, never the text of the description). Also the values the launcher
/// keeps for itself (<see cref="IsReserved"/>) and the collision with an app earlier in the list (<see cref="CollisionWith"/>): a personal app
/// can never take over the detection or the removal of a built-in app or of the launcher. JSON only through <see cref="JsonDocument"/> and
/// <see cref="Utf8JsonWriter"/> (no reflection).
/// </summary>
internal static partial class PersonalAppRules
{
    /// <summary>The most apps of a catalog.</summary>
    public const int MaxApps = 100;

    /// <summary>The largest logo (bytes of the PNG).</summary>
    public const int MaxLogoBytes = 48 * 1024;

    /// <summary>The platforms a package pattern may name.</summary>
    public static readonly IReadOnlyList<string> Platforms = ["win-x64", "osx-arm64", "osx-x64"];

    /// <summary>The words when this computer has no platform of the store (<see cref="StorePlatformOf"/> null, or the store says bad_platform).</summary>
    public const string NoPlatformMessage = StoreApi.NoPlatformMessage;

    /// <summary>
    /// The platform the launcher names to the store (catalog, releases, the signed statement, the package pattern) for a key of
    /// <see cref="UpdateService.PlatformKey"/>: one of <see cref="Platforms"/> as it is; Windows on another processor ("win-arm64") is
    /// "win-x64" – the x64 build runs emulated there, like the launcher itself (it is published for win-x64 only); null for anything else
    /// (no personal apps on that system).
    /// </summary>
    public static string? StorePlatformOf(string platformKey) =>
        Platforms.Contains(platformKey) ? platformKey
        : platformKey.StartsWith("win-", StringComparison.Ordinal) ? "win-x64"
        : null;

    /// <summary>The platform of this computer for the store (<see cref="StorePlatformOf"/>), or null.</summary>
    public static string? StorePlatform { get; } = StorePlatformOf(UpdateService.PlatformKey);

    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static readonly HashSet<string> ReservedIds = new(["thixlauncher", "launcher"], StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> ReservedShortNames = new(["launcher"], StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> ReservedUninstallKeys = new(["ThixLauncher"], StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> ReservedExecutables = new(["ThixLauncher.exe", "ThixLauncherSetup.exe"], StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> ReservedBundleNames = new(["ThixLauncher.app"], StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> ReservedBundleIds = new(["info.schmoldt.thixlauncher"], StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Reads one personal app: of a catalog (<paramref name="fromCache"/> false: "logo" with "sha256" and "png" – "png" may be null only
    /// when <paramref name="knownLogos"/> names that SHA-256) or of the cache (true: "logoSha256"). Null when a rule is broken;
    /// <paramref name="problem"/> then names the field.
    /// </summary>
    public static PersonalAppEntry? Read(JsonElement entry, bool fromCache, IReadOnlyDictionary<string, string>? knownLogos, out string? problem)
    {
        problem = null;
        if (entry.ValueKind != JsonValueKind.Object)
        {
            problem = "entry";
            return null;
        }

        string? failed = null;
        string? Fail(string field)
        {
            failed ??= field;
            return null;
        }

        var id = Text(entry, "id", 2, 32) is { } idText && IdPattern().IsMatch(idText) && !ReservedIds.Contains(idText) ? idText : Fail("id");
        var shortName = Text(entry, "shortName", 1, 30) is { } shortText && ShortNamePattern().IsMatch(shortText) && !ReservedShortNames.Contains(shortText)
            ? shortText
            : Fail("shortName");
        var name = Text(entry, "name", 1, 40) ?? Fail("name");
        var tagline = OptionalText(entry, "tagline", 120, out var taglineOk);
        if (!taglineOk)
        {
            Fail("tagline");
        }

        var description = OptionalText(entry, "description", 2000, out var descriptionOk, allowLineBreaks: true);
        if (!descriptionOk)
        {
            Fail("description");
        }

        var icon = OptionalText(entry, "icon", 40, out var iconOk);
        if (!iconOk || icon is { Length: > 0 } && !IconPattern().IsMatch(icon))
        {
            Fail("icon");
        }

        var patterns = Patterns(entry);
        if (patterns is null)
        {
            Fail("packagePatterns");
        }

        if (entry.TryGetProperty("windowsMsiUpgradeCode", out var msi) && msi.ValueKind != JsonValueKind.Null)
        {
            // personal apps have no Windows Installer family in v1: the store never sends one
            Fail("windowsMsiUpgradeCode");
        }

        var hasWindows = patterns?.ContainsKey("win-x64") == true;
        var hasMac = patterns?.Keys.Any(key => key.StartsWith("osx-", StringComparison.Ordinal)) == true;
        var executable = Identifier(entry, "windowsExecutable", ExecutablePattern(), ReservedExecutables, required: hasWindows, Fail);
        var uninstallKey = Identifier(entry, "windowsUninstallKey", UninstallKeyPattern(), ReservedUninstallKeys, required: hasWindows, Fail);
        var bundleName = Identifier(entry, "macBundleName", BundleNamePattern(), ReservedBundleNames, required: hasMac, Fail);
        var bundleId = Identifier(entry, "macBundleId", BundleIdPattern(), ReservedBundleIds, required: hasMac, Fail);
        var quiet = OptionalText(entry, "windowsQuietInstallArguments", 200, out var quietOk);
        if (!quietOk || quiet is { Length: > 0 } && !QuietArgumentsPattern().IsMatch(quiet))
        {
            Fail("windowsQuietInstallArguments");
        }

        var cloudApp = CloudAppOf(StoreApi.StringOf(entry, "cloudApp"));
        var updatedAt = StoreApi.ParseTime(StoreApi.StringOf(entry, "updatedAt"));
        if (updatedAt is null)
        {
            Fail("updatedAt");
        }

        string? logoSha256 = null;
        byte[]? logoPng = null;
        if (fromCache)
        {
            if (entry.TryGetProperty("logoSha256", out var cached) && cached.ValueKind != JsonValueKind.Null)
            {
                logoSha256 = cached.ValueKind == JsonValueKind.String && StoreApi.IsSha256(cached.GetString()) ? cached.GetString() : Fail("logoSha256");
            }
        }
        else if (!Logo(entry, id, knownLogos, out logoSha256, out logoPng))
        {
            Fail("logo");
        }

        if (failed is not null)
        {
            problem = failed;
            return null;
        }

        var app = new ThixApp
        {
            Id = id!,
            ShortName = shortName!,
            Name = name!,
            Tagline = tagline ?? "",
            Description = description ?? "",
            Icon = icon is { Length: > 0 } ? icon : "apps",
            Repository = "",
            Feed = FeedKind.Store,
            ManifestFileName = null,
            PackagePatterns = patterns!,
            WindowsExecutable = executable ?? "",
            WindowsUninstallKey = uninstallKey ?? "",
            WindowsMsiUpgradeCode = null,
            WindowsQuietInstallArguments = quiet is { Length: > 0 } ? quiet : null,
            MacBundleName = bundleName ?? "",
            MacBundleId = bundleId,
            CloudApp = cloudApp,
            Screenshots = [],
            LogoSha256 = logoSha256,
        };
        return new PersonalAppEntry(app, updatedAt!.Value, logoPng, Canonical(app, updatedAt.Value));
    }

    /// <summary>Writes an entry as the cache keeps it: every field like the catalog, "logoSha256" instead of the logo.</summary>
    public static void Write(Utf8JsonWriter writer, PersonalAppEntry entry)
    {
        var app = entry.App;
        writer.WriteStartObject();
        writer.WriteString("id", app.Id);
        writer.WriteString("shortName", app.ShortName);
        writer.WriteString("name", app.Name);
        writer.WriteString("tagline", app.Tagline);
        writer.WriteString("description", app.Description);
        writer.WriteString("icon", app.Icon);
        WriteOptional(writer, "windowsExecutable", app.WindowsExecutable);
        WriteOptional(writer, "windowsUninstallKey", app.WindowsUninstallKey);
        WriteOptional(writer, "windowsQuietInstallArguments", app.WindowsQuietInstallArguments);
        WriteOptional(writer, "macBundleName", app.MacBundleName);
        WriteOptional(writer, "macBundleId", app.MacBundleId);
        WriteOptional(writer, "cloudApp", app.CloudApp);
        writer.WriteStartObject("packagePatterns");
        foreach (var platform in Platforms.Where(app.PackagePatterns.ContainsKey))
        {
            writer.WriteString(platform, app.PackagePatterns[platform]);
        }

        writer.WriteEndObject();
        WriteOptional(writer, "logoSha256", app.LogoSha256);
        writer.WriteString("updatedAt", entry.UpdatedAt.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", System.Globalization.CultureInfo.InvariantCulture));
        writer.WriteEndObject();
    }

    /// <summary>True when the app names a value the launcher keeps for itself (its id, short name, uninstall key, program, bundle).</summary>
    public static bool IsReserved(ThixApp app) =>
        ReservedIds.Contains(app.Id) || ReservedShortNames.Contains(app.ShortName) || ReservedUninstallKeys.Contains(app.WindowsUninstallKey) ||
        ReservedExecutables.Contains(app.WindowsExecutable) || ReservedBundleNames.Contains(app.MacBundleName) ||
        app.MacBundleId is { } bundleId && ReservedBundleIds.Contains(bundleId);

    /// <summary>
    /// The field in which <paramref name="app"/> names the same value as an app before it (ignoring case): id, short name, uninstall key,
    /// program, bundle name or bundle id; null when it collides with none.
    /// </summary>
    public static string? CollisionWith(ThixApp app, IEnumerable<ThixApp> earlier)
    {
        static bool Same(string? a, string? b) => a is { Length: > 0 } && b is { Length: > 0 } && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        foreach (var other in earlier)
        {
            var field = Same(app.Id, other.Id) ? "id"
                : Same(app.ShortName, other.ShortName) ? "shortName"
                : Same(app.WindowsUninstallKey, other.WindowsUninstallKey) ? "windowsUninstallKey"
                : Same(app.WindowsExecutable, other.WindowsExecutable) ? "windowsExecutable"
                : Same(app.MacBundleName, other.MacBundleName) ? "macBundleName"
                : Same(app.MacBundleId, other.MacBundleId) ? "macBundleId"
                : null;
            if (field is not null)
            {
                return field;
            }
        }

        return null;
    }

    /// <summary>The SHA-256 of bytes (hex, lower-case).</summary>
    public static string Sha256Of(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>A PNG logo: the signature, a square IHDR of 64 … 512 pixels, at most <see cref="MaxLogoBytes"/>.</summary>
    public static bool IsLogo(ReadOnlySpan<byte> png)
    {
        if (png.Length is < 33 or > MaxLogoBytes || !png.StartsWith(PngSignature) || !png.Slice(12, 4).SequenceEqual("IHDR"u8))
        {
            return false;
        }

        var width = BinaryPrimitives.ReadUInt32BigEndian(png.Slice(16, 4));
        var height = BinaryPrimitives.ReadUInt32BigEndian(png.Slice(20, 4));
        return width == height && width is >= 64 and <= 512;
    }

    /// <summary>The cloud app of a personal app, only when MatCloud knows it, it is not the launcher's and no built-in app has it (else none).</summary>
    private static string? CloudAppOf(string? value) =>
        value is { } id && CloudAppPattern().IsMatch(id) && CloudApps.IsKnown(id) && id != CloudApps.Launcher &&
        AppCatalog.Apps.All(app => !string.Equals(app.CloudApp, id, StringComparison.Ordinal))
            ? id
            : null;

    private static string Canonical(ThixApp app, DateTimeOffset updatedAt)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            Write(writer, new PersonalAppEntry(app, updatedAt, null, ""));
        }

        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>A required text: trimmed, <paramref name="min"/> … <paramref name="max"/> characters, no control characters; null when wrong.</summary>
    private static string? Text(JsonElement entry, string name, int min, int max)
    {
        var value = StoreApi.StringOf(entry, name)?.Trim();
        return value is not null && value.Length >= min && value.Length <= max && !value.Any(char.IsControl) ? value : null;
    }

    /// <summary>An optional text (null or missing = null): trimmed, at most <paramref name="max"/>, no control characters (but "\n" where allowed).</summary>
    private static string? OptionalText(JsonElement entry, string name, int max, out bool ok, bool allowLineBreaks = false)
    {
        ok = true;
        if (!entry.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        var text = value.ValueKind == JsonValueKind.String ? value.GetString()!.Trim() : null;
        ok = text is not null && text.Length <= max && !text.Any(c => char.IsControl(c) && !(allowLineBreaks && c == '\n'));
        return ok ? text : null;
    }

    /// <summary>A technical name (program, uninstall key, bundle): its pattern, not reserved, required when a package for its system is named.</summary>
    private static string? Identifier(JsonElement entry, string name, Regex pattern, HashSet<string> reserved, bool required, Func<string, string?> fail)
    {
        var value = OptionalText(entry, name, 100, out var ok);
        if (!ok || value is { Length: > 0 } && (!pattern.IsMatch(value) || reserved.Contains(value)) || required && value is not { Length: > 0 })
        {
            return fail(name);
        }

        return value is { Length: > 0 } ? value : null;
    }

    /// <summary>The package patterns: keys of <see cref="Platforms"/> only, each "^…$" of 3 … 200 characters that compiles; at least one.</summary>
    private static Dictionary<string, string>? Patterns(JsonElement entry)
    {
        if (!entry.TryGetProperty("packagePatterns", out var value) || value.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var patterns = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var property in value.EnumerateObject())
        {
            if (!Platforms.Contains(property.Name) || property.Value.ValueKind != JsonValueKind.String ||
                property.Value.GetString() is not { Length: >= 3 and <= 200 } pattern || !pattern.StartsWith('^') || !pattern.EndsWith('$') ||
                patterns.ContainsKey(property.Name))
            {
                return null;
            }

            try
            {
                _ = new Regex(pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
            }
            catch (ArgumentException)
            {
                return null;
            }

            patterns[property.Name] = pattern;
        }

        return patterns.Count > 0 ? patterns : null;
    }

    /// <summary>The logo of a catalog entry: null, or its SHA-256 with the PNG – or without it when the launcher said it has that one.</summary>
    private static bool Logo(JsonElement entry, string? id, IReadOnlyDictionary<string, string>? knownLogos, out string? sha256, out byte[]? png)
    {
        sha256 = null;
        png = null;
        if (!entry.TryGetProperty("logo", out var logo) || logo.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (logo.ValueKind != JsonValueKind.Object || StoreApi.StringOf(logo, "sha256") is not { } hash || !StoreApi.IsSha256(hash) ||
            !logo.TryGetProperty("png", out var data))
        {
            return false;
        }

        if (data.ValueKind == JsonValueKind.Null)
        {
            // only a logo the launcher has already may come without its bytes
            sha256 = hash;
            return id is not null && knownLogos?.GetValueOrDefault(id) == hash;
        }

        if (data.ValueKind != JsonValueKind.String || data.GetString() is not { Length: <= (MaxLogoBytes + 2) / 3 * 4 } base64)
        {
            return false;
        }

        try
        {
            var bytes = Convert.FromBase64String(base64);
            if (!IsLogo(bytes) || Sha256Of(bytes) != hash)
            {
                return false;
            }

            sha256 = hash;
            png = bytes;
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static void WriteOptional(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is { Length: > 0 })
        {
            writer.WriteString(name, value);
        }
        else
        {
            writer.WriteNull(name);
        }
    }

    [GeneratedRegex("^[a-z0-9]{2,32}$", RegexOptions.CultureInvariant)]
    private static partial Regex IdPattern();

    [GeneratedRegex("^[a-z]{1,30}$", RegexOptions.CultureInvariant)]
    private static partial Regex ShortNamePattern();

    [GeneratedRegex("^[a-z0-9-]{1,40}$", RegexOptions.CultureInvariant)]
    private static partial Regex IconPattern();

    [GeneratedRegex(@"^Thix[A-Za-z0-9]{1,60}\.exe$", RegexOptions.CultureInvariant)]
    private static partial Regex ExecutablePattern();

    [GeneratedRegex("^Thix[A-Za-z0-9]{1,60}$", RegexOptions.CultureInvariant)]
    private static partial Regex UninstallKeyPattern();

    [GeneratedRegex(@"^Thix[A-Za-z0-9]{1,60}\.app$", RegexOptions.CultureInvariant)]
    private static partial Regex BundleNamePattern();

    [GeneratedRegex(@"^(info\.schmoldt|de\.thixapps)\.[a-z0-9]{2,40}$", RegexOptions.CultureInvariant)]
    private static partial Regex BundleIdPattern();

    [GeneratedRegex(@"^(--?|/)[A-Za-z0-9][A-Za-z0-9=._:-]*( (--?|/)[A-Za-z0-9][A-Za-z0-9=._:-]*)*$", RegexOptions.CultureInvariant)]
    private static partial Regex QuietArgumentsPattern();

    [GeneratedRegex("^[a-z]{2,20}$", RegexOptions.CultureInvariant)]
    private static partial Regex CloudAppPattern();
}
