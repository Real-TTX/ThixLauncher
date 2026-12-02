using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using ThixLauncher.Core.Business;
using ThixLauncher.Core.Infrastructure;
using ThixLauncher.Core.Models;

namespace ThixLauncher.Tests;

/// <summary>
/// The rules for every field of a personal app (docs/PERSONAL-APPS.md §6) with the examples of the table, the values the launcher keeps for
/// itself, the collision with a built-in app, and that a bad entry is dropped alone – in a catalog and in the cache.
/// </summary>
public sealed class PersonalCatalogValidationTests
{
    private static readonly byte[] Logo = SamplePicture.Logo("thixlab", 128);

    /// <summary>The example entry of §5.3 with a logo.</summary>
    private static JsonObject Entry() => new()
    {
        ["id"] = "thixlab",
        ["shortName"] = "lab",
        ["name"] = "ThixLab",
        ["tagline"] = "Experimente, die noch nicht öffentlich sind",
        ["description"] = "Erster Absatz.\nZweiter Absatz.",
        ["icon"] = "flask",
        ["windowsExecutable"] = "ThixLab.exe",
        ["windowsUninstallKey"] = "ThixLab",
        ["windowsQuietInstallArguments"] = "--update",
        ["macBundleName"] = "ThixLab.app",
        ["macBundleId"] = "info.schmoldt.thixlab",
        ["cloudApp"] = null,
        ["packagePatterns"] = new JsonObject
        {
            ["win-x64"] = "^ThixLabSetup\\.exe$",
            ["osx-arm64"] = "^ThixLab-macOS-arm64\\.zip$",
            ["osx-x64"] = "^ThixLab-macOS-x64\\.zip$",
        },
        ["logo"] = new JsonObject { ["sha256"] = Sha(Logo), ["png"] = Convert.ToBase64String(Logo) },
        ["updatedAt"] = "2026-11-30T18:12:00Z",
    };

    [Fact]
    public void The_example_entry_is_read()
    {
        var entry = Read(Entry(), out var problem);
        Assert.Null(problem);
        var app = entry!.App;
        Assert.Equal(("thixlab", "lab", "ThixLab", FeedKind.Store), (app.Id, app.ShortName, app.Name, app.Feed));
        Assert.True(app.IsPersonal);
        Assert.Equal("Erster Absatz.\nZweiter Absatz.", app.Description);
        Assert.Equal(("ThixLab.exe", "ThixLab", "--update"), (app.WindowsExecutable, app.WindowsUninstallKey, app.WindowsQuietInstallArguments));
        Assert.Equal(("ThixLab.app", "info.schmoldt.thixlab"), (app.MacBundleName, app.MacBundleId));
        Assert.Equal(("", (string?)null, (Guid?)null), (app.Repository, app.ManifestFileName, app.WindowsMsiUpgradeCode));
        Assert.Empty(app.Screenshots);
        Assert.Equal("", app.ProjectUrl);
        Assert.Equal(Sha(Logo), app.LogoSha256);
        Assert.Equal(Logo, entry.LogoPng);
        Assert.Equal(3, app.PackagePatterns.Count);
    }

    [Theory]
    [InlineData("id", "ThixLab")]
    [InlineData("id", "thix-lab")]
    [InlineData("id", "thixlauncher")]
    [InlineData("id", "launcher")]
    [InlineData("id", "x")]
    [InlineData("shortName", "lab2")]
    [InlineData("shortName", "launcher")]
    [InlineData("name", "")]
    [InlineData("name", "   ")]
    [InlineData("name", "ThixLab mit einem Namen, der viel zu lang ist")]
    [InlineData("icon", "Flask!")]
    [InlineData("windowsExecutable", "lab.exe")]
    [InlineData("windowsExecutable", "..\\x.exe")]
    [InlineData("windowsExecutable", "ThixLauncher.exe")]
    [InlineData("windowsExecutable", "ThixLauncherSetup.exe")]
    [InlineData("windowsUninstallKey", "ThixLab\\..")]
    [InlineData("windowsUninstallKey", "Lab")]
    [InlineData("windowsUninstallKey", "ThixLauncher")]
    [InlineData("windowsQuietInstallArguments", "--x & calc")]
    [InlineData("windowsQuietInstallArguments", "--update \"x\"")]
    [InlineData("macBundleName", "Lab.app")]
    [InlineData("macBundleName", "ThixLauncher.app")]
    [InlineData("macBundleId", "com.evil.x")]
    [InlineData("macBundleId", "info.schmoldt.thixlauncher")]
    [InlineData("updatedAt", "2026-11-30T18:12:00")]
    [InlineData("updatedAt", "gestern")]
    public void A_wrong_value_drops_the_entry(string field, string value)
    {
        var entry = Entry();
        entry[field] = value;
        Assert.Null(Read(entry, out var problem));
        Assert.Equal(field, problem);
    }

