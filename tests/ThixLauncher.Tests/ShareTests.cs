using ThixLauncher.Core.Business;
using ThixLauncher.Core.Infrastructure;

namespace ThixLauncher.Tests;

/// <summary>"Teilen": the link of an app is its page on the website, offered only while that page is there for everybody.</summary>
public sealed class ShareTests
{
    [Fact]
    public async Task The_link_of_an_app_is_its_page_on_the_website_and_the_website_says_whether_it_is_public()
    {
        using var data = new TestData();
        var clip = AppCatalog.Find("thixclip")!;
        Assert.Equal("https://thixapps.de/apps/clip", StoreService.WebPageUrl(clip));
        Assert.Equal(WebPageState.Public, await StoreService.CheckWebPageAsync(clip));
        Assert.Equal(WebPageState.Public, await StoreService.CheckWebPageAsync(clip)); // kept for an hour: asked once
        Assert.Equal(1, data.Store.WebPageCalls);

        // the store hides KommasKorrektus from the website's visitors: its page is not public, a link would end in "not found"
        data.Store.PublicHidden.Add("kommaskorrektus");
        var komma = AppCatalog.Find("kommaskorrektus")!;
        Assert.Equal("https://thixapps.de/apps/komma", StoreService.WebPageUrl(komma));
        Assert.Equal(WebPageState.NotPublic, await StoreService.CheckWebPageAsync(komma));

        // no connection: the website cannot say – not kept, asked again next time
        var note = AppCatalog.Find("thixnote")!;
        data.Store.IsReachable = false;
        Assert.Equal(WebPageState.Unknown, await StoreService.CheckWebPageAsync(note));
        data.Store.IsReachable = true;
        Assert.Equal(WebPageState.Public, await StoreService.CheckWebPageAsync(note));

        // a personal app is never on the website: no link at all
        await CloudService.ConnectAsync(SampleCloud.Address, SampleCloud.UserName, SampleCloud.Password, "ANNA-PC");
        await CatalogService.RefreshAsync(manual: true);
        await AppService.RefreshAsync();
        var lab = AppService.Find("thixlab")!;
        Assert.True(lab.IsPersonal);
        Assert.Null(StoreService.WebPageUrl(lab));
        Assert.Equal(WebPageState.None, await StoreService.CheckWebPageAsync(lab));
    }
}
