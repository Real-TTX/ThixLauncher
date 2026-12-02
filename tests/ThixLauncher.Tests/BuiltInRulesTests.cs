using ThixLauncher.Core.Business;
using ThixLauncher.Core.Infrastructure;
using ThixLauncher.Core.Models;

namespace ThixLauncher.Tests;

/// <summary>
/// The rules of the BUILT-IN apps from the store on thixapps.de (docs/PERSONAL-APPS.md §12): without sign-in the launcher asks GET /public
/// (no ticket), signed in it takes "hidden" of the account's catalog; a hidden app is not offered, an installed one stays; both rules are
/// kept on disk; a store before §12 hides nothing – with the store and the computer in memory.
/// </summary>
public sealed class BuiltInRulesTests
{
    private static Task SignInAsync() => CloudService.ConnectAsync(SampleCloud.Address, SampleCloud.UserName, SampleCloud.Password, "ANNA-PC");

    private static bool Shown(string id) => AppService.Apps.Any(app => app.Id == id);

    [Fact]
    public async Task Without_sign_in_the_launcher_asks_the_public_rules_without_a_ticket_and_hides_what_they_name()
    {
        using var data = new TestData();
        data.Store.PublicHidden.Add("thixphoto");
        Assert.True(Shown("thixphoto"));

        await CatalogService.RefreshAsync(manual: true);
        Assert.Equal(1, data.Store.PublicCalls);
        Assert.Equal(0, data.Store.IssuerCalls + data.Store.CatalogCalls);   // nothing of the personal apps: not signed in
        Assert.Empty(data.Store.TicketsSeen);
        Assert.Equal([PersonalAppRules.StorePlatform!], data.Store.PublicPlatforms);
        Assert.False(Shown("thixphoto"));
        Assert.True(Shown("thixclip"));
        Assert.True(CatalogService.IsHidden(AppCatalog.Find("thixphoto")!));
        Assert.Equal(AppCatalog.Apps.Count - 1, AppService.Apps.Count);

        // not offered: installing it is refused
        var refused = await Assert.ThrowsAsync<BusinessException>(() => AppService.InstallAsync("thixphoto"));
        Assert.Equal("ThixPhoto wird auf diesem System gerade nicht angeboten.", refused.Message);

        // kept on disk: after a restart the rules count before the store is asked again
        Assert.True(File.Exists(Path.Combine(AppPaths.DataDirectory, CatalogService.PublicRulesFileName)));
        CatalogService.ResetForTests();
        Assert.True(Shown("thixphoto"));
        await CatalogService.LoadCacheAsync();
        Assert.False(Shown("thixphoto"));

        // the store does not answer: the kept rules count on
        data.Store.IsReachable = false;
        await CatalogService.RefreshAsync(manual: true);
        Assert.False(Shown("thixphoto"));

        // the owner makes it public again
        data.Store.IsReachable = true;
        data.Store.PublicHidden.Clear();
        await CatalogService.RefreshAsync(manual: true);
        Assert.True(Shown("thixphoto"));
        Assert.False(CatalogService.HidesAny);
    }

    [Fact]
    public async Task An_installed_app_stays_shown_and_keeps_its_updates_while_it_is_hidden()
    {
        using var data = new TestData();
        data.System.Add(AppCatalog.Find("thixclip")!, "0.1.9-20261110");
        data.Store.PublicHidden.UnionWith(["thixclip", "thixnote"]);
        await CatalogService.RefreshAsync(manual: true);
        await AppService.DetectInstalledAsync();
        await AppService.RefreshAsync();

        Assert.True(Shown("thixclip"));
        Assert.False(Shown("thixnote"));
        var clip = AppService.Get("thixclip");
        Assert.Equal(AppState.UpdateAvailable, clip.State);
        Assert.Null(await AppService.InstallAsync("thixclip"));   // the update installs
    }

