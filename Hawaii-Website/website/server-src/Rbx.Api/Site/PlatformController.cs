using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;






[ApiController]
public class PlatformController(AppDb db, PlatformConfig config, ILogger<PlatformController> log) : ControllerBase
{
    
    
    [HttpGet("/_h/economy/v1/user/currency")]
    [HttpGet("/_h/economy/v1/users/null/currency")]
    public Task<object> OwnCurrency() => Currency(HttpContext.RequireUser().Id);

    [HttpGet("/_h/economy/v1/users/{id:long}/currency")]
    public async Task<object> Currency(long id)
    {
        var me = HttpContext.RequireUser();
        if (id != me.Id) throw ApiException.Forbidden(0, "Authorization has been denied for this request.");
        return new { robux = await db.Users.Where(u => u.Id == me.Id).Select(u => u.Robux).FirstAsync() };
    }

    [HttpGet("/_h/friends/v1/user/friend-requests/count")]
    public async Task<object> FriendRequestCount()
    {
        var me = HttpContext.RequireUser();
        return new { count = await db.FriendRequests.CountAsync(r => r.ToUserId == me.Id) };
    }

    [HttpGet("/_h/friends/v1/users/{id:long}/friends/count")]
    public async Task<object> FriendCount(long id)
    {
        if (!await db.Users.AnyAsync(u => u.Id == id)) throw ApiException.NotFound("The target user is invalid or does not exist.");
        return new { count = await db.Friendships.CountAsync(f => f.UserA == id || f.UserB == id) };
    }

    
    [HttpGet("/_h/friends/v1/users/{id:long}/friends/find")]
    public async Task<object> FindFriends(long id, [FromQuery] int limit = 50, [FromQuery] string? cursor = null)
    {
        if (!await db.Users.AnyAsync(u => u.Id == id)) throw ApiException.NotFound("The target user is invalid or does not exist.");
        limit = Math.Clamp(limit, 1, 200);
        var offset = int.TryParse(cursor, out var c) && c > 0 ? c : 0;
        var ids = await db.Friendships.Where(f => f.UserA == id).Select(f => f.UserB)
            .Union(db.Friendships.Where(f => f.UserB == id).Select(f => f.UserA))
            .OrderBy(x => x).Skip(offset).Take(limit + 1).ToListAsync();
        var more = ids.Count > limit;
        return new Dictionary<string, object?>
        {
            ["PreviousCursor"] = offset > 0 ? Math.Max(0, offset - limit).ToString() : null,
            ["PageItems"] = ids.Take(limit).Select(x => new { id = x }).ToList(),
            ["NextCursor"] = more ? (offset + limit).ToString() : null,
            ["HasMore"] = more,
        };
    }

    [HttpGet("/_h/friends/v1/my/new-friend-requests/count")]
    public async Task<object> NewFriendRequestCount()
    {
        var me = HttpContext.RequireUser();
        return new { count = await db.FriendRequests.CountAsync(r => r.ToUserId == me.Id) };
    }

    

    
    [HttpGet("/_h/notifications/v2/stream-notifications/unread-count")]
    public async Task<object> UnreadNotifications()
    {
        var me = HttpContext.RequireUser();
        var renderable = new[] { NotificationCategory.FriendRequestReceived, NotificationCategory.FriendRequestAccepted, NotificationCategory.GroupJoinRequestAccepted };
        return new { unreadNotifications = await db.Notifications.CountAsync(n => n.UserId == me.Id && n.ReadAt == null && renderable.Contains(n.Category)), statusMessage = (string?)null };
    }

    
    [HttpPost("/_h/apis/user-profile-api/v1/user/profiles/get-profiles")]
    public async Task<object> GetProfiles()
    {
        using var doc = await JsonDocument.ParseAsync(Request.Body);
        
        var key = doc.RootElement.ValueKind == JsonValueKind.Object
            ? doc.RootElement.EnumerateObject().Select(p => p.Name).FirstOrDefault(n => n.Equals("userIds", StringComparison.OrdinalIgnoreCase)) : null;
        var ids = JsonIds.Ids(doc.RootElement, key ?? "userIds", 200);
        var users = await db.Users.AsNoTracking().Where(x => ids.Contains(x.Id))
            .Select(x => new { x.Id, x.Username, x.DisplayName, x.HasVerifiedBadge }).ToListAsync();
        
        var me = HttpContext.CurrentUserOrNull();
        var aliases = me is null ? new Dictionary<long, string>()
            : await db.UserAliases.AsNoTracking().Where(a => a.OwnerUserId == me.Id && ids.Contains(a.TargetUserId)).ToDictionaryAsync(a => a.TargetUserId, a => a.Tag);
        return new
        {
            profileDetails = users.Select(x => new
            {
                userId = x.Id,
                names = new { combinedName = aliases.GetValueOrDefault(x.Id) ?? x.DisplayName, username = x.Username, displayName = x.DisplayName, alias = aliases.GetValueOrDefault(x.Id) ?? "",
                    
                    contactName = "", platformName = "" },
                isVerified = x.HasVerifiedBadge, isDeleted = false, platformProfileId = "",
            }),
        };
    }

    
    [HttpGet("/_h/locale/v1/locales")]
    public object Locales() => new
    {
        data = new[] { new {
            locale = new { id = 1, locale = "en_us", name = "English(US)", nativeName = "English", language = new { id = 41, name = "English", nativeName = "English", languageCode = "en" } },
            isEnabledForFullExperience = true, isEnabledForSignupAndLogin = true, isEnabledForInGameUgc = true } },
    };

