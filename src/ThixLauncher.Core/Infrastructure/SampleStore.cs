using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ThixLauncher.Core.Business;
using ThixLauncher.Core.Models;

namespace ThixLauncher.Core.Infrastructure;

/// <summary>A personal app as the sample store holds it: the fields of a catalog entry (free values: a test may break one) and its logo.</summary>
internal sealed class SampleStoreApp
{
    public required string Id { get; set; }

    public required string ShortName { get; set; }

    public required string Name { get; set; }

    public string? Tagline { get; set; }

    public string? Description { get; set; }

    public string? Icon { get; set; }

    public string? WindowsExecutable { get; set; }

    public string? WindowsUninstallKey { get; set; }

    public string? WindowsQuietInstallArguments { get; set; } = "--update";

    public string? WindowsMsiUpgradeCode { get; set; }

    public string? MacBundleName { get; set; }

    public string? MacBundleId { get; set; }

    public string? CloudApp { get; set; }

    public Dictionary<string, string> PackagePatterns { get; set; } = [];

    public byte[]? LogoPng { get; set; }

    public DateTimeOffset UpdatedAt { get; set; } = new(2026, 11, 30, 18, 12, 0, TimeSpan.Zero);

    /// <summary>A personal app with the names after the rule of the Thix apps (ThixLab.exe, ThixLab.app, info.schmoldt.thixlab, ThixLabSetup.exe …).</summary>
    public static SampleStoreApp Named(string name, string shortName, string tagline, string icon, bool withLogo) => new()
    {
        Id = name.ToLowerInvariant(),
        ShortName = shortName,
        Name = name,
        Tagline = tagline,
        Description = $"{name} ist eine persönliche App: freigegeben für dein Konto, nicht im öffentlichen Store.\nDie Builds kommen aus einem privaten Repository.",
        Icon = icon,
        WindowsExecutable = $"{name}.exe",
        WindowsUninstallKey = name,
        MacBundleName = $"{name}.app",
        MacBundleId = $"info.schmoldt.{name.ToLowerInvariant()}",
        PackagePatterns = new Dictionary<string, string>
        {
            ["win-x64"] = $"^{name}Setup\\.exe$",
            ["osx-arm64"] = $"^{name}-macOS-arm64\\.zip$",
            ["osx-x64"] = $"^{name}-macOS-x64\\.zip$",
        },
        LogoPng = withLogo ? SamplePicture.Logo(name.ToLowerInvariant()) : null,
    };
}

/// <summary>
/// The store of thixapps.de in memory, for the tests, the self test and the snapshots (<see cref="StoreApi.HandlerForTests"/>): the three routes for
/// the launcher (docs/PERSONAL-APPS.md §5.3) with the same check of the ticket as the store (§4.6) against <see cref="Trusted"/> (by default the
/// entry of the <see cref="SampleCloud"/>), the catalog of the granted apps (<see cref="Apps"/>, <see cref="Grants"/>), the releases of
/// <see cref="Releases"/> signed with <see cref="ReleaseKey"/> (the tests trust it through <see cref="ReleaseSignature.KeysForTests"/>) – and
/// the downloads from the signed addresses (release-assets.githubusercontent.com/sample/…), which it answers itself. A package is a sample
/// package of <see cref="SampleGitHub"/>, so <see cref="Platform.SampleAppSystem"/> installs it. Cases to set: <see cref="RedirectTo"/>,
/// <see cref="PlainText429"/>, <see cref="Bare404"/>, <see cref="NotConfigured"/>, <see cref="TamperedSha"/>, <see cref="UnsignedRelease"/>,
/// <see cref="ForeignUrlHost"/>, <see cref="OversizedDownload"/>, <see cref="ExpireNextDownloads"/>. Sample apps: ThixLab (granted, Windows and
/// macOS, with a logo) and ThixBeta (granted; the tests take it away). Never used by the real app.
/// </summary>
internal sealed partial class SampleStore : HttpMessageHandler
{
    /// <summary>The host of the signed download addresses.</summary>
    public const string DownloadHost = "release-assets.githubusercontent.com";

    private readonly object _gate = new();
    private int _issuerCalls;
    private int _catalogCalls;
    private int _publicCalls;
    private int _webPageCalls;
    private int _releaseCalls;
    private int _downloads;

