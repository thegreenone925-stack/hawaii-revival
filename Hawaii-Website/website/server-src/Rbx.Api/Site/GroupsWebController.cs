using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Controllers;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;
using Rbx.Api.Notifications;

namespace Rbx.Api.Site;





[ApiController]
public class GroupsWebController(AppDb db, Microsoft.Extensions.Options.IOptions<GroupOptions> opt, NotificationService notes, GroupImageStore images) : ControllerBase
{
    const string G = "/_h/groups";

    async Task<Group> Load(long id) => await db.Groups.AsNoTracking().FirstOrDefaultAsync(g => g.Id == id)
        ?? throw ApiException.BadRequest(1, "Group is invalid or does not exist.");

    Task<GroupMember?> Member(long groupId, long userId) =>
        db.GroupMembers.Include(m => m.Role).FirstOrDefaultAsync(m => m.GroupId == groupId && m.UserId == userId);

    async Task<Dictionary<long, (string Username, string DisplayName, bool Verified)>> Users(IEnumerable<long> ids)
    {
        var list = ids.Distinct().ToList();
        return await db.Users.AsNoTracking().Where(u => list.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => (u.Username, u.DisplayName, u.HasVerifiedBadge));
    }

    static object UserDto(long id, (string Username, string DisplayName, bool Verified) u) =>
        new { hasVerifiedBadge = u.Verified, userId = id, username = u.Username, displayName = u.DisplayName };

    static object Paged<T>(List<T> rows, int offset, int limit) => new
    {
        previousPageCursor = offset > 0 ? Cursor.Encode(Math.Max(0, offset - limit)) : null,
        nextPageCursor = rows.Count > limit ? Cursor.Encode(offset + limit) : null,
        data = rows.Take(limit),
    };

    static int Limit(int? l) => l is 10 or 25 or 50 or 100 ? l.Value : 10;

    

    [HttpGet(G + "/v1/groups/{id:long}")]
    public async Task<object> Get(long id)
    {
        var g = await Load(id);
        var count = await db.GroupMembers.CountAsync(m => m.GroupId == id);
        var people = await Users(new[] { g.OwnerId }.Concat(g.ShoutPosterId is { } p ? [p] : []));
        return new
        {
            id = g.Id, name = g.Name, description = g.Description,
            owner = UserDto(g.OwnerId, people[g.OwnerId]),
            shout = g.ShoutBody is null || g.ShoutPosterId is null || !people.ContainsKey(g.ShoutPosterId.Value) ? null : (object)new
            {
                body = g.ShoutBody, poster = UserDto(g.ShoutPosterId.Value, people[g.ShoutPosterId.Value]),
                created = g.ShoutCreatedAt, updated = g.ShoutUpdatedAt,
            },
            memberCount = count, isBuildersClubOnly = false, publicEntryAllowed = g.JoinMode == JoinMode.Anyone, isLocked = false, hasVerifiedBadge = false,
        };
    }

    [HttpGet(G + "/v1/groups/{id:long}/membership")]
    public async Task<object> Membership(long id)
    {
        var g = await Load(id);
        var me = HttpContext.RequireUser();
        var m = await Member(id, me.Id);
        var r = m?.Role;
        var pending = m is null && await db.GroupJoinRequests.AnyAsync(x => x.GroupId == id && x.UserId == me.Id);
        var isPrimary = m is not null && await db.Users.AnyAsync(u => u.Id == me.Id && u.PrimaryGroupId == id);
        bool owner = g.OwnerId == me.Id, manage = r?.CanManageMembers ?? false;
        return new
        {
            groupId = id, isPrimary, isPendingJoin = pending,
            userRole = m is null ? null : new
            {
                user = new { userId = me.Id, username = me.Username, displayName = me.DisplayName },
                role = new { id = r!.Id, name = r.Name, rank = r.Rank },
            },
            permissions = new
            {
                groupPostsPermissions = new { viewWall = true, postToWall = r?.CanPostWall ?? false, deleteFromWall = r?.CanDeleteWall ?? false, viewStatus = true, postToStatus = r?.CanPostShout ?? false },
                groupMembershipPermissions = new { changeRank = manage, inviteMembers = manage, removeMembers = manage, banMembers = false },
                groupManagementPermissions = new { manageRelationships = owner, manageClan = false, viewAuditLogs = owner },
                groupEconomyPermissions = new
                {
                    spendGroupFunds = owner, advertiseGroup = false, createItems = false, manageItems = false, addGroupPlaces = false,
                    manageGroupGames = false, viewGroupPayouts = owner, viewAnalytics = false,
                },
            },
            areGroupGamesVisible = true, areGroupFundsVisible = owner, areEnemiesAllowed = false, canConfigure = owner || manage,
            isNotificationsEnabled = false, isBannedFromGroup = false,
        };
    }

