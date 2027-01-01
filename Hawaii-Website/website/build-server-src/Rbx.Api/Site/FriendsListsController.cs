using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;








[ApiController]
public class FriendsListsController(AppDb db, PresenceService presence) : ControllerBase
{
    const int MaxLimit = 100;
    const int RandomSuggestions = 20; 

    record Row(long Id, string Name, string DisplayName, bool HasVerifiedBadge, DateTime Created, DateTime? LastOnlineAt);

    object User(Row u)
    {
        var p = presence.Snapshot(u.Id, u.LastOnlineAt);
        return new
        {
            id = u.Id, name = u.Name, displayName = u.DisplayName, hasVerifiedBadge = u.HasVerifiedBadge,
            isDeleted = false, isBanned = false, isOnline = p.Type != PresenceType.Offline, presenceType = (int)p.Type,
            description = (string?)null, created = u.Created,
            externalAppDisplayName = (string?)null, friendFrequentScore = 0, friendFrequentRank = 0,
        };
    }

    static (int Skip, int Take) Page(string? cursor, int? limit) =>
        (int.TryParse(cursor, out var s) && s > 0 ? s : 0, Math.Clamp(limit ?? 18, 1, MaxLimit));

    static object Paged<T>(List<T> rows, int skip, int take, Func<T, object> map) => new
    {
        previousPageCursor = skip > 0 ? Math.Max(0, skip - take).ToString() : null,
        nextPageCursor = rows.Count > take ? (skip + take).ToString() : null,
        data = rows.Take(take).Select(map),
    };