    [HttpGet("/_h/locale/v1/locales/user-localization-locus-supported-locales")]
    public object UserLocales()
    {
        var en = new { id = 1, locale = "en_us", name = "English(US)", nativeName = "English", language = new { id = 41, name = "English", nativeName = "English", languageCode = "en" } };
        return new { signupAndLogin = en, generalExperience = en, ugc = en };
    }

    
    
    [HttpPost("/_h/thumbnails/v1/batch")]
    public async Task<object> ThumbnailBatch([FromServices] Rbx.Api.Site.AvatarRender render)
    {
        using var doc = await JsonDocument.ParseAsync(Request.Body);
        var reqs = doc.RootElement.ValueKind == JsonValueKind.Array
            ? doc.RootElement.EnumerateArray().Select(x => (
                RequestId: x.TryGetProperty("requestId", out var r) ? r.GetString() : null,
                Type: x.TryGetProperty("type", out var ty) ? ty.GetString() : null,
                TargetId: x.TryGetProperty("targetId", out var t) ? JsonIds.Id(t) ?? 0L : 0L,
                Size: x.TryGetProperty("size", out var sz) ? sz.GetString() : null)).ToList()
            : [];
        
        
        var icons = await Rbx.Api.Site.GroupImageStore.CurrentAsync(db, GroupImageKind.Emblem, reqs.Where(r => r.Type == "GroupIcon").Select(r => r.TargetId));
        var avatarIds = reqs.Where(r => r.Type is "AvatarHeadShot" or "Avatar" or "AvatarBust").Select(r => r.TargetId).Distinct().ToList();
        var known = await db.Users.Where(u => avatarIds.Contains(u.Id)).Select(u => u.Id).ToListAsync();
        var avatarUrls = new Dictionary<(long, string?, string?), string?>();
        var assetIds = reqs.Where(r => r.Type == "Asset").Select(r => r.TargetId).Distinct().ToList();
        var itemRows = await db.CatalogItems.AsNoTracking().Where(i => assetIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id);
        var itemUrls = new Dictionary<(long, string?), string?>();
        
        
        foreach (var r in reqs.Where(r => r.Type == "Asset" && itemRows.ContainsKey(r.TargetId)))
            itemUrls[(r.TargetId, r.Size)] = await render.Item2dUrl(itemRows[r.TargetId], Rbx.Api.Site.AvatarRender.Size(r.Size));
        var outfitIds = reqs.Where(r => r.Type == "Outfit").Select(r => r.TargetId).Distinct().ToList();
        var outfits = await db.UserOutfits.AsNoTracking().Where(o => outfitIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id);
        var outfitUrls = new Dictionary<(long, string?), string?>();
        foreach (var r in reqs.Where(r => r.Type == "Outfit" && outfits.ContainsKey(r.TargetId)))
            outfitUrls[(r.TargetId, r.Size)] = await render.Outfit2dUrl(db, outfits[r.TargetId], Rbx.Api.Site.AvatarRender.Size(r.Size));
        
        
        var bundleIds = reqs.Where(r => r.Type == "BundleThumbnail").Select(r => r.TargetId).Distinct().ToList();
        var bundleContents = await Controllers.BundlesController.ContentsAsync(db, bundleIds);
        var knownBundles = await db.CatalogItems.Where(i => bundleIds.Contains(i.Id) && i.ItemType == ItemType.Bundle).ToDictionaryAsync(i => i.Id);
        var bundleUrls = new Dictionary<(long, string?), string?>();
        foreach (var r in reqs.Where(r => r.Type == "BundleThumbnail" && knownBundles.ContainsKey(r.TargetId)))
            bundleUrls[(r.TargetId, r.Size)] = await Controllers.BundlesController.ThumbnailAsync(db, render, knownBundles[r.TargetId], bundleContents[r.TargetId], Rbx.Api.Site.AvatarRender.Size(r.Size));
        foreach (var r in reqs.Where(r => r.Type is "AvatarHeadShot" or "Avatar" or "AvatarBust" && known.Contains(r.TargetId)))
            avatarUrls[(r.TargetId, r.Type, r.Size)] = await render.Avatar2dUrl(db, r.TargetId, r.Type == "Avatar" ? "Avatar" : "AvatarHeadshot", Rbx.Api.Site.AvatarRender.Size(r.Size));
        return new
        {
            data = reqs.Select(r =>
            {
                if (r.Type is not null && (GameIconTypes.Contains(r.Type) || GameThumbTypes.Contains(r.Type)))
                    return new { requestId = r.RequestId, errorCode = 0, errorMessage = "", targetId = r.TargetId, state = "Completed", imageUrl = (string?)(GameThumbTypes.Contains(r.Type) ? DefaultGameThumbnail : DefaultGameIcon), version = (string?)"TN3" };
                if (r.Type == "Asset" && itemUrls.TryGetValue((r.TargetId, r.Size), out var iu))
                    return new { requestId = r.RequestId, errorCode = 0, errorMessage = "", targetId = r.TargetId, state = iu is null ? "Pending" : "Completed", imageUrl = iu, version = (string?)(iu is null ? null : "TN3") };
                if (r.Type == "BundleThumbnail" && bundleUrls.TryGetValue((r.TargetId, r.Size), out var bu))
                    return new { requestId = r.RequestId, errorCode = 0, errorMessage = "", targetId = r.TargetId, state = bu is null ? "Pending" : "Completed", imageUrl = bu, version = (string?)(bu is null ? null : "TN3") };
                if (r.Type == "Outfit")
                {
                    var ou = outfitUrls.GetValueOrDefault((r.TargetId, r.Size));
                    return new { requestId = r.RequestId, errorCode = 0, errorMessage = "", targetId = r.TargetId, state = ou is null ? "Error" : "Completed", imageUrl = ou, version = (string?)"TN3" };
                }
                if (r.Type is "AvatarHeadShot" or "Avatar" or "AvatarBust")
                {
                    var au = avatarUrls.GetValueOrDefault((r.TargetId, r.Type, r.Size));
                    return new { requestId = r.RequestId, errorCode = 0, errorMessage = "", targetId = r.TargetId, state = au is null ? "Error" : "Completed", imageUrl = au, version = (string?)"TN3" };
                }
                var (url, pending) = r.Type == "GroupIcon" ? icons.GetValueOrDefault(r.TargetId) : (null, false);
                return new
                {
                    requestId = r.RequestId, errorCode = 0, errorMessage = "", targetId = r.TargetId,
                    state = url is not null ? "Completed" : pending ? "InReview" : "Pending", imageUrl = url, version = (string?)null,
                };
            }).Select(t => t with { imageUrl = ForClient(t.imageUrl) }).ToList(),
        };
    }

    
    