    public SampleStore(SampleCloud cloud)
    {
        Trusted.Add(cloud.TrustedEntry);
        Apps.Add(SampleStoreApp.Named("ThixLab", "lab", "Experimente, die noch nicht öffentlich sind", "flask", withLogo: true));
        Apps.Add(SampleStoreApp.Named("ThixBeta", "beta", "Die nächste Version vor allen anderen", "rocket", withLogo: false));
        Grants.UnionWith(["thixlab", "thixbeta"]);
        Releases[("thixlab", AppVersion.Release)] = "0.3.7-20261130";
        Releases[("thixlab", AppVersion.Nightly)] = "nightly-9-20261130";
        Releases[("thixbeta", AppVersion.Release)] = "0.2.1-20261120";
        Releases[("thixbeta", AppVersion.Nightly)] = "nightly-4-20261120";
    }

    /// <summary>The release key of the CI of the private repositories (in memory, one per process): every sample release is signed with it.</summary>
    public static ECDsa ReleaseKey { get; } = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    /// <summary>The public part of <see cref="ReleaseKey"/> in the form of <see cref="ReleaseSignature.Keys"/>.</summary>
    public static IReadOnlyDictionary<string, (string X, string Y)> ReleaseKeys { get; } =
        new Dictionary<string, (string X, string Y)>([ReleaseSignature.PublicKeyOf(ReleaseKey)], StringComparer.Ordinal);

    /// <summary>The entries of the setting "trustedIssuers" ({"issuer","keys"} each, §4.3).</summary>
    public List<string> Trusted { get; } = [];

    /// <summary>Every personal app of the store (also those nobody sees).</summary>
    public List<SampleStoreApp> Apps { get; } = [];

    /// <summary>The ids of the apps the account sees (every account of a trusted issuer).</summary>
    public HashSet<string> Grants { get; } = new(StringComparer.Ordinal);

    /// <summary>The newest version per app and channel ("thixlab", "release" → "0.3.7-20261130"); missing = no build.</summary>
    public Dictionary<(string AppId, string Channel), string> Releases { get; } = new();

    /// <summary>The block "installer" of an app's manifests.</summary>
    public Dictionary<string, InstallerConfig> Installers { get; } = new(StringComparer.Ordinal);

    /// <summary>The block "installer" of an app as raw JSON, passed on as it is (the real store only checks that it is an object of ≤ 8 KB).</summary>
    public Dictionary<string, string> RawInstallers { get; } = new(StringComparer.Ordinal);

    /// <summary>The store knows no platform of this computer: the catalog and the releases answer 400 bad_platform.</summary>
    public bool UnknownPlatform { get; set; }

    /// <summary>The "knownLogos" of every catalog request, in order (id → SHA-256).</summary>
    public List<Dictionary<string, string>> KnownLogosSeen { get; } = [];

    /// <summary>False: every request fails as if thixapps.de were not reachable.</summary>
    public bool IsReachable { get; set; } = true;

    /// <summary>Answers the catalog and the releases with 308 to this host (a store that wants to send the ticket elsewhere).</summary>
    public string? RedirectTo { get; set; }

    /// <summary>Answers the catalog and the releases like the rate limit of the host: 429, text/plain "Too many requests".</summary>
    public bool PlainText429 { get; set; }

    /// <summary>Answers the catalog and the releases with a 404 without a body (the plugin off, a restore running).</summary>
    public bool Bare404 { get; set; }

    /// <summary>Answers every route with 503 store_not_configured.</summary>
    public bool NotConfigured { get; set; }

    /// <summary>The manifest names (and the CI signed) a SHA-256 that is not the one of the package.</summary>
    public bool TamperedSha { get; set; }

    /// <summary>The release comes without a signature.</summary>
    public bool UnsignedRelease { get; set; }

    /// <summary>The download address names a host that is not GitHub's.</summary>
    public bool ForeignUrlHost { get; set; }

    /// <summary>The download brings more bytes than the release says.</summary>
    public bool OversizedDownload { get; set; }

    /// <summary>The next downloads answer 403 (the signed address ran out).</summary>
    public int ExpireNextDownloads { get; set; }

    /// <summary>The next requests with a ticket answer 401 ticket_expired (a ticket the store does not take).</summary>
    public int RefuseNextTickets { get; set; }