    [Theory]
    [InlineData("shortName", "lab")]
    [InlineData("icon", "rocket")]
    [InlineData("windowsQuietInstallArguments", "--update --quiet")]
    [InlineData("windowsQuietInstallArguments", "/S")]
    [InlineData("macBundleId", "de.thixapps.thixlab")]
    public void A_right_value_is_taken(string field, string value)
    {
        var entry = Entry();
        entry[field] = value;
        Assert.NotNull(Read(entry, out var problem));
        Assert.Null(problem);
    }

    [Fact]
    public void Texts_have_their_lengths_and_no_control_characters()
    {
        Assert.Null(Read(With("tagline", new string('a', 121)), out _));
        Assert.NotNull(Read(With("tagline", new string('a', 120)), out _));
        Assert.Null(Read(With("tagline", "Zeile\nZeile"), out _));
        Assert.Null(Read(With("description", new string('a', 2001)), out _));
        Assert.Null(Read(With("description", "Glocke\u0007"), out _));
        Assert.Equal("ThixLab", Read(With("name", "  ThixLab  "), out _)!.App.Name);

        // a missing icon is "apps", a missing tagline or description is empty
        var entry = Entry();
        entry["icon"] = null;
        entry["tagline"] = null;
        entry["description"] = null;
        var app = Read(entry, out _)!.App;
        Assert.Equal(("apps", "", ""), (app.Icon, app.Tagline, app.Description));
    }

    [Fact]
    public void The_technical_names_are_required_with_a_package_for_their_system()
    {
        Assert.Equal("windowsExecutable", Problem(With("windowsExecutable", null)));
        Assert.Equal("windowsUninstallKey", Problem(With("windowsUninstallKey", null)));
        Assert.Equal("macBundleName", Problem(With("macBundleName", null)));
        Assert.Equal("macBundleId", Problem(With("macBundleId", null)));

        // without a package for Windows the Windows names may be missing
        var macOnly = Entry();
        macOnly["packagePatterns"] = new JsonObject { ["osx-arm64"] = "^ThixLab-macOS-arm64\\.zip$" };
        macOnly["windowsExecutable"] = null;
        macOnly["windowsUninstallKey"] = null;
        var app = Read(macOnly, out _)!.App;
        Assert.Equal(("", ""), (app.WindowsExecutable, app.WindowsUninstallKey));
    }

    [Fact]
    public void A_personal_app_has_no_Windows_Installer_family()
    {
        Assert.Equal("windowsMsiUpgradeCode", Problem(With("windowsMsiUpgradeCode", Guid.NewGuid().ToString())));
        Assert.NotNull(Read(With("windowsMsiUpgradeCode", null), out _));
    }

    [Fact]
    public void The_package_patterns_are_anchored_regular_expressions_of_the_three_systems()
    {
        Assert.Equal("packagePatterns", Problem(With("packagePatterns", new JsonObject { ["win-x64"] = "ThixLab.*" })));
        Assert.Equal("packagePatterns", Problem(With("packagePatterns", new JsonObject { ["win-x64"] = "^ThixLab(Setup\\.exe$" })));
        Assert.Equal("packagePatterns", Problem(With("packagePatterns", new JsonObject { ["linux-x64"] = "^ThixLab$" })));
        Assert.Equal("packagePatterns", Problem(With("packagePatterns", new JsonObject())));
        Assert.Equal("packagePatterns", Problem(With("packagePatterns", null)));
        Assert.Equal("packagePatterns", Problem(With("packagePatterns", new JsonObject { ["win-x64"] = "^" + new string('a', 200) + "$" })));
    }

    [Fact]
    public void The_cloud_app_is_taken_only_when_MatCloud_knows_it_and_no_built_in_app_has_it()
    {
        Assert.Null(Read(With("cloudApp", "clip"), out _)!.App.CloudApp);
        Assert.Null(Read(With("cloudApp", "launcher"), out _)!.App.CloudApp);
        Assert.Null(Read(With("cloudApp", "unbekannt"), out _)!.App.CloudApp);
        Assert.Null(Read(With("cloudApp", "Clip!"), out _)!.App.CloudApp);
        Assert.Null(Read(With("cloudApp", "komma"), out _)!.App.CloudApp);   // KommasKorrektus is built in now
        Assert.Equal("drive", Read(With("cloudApp", "drive"), out _)!.App.CloudApp);
    }