    [HttpGet(G + "/v1/groups/{id:long}/roles")]
    public async Task<object> Roles(long id)
    {
        await Load(id);
        var roles = await db.GroupRoles.AsNoTracking().Where(r => r.GroupId == id).OrderBy(r => r.Rank).ToListAsync();
        var counts = await db.GroupMembers.Where(m => m.GroupId == id).GroupBy(m => m.RoleId).Select(x => new { x.Key, n = x.Count() }).ToDictionaryAsync(x => x.Key, x => x.n);
        return new { groupId = id, roles = roles.Select(r => new { id = r.Id, name = r.Name, rank = r.Rank, memberCount = counts.GetValueOrDefault(r.Id) }) };
    }

    
    [HttpGet(G + "/v1/groups/{id:long}/roles/{roleId:long}/users")]
    public async Task<object> RoleMembers(long id, long roleId, [FromQuery] int? limit, [FromQuery] string? cursor, [FromQuery] string? sortOrder)
    {
        await Load(id);
        var l = Limit(limit); var offset = Cursor.Decode(cursor);
        var q = db.GroupMembers.AsNoTracking().Where(m => m.GroupId == id && m.RoleId == roleId);
        q = sortOrder == "Asc" ? q.OrderBy(m => m.JoinedAt).ThenBy(m => m.UserId) : q.OrderByDescending(m => m.JoinedAt).ThenBy(m => m.UserId);
        var rows = await q.Skip(offset).Take(l + 1)
            .Select(m => new { hasVerifiedBadge = m.User.HasVerifiedBadge, userId = m.UserId, username = m.User.Username, displayName = m.User.DisplayName }).ToListAsync();
        return Paged(rows, offset, l);
    }

    
    [HttpGet(G + "/v1/groups/{id:long}/name-history")]
    public async Task<object> NameHistory(long id) { await Load(id); return new { previousPageCursor = (string?)null, nextPageCursor = (string?)null, data = Array.Empty<object>() }; }

    [HttpGet(G + "/v1/groups/{id:long}/social-links")]
    public async Task<object> SocialLinks(long id) { await Load(id); return new { data = Array.Empty<object>() }; }

    
    [HttpGet(G + "/v1/groups/{id:long}/relationships/{type}")]
    public async Task<object> Relationships(long id, string type)
    {
        await Load(id);
        return new { groupId = id, relationshipType = type, totalGroupCount = 0, relatedGroups = Array.Empty<object>(), nextRowIndex = 0 };
    }

    
    [HttpGet(G + "/v1/groups/{id:long}/payouts")]
    public async Task<object> Payouts(long id) { await RequireOwner(id); return new { data = Array.Empty<object>() }; }

    [HttpGet("/_h/economy/v1/groups/{id:long}/currency")] 
    public async Task<object> Currency(long id) { var g = await RequireOwner(id); return new { robux = g.Funds }; }

    async Task<Group> RequireOwner(long id)
    {
        var me = HttpContext.RequireUser();
        var g = await Load(id);
        if (g.OwnerId != me.Id) throw ApiException.Forbidden(4, "Insufficient permissions to complete the request.");
        return g;
    }

    

    
    
    
    