    IQueryable<Row> Users(IQueryable<long> ids) =>
        db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).Select(u => new Row(u.Id, u.Username, u.DisplayName, u.HasVerifiedBadge, u.CreatedAt, u.LastOnlineAt));

    async Task Ensure(long id)
    {
        HttpContext.RequireUser();
        if (!await db.Users.AnyAsync(u => u.Id == id)) throw ApiException.NotFound("The target user is invalid or does not exist.");
    }

    [HttpGet("/_h/friends/v1/users/{id:long}/followers")]
    public async Task<object> Followers(long id, string? cursor, int? limit, string? sortOrder)
    {
        await Ensure(id);
        var (skip, take) = Page(cursor, limit);
        var q = db.Follows.Where(f => f.FolloweeId == id);
        q = sortOrder == "Asc" ? q.OrderBy(f => f.CreatedAt) : q.OrderByDescending(f => f.CreatedAt);
        var ids = await q.Select(f => f.FollowerId).Skip(skip).Take(take + 1).ToListAsync();
        return await Ordered(ids, skip, take);
    }

    [HttpGet("/_h/friends/v1/users/{id:long}/followings")]
    public async Task<object> Followings(long id, string? cursor, int? limit, string? sortOrder)
    {
        await Ensure(id);
        var (skip, take) = Page(cursor, limit);
        var q = db.Follows.Where(f => f.FollowerId == id);
        q = sortOrder == "Asc" ? q.OrderBy(f => f.CreatedAt) : q.OrderByDescending(f => f.CreatedAt);
        var ids = await q.Select(f => f.FolloweeId).Skip(skip).Take(take + 1).ToListAsync();
        return await Ordered(ids, skip, take);
    }

    async Task<object> Ordered(List<long> ids, int skip, int take)
    {
        var byId = await Users(db.Users.Where(u => ids.Contains(u.Id)).Select(u => u.Id)).ToDictionaryAsync(u => u.Id);
        return Paged(ids.Where(byId.ContainsKey).Select(i => byId[i]).ToList(), skip, take, User);
    }

    IQueryable<long> FriendIds(long id) =>
        db.Friendships.Where(f => f.UserA == id).Select(f => f.UserB).Union(db.Friendships.Where(f => f.UserB == id).Select(f => f.UserA));

    
    async Task<Dictionary<long, List<string>>> Mutuals(long me, IEnumerable<long> candidates)
    {
        var c = candidates.ToList();
        var mine = FriendIds(me);
        var pairs = await db.Friendships.Where(f => (c.Contains(f.UserA) && mine.Contains(f.UserB)) || (c.Contains(f.UserB) && mine.Contains(f.UserA)))
            .Select(f => new { f.UserA, f.UserB }).ToListAsync();
        var names = await db.Users.AsNoTracking().Where(u => mine.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Username);
        var r = c.ToDictionary(x => x, _ => new List<string>());
        foreach (var p in pairs)
        {
            if (r.TryGetValue(p.UserA, out var la) && names.TryGetValue(p.UserB, out var nb)) la.Add(nb);
            if (r.TryGetValue(p.UserB, out var lb) && names.TryGetValue(p.UserA, out var na)) lb.Add(na);
        }
        foreach (var l in r.Values) l.Sort(StringComparer.OrdinalIgnoreCase);
        return r;
    }

    static object Request(DateTime sentAt, long senderId) => new
    {
        sentAt, senderId, sourceUniverseId = (long?)null, originSourceType = "UserProfile", contactName = (string?)null, senderNickname = "",
    };

    [HttpGet("/_h/friends/v1/my/friends/requests")]
    public async Task<object> Requests(string? cursor, int? limit)
    {
        var me = HttpContext.RequireUser();
        var (skip, take) = Page(cursor, limit);
        var reqs = await db.FriendRequests.AsNoTracking().Where(r => r.ToUserId == me.Id).OrderByDescending(r => r.CreatedAt)
            .Skip(skip).Take(take + 1).Select(r => new { r.FromUserId, r.CreatedAt }).ToListAsync();
        var ids = reqs.Select(r => r.FromUserId).ToList();
        var users = await Users(db.Users.Where(u => ids.Contains(u.Id)).Select(u => u.Id)).ToDictionaryAsync(u => u.Id);
        var mutual = await Mutuals(me.Id, ids);
        var rows = reqs.Where(r => users.ContainsKey(r.FromUserId)).ToList();
        return Paged(rows, skip, take, r =>
        {
            var u = users[r.FromUserId];
            return new
            {
                u.Id, name = u.Name, displayName = u.DisplayName, hasVerifiedBadge = u.HasVerifiedBadge, isDeleted = false, isBanned = false,
                description = (string?)null, created = u.Created, friendRequest = Request(r.CreatedAt, r.FromUserId), mutualFriendsList = mutual[r.FromUserId],
            };
        });
    }

    
    
    
    
    [HttpGet("/_h/friends/v1/users/{id:long}/friends/recommendations")]
    public async Task<object> Recommendations(long id)
    {
        var me = HttpContext.RequireUser();
        if (id != me.Id) throw ApiException.Forbidden(0, "Recommendations are only available for the authenticated user.");
        var myFriends = await FriendIds(me.Id).ToListAsync();
        var friendSet = myFriends.ToHashSet();
        var requests = await db.FriendRequests.AsNoTracking().Where(r => r.FromUserId == me.Id || r.ToUserId == me.Id).ToListAsync();
        var outgoing = requests.Where(r => r.FromUserId == me.Id).Select(r => r.ToUserId).ToHashSet();
        var incoming = requests.Where(r => r.ToUserId == me.Id).GroupBy(r => r.FromUserId).ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.CreatedAt).First());
        var banned = (await db.ModerationActions.AsNoTracking().Where(a => a.Kind == ModerationKind.Ban).Select(a => a.UserId).Distinct().ToListAsync()).ToHashSet();

        List<long> candidates;
        if (friendSet.Count > 0)
        {
            candidates = await db.Friendships.AsNoTracking()
                .Where(f => (friendSet.Contains(f.UserA) && !friendSet.Contains(f.UserB) && f.UserB != me.Id)
                         || (friendSet.Contains(f.UserB) && !friendSet.Contains(f.UserA) && f.UserA != me.Id))
                .Select(f => friendSet.Contains(f.UserA) ? f.UserB : f.UserA).Distinct().ToListAsync();
            candidates = candidates.Where(c => !friendSet.Contains(c) && !outgoing.Contains(c) && !banned.Contains(c)).Distinct().ToList();
        }
        else
        {
            candidates = await db.Users.AsNoTracking().Where(u => u.Id != me.Id && !banned.Contains(u.Id))
                .OrderBy(u => u.Id).Select(u => u.Id).Take(50).ToListAsync();
            candidates = candidates.Where(c => !outgoing.Contains(c)).Distinct().ToList();
        }

        var mutual = await Mutuals(me.Id, candidates);
        var users = await db.Users.AsNoTracking().Where(u => candidates.Contains(u.Id))
            .Select(u => new Row(u.Id, u.Username, u.DisplayName, u.HasVerifiedBadge, u.CreatedAt, u.LastOnlineAt))
            .ToListAsync();
        var ordered = friendSet.Count > 0
            ? users.OrderByDescending(u => mutual.GetValueOrDefault(u.Id)?.Count ?? 0).ThenBy(u => u.Name, StringComparer.OrdinalIgnoreCase).ThenBy(u => u.Id).ToList()
            : users.OrderBy(u => u.Id).ToList();
        return new
        {
            data = ordered.Select(u => new
            {
                id = u.Id, name = u.Name, displayName = u.DisplayName, hasVerifiedBadge = u.HasVerifiedBadge,
                isDeleted = false, isBanned = false, description = (string?)null, created = u.Created,
                friendRequest = incoming.TryGetValue(u.Id, out var r) ? (object)Request(r.CreatedAt, r.FromUserId) : null,
                mutualFriendsList = mutual.GetValueOrDefault(u.Id) ?? new List<string>(),
            }).ToList(),
        };
    }
}