    /// <summary>The built-in apps hidden from a launcher without sign-in (GET /public, §12).</summary>
    public HashSet<string> PublicHidden { get; } = new(StringComparer.Ordinal);

    /// <summary>The built-in apps hidden from the signed-in account ("hidden" of its catalog, §12).</summary>
    public HashSet<string> AccountHidden { get; } = new(StringComparer.Ordinal);

    /// <summary>The catalog and GET /public answer without "hidden" (a store before §12).</summary>
    public bool OmitHidden { get; set; }

    /// <summary>"hidden" comes as a string instead of a list (an answer of the wrong form).</summary>
    public bool HiddenNotAList { get; set; }

    /// <summary>GET /public answers 404 without a body (a store before §12, or the plugin off).</summary>
    public bool NoPublicRoute { get; set; }

    /// <summary>The platform of every GET /public, in order.</summary>
    public List<string> PublicPlatforms { get; } = [];

    public int PublicCalls => Volatile.Read(ref _publicCalls);

    /// <summary>How often a page of the website (/apps/&lt;short name&gt;) was asked for.</summary>
    public int WebPageCalls => Volatile.Read(ref _webPageCalls);

    public int IssuerCalls => Volatile.Read(ref _issuerCalls);

    public int CatalogCalls => Volatile.Read(ref _catalogCalls);

    public int ReleaseCalls => Volatile.Read(ref _releaseCalls);

    public int Downloads => Volatile.Read(ref _downloads);

    /// <summary>Every release asked for: the app and whether the address was asked for too.</summary>
    public List<(string App, bool Download)> ReleaseRequests { get; } = [];

    /// <summary>The ticket of every request to the store, in order (only in the memory of the test).</summary>
    public List<string> TicketsSeen { get; } = [];

    /// <summary>Downloads that came with an Authorization header (must stay 0).</summary>
    public int DownloadsWithAuthorization { get; private set; }

    /// <summary>The app of the store with this id.</summary>
    public SampleStoreApp App(string id) => Apps.Single(app => app.Id == id);

    /// <summary>The owner takes the app away from the account.</summary>
    public void Revoke(string id)
    {
        lock (_gate)
        {
            Grants.Remove(id);
        }
    }

    /// <summary>The package file of an app for a platform, after the rule of the patterns.</summary>
    public static string PackageFileOf(SampleStoreApp app, string platform) => platform switch
    {
        "win-x64" => $"{app.Name}Setup.exe",
        "osx-arm64" => $"{app.Name}-macOS-arm64.zip",
        _ => $"{app.Name}-macOS-x64.zip",
    };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        await Task.Yield();
        if (!IsReachable)
        {
            throw new HttpRequestException("No such host is known. (thixapps.de:443)");
        }