    [HttpPost(G + "/v1/groups/create")]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<object> Create([FromForm] string? name, [FromForm] string? description, [FromForm] bool publicGroup, IFormFile? coverPhoto)
    {
        var me = HttpContext.RequireUser();
        if (coverPhoto is null) throw ApiException.BadRequest(30, "A cover photo is required.");
        var (bytes, probe) = await GroupImageStore.ReadAsync(coverPhoto, GroupImageKind.Cover);
        var g = await GroupsController.CreateGroupAsync(db, opt.Value, me.Id, name ?? "", description, publicGroup,
            created => images.StoreAsync(db, created.Id, me.Id, GroupImageKind.Cover, bytes, probe));
        return new { id = g.Id, name = g.Name };
    }

    
    [HttpGet("/group-images/{file:regex(^[[0-9a-f]]{{32}}\\.(png|jpg)$)}")]
    public async Task<IActionResult> Image(string file)
    {
        var img = await db.GroupImages.AsNoTracking().FirstOrDefaultAsync(x => x.FileName == file && x.Status == ReviewStatus.Approved);
        var path = Path.Combine(images.Dir, file);
        if (img is null || !System.IO.File.Exists(path)) return NotFound();
        Response.Headers.CacheControl = "public, max-age=3600";
        return PhysicalFile(path, img.ContentType);
    }

    

    public record ShoutRequest([MaxLength(255)] string? Message);

    [HttpPatch(G + "/v1/groups/{id:long}/status")]
    public async Task<object> Shout(long id, ShoutRequest req)
    {
        var me = HttpContext.RequireUser();
        await Load(id);
        var m = await Member(id, me.Id);
        if (m is null || !m.Role.CanPostShout) throw ApiException.Forbidden(5, "You do not have permission to set the group's status.");
        var body = (req.Message ?? "").Trim();
        var now = DateTime.UtcNow;
        var g = await db.Groups.FirstAsync(x => x.Id == id);
        if (body.Length == 0) { g.ShoutBody = null; g.ShoutPosterId = null; g.ShoutCreatedAt = null; g.ShoutUpdatedAt = null; }
        else { g.ShoutBody = body; g.ShoutPosterId = me.Id; g.ShoutCreatedAt = now; g.ShoutUpdatedAt = now; }
        await db.SaveChangesAsync();
        return body.Length == 0 ? new { } : new
        {
            body, poster = new { hasVerifiedBadge = false, userId = me.Id, username = me.Username, displayName = me.DisplayName }, created = now, updated = now,
        };
    }

    

