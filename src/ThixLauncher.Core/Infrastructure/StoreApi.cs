using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ThixLauncher.Core.Models;

namespace ThixLauncher.Core.Infrastructure;

/// <summary>
/// The answer of the store to "/release" (docs/PERSONAL-APPS.md §5.3), its form checked: the version of the channel, the package with its
/// size, SHA-256 (lower-case) and the signature of the CI, and – only when asked for a download – the short-lived address. Whether the
/// file fits the app and the signature is valid is checked by <see cref="ReleaseFeed"/>.
/// </summary>
internal sealed record StoreRelease(
    string App,
    string Version,
    int BuildNumber,
    string Channel,
    DateTimeOffset? PublishedAt,
    string FileName,
    long Size,
    string Sha256,
    string? Signature,
    string? SignatureKey,
    string? Url,
    DateTimeOffset? UrlExpiresAt,
    InstallerConfig? Installer);

/// <summary>
/// The store of the Thix apps on thixapps.de for personal apps (docs/PERSONAL-APPS.md §5.3): the list of the MatClouds it trusts
/// (<see cref="IssuersAsync"/>, SHA-256 only), the catalog of the signed-in account (<see cref="CatalogAsync"/>) and the newest build of a
/// personal app (<see cref="ReleaseAsync"/>), each with the ticket of MatCloud in the JSON body – plus the download of a personal package
/// from its signed address (<see cref="DownloadAsync"/>). One client of its own that never follows a redirect (a ticket never goes after
/// one), never decompresses and never sends an Authorization header. JSON is read with <see cref="JsonDocument"/> and written with
/// <see cref="Utf8JsonWriter"/> (no reflection under trimming), the block "installer" by hand and checked (<see cref="ReadInstaller"/>). Only the business
/// layer uses this class; tests answer with <see cref="HandlerForTests"/> (<see cref="SampleStore"/>).
/// </summary>
internal static partial class StoreApi
{
    /// <summary>The store (compiled in).</summary>
    public const string DefaultBaseUrl = "https://thixapps.de";

    /// <summary>
    /// Only to try the launcher against a local MatCMS: https://localhost[:port] or https://127.0.0.1[:port], nothing else. Never plain http: the
    /// real ticket of MatCloud goes there, and any other user of the computer could listen on a loopback port first – over TLS the certificate
    /// (e.g. the development certificate of .NET) must be one this user trusts.
    /// </summary>
    public const string UrlVariable = "THIXLAUNCHER_STORE_URL";

    public const string IssuersPath = "/thix-store/api/v1/issuers";
    public const string CatalogPath = "/thix-store/api/v1/catalog";
    public const string ReleasePath = "/thix-store/api/v1/release";
    public const string PublicPath = "/thix-store/api/v1/public";

    /// <summary>The most ids "hidden" may name (more are left out).</summary>
    public const int MaxHidden = 500;

    /// <summary>A catalog larger than this is no catalog (100 apps with a logo of 48 KB each fit easily).</summary>
    public const int MaxCatalogBytes = 8 * 1024 * 1024;

    /// <summary>The largest package of a personal app (1 GiB).</summary>
    public const long MaxPackageBytes = 1024L * 1024 * 1024;

    /// <summary>The only hosts a signed download address of GitHub may name.</summary>
    public static readonly IReadOnlyList<string> DownloadHosts = ["release-assets.githubusercontent.com", "objects.githubusercontent.com"];

    /// <summary>The words when the store knows no platform of this computer (400 bad_platform, or none to send).</summary>
    public const string NoPlatformMessage = "Persönliche Apps gibt es für dieses System nicht.";

    /// <summary>The most file types the block "installer" of a personal app may name.</summary>
    public const int MaxFileTypes = 32;