    [Fact]
    public void A_logo_is_a_small_square_PNG_whose_SHA_256_matches()
    {
        Assert.Null(Read(WithLogo(SamplePicture.Logo("x", 600)), out _));                                 // 600 px
        Assert.Null(Read(WithLogo(SamplePicture.Png("x", 128, 64)), out _));                               // not square
        Assert.Null(Read(WithLogo(SamplePicture.Logo("x", 32)), out _));                                   // too small
        Assert.Null(Read(WithLogo([0xFF, 0xD8, 0xFF, 0xE0, .. new byte[200]]), out _));                    // JPEG
        Assert.Null(Read(WithLogo([.. Logo, .. new byte[100 * 1024]]), out _));                            // 100 KB
        var wrongSha = Entry();
        wrongSha["logo"] = new JsonObject { ["sha256"] = new string('0', 64), ["png"] = Convert.ToBase64String(Logo) };
        Assert.Equal("logo", Problem(wrongSha));

        // without the bytes only when the launcher said it has that logo
        var known = Entry();
        known["logo"] = new JsonObject { ["sha256"] = Sha(Logo), ["png"] = null };
        Assert.Null(Read(known, out _));
        var taken = PersonalAppRules.Read(Parse(known), fromCache: false, new Dictionary<string, string> { ["thixlab"] = Sha(Logo) }, out _);
        Assert.Equal(Sha(Logo), taken!.App.LogoSha256);
        Assert.Null(taken.LogoPng);

        // no logo at all
        Assert.Null(Read(With("logo", null), out _)!.App.LogoSha256);
    }

    [Fact]
    public void The_launcher_keeps_its_own_values_and_those_of_the_built_in_apps()
    {
        var lab = Read(Entry(), out _)!.App;
        Assert.False(PersonalAppRules.IsReserved(lab));
        Assert.True(PersonalAppRules.IsReserved(lab with { WindowsUninstallKey = "thixlauncher" }));
        Assert.True(PersonalAppRules.IsReserved(lab with { MacBundleId = "INFO.SCHMOLDT.THIXLAUNCHER" }));
        Assert.True(PersonalAppRules.IsReserved(lab with { WindowsExecutable = "ThixLauncherSetup.exe" }));

        Assert.Null(PersonalAppRules.CollisionWith(lab, AppCatalog.Apps));
        Assert.Equal("id", PersonalAppRules.CollisionWith(lab with { Id = "thixclip" }, AppCatalog.Apps));
        Assert.Equal("shortName", PersonalAppRules.CollisionWith(lab with { ShortName = "clip" }, AppCatalog.Apps));
        Assert.Equal("windowsUninstallKey", PersonalAppRules.CollisionWith(lab with { WindowsUninstallKey = "thixclip" }, AppCatalog.Apps));
        Assert.Equal("windowsExecutable", PersonalAppRules.CollisionWith(lab with { WindowsExecutable = "ThixNote.exe" }, AppCatalog.Apps));
        Assert.Equal("macBundleName", PersonalAppRules.CollisionWith(lab with { MacBundleName = "ThixFred.app" }, AppCatalog.Apps));
        Assert.Equal("macBundleId", PersonalAppRules.CollisionWith(lab with { MacBundleId = "info.schmoldt.thixclip" }, AppCatalog.Apps));
    }

    [Fact]
    public void The_download_address_is_one_of_the_two_hosts_of_GitHub_over_https()
    {
        Assert.True(StoreApi.IsAllowedDownloadUrl("https://release-assets.githubusercontent.com/github-production-release-asset/1/2?sig=x"));
        Assert.True(StoreApi.IsAllowedDownloadUrl("https://objects.githubusercontent.com/github-production-release-asset-2e65be/1"));
        Assert.False(StoreApi.IsAllowedDownloadUrl("http://release-assets.githubusercontent.com/x"));
        Assert.False(StoreApi.IsAllowedDownloadUrl("https://raw.githubusercontent.com/Real-TTX/ThixLab/main/x.exe"));
        Assert.False(StoreApi.IsAllowedDownloadUrl("https://example.com/x.exe"));
        Assert.False(StoreApi.IsAllowedDownloadUrl("https://user@release-assets.githubusercontent.com/x"));
        Assert.False(StoreApi.IsAllowedDownloadUrl("https://release-assets.githubusercontent.com:8443/x"));
        Assert.False(StoreApi.IsAllowedDownloadUrl("https://release-assets.githubusercontent.com.evil.example/x"));
        Assert.False(StoreApi.IsAllowedDownloadUrl(null));
    }