        var uri = request.RequestUri!;
        if (uri.Host == DownloadHost || uri.Host == "example.com")
        {
            return Download(request);
        }

        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        lock (_gate)
        {
            return Answer(request, uri.AbsolutePath, body);
        }
    }

    private HttpResponseMessage Answer(HttpRequestMessage request, string path, string? body)
    {
        JsonDocument? document = null;
        try
        {
            if (request.Method == HttpMethod.Post)
            {
                try
                {
                    document = JsonDocument.Parse(body ?? "");
                }
                catch (JsonException)
                {
                    return Error(HttpStatusCode.BadRequest, "bad_request", "Die Anfrage ist ungültig.");
                }

                if (StoreApi.StringOf(document.RootElement, "ticket") is { } seen)
                {
                    TicketsSeen.Add(seen);
                }
            }

            if (path == StoreApi.PublicPath && request.Method == HttpMethod.Get)
            {
                // the rules of the built-in apps need no set-up of the personal apps
                Interlocked.Increment(ref _publicCalls);
                return NoPublicRoute ? new HttpResponseMessage(HttpStatusCode.NotFound) : PublicRules(request.RequestUri!);
            }

            if (path.StartsWith("/apps/", StringComparison.Ordinal) && request.Method == HttpMethod.Get)
            {
                // the website: an app's page is there for everybody unless the store hides the app from visitors (like GET /public)
                Interlocked.Increment(ref _webPageCalls);
                var shortName = Uri.UnescapeDataString(path["/apps/".Length..]);
                var app = AppCatalog.Apps.FirstOrDefault(app => app.ShortName == shortName);
                return new HttpResponseMessage(app is not null && !PublicHidden.Contains(app.Id) ? HttpStatusCode.OK : HttpStatusCode.NotFound)
                {
                    Content = new StringContent("<!DOCTYPE html><title>ThixApps</title>"),
                };
            }

            if (NotConfigured)
            {
                return Error(HttpStatusCode.ServiceUnavailable, "store_not_configured", "Persönliche Apps sind im Store noch nicht eingerichtet.");
            }

            switch (path)
            {
                case StoreApi.IssuersPath when request.Method == HttpMethod.Get:
                    Interlocked.Increment(ref _issuerCalls);
                    return Issuers();
                case StoreApi.CatalogPath when document is not null:
                    Interlocked.Increment(ref _catalogCalls);
                    return Disturbed(path) ?? Catalog(document.RootElement);
                case StoreApi.ReleasePath when document is not null:
                    Interlocked.Increment(ref _releaseCalls);
                    return Disturbed(path) ?? Release(document.RootElement);
                default:
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
        }
        finally
        {
            document?.Dispose();
        }
    }

    /// <summary>The cases of a store that answers wrongly (the catalog and the releases).</summary>
    private HttpResponseMessage? Disturbed(string path)
    {
        if (RedirectTo is { } host)
        {
            var response = new HttpResponseMessage(HttpStatusCode.PermanentRedirect);
            response.Headers.Location = new Uri($"https://{host}{path}");
            return response;
        }

        if (PlainText429)
        {
            return new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("Too many requests", Encoding.UTF8, "text/plain") };
        }

        return Bare404 ? new HttpResponseMessage(HttpStatusCode.NotFound) : null;
    }

    private HttpResponseMessage Issuers() => Json(HttpStatusCode.OK, writer =>
    {
        writer.WriteStartArray("issuers");
        foreach (var issuer in TrustedIssuers().Keys)
        {
            writer.WriteStringValue(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(issuer))));
        }

        writer.WriteEndArray();
    });

    private HttpResponseMessage Catalog(JsonElement request)
    {
        if (Check(request, out var account) is { } refused)
        {
            return refused;
        }

        var known = request.TryGetProperty("knownLogos", out var logos) && logos.ValueKind == JsonValueKind.Object
            ? logos.EnumerateObject().Where(item => item.Value.ValueKind == JsonValueKind.String).ToDictionary(item => item.Name, item => item.Value.GetString()!)
            : [];
        KnownLogosSeen.Add(known);

        var platform = StoreApi.StringOf(request, "platform");
        if (UnknownPlatform || platform is not ("win-x64" or "osx-arm64" or "osx-x64"))
        {
            return Error(HttpStatusCode.BadRequest, "bad_platform", "Dieses System kennt der Store nicht.");
        }

        var visible = Apps.Where(app => Grants.Contains(app.Id) && app.PackagePatterns.ContainsKey(platform))
            .OrderBy(app => app.Name, StringComparer.Ordinal)
            .Take(100)
            .ToList();
        return Json(HttpStatusCode.OK, writer =>
        {
            writer.WriteStartObject("account");
            writer.WriteString("key", Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{account.Issuer}|{account.Subject}"))));
            writer.WriteString("name", account.Name);
            writer.WriteString("userName", account.UserName);
            writer.WriteEndObject();
            writer.WriteString("generatedAt", DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture));
            writer.WriteStartArray("apps");
            foreach (var app in visible)
            {
                WriteApp(writer, app, known);
            }

            writer.WriteEndArray();
            WriteHidden(writer, AccountHidden);
        });
    }

    /// <summary>GET /public?platform=… (no ticket, §12): the built-in apps hidden from a launcher without sign-in.</summary>
    private HttpResponseMessage PublicRules(Uri uri)
    {
        var platform = uri.Query.StartsWith("?platform=", StringComparison.Ordinal) ? Uri.UnescapeDataString(uri.Query["?platform=".Length..]) : null;
        if (platform is null)
        {
            return Error(HttpStatusCode.BadRequest, "bad_request", "Die Anfrage ist ungültig.");
        }

        PublicPlatforms.Add(platform);
        if (UnknownPlatform || platform is not ("win-x64" or "osx-arm64" or "osx-x64"))
        {
            return Error(HttpStatusCode.BadRequest, "bad_platform", "Dieses System kennt der Store nicht.");
        }

        return Json(HttpStatusCode.OK, writer =>
        {
            writer.WriteString("generatedAt", DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture));
            WriteHidden(writer, PublicHidden);
        });
    }

    /// <summary>"hidden" as the store writes it – or not at all (<see cref="OmitHidden"/>, a store before §12), or as a string (<see cref="HiddenNotAList"/>).</summary>
    private void WriteHidden(Utf8JsonWriter writer, HashSet<string> hidden)
    {
        if (OmitHidden)
        {
            return;
        }

        if (HiddenNotAList)
        {
            writer.WriteString("hidden", string.Join(",", hidden));
            return;
        }

        writer.WriteStartArray("hidden");
        foreach (var id in hidden.Order(StringComparer.Ordinal))
        {
            writer.WriteStringValue(id);
        }

        writer.WriteEndArray();
    }

    private static void WriteApp(Utf8JsonWriter writer, SampleStoreApp app, Dictionary<string, string> knownLogos)
    {
        static void Optional(Utf8JsonWriter writer, string name, string? value)
        {
            if (value is null)
            {
                writer.WriteNull(name);
            }
            else
            {
                writer.WriteString(name, value);
            }
        }

        writer.WriteStartObject();
        writer.WriteString("id", app.Id);
        writer.WriteString("shortName", app.ShortName);
        writer.WriteString("name", app.Name);
        Optional(writer, "tagline", app.Tagline);
        Optional(writer, "description", app.Description);
        Optional(writer, "icon", app.Icon);
        Optional(writer, "windowsExecutable", app.WindowsExecutable);
        Optional(writer, "windowsUninstallKey", app.WindowsUninstallKey);
        Optional(writer, "windowsQuietInstallArguments", app.WindowsQuietInstallArguments);
        if (app.WindowsMsiUpgradeCode is not null)
        {
            writer.WriteString("windowsMsiUpgradeCode", app.WindowsMsiUpgradeCode);
        }

        Optional(writer, "macBundleName", app.MacBundleName);
        Optional(writer, "macBundleId", app.MacBundleId);
        Optional(writer, "cloudApp", app.CloudApp);
        writer.WriteStartObject("packagePatterns");
        foreach (var (platform, pattern) in app.PackagePatterns)
        {
            writer.WriteString(platform, pattern);
        }

        writer.WriteEndObject();
        if (app.LogoPng is { } png)
        {
            var sha = Convert.ToHexStringLower(SHA256.HashData(png));
            writer.WriteStartObject("logo");
            writer.WriteString("sha256", sha);
            if (knownLogos.GetValueOrDefault(app.Id) == sha)
            {
                writer.WriteNull("png");
            }
            else
            {
                writer.WriteString("png", Convert.ToBase64String(png));
            }

            writer.WriteEndObject();
        }
        else
        {
            writer.WriteNull("logo");
        }

        writer.WriteString("updatedAt", app.UpdatedAt.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture));
        writer.WriteEndObject();
    }

    private HttpResponseMessage Release(JsonElement request)
    {
        if (Check(request, out _) is { } refused)
        {
            return refused;
        }

        var platform = StoreApi.StringOf(request, "platform");
        if (UnknownPlatform || platform is not ("win-x64" or "osx-arm64" or "osx-x64"))
        {
            return Error(HttpStatusCode.BadRequest, "bad_platform", "Dieses System kennt der Store nicht.");
        }

        var download =request.TryGetProperty("download", out var flag) && flag.ValueKind == JsonValueKind.True;
        var appId = StoreApi.StringOf(request, "app") ?? "";
        ReleaseRequests.Add((appId, download));
        var app = Apps.FirstOrDefault(each => each.Id == appId);
        if (app is null || !Grants.Contains(app.Id))
        {
            return Error(HttpStatusCode.NotFound, "app_not_available", "Diese App ist für dein Konto nicht freigegeben.");
        }

        var channel = StoreApi.StringOf(request, "channel");
        if (channel is not (AppVersion.Release or AppVersion.Nightly))
        {
            return Error(HttpStatusCode.BadRequest, "bad_channel", "Diesen Kanal kennt der Store nicht.");
        }

        if (!app.PackagePatterns.ContainsKey(platform) || !Releases.TryGetValue((app.Id, channel), out var version))
        {
            return Error(HttpStatusCode.NotFound, "no_build", "Für dieses System gibt es in diesem Kanal noch keinen Build.");
        }

        var file = PackageFileOf(app, platform);
        var bytes = SampleGitHub.PackageBytes(app.Id, version);
        var sha = Convert.ToHexStringLower(SHA256.HashData(TamperedSha ? bytes.Append((byte)'x').ToArray() : bytes));
        var signature = UnsignedRelease ? null : ReleaseSignature.Sign(ReleaseKey, app.Id, channel, version, platform, file, sha);
        var host = ForeignUrlHost ? "example.com" : DownloadHost;
        return Json(HttpStatusCode.OK, writer =>
        {
            writer.WriteString("app", app.Id);
            writer.WriteString("version", version);
            writer.WriteNumber("buildNumber", AppVersion.Parse(version)?.BuildNumber ?? 0);
            writer.WriteString("channel", channel);
            writer.WriteString("publishedAt", "2026-11-30T17:55:00Z");
            writer.WriteString("fileName", file);
            writer.WriteNumber("size", bytes.Length);
            writer.WriteString("sha256", sha);
            if (signature is null)
            {
                writer.WriteNull("signature");
                writer.WriteNull("signatureKey");
            }
            else
            {
                writer.WriteString("signature", signature);
                writer.WriteString("signatureKey", ReleaseKeys.Keys.Single());
            }

            if (download)
            {
                writer.WriteString("url", $"https://{host}/sample/{app.Id}/{version}/{file}");
                writer.WriteString("urlExpiresAt", DateTimeOffset.UtcNow.AddMinutes(4).ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture));
            }
            else
            {
                writer.WriteNull("url");
                writer.WriteNull("urlExpiresAt");
            }

            if (RawInstallers.TryGetValue(app.Id, out var raw))
            {
                writer.WritePropertyName("installer");
                writer.WriteRawValue(raw);
            }
            else if (Installers.TryGetValue(app.Id, out var installer))
            {
                writer.WritePropertyName("installer");
                JsonSerializer.Serialize(writer, installer);
            }
        });
    }

    /// <summary>A download from a signed address: the sample package, unless a case says otherwise.</summary>
    private HttpResponseMessage Download(HttpRequestMessage request)
    {
        Interlocked.Increment(ref _downloads);
        lock (_gate)
        {
            if (request.Headers.Authorization is not null)
            {
                DownloadsWithAuthorization++;
            }

            if (ExpireNextDownloads > 0)
            {
                ExpireNextDownloads--;
                return new HttpResponseMessage(HttpStatusCode.Forbidden);
            }
        }

        var parts = request.RequestUri!.AbsolutePath.Trim('/').Split('/');
        if (parts is not ["sample", var appId, var version, _])
        {
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        var bytes = SampleGitHub.PackageBytes(appId, version);
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(OversizedDownload ? [.. bytes, .. new byte[64]] : bytes) };
    }

    /// <summary>
    /// The check of the store (§4.6), in its order: form, header (ES256, kid, no crit), the issuer still unchecked against the trusted ones
    /// (403, nothing kept), the key of that issuer, the signature, the audience, the times (60 s of skew, at most 600 s), the subject.
    /// </summary>
    private HttpResponseMessage? Check(JsonElement request, out Account account)
    {
        account = new Account("", "", "", "");
        if (RefuseNextTickets > 0)
        {
            RefuseNextTickets--;
            return Error(HttpStatusCode.Unauthorized, "ticket_expired", "Die Anmeldung ist abgelaufen.");
        }

        var ticket = StoreApi.StringOf(request, "ticket");
        var parts = ticket?.Split('.');
        if (ticket is not { Length: > 0 and <= 4096 } || parts is not { Length: 3 })
        {
            return TicketInvalid();
        }

        byte[] header, payload, signature;
        try
        {
            header = ReleaseSignature.FromBase64Url(parts[0]);
            payload = ReleaseSignature.FromBase64Url(parts[1]);
            signature = ReleaseSignature.FromBase64Url(parts[2]);
        }
        catch (FormatException)
        {
            return TicketInvalid();
        }

        try
        {
            using var head = JsonDocument.Parse(header);
            using var claims = JsonDocument.Parse(payload);
            if (StoreApi.StringOf(head.RootElement, "alg") != "ES256" || StoreApi.StringOf(head.RootElement, "kid") is not { } kid ||
                head.RootElement.TryGetProperty("crit", out _) || StoreApi.StringOf(claims.RootElement, "iss") is not { } issuer)
            {
                return TicketInvalid();
            }

            if (!TrustedIssuers().TryGetValue(issuer.TrimEnd('/'), out var keys))
            {
                return Error(HttpStatusCode.Forbidden, "issuer_untrusted", "Diese MatCloud ist für persönliche Apps nicht freigeschaltet.");
            }

            if (!keys.TryGetValue(kid, out var key) || signature.Length != 64)
            {
                return TicketInvalid();
            }

            using var ecdsa = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = key.X, Y = key.Y } });
            if (!ecdsa.VerifyData(Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"), signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
            {
                return TicketInvalid();
            }

            var root = claims.RootElement;
            var audience = root.TryGetProperty("aud", out var aud) ? aud : default;
            var audienceOk = audience.ValueKind == JsonValueKind.String && audience.GetString() == "thixapps-store" ||
                             audience.ValueKind == JsonValueKind.Array && audience.EnumerateArray().Any(item => item.ValueKind == JsonValueKind.String && item.GetString() == "thixapps-store");
            if (!audienceOk || !root.TryGetProperty("iat", out var iatValue) || !iatValue.TryGetInt64(out var iat) ||
                !root.TryGetProperty("exp", out var expValue) || !expValue.TryGetInt64(out var exp))
            {
                return TicketInvalid();
            }

            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (now > exp + 60)
            {
                return Error(HttpStatusCode.Unauthorized, "ticket_expired", "Die Anmeldung ist abgelaufen.");
            }

            if (iat > now + 60 || exp - iat is <= 0 or > 600 || StoreApi.StringOf(root, "sub") is not { } subject || !SubjectPattern().IsMatch(subject))
            {
                return TicketInvalid();
            }

            account = new Account(issuer.TrimEnd('/'), subject, StoreApi.StringOf(root, "name") ?? "", StoreApi.StringOf(root, "preferred_username") ?? "");
            return null;
        }
        catch (Exception exception) when (exception is JsonException or CryptographicException or InvalidOperationException)
        {
            return TicketInvalid();
        }
    }

    /// <summary>The trusted issuers with their keys (kid → x, y), read from <see cref="Trusted"/>.</summary>
    private Dictionary<string, Dictionary<string, (byte[] X, byte[] Y)>> TrustedIssuers()
    {
        var issuers = new Dictionary<string, Dictionary<string, (byte[] X, byte[] Y)>>(StringComparer.Ordinal);
        foreach (var text in Trusted)
        {
            using var document = JsonDocument.Parse(text);
            var issuer = StoreApi.StringOf(document.RootElement, "issuer")!.TrimEnd('/');
            var keys = new Dictionary<string, (byte[] X, byte[] Y)>(StringComparer.Ordinal);
            foreach (var key in document.RootElement.GetProperty("keys").EnumerateArray())
            {
                keys[StoreApi.StringOf(key, "kid")!] = (ReleaseSignature.FromBase64Url(StoreApi.StringOf(key, "x")!), ReleaseSignature.FromBase64Url(StoreApi.StringOf(key, "y")!));
            }

            issuers[issuer] = keys;
        }

        return issuers;
    }

    private static HttpResponseMessage TicketInvalid() => Error(HttpStatusCode.Unauthorized, "ticket_invalid", "Die Anmeldung konnte nicht geprüft werden.");

    private static HttpResponseMessage Error(HttpStatusCode status, string code, string message) => Json(status, writer =>
    {
        writer.WriteString("error", code);
        writer.WriteString("message", message);
    });

    private static HttpResponseMessage Json(HttpStatusCode status, Action<Utf8JsonWriter> write)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            write(writer);
            writer.WriteEndObject();
        }

        var response = new HttpResponseMessage(status) { Content = new ByteArrayContent(stream.ToArray()) };
        response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        return response;
    }

    [GeneratedRegex("^[A-Za-z0-9._:-]{1,80}$", RegexOptions.CultureInvariant)]
    private static partial Regex SubjectPattern();

    /// <summary>The account of a ticket: the issuer, its subject, the name and the user name it says.</summary>
    private sealed record Account(string Issuer, string Subject, string Name, string UserName);
}
