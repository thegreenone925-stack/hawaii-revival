using System.Net;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

// Local data bridge for the Hawaii-Client native app on the same PC.
// It lets the old 2026L webserver read accounts, avatars and experiences from this website.
[ApiController]
public class HawaiiBridgeController(AppDb db, CreatorStore store) : ControllerBase
{
    bool IsLocal() => HttpContext.Connection.RemoteIpAddress is { } ip && IPAddress.IsLoopback(ip);

    IActionResult? NotLocal() => IsLocal() ? null : NotFound();

    static string TypeName(CreatorType type) => type == CreatorType.Group ? "Group" : "User";

    [HttpGet("/_h/hawaii/user/{id:long}")]
    public async Task<IActionResult> User(long id)
    {
        if (NotLocal() is { } denied) return denied;
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id);
        if (user is null) return NotFound();
        var premium = await db.PremiumMemberships.AsNoTracking()
            .AnyAsync(p => p.UserId == id && p.ExpiresAt > DateTime.UtcNow);
        return Ok(new
        {
            id = user.Id,
            username = user.Username,
            displayName = string.IsNullOrWhiteSpace(user.DisplayName) ? user.Username : user.DisplayName,
            hasVerifiedBadge = user.HasVerifiedBadge,
            isPremium = premium,
            created = user.CreatedAt,
        });
    }

    [HttpGet("/_h/hawaii/avatar/{userId:long}")]
    public async Task<IActionResult> Avatar(long userId)
    {
        if (NotLocal() is { } denied) return denied;
        if (!await db.Users.AnyAsync(u => u.Id == userId)) return NotFound();

        var (a, worn) = await AvatarRender.StateAsync(db, userId);
        string H(int c) => AvatarEditorApiController.HexOf(c);
        var (shirt, pants) = AvatarRender.DefaultClothing(a, worn.Select(w => w.Item));

        var wornIds = worn.Select(w => new
        {
            assetId = w.Item.SourceAssetId ?? w.Item.Id,
            assetTypeId = w.Item.AssetTypeId,
            name = w.Item.Name,
        }).ToList();
        var dressed = new[] { (Id: shirt, Type: 11), (Id: pants, Type: 12) }
            .Where(d => d.Id is not null)
            .Select(d => new { assetId = d.Id!.Value, assetTypeId = d.Type, name = d.Type == 11 ? "Default Shirt" : "Default Pants" });
        var all = wornIds.Concat(dressed).ToList();

        var r15 = string.Equals(a.AvatarType, "R15", StringComparison.OrdinalIgnoreCase);
        var animations = new Dictionary<string, long>
        {
            ["mood"] = 10647852134,
        };
        if (r15)
        {
            animations["climb"] = 2510230574;
            animations["fall"] = 2510233257;
            animations["idle"] = 2510235063;
            animations["jump"] = 2510236649;
            animations["run"] = 2510238627;
            animations["swim"] = 2510240941;
            animations["walk"] = 2510242378;
        }

        return Ok(new
        {
            resolvedAvatarType = a.AvatarType,
            playerAvatarType = a.AvatarType,
            equippedGearVersionIds = Array.Empty<long>(),
            backpackGearVersionIds = Array.Empty<long>(),
            assetAndAssetTypeIds = all.Select(x => new { assetId = x.assetId, assetTypeId = x.assetTypeId }),
            assets = all.Select(x => new
            {
                id = x.assetId,
                name = x.name,
                assetType = new { id = x.assetTypeId, name = AvatarController.TypeNames.GetValueOrDefault(x.assetTypeId, "Unknown") },
                currentVersionId = 0,
            }),
            animationAssetIds = animations,
            bodyColor3s = new
            {
                headColor3 = H(a.HeadColorId),
                torsoColor3 = H(a.TorsoColorId),
                rightArmColor3 = H(a.RightArmColorId),
                leftArmColor3 = H(a.LeftArmColorId),
                rightLegColor3 = H(a.RightLegColorId),
                leftLegColor3 = H(a.LeftLegColorId),
            },
            scales = new
            {
                height = a.Height,
                width = a.Width,
                head = a.Head,
                depth = a.Depth,
                proportion = a.Proportion,
                bodyType = a.BodyType,
            },
            defaultShirtApplied = shirt is not null,
            defaultPantsApplied = pants is not null,
            emotes = Array.Empty<object>(),
        });
    }

    async Task<List<Dictionary<string, object?>>> Games(long? ownerId)
    {
        var rows = await db.Experiences.AsNoTracking()
            .Where(e => e.IsPublic || (ownerId != null && e.CreatorType == CreatorType.User && e.CreatorTargetId == ownerId))
            .OrderByDescending(e => e.Visits).ThenBy(e => e.Id).Take(100).ToListAsync();
        if (rows.Count == 0) return [];

        var userIds = rows.Where(e => e.CreatorType == CreatorType.User).Select(e => e.CreatorTargetId).Distinct().ToList();
        var groupIds = rows.Where(e => e.CreatorType == CreatorType.Group).Select(e => e.CreatorTargetId).Distinct().ToList();
        var userNames = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Username);
        var groupNames = await db.Groups.AsNoTracking().Where(g => groupIds.Contains(g.Id)).ToDictionaryAsync(g => g.Id, g => g.Name);
        var ids = rows.Select(e => e.Id).ToList();
        var upVotes = await db.ExperienceVotes.AsNoTracking().Where(v => ids.Contains(v.ExperienceId) && v.Up)
            .GroupBy(v => v.ExperienceId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
        var downVotes = await db.ExperienceVotes.AsNoTracking().Where(v => ids.Contains(v.ExperienceId) && !v.Up)
            .GroupBy(v => v.ExperienceId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);

        var list = new List<Dictionary<string, object?>>();
        foreach (var e in rows)
        {
            var published = 0;
            try { published = store.Read(e.Id).Published; } catch (Exception) { }
            var creatorName = e.CreatorType == CreatorType.Group
                ? groupNames.GetValueOrDefault(e.CreatorTargetId, "Group")
                : userNames.GetValueOrDefault(e.CreatorTargetId, "User");
            list.Add(new Dictionary<string, object?>
            {
                ["universeId"] = e.Id,
                ["placeId"] = e.RootPlaceId,
                ["rootPlaceId"] = e.RootPlaceId,
                ["name"] = e.Name,
                ["description"] = e.Description ?? "",
                ["creatorId"] = e.CreatorTargetId,
                ["creatorName"] = creatorName,
                ["creatorType"] = TypeName(e.CreatorType),
                ["isPublic"] = e.IsPublic,
                ["published"] = published > 0,
                ["publishedVersion"] = published,
                ["visits"] = e.Visits,
                ["maxPlayers"] = e.MaxPlayers,
                ["genre"] = e.Genre ?? "",
                ["totalUpVotes"] = upVotes.GetValueOrDefault(e.Id),
                ["totalDownVotes"] = downVotes.GetValueOrDefault(e.Id),
                ["createdAt"] = e.CreatedAt,
                ["updatedAt"] = e.UpdatedAt,
            });
        }
        return list;
    }

    [HttpGet("/_h/hawaii/experiences")]
    public async Task<IActionResult> Experiences([FromQuery] long? userId = null)
    {
        if (NotLocal() is { } denied) return denied;
        return Ok(new { games = await Games(userId) });
    }

    [HttpGet("/_h/hawaii/experience/{placeId:long}")]
    public async Task<IActionResult> Experience(long placeId, [FromQuery] long? userId = null)
    {
        if (NotLocal() is { } denied) return denied;
        var all = await Games(userId);
        var hit = all.FirstOrDefault(x =>
            Convert.ToInt64(x["placeId"]) == placeId || Convert.ToInt64(x["universeId"]) == placeId);
        if (hit is null) return NotFound();
        return Ok(hit);
    }
}