    private const int MaxSmallAnswerBytes = 1024 * 1024;

    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);

    private static readonly Lazy<HttpClient> SharedClient = new(() => CreateClient(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.None,
    }));

    private static HttpMessageHandler? _handlerForTests;
    private static HttpClient? _testClient;

    /// <summary>The address of the store: <see cref="DefaultBaseUrl"/>, or a local one from <see cref="UrlVariable"/>.</summary>
    public static string BaseUrl { get; } = ReadBaseUrl(Environment.GetEnvironmentVariable(UrlVariable));

    /// <summary>Tests answer every request themselves (<see cref="SampleStore"/>); null = the network again.</summary>
    internal static HttpMessageHandler? HandlerForTests
    {
        get => _handlerForTests;
        set
        {
            _handlerForTests = value;
            _testClient = value is null ? null : CreateClient(value);
        }
    }

    private static HttpClient Http => _testClient ?? SharedClient.Value;

    /// <summary>The address of the store from <see cref="UrlVariable"/>: only a loopback address over https is taken, anything else is the real store.</summary>
    internal static string ReadBaseUrl(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || !Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || uri.Host is not ("localhost" or "127.0.0.1") || uri.UserInfo.Length > 0 ||
            uri.AbsolutePath != "/" || uri.Query.Length > 0 || uri.Fragment.Length > 0)
        {
            return DefaultBaseUrl;
        }

        return uri.GetLeftPart(UriPartial.Authority);
    }

    /// <summary>
    /// The MatClouds the store trusts, as SHA-256 of their addresses (hex, lower-case). Asks nothing personal. Throws
    /// <see cref="StoreAnswerException"/> when the store does not answer properly.
    /// </summary>
    public static async Task<IReadOnlySet<string>> IssuersAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, BaseUrl + IssuersPath);
        using var document = await SendAsync(request, MaxSmallAnswerBytes, cancellationToken);
        if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("issuers", out var list) ||
            list.ValueKind != JsonValueKind.Array)
        {
            throw Invalid();
        }

        return list.EnumerateArray()
            .Where(item => item.ValueKind == JsonValueKind.String)
            .Select(item => item.GetString()!)
            .Where(IsSha256)
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// The built-in apps the store does not want offered on <paramref name="platform"/> to a launcher WITHOUT sign-in (docs/PERSONAL-APPS.md
    /// §12): a GET without ticket – nothing personal in it. Throws <see cref="StoreAnswerException"/> (also for an answer of the wrong form).
    /// </summary>
    public static async Task<IReadOnlySet<string>> PublicHiddenAsync(string platform, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, BaseUrl + PublicPath + "?platform=" + Uri.EscapeDataString(platform));
        using var document = await SendAsync(request, MaxSmallAnswerBytes, cancellationToken);
        return document.RootElement.ValueKind == JsonValueKind.Object && ReadHidden(document.RootElement) is { } hidden ? hidden : throw Invalid();
    }

    /// <summary>
    /// "hidden" of an answer (§12): the ids of the built-in apps not to offer – each of the form of an id, at most <see cref="MaxHidden"/>, other
    /// strings left out. Without the field (a store before §12) nothing is hidden; a field that is not a list of strings is null (the answer
    /// has the wrong form).
    /// </summary>
    internal static IReadOnlySet<string>? ReadHidden(JsonElement root)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        if (!root.TryGetProperty("hidden", out var list))
        {
            return ids;
        }

        if (list.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var item in list.EnumerateArray().Take(MaxHidden))
        {
            if (item.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            if (item.GetString() is { } id && HiddenIdPattern().IsMatch(id))
            {
                ids.Add(id);
            }
        }

        return ids;
    }

    /// <summary>
    /// The catalog of the account of <paramref name="ticket"/> for <paramref name="platform"/> as the store sent it (the caller checks every
    /// entry and disposes the document). <paramref name="knownLogos"/>: id → SHA-256 of the logos the launcher has already (the store leaves
    /// those out). Throws <see cref="StoreAnswerException"/>.
    /// </summary>
    public static async Task<JsonDocument> CatalogAsync(string ticket, string platform, string launcherVersion,
        IReadOnlyDictionary<string, string> knownLogos, CancellationToken cancellationToken)
    {
        var body = Json(writer =>
        {
            writer.WriteString("ticket", ticket);
            writer.WriteString("platform", platform);
            writer.WriteString("launcherVersion", launcherVersion);
            writer.WriteStartObject("knownLogos");
            foreach (var (id, sha256) in knownLogos.Take(100))
            {
                writer.WriteString(id, sha256);
            }

            writer.WriteEndObject();
        });
        using var request = new HttpRequestMessage(HttpMethod.Post, BaseUrl + CatalogPath) { Content = body };
        return await SendAsync(request, MaxCatalogBytes, cancellationToken);
    }

    /// <summary>
    /// The newest build of a personal app in a channel for a platform; null when the store says there is none (no_build).
    /// <paramref name="download"/>: the store also fetches the short-lived address (only right before a download). Throws
    /// <see cref="StoreAnswerException"/> for every other error and for an answer of the wrong form.
    /// </summary>
    public static async Task<StoreRelease?> ReleaseAsync(string appId, string channel, string platform, string ticket, bool download,
        CancellationToken cancellationToken)
    {
        var body = Json(writer =>
        {
            writer.WriteString("ticket", ticket);
            writer.WriteString("app", appId);
            writer.WriteString("platform", platform);
            writer.WriteString("channel", channel);
            writer.WriteString("launcherVersion", AppInfo.Version);
            writer.WriteBoolean("download", download);
        });
        using var request = new HttpRequestMessage(HttpMethod.Post, BaseUrl + ReleasePath) { Content = body };
        JsonDocument document;
        try
        {
            document = await SendAsync(request, MaxSmallAnswerBytes, cancellationToken);
        }
        catch (StoreAnswerException exception) when (exception is { Status: 404, Code: "no_build" })
        {
            return null;
        }

        using (document)
        {
            return ReadRelease(document.RootElement, appId, channel, download);
        }
    }

    /// <summary>
    /// Downloads a personal package from its signed address into <paramref name="targetFile"/>: the address is checked again (https, port
    /// 443, no user info, one of <see cref="DownloadHosts"/>), nothing is followed, nothing decompressed, no Authorization sent; more than
    /// <paramref name="size"/> bytes (announced or arriving) end it, then the SHA-256 must match. A file that does not fit is deleted.
    /// Another status than 200 throws <see cref="DownloadException"/>.
    /// </summary>
    public static async Task DownloadAsync(string url, string targetFile, string sha256, long size, string appName, IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        if (!IsAllowedDownloadUrl(url) || size is < 1 or > MaxPackageBytes)
        {
            throw new FeedException(NotMatching(appName));
        }

        Directory.CreateDirectory(Path.GetDirectoryName(targetFile)!);
        try
        {
            using (var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken))
            {
                if (response.StatusCode != HttpStatusCode.OK)
                {
                    throw new DownloadException($"Der Download von {appName} ist fehlgeschlagen (Antwort {(int)response.StatusCode}).", (int)response.StatusCode);
                }

                if (response.Content.Headers.ContentLength > size)
                {
                    throw new FeedException(NotMatching(appName));
                }

                await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
                await using var target = File.Create(targetFile);
                var buffer = new byte[81920];
                long received = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    received += read;
                    if (received > size)
                    {
                        throw new FeedException(NotMatching(appName));
                    }

                    await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    progress?.Report((double)received / size);
                }
            }

            var hash = await Task.Run(() =>
            {
                using var stream = File.OpenRead(targetFile);
                return Convert.ToHexStringLower(SHA256.HashData(stream));
            }, cancellationToken);
            if (!string.Equals(hash, sha256, StringComparison.Ordinal))
            {
                throw new FeedException("Die heruntergeladene Datei ist beschädigt (Prüfsumme stimmt nicht).");
            }
        }
        catch (FeedException)
        {
            TryDelete(targetFile);
            throw;
        }
        catch (HttpRequestException exception)
        {
            TryDelete(targetFile);
            throw new FeedException(Unreachable(appName), exception);
        }
        catch (OperationCanceledException)
        {
            TryDelete(targetFile);
            throw;
        }
    }

    /// <summary>A signed download address of GitHub: https, port 443, no user info, the host exactly one of <see cref="DownloadHosts"/>.</summary>
    public static bool IsAllowedDownloadUrl(string? url) =>
        url is not null && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.Port == 443 &&
        uri.UserInfo.Length == 0 && url.StartsWith("https://", StringComparison.Ordinal) &&
        DownloadHosts.Contains(uri.Host, StringComparer.Ordinal) &&
        url.Length > 8 && url[8..].StartsWith(uri.Host, StringComparison.OrdinalIgnoreCase);

    /// <summary>64 hex characters, lower-case.</summary>
    public static bool IsSha256(string? value) => value is { Length: 64 } && Sha256Pattern().IsMatch(value);

    /// <summary>"Der Store ist gerade nicht erreichbar – ThixLab kann später installiert werden."</summary>
    public static string Unreachable(string appName) => $"Der Store ist gerade nicht erreichbar – {appName} kann später installiert werden.";

    /// <summary>"Der Download von ThixLab wurde abgebrochen, weil er nicht zur Angabe des Stores passt."</summary>
    public static string NotMatching(string appName) => $"Der Download von {appName} wurde abgebrochen, weil er nicht zur Angabe des Stores passt.";

    /// <summary>A string property of an object, or null (missing, null or another kind).</summary>
    internal static string? StringOf(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    /// <summary>An ISO 8601 time with its zone ("2026-12-01T10:00:00Z", "…+01:00"); null for anything else.</summary>
    internal static DateTimeOffset? ParseTime(string? value) =>
        value is not null && TimeZonePattern().IsMatch(value) &&
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var time)
            ? time
            : null;

    /// <summary>The answer of "/release" of the form of §5.3 (the self test reads one under trimming).</summary>
    internal static StoreRelease ReadRelease(JsonElement root, string appId, string channel, bool download)
    {
        if (root.ValueKind != JsonValueKind.Object || StringOf(root, "app") != appId || StringOf(root, "channel") != channel ||
            StringOf(root, "version") is not { Length: > 0 and <= 64 } version || StringOf(root, "fileName") is not { Length: > 0 } fileName ||
            !root.TryGetProperty("size", out var sizeValue) || sizeValue.ValueKind != JsonValueKind.Number ||
            !sizeValue.TryGetInt64(out var size) || size is < 1 or > MaxPackageBytes ||
            StringOf(root, "sha256") is not { } sha256 || !IsSha256(sha256))
        {
            throw Invalid();
        }

        var buildNumber = root.TryGetProperty("buildNumber", out var build) && build.ValueKind == JsonValueKind.Number && build.TryGetInt32(out var number)
            ? number
            : 0;
        // publishedAt is only shown, never trusted: a value the launcher cannot read counts as missing
        // instead of refusing the whole release.
        var publishedAt = root.TryGetProperty("publishedAt", out var published) && published.ValueKind == JsonValueKind.String
            ? ParseTime(published.GetString())
            : null;

        var url = StringOf(root, "url");
        if (download && !IsAllowedDownloadUrl(url))
        {
            throw new StoreAnswerException("Die Download-Adresse des Stores ist nicht erlaubt.", 200, "url_not_allowed");
        }

        InstallerConfig? installer = null;
        if (root.TryGetProperty("installer", out var block) && block.ValueKind != JsonValueKind.Null)
        {
            installer = ReadInstaller(block) ?? throw Invalid();
        }

        return new StoreRelease(appId, version, buildNumber, channel, publishedAt, fileName, size, sha256, StringOf(root, "signature"),
            StringOf(root, "signatureKey"), download ? url : null, ParseTime(StringOf(root, "urlExpiresAt")), installer);
    }

    /// <summary>
    /// The block "installer" of a release (SETUP-08), read by hand and checked – the store passes it on from a private repository unchecked:
    /// an object; "desktopShortcut", "autostart", "automaticUpdates" each null or {"default": true|false} (default missing = false);
    /// "fileTypes" null or at most <see cref="MaxFileTypes"/> objects {"extension": ".md", "name": text, "default": true|false}, each extension
    /// once. Names of properties are compared without case like the manifests; unknown ones are ignored. Null for anything else.
    /// </summary>
    internal static InstallerConfig? ReadInstaller(JsonElement block)
    {
        if (block.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var config = new InstallerConfig();
        foreach (var property in block.EnumerateObject())
        {
            switch (property.Name.ToLowerInvariant())
            {
                case "desktopshortcut":
                    if (!TryReadSwitch(property.Value, out var shortcut))
                    {
                        return null;
                    }

                    config = config with { DesktopShortcut = shortcut };
                    break;
                case "autostart":
                    if (!TryReadSwitch(property.Value, out var autostart))
                    {
                        return null;
                    }

                    config = config with { Autostart = autostart };
                    break;
                case "automaticupdates":
                    if (!TryReadSwitch(property.Value, out var updates))
                    {
                        return null;
                    }

                    config = config with { AutomaticUpdates = updates };
                    break;
                case "minimizetotray":
                    if (!TryReadSwitch(property.Value, out var tray))
                    {
                        return null;
                    }

                    config = config with { MinimizeToTray = tray };
                    break;
                case "filetypes":
                    if (ReadFileTypes(property.Value) is not { } types)
                    {
                        return null;
                    }

                    config = config with { FileTypes = types };
                    break;
            }
        }

        return config;
    }

    /// <summary>null (not offered) or {"default": true|false}.</summary>
    private static bool TryReadSwitch(JsonElement value, out InstallerSwitch? result)
    {
        result = null;
        if (value.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (value.ValueKind != JsonValueKind.Object || !TryReadDefault(value, out var isDefault))
        {
            return false;
        }

        result = new InstallerSwitch { Default = isDefault };
        return true;
    }

    /// <summary>The property "default" of an object (any case): true, false, or missing/null = false.</summary>
    private static bool TryReadDefault(JsonElement value, out bool isDefault)
    {
        isDefault = false;
        foreach (var property in value.EnumerateObject())
        {
            if (!property.Name.Equals("default", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            switch (property.Value.ValueKind)
            {
                case JsonValueKind.True:
                    isDefault = true;
                    break;
                case JsonValueKind.False or JsonValueKind.Null:
                    isDefault = false;
                    break;
                default:
                    return false;
            }
        }

        return true;
    }

    /// <summary>The file types of the block: null (none) or an array of {"extension", "name", "default"}; null for anything else.</summary>
    private static List<InstallerFileType>? ReadFileTypes(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Null)
        {
            return [];
        }

        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() > MaxFileTypes)
        {
            return null;
        }

        var types = new List<InstallerFileType>();
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || !TryReadDefault(item, out var isDefault))
            {
                return null;
            }

            string? extension = null;
            var name = "";
            foreach (var property in item.EnumerateObject())
            {
                if (property.Name.Equals("extension", StringComparison.OrdinalIgnoreCase))
                {
                    extension = property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() : null;
                    if (extension is null)
                    {
                        return null;
                    }
                }
                else if (property.Name.Equals("name", StringComparison.OrdinalIgnoreCase))
                {
                    if (property.Value.ValueKind != JsonValueKind.String || property.Value.GetString() is not { Length: <= 100 } text || text.Any(char.IsControl))
                    {
                        return null;
                    }

                    name = text;
                }
            }

            // the extension goes into "--file-types=.a,.b": a dot, then letters and digits only, each once
            if (extension is null || !FileExtensionPattern().IsMatch(extension) ||
                types.Any(other => other.Extension.Equals(extension, StringComparison.OrdinalIgnoreCase)))
            {
                return null;
            }

            types.Add(new InstallerFileType { Extension = extension, Name = name, Default = isDefault });
        }

        return types;
    }

    /// <summary>The address of an app's page on the website: <see cref="BaseUrl"/>/apps/&lt;short name&gt;.</summary>
    public static string WebPageUrl(string shortName) => $"{BaseUrl}/apps/{Uri.EscapeDataString(shortName)}";

    /// <summary>
    /// Is the app's page on the website there for everybody? True for 200, false for 404 (the store hides the app from visitors), null
    /// when the website cannot say now (no connection, another status, a redirect – which is not followed). Nothing is read but the
    /// status, no ticket goes along. Never throws but for cancellation.
    /// </summary>
    public static async Task<bool?> WebPageExistsAsync(string shortName, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, WebPageUrl(shortName));
        request.Headers.UserAgent.ParseAdd(AppInfo.UserAgent);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(RequestTimeout);
        try
        {
            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            return response.StatusCode switch
            {
                System.Net.HttpStatusCode.OK => true,
                System.Net.HttpStatusCode.NotFound => false,
                _ => null,
            };
        }
        catch (HttpRequestException)
        {
            return null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null; // the timeout
        }
    }

    /// <summary>Sends a request to the store and reads its JSON answer (at most <paramref name="maxBytes"/>); every error is a <see cref="StoreAnswerException"/>.</summary>
    private static async Task<JsonDocument> SendAsync(HttpRequestMessage request, int maxBytes, CancellationToken cancellationToken)
    {
        request.Headers.UserAgent.ParseAdd(AppInfo.UserAgent);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(RequestTimeout);
        try
        {
            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            var status = (int)response.StatusCode;
            if (status is >= 300 and < 400)
            {
                throw new StoreAnswerException("Der Store leitet weiter – das wird nicht befolgt.", status, null);
            }

            var bytes = await ReadLimitedAsync(response.Content, maxBytes, timeout.Token);
            if (bytes is null)
            {
                throw new StoreAnswerException("Die Antwort des Stores ist zu groß.", status, null);
            }

            if (status != 200)
            {
                throw new StoreAnswerException(MessageOf(status, bytes), status, ErrorCode(bytes));
            }

            try
            {
                return JsonDocument.Parse(bytes);
            }
            catch (JsonException exception)
            {
                throw new StoreAnswerException("Die Antwort des Stores ist unerwartet.", status, null, exception);
            }
        }
        catch (HttpRequestException exception)
        {
            throw new StoreAnswerException("Der Store ist gerade nicht erreichbar.", 0, null, exception);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new StoreAnswerException("Der Store antwortet nicht (Zeitüberschreitung).", 0, null, exception);
        }
    }

    /// <summary>The body, or null when it is longer than <paramref name="maxBytes"/>.</summary>
    private static async Task<byte[]?> ReadLimitedAsync(HttpContent content, int maxBytes, CancellationToken cancellationToken)
    {
        if (content.Headers.ContentLength > maxBytes)
        {
            return null;
        }

        await using var stream = await content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        var chunk = new byte[16384];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > maxBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    /// <summary>The code of an error: only when the body is JSON with a string "error" (a host's text/plain 429 or a bare 404 has none).</summary>
    private static string? ErrorCode(byte[] body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return StringOf(document.RootElement, "error") is { Length: > 0 and <= 64 } code ? code : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string MessageOf(int status, byte[] body) =>
        ErrorCode(body) == "store_not_configured" ? "Persönliche Apps sind im Store noch nicht eingerichtet." : $"Der Store antwortet mit {status}.";

    private static StoreAnswerException Invalid() => new("Die Antwort des Stores ist unerwartet.", 200, null);

    private static StringContent Json(Action<Utf8JsonWriter> write)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            write(writer);
            writer.WriteEndObject();
        }

        return new StringContent(Encoding.UTF8.GetString(stream.ToArray()), Encoding.UTF8, "application/json");
    }

    private static HttpClient CreateClient(HttpMessageHandler handler) => new(handler, disposeHandler: false) { Timeout = TimeSpan.FromMinutes(10) };

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    [GeneratedRegex(@"^\.[A-Za-z0-9]{1,16}$", RegexOptions.CultureInvariant)]
    private static partial Regex FileExtensionPattern();

    [GeneratedRegex("^[0-9a-f]{64}$", RegexOptions.CultureInvariant)]
    private static partial Regex Sha256Pattern();

    [GeneratedRegex("^[a-z0-9]{2,32}$", RegexOptions.CultureInvariant)]
    private static partial Regex HiddenIdPattern();

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(:\d{2}(\.\d{1,7})?)?(Z|[+-]\d{2}:\d{2})$", RegexOptions.CultureInvariant)]
    private static partial Regex TimeZonePattern();
}
