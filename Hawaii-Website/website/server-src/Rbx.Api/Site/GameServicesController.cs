using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Site;





[ApiController]
public class GameServicesController(AppDb db) : ControllerBase
{
    static readonly string[] Lookups =
    [
        "/_h/apis/game-passes/v1/game-passes:batchGetOwnership", "/_h/apis/game-passes/v1/game-passes:batchGet",
        "/_h/apis/asset-permissions-api/v1/assets/check-permissions", "/_h/apis/event-subscription/v1/subscribe",
        "/_h/apis/user-blocking-api/v1/users/batch-check-reciprocal-block",
    ];

    
    public static bool IsLookup(PathString path) => Lookups.Any(l => path.Equals(l, StringComparison.OrdinalIgnoreCase));

    [HttpGet("/_h/apis/game-passes/v1/game-passes:batchGetOwnership"), HttpPost("/_h/apis/game-passes/v1/game-passes:batchGetOwnership")]
    public object PassOwnership() => new { ownershipIdentifiers = Array.Empty<object>() };

    [HttpGet("/_h/apis/game-passes/v1/game-passes:batchGet"), HttpPost("/_h/apis/game-passes/v1/game-passes:batchGet")]
    public object Passes() => new { gamePasses = Array.Empty<object>(), nextPageToken = (string?)null };

    [HttpGet("/_h/apis/developer-products/v1/developer-products/batch")]
    [HttpGet("/_h/apis/developer-products/v2/universes/{universeId:long}/developerproducts")]
    public object Products() => new { developerProducts = Array.Empty<object>() };

    [HttpGet("/_h/apis/developer-products/v1/universes/{universeId:long}/price-levels")]
    public object PriceLevels() => new { priceLevels = Array.Empty<object>() };

    [HttpPost("/_h/apis/asset-permissions-api/v1/assets/check-permissions")]
    public object Permissions([FromBody] JsonElement body)
    {
        var count = body.ValueKind == JsonValueKind.Object && body.TryGetProperty("requests", out var r) && r.ValueKind == JsonValueKind.Array
            ? Math.Min(r.GetArrayLength(), 500) : 0;
        return new { results = Enumerable.Range(0, count).Select(_ => new { value = new { status = "HasPermission" } }) };
    }

    
    [HttpGet("/_h/friends/v1/user/{userId:long}/multiget-are-trusted-friends")]
    public object TrustedFriends(long userId) => new { trustedFriendsId = Array.Empty<long>() };

    
    [HttpDelete("/_h/friends/v1/my/new-friend-requests")]
    public object SeenRequests() => new { };

    
    [HttpGet("/_h/games/v1/private-servers/enabled-in-universe/{universeId:long}")]
    public object PrivateServers(long universeId, [FromServices] Rbx.Api.Infrastructure.CreatorStore store) => new { privateServersEnabled = store.Read(universeId).PrivateServers };

    [HttpGet("/_h/apis/community-links/v1/universes/{universeId:long}/community")]
    public object Community(long universeId) => new { };

    [HttpGet("/_h/apis/game-passes/v1/universes/{universeId:long}/game-passes")]
    public object UniversePasses(long universeId, [FromServices] Rbx.Api.Infrastructure.CreatorStore store) => new
    {
        gamePasses = store.Read(universeId).GamePasses.Where(p => p.ForSale).Select(p => new
        { id = p.Id, name = p.Name, displayName = p.Name, displayDescription = p.Description, price = p.Price, isForSale = true, isOwned = false, productId = p.Id }),
        nextPageToken = (string?)null,
    };

    [HttpGet("/_h/apis/v1/subscriptions/active-subscription-products")]
    public object Subscriptions() => new { subscriptionProducts = Array.Empty<object>() };

    [HttpGet("/_h/voice/v1/settings")]
    public object Voice() => new { isVoiceEnabled = false, isUserOptIn = false, isUserEligible = false };

    [HttpGet("/_h/voice/v1/settings/user-opt-in"), HttpPost("/_h/voice/v1/settings/user-opt-in")]
    public object VoiceOptIn() => new { isUserOptIn = false };

    [HttpGet("/_h/games/v1/games/{universeId:long}/votes")]
    public async Task<object> Votes(long universeId) => new
    {
        id = universeId,
        upVotes = await db.ExperienceVotes.CountAsync(v => v.ExperienceId == universeId && v.Up),
        downVotes = await db.ExperienceVotes.CountAsync(v => v.ExperienceId == universeId && !v.Up),
    };

    [HttpPost("/_h/apis/event-subscription/v1/subscribe")]
    public object Subscribe() => new { };

    
    [HttpGet("/_h/gameinternationalization/v1/user-localization-settings/player-choice/{universeId:long}")]
    public object LanguageChoice() => new { };

    
    [HttpGet("/_h/voice/v1/settings/verify/show-age-verification-overlay/{universeId:long}")]
    public object VoiceOverlay() => new
    {
        showAgeVerificationOverlay = false, showVoiceInExperienceNudge = false, showVoiceOptInOverlay = false,
        universePlaceSupportsVoice = false, elegibleToSeeVoiceUpsell = false,
    };
}