    string? ForClient(string? url) =>
        url is ['/', ..] && Request.Host.Host.StartsWith("thumbnails.", StringComparison.OrdinalIgnoreCase)
            ? $"https://www.{Request.Host.Host["thumbnails.".Length..]}{url}" : url;

    
    
    public const string DefaultGameIcon = "/thumbs/default/game-icon.png", DefaultGameThumbnail = "/thumbs/default/game-thumbnail.png";
    static readonly HashSet<string> GameIconTypes = ["GameIcon", "PlaceIcon", "AutoGeneratedGameIcon", "AutoGeneratedAsset"];
    static readonly HashSet<string> GameThumbTypes = ["GameThumbnail", "GameThumbnails"];

    [HttpGet("/thumbs/default/{name}")]
    public IActionResult DefaultImage(string name, [FromServices] Rbx.Api.Site.SiteShell shell)
    {
        if (name is not ("game-icon.png" or "game-thumbnail.png")) return NotFound();
        Response.Headers.CacheControl = "public, max-age=86400";
        return PhysicalFile(Path.Combine(shell.Root, "defaults", name), "image/png");
    }

    [HttpGet("/_h/thumbnails/v1/games/icons")]
    [HttpGet("/_h/thumbnails/v1/places/gameicons")]
    public object GameIcons([FromQuery] string? universeIds, [FromQuery] string? placeIds) => new
    {
        data = ((universeIds ?? placeIds) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => long.TryParse(x, out var v) ? v : 0).Where(x => x > 0).Distinct().Take(100)
            .Select(id => new { targetId = id, state = "Completed", imageUrl = DefaultGameIcon, version = "TN3" }),
    };