    [Fact]
    public void Only_a_loopback_address_over_https_replaces_the_store()
    {
        Assert.Equal("https://thixapps.de", StoreApi.ReadBaseUrl(null));
        Assert.Equal("https://localhost:5081", StoreApi.ReadBaseUrl("https://localhost:5081"));
        Assert.Equal("https://127.0.0.1:5081", StoreApi.ReadBaseUrl("https://127.0.0.1:5081/"));
        Assert.Equal("https://thixapps.de", StoreApi.ReadBaseUrl("https://evil.example"));
        Assert.Equal("https://thixapps.de", StoreApi.ReadBaseUrl("https://localhost.evil.example"));
        Assert.Equal("https://thixapps.de", StoreApi.ReadBaseUrl("https://user@localhost:5081"));

        // plain http never: whoever listens on a loopback port first would get the real ticket of MatCloud
        Assert.Equal("https://thixapps.de", StoreApi.ReadBaseUrl("http://localhost:5080"));
        Assert.Equal("https://thixapps.de", StoreApi.ReadBaseUrl("http://127.0.0.1:5080/"));
    }

    [Fact]
    public async Task A_bad_entry_of_a_catalog_drops_only_itself()
    {
        using var data = new TestData();
        data.Store.Apps.Add(SampleStoreApp.Named("ThixLeer", "leer", "", "apps", withLogo: false));
        data.Store.App("thixleer").Name = "";
        data.Store.Apps.Add(SampleStoreApp.Named("ThixMsi", "msi", "", "apps", withLogo: false));
        data.Store.App("thixmsi").WindowsMsiUpgradeCode = Guid.NewGuid().ToString();
        data.Store.Grants.UnionWith(["thixleer", "thixmsi"]);
        await CloudService.ConnectAsync(SampleCloud.Address, SampleCloud.UserName, SampleCloud.Password, "ANNA-PC");
        await CatalogService.RefreshAsync(manual: true);

        Assert.Equal(PersonalCatalogState.Ready, CatalogService.Status.State);
        Assert.Equal(["thixbeta", "thixlab"], CatalogService.KnownApps.Select(app => app.Id));
    }

    [Fact]
    public async Task A_reserved_or_colliding_entry_of_the_cache_drops_out_when_it_is_read()
    {
        using var data = new TestData();
        var good = Entry();
        good.Remove("logo");
        good["logoSha256"] = null;
        var reserved = Entry();
        reserved.Remove("logo");
        reserved["id"] = "thixeins";
        reserved["shortName"] = "eins";
        reserved["windowsUninstallKey"] = "ThixLauncher";
        var colliding = Entry();
        colliding.Remove("logo");
        colliding["id"] = "thixzwei";
        colliding["shortName"] = "zwei";
        colliding["windowsUninstallKey"] = "ThixClip";
        var cache = new JsonObject
        {
            ["version"] = 1,
            ["serverUrl"] = SampleCloud.Address,
            ["deviceId"] = 101,
            ["accountKey"] = new string('a', 64),
            ["accountName"] = "Anna Beispiel",
            ["fetchedAt"] = "2026-12-01T10:00:01Z",
            ["apps"] = new JsonArray(),
            ["retained"] = new JsonArray(good, reserved, colliding),
        };
        Directory.CreateDirectory(AppPaths.DataDirectory);
        await File.WriteAllTextAsync(Path.Combine(AppPaths.DataDirectory, CatalogService.CacheFileName), cache.ToJsonString());

        await CatalogService.LoadCacheAsync();
        Assert.Equal(["thixlab"], CatalogService.KnownApps.Select(app => app.Id));

        // an unreadable cache counts as empty
        await File.WriteAllTextAsync(Path.Combine(AppPaths.DataDirectory, CatalogService.CacheFileName), "{ kaputt");
        CatalogService.ResetForTests();
        await CatalogService.LoadCacheAsync();
        Assert.Empty(CatalogService.KnownApps);
    }

    private static JsonObject With(string field, JsonNode? value)
    {
        var entry = Entry();
        entry[field] = value;
        return entry;
    }

    private static JsonObject WithLogo(byte[] png)
    {
        var entry = Entry();
        entry["logo"] = new JsonObject { ["sha256"] = Sha(png), ["png"] = Convert.ToBase64String(png) };
        return entry;
    }

    private static string? Problem(JsonObject entry)
    {
        Read(entry, out var problem);
        return problem;
    }

    private static PersonalAppEntry? Read(JsonObject entry, out string? problem) =>
        PersonalAppRules.Read(Parse(entry), fromCache: false, null, out problem);

    private static JsonElement Parse(JsonObject entry) => JsonDocument.Parse(entry.ToJsonString()).RootElement.Clone();

    private static string Sha(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}
