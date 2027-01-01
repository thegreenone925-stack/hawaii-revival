using System.Collections.Concurrent;
using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;








[ApiController]
public partial class Live2026Controller(AppDb db, SiteShell shell, IConfiguration cfg) : ControllerBase
{
    string Root => cfg["Captures2026:Root"] ?? Path.Combine(Directory.GetParent(shell.Root)!.FullName, "reference", "captures", "2026-live");
    static readonly ConcurrentDictionary<string, (string Html, string Title)> Cache = new();

    (string Html, string Title) Load(string name) => Cache.GetOrAdd(name, n =>
    {
        var html = SiteRewrite.Html(System.IO.File.ReadAllText(Path.Combine(Root, n, "page.html")));
        
        html = html.Replace("<meta name=\"show-unchecked-badge\" data-show=\"True\" />", "<meta name=\"show-unchecked-badge\" data-show=\"False\" />");
        var man = JsonNode.Parse(System.IO.File.ReadAllText(Path.Combine(Root, "manifest.json")))!;
        return (html, man[n]?["title"]?.GetValue<string>() ?? "Roblox");
    });

    
    Task<IActionResult> PageNotFound() => Serve(HttpContext.CurrentUserOrNull() is null ? "notfound-anon" : "notfound", requireAuth: false, status: 404);

    record Subject(string? Id = null, string? Name = null, long? UserId = null, string? UserName = null, string? DisplayName = null, long? UniverseId = null);

    static string Slug(string s) => Regex.Replace(Regex.Replace(s, @"[^A-Za-z0-9 ]", ""), @"\s+", "-").Trim('-') is { Length: > 0 } x ? x : "unnamed";