    [HttpPost(G + "/v1/groups/{id:long}/users")]
    public async Task<object> Join(long id)
    {
        var me = HttpContext.RequireUser();
        var g = await Load(id);
        if (await Member(id, me.Id) is not null) throw ApiException.Conflict(7, "You are already a member of this group.");
        if (await db.GroupMembers.CountAsync(m => m.UserId == me.Id) >= opt.Value.MaxMemberships) throw ApiException.Forbidden(6, "You are already in the maximum number of groups.");
        if (g.JoinMode == JoinMode.Manual)
        {
            if (!await db.GroupJoinRequests.AnyAsync(r => r.GroupId == id && r.UserId == me.Id))
            {
                db.GroupJoinRequests.Add(new GroupJoinRequest { GroupId = id, UserId = me.Id });
                notes.Add(g.OwnerId, NotificationCategory.GroupJoinRequestReceived, me.Id, groupId: id);
                try { await db.SaveChangesAsync(); } catch (DbUpdateException) {  }
            }
            return new { };
        }
        var role = await db.GroupRoles.Where(r => r.GroupId == id && r.Rank > 0).OrderBy(r => r.Rank).FirstAsync();
        db.GroupMembers.Add(new GroupMember { GroupId = id, UserId = me.Id, RoleId = role.Id });
        try { await db.SaveChangesAsync(); } catch (DbUpdateException) { throw ApiException.Conflict(7, "You are already a member of this group."); }
        return new { };
    }

    
    [HttpDelete(G + "/v1/groups/{id:long}/users/{userId:long}")]
    public async Task<object> Remove(long id, long userId)
    {
        var me = HttpContext.RequireUser();
        var g = await Load(id);
        var target = await Member(id, userId);
        if (target is null)
        {
            if (userId == me.Id && await db.GroupJoinRequests.Where(r => r.GroupId == id && r.UserId == me.Id).ExecuteDeleteAsync() > 0) return new { };
            throw ApiException.BadRequest(3, "The user is invalid or does not exist.");
        }
        if (userId == me.Id) { if (g.OwnerId == me.Id) throw ApiException.Forbidden(17, "You cannot leave a group you own."); }
        else
        {
            var mine = await Member(id, me.Id);
            if (mine is null || !mine.Role.CanManageMembers || mine.Role.Rank <= target.Role.Rank) throw ApiException.Forbidden(4, "You do not have permission to manage this member.");
        }
        db.GroupMembers.Remove(target);
        await db.Users.Where(u => u.Id == userId && u.PrimaryGroupId == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.PrimaryGroupId, (long?)null));
        await db.SaveChangesAsync();
        return new { };
    }

    public record PrimaryRequest(long GroupId);

    [HttpPost(G + "/v1/user/groups/primary")]
    public async Task<object> SetPrimary(PrimaryRequest req)
    {
        var me = HttpContext.RequireUser();
        if (await Member(req.GroupId, me.Id) is null) throw ApiException.BadRequest(3, "You are not a member of this group.");
        await db.Users.Where(u => u.Id == me.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.PrimaryGroupId, req.GroupId));
        return new { };
    }

    [HttpDelete(G + "/v1/user/groups/primary")]
    public async Task<object> ClearPrimary()
    {
        var me = HttpContext.RequireUser();
        await db.Users.Where(u => u.Id == me.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.PrimaryGroupId, (long?)null));
        return new { };
    }

    
    [HttpGet(G + "/v1/users/{id:long}/groups/primary/role")]
    public async Task<IActionResult> PrimaryRole(long id)
    {
        var pg = await db.Users.AsNoTracking().Where(u => u.Id == id).Select(u => u.PrimaryGroupId).FirstOrDefaultAsync();
        var m = pg is null ? null : await db.GroupMembers.AsNoTracking().Include(x => x.Role).FirstOrDefaultAsync(x => x.GroupId == pg && x.UserId == id);
        if (m is null) return Content("null", "application/json");
        var g = await Load(m.GroupId);
        var owner = (await Users([g.OwnerId]))[g.OwnerId];
        return Ok(new
        {
            group = new
            {
                id = g.Id, name = g.Name, description = g.Description, owner = UserDto(g.OwnerId, owner),
                memberCount = await db.GroupMembers.CountAsync(x => x.GroupId == g.Id), hasVerifiedBadge = false,
            },
            role = new { id = m.RoleId, name = m.Role.Name, rank = m.Role.Rank },
        });
    }

    

    [HttpGet(G + "/v2/groups/{id:long}/wall/posts")]
    public async Task<object> Wall(long id, [FromQuery] int? limit, [FromQuery] string? cursor)
    {
        await Load(id);
        var l = Limit(limit); var offset = Cursor.Decode(cursor);
        var posts = await db.GroupWallPosts.AsNoTracking().Where(p => p.GroupId == id).OrderByDescending(p => p.Id).Skip(offset).Take(l + 1).ToListAsync();
        var people = await Users(posts.Select(p => p.AuthorId));
        var authorIds = posts.Select(p => p.AuthorId).Distinct().ToList();
        var roles = await db.GroupMembers.AsNoTracking().Where(m => m.GroupId == id && authorIds.Contains(m.UserId)).Include(m => m.Role)
            .ToDictionaryAsync(m => m.UserId, m => new { id = m.Role.Id, name = m.Role.Name, rank = m.Role.Rank });
        var rows = posts.Select(p => (object)new
        {
            id = p.Id,
            poster = people.TryGetValue(p.AuthorId, out var u) ? new { user = UserDto(p.AuthorId, u), role = roles.GetValueOrDefault(p.AuthorId) } : null,
            body = p.Body, created = p.CreatedAt, updated = p.CreatedAt,
        }).ToList();
        return Paged(rows, offset, l);
    }

    [HttpPost(G + "/v1/groups/{id:long}/wall/posts")] 
    [HttpPost(G + "/v2/groups/{id:long}/wall/posts")]
    public async Task<object> Post(long id, WallPostRequest req)
    {
        var me = HttpContext.RequireUser();
        await Load(id);
        var body = req.Body.Trim();
        if (body.Length == 0) throw ApiException.BadRequest(5, "Your post was empty.");
        var m = await Member(id, me.Id);
        if (m is null || !m.Role.CanPostWall) throw ApiException.Forbidden(2, "You do not have permission to access this group wall.");
        var p = new GroupWallPost { GroupId = id, AuthorId = me.Id, Body = body };
        db.GroupWallPosts.Add(p);
        await db.SaveChangesAsync();
        var u = (await Users([me.Id]))[me.Id];
        return new { id = p.Id, poster = new { user = UserDto(me.Id, u), role = new { id = m.RoleId, name = m.Role.Name, rank = m.Role.Rank } }, body = p.Body, created = p.CreatedAt, updated = p.CreatedAt };
    }

    [HttpDelete(G + "/v1/groups/{id:long}/wall/posts/{postId:long}")]
    public async Task<object> DeletePost(long id, long postId)
    {
        var me = HttpContext.RequireUser();
        var p = await db.GroupWallPosts.FirstOrDefaultAsync(x => x.Id == postId && x.GroupId == id) ?? throw ApiException.BadRequest(4, "The post is invalid.");
        var m = await Member(id, me.Id);
        if (p.AuthorId != me.Id && (m is null || !m.Role.CanDeleteWall)) throw ApiException.Forbidden(2, "You do not have permission to delete this post.");
        db.GroupWallPosts.Remove(p);
        await db.SaveChangesAsync();
        return new { };
    }

    [HttpDelete(G + "/v1/groups/{id:long}/wall/users/{userId:long}/posts")]
    public async Task<object> DeleteUserPosts(long id, long userId)
    {
        var me = HttpContext.RequireUser();
        var m = await Member(id, me.Id);
        if (m is null || !m.Role.CanDeleteWall) throw ApiException.Forbidden(2, "You do not have permission to delete posts.");
        await db.GroupWallPosts.Where(p => p.GroupId == id && p.AuthorId == userId).ExecuteDeleteAsync();
        return new { };
    }

    

    
    [HttpGet("/_h/apis/ads-management-api/v1/metadata")]
    public object AdsMetadata() => new { isAdvertiseGroupDisabled = true };

    
    [HttpGet("/_h/accountsettings/v1/app-chat-privacy")]
    public object AppChatPrivacy() { HttpContext.RequireUser(); return new { appChatPrivacy = "AllUsers" }; }

    

    [HttpGet("/_h/games/v2/groups/{id:long}/games")]
    public async Task<object> Games(long id, [FromQuery] int? limit, [FromQuery] string? cursor, [FromQuery] string? sortOrder)
    {
        await Load(id);
        var l = Limit(limit); var offset = Cursor.Decode(cursor);
        var q = db.Experiences.AsNoTracking().Where(e => e.CreatorType == CreatorType.Group && e.CreatorTargetId == id && e.IsPublic);
        q = sortOrder == "Desc" ? q.OrderByDescending(e => e.Id) : q.OrderBy(e => e.Id);
        var rows = await q.Skip(offset).Take(l + 1).Select(e => (object)new
        {
            id = e.Id, name = e.Name, description = e.Description, creator = new { id, type = "Group" },
            rootPlace = new { id = e.RootPlaceId, type = "Place" }, created = e.CreatedAt, updated = e.UpdatedAt, placeVisits = e.Visits,
        }).ToListAsync();
        return Paged(rows, offset, l);
    }
}