    [Fact]
    public async Task Signed_in_the_rules_of_the_account_count_and_a_grant_shows_what_is_hidden_from_everyone_else()
    {
        using var data = new TestData();
        data.Store.PublicHidden.UnionWith(["thixphoto", "thixdock"]);
        data.Store.AccountHidden.Add("thixdock");   // ThixPhoto is granted to the account (or for every signed-in one), ThixDock not
        await CatalogService.RefreshAsync(manual: true);
        Assert.False(Shown("thixphoto"));

        await SignInAsync();
        await CatalogService.RefreshAsync(manual: true);
        Assert.Equal(PersonalCatalogState.Ready, CatalogService.Status.State);
        Assert.Equal(1, data.Store.PublicCalls);   // with the catalog of the account the public rules are not asked
        Assert.True(Shown("thixphoto"));
        Assert.False(Shown("thixdock"));

        // after a restart, signed in as the account of the cache: its rules count before the store is asked
        CatalogService.ResetForTests();
        await CatalogService.LoadCacheAsync();
        Assert.True(Shown("thixphoto"));
        Assert.False(Shown("thixdock"));

        // the store does not answer: the account's rules count on
        data.Store.IsReachable = false;
        await CatalogService.RefreshAsync(manual: true);
        Assert.Equal(PersonalCatalogState.Unavailable, CatalogService.Status.State);
        Assert.True(Shown("thixphoto"));

        // signed out: the public rules again
        data.Store.IsReachable = true;
        await CloudService.DisconnectAsync();
        await CatalogService.RefreshAsync(manual: true);
        Assert.False(Shown("thixphoto"));
        Assert.False(Shown("thixdock"));
    }

    [Fact]
    public async Task A_MatCloud_the_store_does_not_trust_gets_the_public_rules()
    {
        using var data = new TestData();
        data.Cloud.UntrustedIssuer = true;
        data.Store.PublicHidden.Add("thixphoto");
        await SignInAsync();
        await CatalogService.RefreshAsync(manual: true);
        Assert.Equal(PersonalCatalogState.IssuerUntrusted, CatalogService.Status.State);
        Assert.Empty(data.Store.TicketsSeen);
        Assert.Equal(1, data.Store.PublicCalls);
        Assert.False(Shown("thixphoto"));
    }

    [Fact]
    public async Task A_store_before_the_rules_hides_nothing_and_a_wrong_form_is_not_taken()
    {
        using var data = new TestData();

        // no route GET /public (404 without a body): nothing hidden, nothing breaks
        data.Store.NoPublicRoute = true;
        data.Store.PublicHidden.Add("thixphoto");
        await CatalogService.RefreshAsync(manual: true);
        Assert.True(Shown("thixphoto"));

        // a catalog without "hidden": the account's apps, nothing hidden
        data.Store.NoPublicRoute = false;
        data.Store.OmitHidden = true;
        await SignInAsync();
        await CatalogService.RefreshAsync(manual: true);
        Assert.Equal(PersonalCatalogState.Ready, CatalogService.Status.State);
        Assert.True(Shown("thixphoto"));
        Assert.Contains(AppService.Apps, app => app.Id == "thixlab");

        // "hidden" that is not a list: the catalog counts as not reachable, the public answer of the wrong form is not taken either
        data.Store.OmitHidden = false;
        data.Store.HiddenNotAList = true;
        await CatalogService.RefreshAsync(manual: true);
        Assert.Equal(PersonalCatalogState.Unavailable, CatalogService.Status.State);
        Assert.True(Shown("thixphoto"));
    }

    [Fact]
    public void The_hidden_list_takes_only_ids_and_at_most_its_limit()
    {
        using var document = System.Text.Json.JsonDocument.Parse(
            "{\"hidden\":[\"thixphoto\",\"Thix-Evil\",\"../x\",\"a\"," + string.Join(',', Enumerable.Range(0, 600).Select(i => $"\"app{i}\"")) + "]}");
        var hidden = StoreApi.ReadHidden(document.RootElement)!;
        Assert.Contains("thixphoto", hidden);
        Assert.DoesNotContain("Thix-Evil", hidden);
        Assert.DoesNotContain("../x", hidden);
        Assert.DoesNotContain("a", hidden);
        Assert.Equal(StoreApi.MaxHidden - 3, hidden.Count);   // the first 500 entries, three of them no id

        using var numbers = System.Text.Json.JsonDocument.Parse("{\"hidden\":[1]}");
        Assert.Null(StoreApi.ReadHidden(numbers.RootElement));
        using var none = System.Text.Json.JsonDocument.Parse("{}");
        Assert.Empty(StoreApi.ReadHidden(none.RootElement)!);
    }
}