    [HttpGet("/_h/thumbnails/v1/games/multiget/thumbnails")]
    public object GameThumbnails([FromQuery] string? universeIds) => new
    {
        data = (universeIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => long.TryParse(x, out var v) ? v : 0).Where(x => x > 0).Distinct().Take(100)
            .Select(id => new { universeId = id, error = (object?)null, thumbnails = new[] { new { targetId = 0L, state = "Completed", imageUrl = DefaultGameThumbnail, version = "TN3" } } }),
    };

    [HttpGet("/_h/thumbnails/v1/games/{universeId:long}/thumbnails")]
    public object GameThumbnailList(long universeId) => new { data = new[] { new { targetId = 0L, state = "Completed", imageUrl = DefaultGameThumbnail, version = "TN3" } } };

    [HttpGet("/_h/thumbnails/v1/groups/icons")]
    public async Task<object> GroupIcons([FromQuery] string? groupIds)
    {
        var ids = (groupIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => long.TryParse(x, out var v) ? v : 0).Where(x => x > 0).Distinct().Take(100).ToList();
        var icons = await Rbx.Api.Site.GroupImageStore.CurrentAsync(db, GroupImageKind.Emblem, ids);
        return new
        {
            data = ids.Select(id => new
            {
                targetId = id, state = icons[id].Url is not null ? "Completed" : icons[id].Pending ? "InReview" : "Pending",
                imageUrl = icons[id].Url, version = (string?)null,
            }),
        };
    }

    
    [HttpGet("/_h/apis/captcha/v1/metadata")]
    public object CaptchaMetadata() => new { funCaptchaPublicKeys = new { } };

    [HttpGet("/_h/metrics/v1/thumbnails/metadata")]
    public object ThumbnailMetadata() => new { };

    
    public const long RecommendedTopicId = 100000000, ContinueTopicId = 100000003, SponsoredTopicId = 400000000; 

    static object Sort(string topic, long topicId, IEnumerable<long> ids) => new
    {
        topic, topicId, treatmentType = "Carousel",
        recommendationList = ids.Select(id => new { contentType = "Game", contentId = id, contentStringId = id.ToString(), contentMetadata = new { } }),
        nextPageTokenForTopic = (string?)null, numberOfRows = 1, topicLayoutData = new { },
    };

    [HttpPost("/_h/apis/discovery-api/omni-recommendation")]
    public async Task<object> OmniRecommendation()
    {
        var me = HttpContext.CurrentUserOrNull();
        var games = await db.Experiences.AsNoTracking().Where(e => e.IsPublic)
            .OrderByDescending(e => e.Visits).ThenBy(e => e.Id).Take(60)
            .Select(e => new
            {
                e.Id, e.RootPlaceId, e.Name, e.Description, e.MaxPlayers,
                Up = db.ExperienceVotes.Count(v => v.ExperienceId == e.Id && v.Up),
                Down = db.ExperienceVotes.Count(v => v.ExperienceId == e.Id && !v.Up),
            }).ToListAsync();

        
        var continueIds = me is null ? [] : await db.ExperiencePlays.AsNoTracking()
            .Where(p => p.UserId == me.Id && db.Experiences.Any(e => e.Id == p.ExperienceId && e.IsPublic))
            .OrderByDescending(p => p.LastPlayedAt).Select(p => p.ExperienceId).Take(30).ToListAsync();
        var sponsoredIds = config.SponsoredExperienceIds.Count == 0 ? [] : await db.Experiences.AsNoTracking()
            .Where(e => e.IsPublic && config.SponsoredExperienceIds.Contains(e.Id)).Select(e => e.Id).ToListAsync();
        sponsoredIds = config.SponsoredExperienceIds.Where(sponsoredIds.Contains).ToList(); 
        var extra = continueIds.Concat(sponsoredIds).Except(games.Select(g => g.Id)).ToList();
        if (extra.Count > 0)
            games.AddRange(await db.Experiences.AsNoTracking().Where(e => extra.Contains(e.Id)).Select(e => new
            {
                e.Id, e.RootPlaceId, e.Name, e.Description, e.MaxPlayers,
                Up = db.ExperienceVotes.Count(v => v.ExperienceId == e.Id && v.Up),
                Down = db.ExperienceVotes.Count(v => v.ExperienceId == e.Id && !v.Up),
            }).ToListAsync());

        
        var sorts = new List<object>();
        if (continueIds.Count > 0)
            sorts.Add(Sort("Continue", ContinueTopicId, continueIds));
        if (sponsoredIds.Count > 0)
            sorts.Add(Sort("Sponsored", SponsoredTopicId, sponsoredIds));
        var recommended = games.Where(g => !sponsoredIds.Contains(g.Id) && (!continueIds.Contains(g.Id) || games.Count == continueIds.Count)).Select(g => g.Id).ToList();
        if (recommended.Count > 0) sorts.Add(Sort("Recommended For You", RecommendedTopicId, recommended));

        var meta = games.ToDictionary(g => g.Id.ToString(), g => (object)new
        {
            universeId = g.Id, rootPlaceId = g.RootPlaceId, name = g.Name, description = g.Description,
            totalUpVotes = g.Up, totalDownVotes = g.Down,
            playerCount = 0, 
            under9 = false, under13 = false, minimumAge = 0, ageRecommendationDisplayName = "",
            friendVisits = Array.Empty<object>(), friendVisitedString = "", isShowSponsoredLabel = false, isSponsored = sponsoredIds.Contains(g.Id), nativeAdData = "",
            layoutDataBySort = new { },
        });

        return new Dictionary<string, object?>
        {
            
            ["pageType"] = "Home", ["requestId"] = Guid.NewGuid().ToString(), ["sortsRefreshInterval"] = 300,
            ["isSessionExpired"] = false, ["isPartialFeed"] = false, ["globalLayoutData"] = new Dictionary<string, object>(),
            ["sorts"] = sorts,
            
            ["contentMetadata"] = new Dictionary<string, object> { ["Game"] = meta, ["CatalogAsset"] = new Dictionary<string, object>(), ["CatalogBundle"] = new Dictionary<string, object>(),
                ["RecommendedFriend"] = new Dictionary<string, object>(), ["GameCoPlay"] = new Dictionary<string, object>() },
            ["nextPageToken"] = "",
        };
    }

    
    [HttpGet("/_h/apis/universal-app-configuration/v1/behaviors/{name}/content")]
    public IActionResult Behavior(string name) => config.Behaviors.TryGetValue(name, out var b)
        ? Content(b.ToJsonString(), "application/json")
        : NotFound(new { errors = new[] { new { code = 0, message = "Behavior is not configured." } } }); 