    async Task<IActionResult> Serve(string name, Subject? subject = null, bool requireAuth = true, Func<string, Task<string>>? edit = null, int? status = null)
    {
        var me = HttpContext.CurrentUserOrNull();
        if (requireAuth && me is null) return Redirect("/login?ReturnUrl=" + Uri.EscapeDataString(Request.Path + Request.QueryString));
        var (html, title) = Load(name);
        string E(string? s) => WebUtility.HtmlEncode(s ?? "");
        if (me is not null)
        {
            var acc = await shell.AccountAsync(db, me.Id);
            
            html = Regex.Replace(html, @"<meta name=""user-data""[^>]*?/>", m => m.Value
                .Replace("[[RBX:USERID]]", me.Id.ToString()).Replace("[[RBX:USERNAME]]", E(me.Username)).Replace("[[RBX:DISPLAYNAME]]", E(me.DisplayName))
                .Replace("data-isunder13=\"false\"", $"data-isunder13=\"{(me.IsUnder13 ? "true" : "false")}\"")
                .Replace("data-ispremiumuser=\"false\"", $"data-ispremiumuser=\"{(acc.IsPremium ? "true" : "false")}\"")
                .Replace("data-membership=\"\"", acc.IsPremium ? "data-membership=\"blackbird\"" : "data-membership=\"\"") 
                .Replace("data-hasverifiedbadge=\"false\"", $"data-hasverifiedbadge=\"{(acc.HasVerifiedBadge ? "true" : "false")}\"")
                .Let(v => Regex.Replace(v, @"data-created=""[^""]*""", $"data-created=\"{acc.Created.ToUniversalTime().ToString("MM/dd/yyyy HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)}\"")), RegexOptions.Singleline);
        }
        else
        {   
            
            
            html = UserDataMeta().Replace(html, "");
            html = WrapClass().Replace(html, "<div id=\"wrap\" class=\"wrap no-gutter-ads logged-out\"");
        }
        
        var uid = subject?.UserId ?? me?.Id; var uname = subject?.UserName ?? me?.Username; var dname = subject?.DisplayName ?? me?.DisplayName;
        string Fill(string s) => s.Replace("[[RBX:USERID]]", uid?.ToString() ?? "").Replace("[[RBX:USERNAME]]", E(uname)).Replace("[[RBX:DISPLAYNAME]]", E(dname))
            .Replace("[[RBX:PAGEID]]", E(subject?.Id)).Replace("[[RBX:UNIVERSEID]]", subject?.UniverseId?.ToString() ?? "").Replace("[[RBX:PAGESLUG]]", E(Slug(subject?.Name ?? ""))).Replace("[[RBX:PAGENAME]]", E(subject?.Name));
        html = html.Replace("[[RBX:TITLE]]", Fill(title));
        if (edit is not null) html = await edit(html);
        if (status is not null) Response.StatusCode = status.Value;
        return Content(Fill(html), "text/html; charset=utf-8");
    }

    
    [GeneratedRegex(@"\s*<meta name=""user-data""[^>]*?/>")]
    private static partial Regex UserDataMeta();
    [GeneratedRegex(@"<div id=""wrap"" class=""wrap[^""]*""")]
    private static partial Regex WrapClass();
    [HttpGet("/", Order = -1)]
    public Task<IActionResult> Landing() => HttpContext.CurrentUserOrNull() is null ? Serve("login", requireAuth: false) : Task.FromResult<IActionResult>(Redirect("/home"));

    
    static readonly Dictionary<string, string> LandingGenres = new()
    {
        ["sports-racing"] = "Sports & Racing", ["simulation"] = "Simulation", ["puzzle"] = "Puzzle", ["adventure"] = "Adventure", ["shooter"] = "Shooter",
        ["rpg"] = "RPG", ["platformer"] = "Obby & Platformer", ["survival"] = "Survival", ["roleplay-social"] = "Roleplay & Avatar Sim",
        ["party-casual"] = "Party & Casual", ["strategy"] = "Strategy", ["action"] = "Action",
    };

    
    
    
    
    async Task<string> LandingGames(string html)
    {
        var m = LandingJson().Match(html);
        if (!m.Success) return html;
        var page = await LandingPage(JsonNode.Parse(m.Groups[2].Value)!.AsObject(), null);
        
        var json = page.ToJsonString().Replace("</", "<\\/");
        return html[..m.Groups[2].Index] + json + html[(m.Groups[2].Index + m.Groups[2].Length)..];
    }

    [GeneratedRegex(@"(<script id=""landing-page-api-response"" type=""application/json"">)(.*?)(</script>)", RegexOptions.Singleline)]
    private static partial Regex LandingJson();

    
    
    
    
    [HttpGet("/_h/apis/landing-page-api/pre-auth-landing")]
    public async Task<IActionResult> LandingApi([FromQuery] string? selectedOptions)
    {
        var m = LandingJson().Match(Load("landing").Html);
        if (!m.Success) return NotFound();
        var page = await LandingPage(JsonNode.Parse(m.Groups[2].Value)!.AsObject(), selectedOptions);
        return File(LandingProto.EncodeResponse(page), "application/x-protobuf");
    }

    async Task<JsonObject> LandingPage(JsonObject page, string? option)
    {
        var games = await db.Experiences.AsNoTracking().Where(e => e.IsPublic).OrderByDescending(e => e.Visits).ThenBy(e => e.Id).Take(60)
            .Select(e => new { e.Id, e.Name, e.RootPlaceId, e.Genre }).ToListAsync();
        var ids = games.Select(g => g.Id).ToList();
        var votes = await db.ExperienceVotes.AsNoTracking().Where(v => ids.Contains(v.ExperienceId)).GroupBy(v => v.ExperienceId)
            .Select(g => new { g.Key, Up = g.Count(v => v.Up), Down = g.Count(v => !v.Up) }).ToDictionaryAsync(x => x.Key);
        JsonArray Items(IEnumerable<long> pick) => new(pick.Select(id => (JsonNode)new JsonObject
        {
            ["universeId"] = id.ToString(), ["isSponsored"] = false, ["robloxComponent"] = "", ["nativeAdData"] = "", ["isContentLocked"] = false,
            ["title"] = games.First(g => g.Id == id).Name, ["subtitle"] = "", ["imageAssetId"] = "", ["videoAssetId"] = "", ["badgeText"] = "",
            ["creatorKey"] = "", ["gameItems"] = new JsonArray(), ["gameItemsCompact"] = new JsonArray(),
        }).ToArray());
        var feed = page["pageEntries"]?.AsArray().Select(e => e?["inputData"]?["verticalFeed"]).FirstOrDefault(f => f is not null);
        var skip = 0;
        if (feed?["entryMap"] is JsonObject map)
            foreach (var (key, entry) in map)
            {
                if (entry?["inputData"]?["experienceCarousel"] is JsonObject car)
                {   
                    var n = car["universeItems"]?.AsArray().Count ?? 6;
                    var pick = games.Skip(skip).Take(n).ToList(); if (pick.Count == 0) pick = games.Take(n).ToList();
                    skip += pick.Count; car["universeItems"] = Items(pick.Select(g => g.Id));
                }
                if (entry?["inputData"]?["optionSelectorCarousel"] is JsonObject sel && sel["experienceCarousel"] is JsonObject gc)
                {
                    if (option is not null && LandingGenres.ContainsKey(option) && sel["options"] is JsonArray opts)
                    {
                        sel["selectedOption"] = option;
                        foreach (var o in opts) if (o is JsonObject oo) oo["isSelected"] = oo["id"]?.GetValue<string>() == option;
                    }
                    var genre = LandingGenres.GetValueOrDefault(sel["selectedOption"]?.GetValue<string>() ?? "");
                    var n = gc["universeItems"]?.AsArray().Count ?? 4;
                    gc["universeItems"] = Items(games.Where(g => g.Genre == genre).Take(n).Select(g => g.Id));
                }
            }
        
        var hyd = new JsonObject();
        if (page["hydrationData"] is JsonObject old) foreach (var k in old.Select(x => x.Key).ToList()) hyd[k] = new JsonObject();
        var uni = new JsonObject();
        foreach (var g in games)
        {
            var v = votes.GetValueOrDefault(g.Id);
            uni[g.Id.ToString()] = new JsonObject
            {
                ["id"] = g.Id.ToString(), ["name"] = g.Name, ["description"] = "", ["rootPlaceId"] = g.RootPlaceId.ToString(), ["playerCount"] = "0",
                ["totalUpVotes"] = (v?.Up ?? 0).ToString(), ["totalDownVotes"] = (v?.Down ?? 0).ToString(), ["canonicalUrlPath"] = "",
                ["gameMinimumAge"] = 0, ["gameAgeDisplayName"] = "Maturity: Minimal", ["contentMaturity"] = "minimal", ["tags"] = new JsonArray(),
            };
        }
        hyd["universe"] = uni; page["hydrationData"] = hyd;
        return page;
    }

    [HttpGet("/login", Order = -1)] [HttpGet("/newlogin", Order = -1)]
    public IActionResult Login() => Redirect("/");

    
    
    
    
    [HttpGet("/_404", Order = -1)]
    public async Task<IActionResult> NotFoundPage([FromQuery] string? path)
    {
        var original = HttpContext.Features.Get<Microsoft.AspNetCore.Diagnostics.IStatusCodeReExecuteFeature>()?.OriginalStatusCode;
        if (original is not null && original != 404) return StatusCode(original.Value);
        if (path is not null && NotPagePath().IsMatch(path)) return NotFound();
        return await Serve("notfound", requireAuth: false, status: 404);
    }

    [GeneratedRegex(@"^/(?:_h|api|__admin|cdn|js|css|thumbs|images|fonts)(?:/|$)", RegexOptions.IgnoreCase)]
    private static partial Regex NotPagePath();

    [HttpGet("/signup", Order = -1)] [HttpGet("/CreateAccount", Order = -1)]
    public IActionResult Signup() => Redirect("/?mode=signup");

    
    [HttpGet("/account/signupredir", Order = -1)]
    public IActionResult SignupRedirect() => Redirect("/?mode=signup");

    
    static string SafeReturnUrl(string? url) => url is { Length: > 1 } && url[0] == '/' && !url.StartsWith("//") && !url.StartsWith("/\\") ? url : "/home";

    
    [HttpGet("/premium", Order = -1)]
    public IActionResult PremiumRedirect() => Redirect("/plus");

    [HttpGet("/login/forgot-password-or-username", Order = -1)]
    public Task<IActionResult> Forgot() => Serve("forgot", requireAuth: false);

    
    [HttpGet("/home", Order = -1)] public Task<IActionResult> Home() => Serve("home");
    [HttpGet("/charts", Order = -1)]
    public Task<IActionResult> Charts() => Serve("charts", requireAuth: false);
    
    [HttpGet("/games", Order = -1)] public IActionResult Games() => Redirect("/charts" + Request.QueryString);
    [HttpGet("/discover", Order = -1)]
    public Task<IActionResult> Discover() => Request.Query.ContainsKey("Keyword") ? Serve("games-search", requireAuth: false) : Task.FromResult<IActionResult>(Redirect("/charts"));
    [HttpGet("/catalog", Order = -1)] [HttpGet("/marketplace", Order = -1)]
    public Task<IActionResult> Catalog() => Serve("catalog", requireAuth: false);
    [HttpGet("/users/friends", Order = -1)] [HttpGet("/users/{id:long}/friends", Order = -1)]
    public Task<IActionResult> Friends() => Serve("friends");
    [HttpGet("/my/avatar", Order = -1)] [HttpGet("/my/character.aspx", Order = -1)]
    public Task<IActionResult> Avatar() => Serve("avatar");
    [HttpGet("/trades", Order = -1)] [HttpGet("/trade", Order = -1)] [HttpGet("/trades/{tradeId:long}/counter", Order = -1)]
    public Task<IActionResult> Trades() => Serve("trades");
    [HttpGet("/search/communities", Order = -1)] [HttpGet("/communities", Order = -1)] [HttpGet("/my/communities", Order = -1)] [HttpGet("/my/groups", Order = -1)]
    public Task<IActionResult> Communities() => Serve("communities", requireAuth: false);
    [HttpGet("/communities/create", Order = -1)] [HttpGet("/groups/create", Order = -1)]
    public Task<IActionResult> CommunityCreate() => Serve("community-create");
    [HttpGet("/search/users", Order = -1)] public Task<IActionResult> UsersSearch() => Serve("users-search", requireAuth: false);
    [HttpGet("/transactions", Order = -1)] public Task<IActionResult> Transactions() => Serve("transactions");
    
    
    
    [HttpGet("/my/account", Order = -1)]
    public Task<IActionResult> Settings([FromServices] IConfiguration config)
    {
        var domain = config["Site:Domain"];
        var own = $"'self' https://{domain} https://*.{domain}";
        Response.Headers.ContentSecurityPolicy = $"script-src {own} 'unsafe-inline' 'unsafe-eval' blob:; frame-src {own}";
        return Serve("settings");
    }
    [HttpGet("/my/messages", Order = -1)]
    public Task<IActionResult> Messages() => Serve("messages", edit: html => Task.FromResult(html.Replace("</body>",
        "<script>" + ComposeScript.Value + "</script></body>")));
    static readonly Lazy<string> ComposeScript = new(() => System.IO.File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Site", "messages-compose.js")).Replace("</script", "<\\/script"));
    
    [HttpGet("/upgrades/robux", Order = -1)] [HttpGet("/robux", Order = -1)] [HttpGet("/upgrades/robux.aspx", Order = -1)]
    public Task<IActionResult> Robux() => Serve("robux");
    [HttpGet("/plus", Order = -1)] [HttpGet("/premium/membership", Order = -1)]
    public Task<IActionResult> Premium() => Serve("premium", requireAuth: false);
    [HttpGet("/redeem", Order = -1)] public Task<IActionResult> Redeem() => Serve("redeem");
    [HttpGet("/giftcards", Order = -1)] public Task<IActionResult> GiftCards() => Serve("giftcards", requireAuth: false);
    [HttpGet("/download", Order = -1)] public Task<IActionResult> Download() => Serve("download", requireAuth: false);

    
    async Task<IActionResult> UserPage(string page, long id)
    {
        var u = await db.Users.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.Id, x.Username, x.DisplayName }).FirstOrDefaultAsync();
        return u is null ? await PageNotFound() : await Serve(page, new Subject(u.Id.ToString(), u.Username, u.Id, u.Username, u.DisplayName), requireAuth: page == "profile" ? false : true);
    }
    [HttpGet("/users/{id:long}/profile", Order = -1)] public Task<IActionResult> Profile(long id) => UserPage("profile", id);
    
    [HttpGet("/users/profile", Order = -1)]
    public IActionResult OwnProfile()
    {
        var me = HttpContext.CurrentUserOrNull();
        return me is null
            ? Redirect("/login?ReturnUrl=" + Uri.EscapeDataString("/users/profile"))
            : Redirect($"/users/{me.Id}/profile{Request.QueryString}");
    }
    [HttpGet("/users/{id:long}/inventory", Order = -1)] public Task<IActionResult> Inventory(long id) => UserPage("inventory", id);
    
    [HttpGet("/users/inventory", Order = -1)]
    public IActionResult OwnInventory()
    {
        var me = HttpContext.CurrentUserOrNull();
        return me is null
            ? Redirect("/login?ReturnUrl=" + Uri.EscapeDataString("/users/inventory"))
            : Redirect($"/users/{me.Id}/inventory{Request.QueryString}");
    }
    [HttpGet("/users/{id:long}/favorites", Order = -1)] public Task<IActionResult> Favorites(long id) => UserPage("favorites", id);
    [HttpGet("/users/{id:long}/trade", Order = -1)]
    public async Task<IActionResult> NewTrade(long id) => await db.Users.AnyAsync(u => u.Id == id) ? await Serve("trades") : await PageNotFound();

    [HttpGet("/catalog/{id:long}", Order = -1)] [HttpGet("/catalog/{id:long}/{slug}", Order = -1)]
    public async Task<IActionResult> Item(long id, string? slug)
    {
        var name = await db.CatalogItems.Where(i => i.Id == id).Select(i => i.Name).FirstOrDefaultAsync();
        if (name is null) return await PageNotFound();
        return slug is null ? Redirect($"/catalog/{id}/{Slug(name)}") : await Serve("item", new Subject(id.ToString(), name), requireAuth: false); 
    }

    [HttpGet("/bundles/{id:long}", Order = -1)] [HttpGet("/bundles/{id:long}/{slug}", Order = -1)]
    public async Task<IActionResult> Bundle(long id, string? slug)
    {
        var name = await db.CatalogItems.Where(i => i.Id == id && i.ItemType == ItemType.Bundle).Select(i => i.Name).FirstOrDefaultAsync();
        if (name is null) return await PageNotFound();
        return slug is null ? Redirect($"/bundles/{id}/{Slug(name)}") : await Serve("bundle", new Subject(id.ToString(), name), requireAuth: false);
    }

    [HttpGet("/badges/{id:long}", Order = -1)] [HttpGet("/badges/{id:long}/{slug}", Order = -1)]
    public async Task<IActionResult> BadgePage(long id, string? slug, [FromServices] AvatarRender render)
    {
        var b = await db.Badges.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (b is null) return await PageNotFound();
        if (slug is null) return Redirect($"/badges/{id}/{Slug(b.Name)}");
        var g = await db.Experiences.AsNoTracking().FirstAsync(e => e.Id == b.UniverseId);
        var creator = g.CreatorType == CreatorType.User
            ? (Name: await db.Users.Where(u => u.Id == g.CreatorTargetId).Select(u => u.Username).FirstOrDefaultAsync() ?? "", Url: $"/users/{g.CreatorTargetId}/profile/")
            : (Name: await db.Groups.Where(x => x.Id == g.CreatorTargetId).Select(x => x.Name).FirstOrDefaultAsync() ?? "", Url: $"/communities/{g.CreatorTargetId}/{Slug(g.Name)}");
        var icon = b.IconImageAssetId is { } a ? await render.ImageUrl(a) : null;
        string E(string v) => WebUtility.HtmlEncode(v);
        
        var game = $"/games/{g.RootPlaceId}/{Slug(g.Name)}";
        return await Serve("badge", new Subject(id.ToString(), b.Name), requireAuth: false, edit: html => Task.FromResult(BadgeHtml().Replace(html, m =>
            m.Groups["desc"].Success ? m.Groups["desc"].Value + E(b.Description).Replace("\n", "&#xA;") + "</p>"
            : m.Groups["thumb"].Success ? $"<img class='' src='{E(icon ?? "")}' alt=''/>"
            : m.Groups["game"].Success ? $"href={game}>{E(g.Name)}</a>"
            : m.Groups["gamelink"].Success ? $"<a href=\"{game}\">"
            : m.Groups["gameimg"].Success ? $"<img alt=\"{E(g.Name)}\" src=\"{E(icon ?? "")}\" />" 
            : m.Groups["creator"].Success ? $"By <a href='{E(creator.Url)}' class='text-name'>{E(creator.Name)}</a>"
            : $"data-current-time=\"{DateTime.UtcNow.ToString("M/d/yyyy HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)}\"")));
    }

    
    [GeneratedRegex(@"(?<desc><p\s+(?:id=""item-details-description""\s+)?class=""[^""]*description-content[^""]*"">)[^<]*</p>|(?<thumb><img\s+class=''\s+src='https://tr\.rbxcdn\.com/[^']*'/>)|(?<game>href=[^>\s]*/games/\d+>[^<]*</a>)|(?<gamelink><a href=""[^""]*/games/\d+"">)|(?<gameimg><img alt=""[^""]*"" src=""https://tr\.rbxcdn\.com/[^""]*"" />)|(?<creator>By <a href='[^']*/users/\d+/profile/' class='text-name'>[^<]*</a>)|(?<time>data-current-time=""[^""]*"")")]
    private static partial Regex BadgeHtml();

    [HttpGet("/games/{placeId:long}", Order = -1)] [HttpGet("/games/{placeId:long}/{slug}", Order = -1)]
    public async Task<IActionResult> Game(long placeId, string? slug)
    {
        var g = await db.Experiences.AsNoTracking().FirstOrDefaultAsync(e => e.RootPlaceId == placeId);
        if (g is null)
        {   
            var owning = HttpContext.RequestServices.GetRequiredService<CreatorStore>().Shared().SubPlaces.GetValueOrDefault(placeId);
            var start = await db.Experiences.AsNoTracking().Where(e => e.Id == owning).Select(e => (long?)e.RootPlaceId).FirstOrDefaultAsync();
            return start is null ? await PageNotFound() : Redirect($"/games/{start}");
        }
        if (slug is null) return Redirect($"/games/{placeId}/{Slug(g.Name)}");
        var user = g.CreatorType == CreatorType.User
            ? await db.Users.Where(u => u.Id == g.CreatorTargetId).Select(u => new { u.Username, u.HasVerifiedBadge }).FirstOrDefaultAsync() : null;
        var name = g.CreatorType == CreatorType.User ? user?.Username ?? ""
            : await db.Groups.Where(x => x.Id == g.CreatorTargetId).Select(x => x.Name).FirstOrDefaultAsync() ?? "";
        var url = g.CreatorType == CreatorType.User ? $"/users/{g.CreatorTargetId}/profile/" : $"/communities/{g.CreatorTargetId}/{Slug(name)}";
        string E(string v) => WebUtility.HtmlEncode(v);
        
        return await Serve("game", new Subject(placeId.ToString(), g.Name, UniverseId: g.Id), requireAuth: false, edit: html => Task.FromResult(GameCreatorHtml().Replace(html, m =>
            m.Groups["link"].Success ? $"<a class='text-name text-overflow' href='{E(url)}'>{E(name)}</a>"
            : m.Groups["badge"].Success ? (user?.HasVerifiedBadge == true ? m.Value : "game-creator")
            
            : m.Groups["tick"].Success ? (user?.HasVerifiedBadge == true ? m.Value.Replace("verified-badge-icon hidden", "verified-badge-icon").Replace("data-creatorid='1'", $"data-creatorid='{g.CreatorTargetId}'") : "")
            : m.Groups["id"].Success ? $"data-creatorid='{g.CreatorTargetId}'"
            : m.Groups["seller"].Success ? $"data-seller-name=\"{E(name)}\""
            : $"data-seller-id=\"{g.CreatorTargetId}\"")));
    }

    
    [GeneratedRegex(@"(?<tick><span class='verified-badge-icon hidden' data-size='Subheader'[^>]*experience-creator[^>]*></span>)|(?<link><a class='text-name text-overflow' href='/users/\d+/profile/'>[^<]*</a>)|(?<badge>game-creator with-verified-badge)|(?<id>data-creatorid='\d+')|(?<seller>data-seller-name=""[^""]*"")|(?<sellerid>data-seller-id=""\d+"")")]
    private static partial Regex GameCreatorHtml();

    [HttpGet("/communities/{id:long}", Order = -1)] [HttpGet("/communities/{id:long}/{slug}", Order = -1)] [HttpGet("/groups/{id:long}/{slug?}", Order = -1)]
    public async Task<IActionResult> Community(long id, string? slug)
    {
        var name = await db.Groups.Where(g => g.Id == id).Select(g => g.Name).FirstOrDefaultAsync();
        if (name is null) return await PageNotFound();
        return slug is null ? Redirect($"/communities/{id}/{Slug(name)}") : await Serve("community", new Subject(id.ToString(), name), requireAuth: false);
    }
}

static class LetExt { public static T Let<T>(this T v, Func<T, T> f) => f(v); }
