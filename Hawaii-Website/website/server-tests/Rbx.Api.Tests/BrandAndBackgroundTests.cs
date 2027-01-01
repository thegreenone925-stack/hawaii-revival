using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Tests;

[Collection("db")]
public class BrandAndBackgroundTests(TestApp app) : CommerceBase(app)
{
    [Fact]
    public async Task Pages_carry_the_sites_name_and_logos()
    {
        var c = App.NewClient(); await c.SignUp("Branded");
        var page = await (await c.Get("/my/messages")).Content.ReadAsStringAsync();
        Assert.Contains("/brand/brand.js", page);
        Assert.Contains("/brand/favicon.png", page);
        Assert.DoesNotContain("- Roblox</title>", page);
        foreach (var file in new[] { "brand.js", "brand.css", "wordmark.png", "mark.png", "icon.png", "favicon.png" })
            Assert.Equal(HttpStatusCode.OK, (await c.Get("/brand/" + file)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.Get("/brand/nothing.png")).StatusCode);
    }

    [Fact]
    public async Task A_worn_background_shows_on_the_profile()
    {
        var c = App.NewClient(); var id = await c.SignUp("Scenic");
        var item = await Item("Sunset", 92, id, 0);
        async Task<System.Text.Json.JsonElement> Background() => (await Client.Json(await c.Post("/_h/apis/profile-platform-api/v1/profiles/get",
            new { profileType = "User", profileId = id.ToString(), components = new[] { new { component = "ProfileBackground" } } }))).GetProperty("components").GetProperty("ProfileBackground").GetProperty("assetId");
        Assert.Equal(System.Text.Json.JsonValueKind.Null, (await Background()).ValueKind);
        Assert.Equal(HttpStatusCode.OK, (await c.Post($"/_h/avatar/v1/avatar/assets/{item}/wear")).StatusCode);
        Assert.Equal(item, (await Background()).GetInt64());

        var file = Path.Combine(App.Services.GetRequiredService<CreatorStore>().Root, "assets", item.ToString());
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, "<roblox/>");
        try
        {
            var location = (await Client.Json(await c.Get($"/_h/assetdelivery/v2/assetId/{item}"))).GetProperty("locations")[0].GetProperty("location").GetString()!;
            Assert.EndsWith($"uploaded-assets/{item}", location);
        }
        finally { File.Delete(file); }
    }
}