    [HttpGet("/_h/apis/rotating-client-service/v1/prelude/latest")]
    [HttpGet("/_h/apis/rotating-client-service/v1/metadata")]
    public object EmptyObject() => new { };

    
    
    [HttpGet("/_h/apis/user-agreements/v1/agreements-resolution/{client}")]
    public object Agreements(string client) => Array.Empty<object>();

    
    [HttpGet("/_h/apis/account-security-service/v1/prompt-assignments")]
    public object PromptAssignments() => Array.Empty<object>();

    
    [HttpPost("/_h/apis/product-experimentation-platform/v1/projects/{p:int}/values")]
    public async Task<object> ExperimentValues(int p)
    {
        using var doc = await JsonDocument.ParseAsync(Request.Body);
        var layers = new Dictionary<string, object>();
        if (doc.RootElement.TryGetProperty("layers", out var l) && l.ValueKind == JsonValueKind.Object)
            foreach (var layer in l.EnumerateObject()) layers[layer.Name] = new Dictionary<string, object> { ["parameters"] = config.Layer(layer.Name) };
        return new { layers };
    }

    [HttpGet("/_h/apis/product-experimentation-platform/v1/projects/{p:int}/layers/{layer}/values")]
    public IActionResult ExperimentLayer(int p, string layer) => Content(config.Layer(layer).ToJsonString(), "application/json");

    
    [HttpGet("/_h/ecsv2/www/e.png")]
    [HttpGet("/_h/ecsv2.robloxlabs.com/www/e.png")]
    [HttpGet("/_h/lms/recipe")]
    [HttpGet("/_h/ns1p/p.js")]
    [HttpGet("/_h/www/js/hsts.js")]
    [HttpPost("/_h/metrics/v1/performance/send-measurement")]
    [HttpPost("/_h/thumbnails/v1/measurements")]
    [HttpPost("/_h/assetgame/game/report-event")]
    [HttpPost("/_h/sentry/{**rest}")]
    [HttpPost("/_h/apis/beacon-api/v1/measurements")]
    [HttpPost("/_h/apis/realtime-replay-api/{**rest}")]
    public IActionResult Sink() => NoContent();

    
    [Route("/_h/{**rest}")]
    public IActionResult Unimplemented(string rest)
    {
        log.LogWarning("unimplemented platform call: {M} /_h/{P}", Request.Method, rest);
        return NotFound(new { errors = new[] { new { code = 0, message = "Not implemented." } } });
    }
}
