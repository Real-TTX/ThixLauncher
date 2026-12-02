using System.Text.Json.Nodes;
using ThixLauncher.Core.Business;
using ThixLauncher.Core.Infrastructure;
using ThixLauncher.Core.Models;

namespace ThixLauncher.Tests;

/// <summary>
/// The catalog of the website (<see cref="WebCatalog"/>): docs/catalog.json is what the catalog says (the website reads that file), every app
/// has its own short name for its page, and every address points where the launcher itself looks.
/// </summary>
public sealed class WebCatalogTests
{
    [Fact]
    public void The_catalog_file_of_the_website_is_up_to_date()
    {
        var path = Path.Combine(Repository.Root, WebCatalog.FilePath);
        var expected = WebCatalog.Json();
        if (Environment.GetEnvironmentVariable("THIXLAUNCHER_WRITE_CATALOG") == "1")
        {
            File.WriteAllText(path, expected);
        }

        Assert.True(File.Exists(path), $"{WebCatalog.FilePath} is missing: run the tests with THIXLAUNCHER_WRITE_CATALOG=1");
        Assert.True(expected == File.ReadAllText(path).Replace("\r\n", "\n"),
            $"{WebCatalog.FilePath} is not the catalog any more: run the tests with THIXLAUNCHER_WRITE_CATALOG=1");
    }

    [Fact]
    public async Task Personal_apps_never_reach_the_catalog_of_the_website_also_when_the_cache_holds_some()
    {
        using var data = new TestData();
        await CloudService.ConnectAsync(SampleCloud.Address, SampleCloud.UserName,
            SampleCloud.Password, "ANNA-PC");
        await CatalogService.RefreshAsync(manual: true);
        Assert.NotEmpty(CatalogService.KnownApps);

        var json = WebCatalog.Json();
        Assert.DoesNotContain("thixlab", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("thixbeta", json, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(json, File.ReadAllText(Path.Combine(Repository.Root, WebCatalog.FilePath)).Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    [Fact]
    public void Every_app_has_a_short_name_of_its_own_in_lower_case_letters()
    {
        var names = AppCatalog.Apps.Select(app => app.ShortName).ToList();
        Assert.All(names, name => Assert.Matches("^[a-z]+$", name));
        Assert.Equal(names.Count, names.Distinct().Count());
    }

    [Fact]
    public void The_catalog_names_every_app_with_its_manifest_its_icon_and_its_pictures()
    {
        var catalog = JsonNode.Parse(WebCatalog.Json())!;
        Assert.Equal(WebCatalog.Format, (int)catalog["format"]!);
        Assert.Equal("https://github.com/Real-TTX/ThixLauncher/releases/download/release-channel/thixlauncher-update.json",
            (string?)catalog["launcher"]!["manifest"]);

        var apps = catalog["apps"]!.AsArray();
        Assert.Equal(AppCatalog.Apps.Count, apps.Count);
        var mail = apps.Single(app => (string?)app!["id"] == "thixmail")!;
        Assert.Equal("mail", (string?)mail["shortName"]);
        Assert.Equal("https://github.com/Real-TTX/ThixOffice/releases/download/release-channel/thixmail-update.json", (string?)mail["manifest"]);
        Assert.Equal("https://raw.githubusercontent.com/Real-TTX/ThixLauncher/main/src/ThixLauncher/Assets/apps/thixmail.png", (string?)mail["icon"]);
        Assert.True((bool)mail["cloud"]!);

        // the features with what the store says about them; an app without any has an empty list
        var feature = Assert.Single(mail["features"]!.AsArray())!;
        Assert.Equal("cloud", (string?)feature["id"]);
        Assert.Equal("Cloud", (string?)feature["name"]);
        Assert.Equal("Synchronisiert über MatCloud auf allen Geräten", (string?)feature["description"]);
        Assert.Empty(apps.Single(app => (string?)app!["id"] == "thixtunnel")!["features"]!.AsArray());

        foreach (var app in AppCatalog.Apps)
        {
            Assert.True(File.Exists(Path.Combine(Repository.Root, WebCatalog.AppIconFolder, app.Id + ".png")), app.Id + " has no logo");
            var entry = apps.Single(node => (string?)node!["id"] == app.Id)!;
            var pictures = entry["screenshots"]!.AsArray();
            Assert.Equal(app.Screenshots.Count, pictures.Count);
            Assert.All(pictures, picture => Assert.StartsWith($"https://raw.githubusercontent.com/{app.Repository}/main/", (string?)picture!["url"]));
            Assert.Equal(app.Features.Select(AppFeatures.Key), entry["features"]!.AsArray().Select(feature => (string?)feature!["id"]));
            Assert.Equal(app.CloudApp is not null, (bool)entry["cloud"]!);
        }

        Assert.True(File.Exists(Path.Combine(Repository.Root, WebCatalog.LauncherIconPath)));
    }
}
