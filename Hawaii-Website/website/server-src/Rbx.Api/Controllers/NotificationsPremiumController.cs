using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Controllers;






[ApiController]
public class NotificationsController(AppDb db) : ControllerBase
{
    
    private static readonly NotificationCategory[] Renderable =
        [NotificationCategory.FriendRequestReceived, NotificationCategory.FriendRequestAccepted, NotificationCategory.GroupJoinRequestAccepted];

    [HttpGet("/v2/stream-notifications/metadata")]
    [HttpGet("/_h/notifications/v2/stream-notifications/metadata")]
    public object Metadata() => new
    {
        bannerDismissTimeSpan = 5,
        signalRDisconnectionResponseInMilliseconds = 5000,
        canLaunchGameFromGameUpdate = false,
        eventStreamMetaData = new { },
    };

    [HttpGet("/v2/stream-notifications/unread-count")]
    public async Task<object> UnreadCount()
    {
        var me = HttpContext.RequireUser();
        var unread = await db.Notifications.CountAsync(n => n.UserId == me.Id && n.ReadAt == null && Renderable.Contains(n.Category));
        return new { unreadNotifications = unread, statusMessage = (string?)null };
    }

    [HttpGet("/v2/stream-notifications/get-recent")]
    [HttpGet("/_h/notifications/v2/stream-notifications/get-recent")]
    public async Task<object> Recent([FromQuery] int startIndex = 0, [FromQuery] int maxRows = 10, [FromQuery] int? limit = null)
    {
        var me = HttpContext.RequireUser();
        var take = Math.Clamp(limit ?? maxRows, 1, 100);
        var rows = await db.Notifications.AsNoTracking()
            .Where(n => n.UserId == me.Id && Renderable.Contains(n.Category))
            .OrderByDescending(n => n.Id).Skip(Math.Max(0, startIndex)).Take(take)
            .Select(n => new
            {
                n.Id, n.Category, n.CreatedAt, n.ReadAt, n.GroupId,
                Actor = n.ActorUserId == null ? null : db.Users.Where(u => u.Id == n.ActorUserId)
                    .Select(u => new { u.Id, u.Username, u.DisplayName }).FirstOrDefault(),
                Group = n.GroupId == null ? null : db.Groups.Where(g => g.Id == n.GroupId).Select(g => g.Name).FirstOrDefault(),
            }).ToListAsync();
        return rows.Select(r =>
        {
            var source = SourceType(r.Category);
            var metadata = new Dictionary<string, object?>();
            if (r.Actor is not null)
            {
                if (r.Category == NotificationCategory.FriendRequestReceived)
                {
                    metadata["SenderUserId"] = r.Actor.Id;
                    metadata["SenderUserName"] = r.Actor.Username;
                    metadata["SenderDisplayName"] = r.Actor.DisplayName;
                }
                else
                {
                    metadata["AccepterUserId"] = r.Actor.Id;
                    metadata["AccepterUserName"] = r.Actor.Username;
                    metadata["AccepterDisplayName"] = r.Actor.DisplayName;
                }
            }
            if (r.GroupId is not null) metadata["GroupId"] = r.GroupId;
            if (r.Group is not null) metadata["GroupName"] = r.Group;
            return (object)new Dictionary<string, object?>
            {
                ["id"] = r.Id,
                ["eventDate"] = r.CreatedAt,
                ["eventCount"] = 1,
                ["isRead"] = r.ReadAt != null,
                ["isInteracted"] = r.ReadAt != null,
                ["notificationSourceType"] = source,
                ["content"] = new Dictionary<string, object?> { ["notificationType"] = source, ["minVersion"] = 0 },
                ["metadataCollection"] = new[] { metadata },
            };
        }).ToList();
    }

    
    [HttpGet("/v2/stream-notifications/get-latest-game-updates")]
    [HttpGet("/_h/notifications/v2/stream-notifications/get-latest-game-updates")]
    public object[] LatestGameUpdates() => [];

    [HttpPost("/v2/stream-notifications/mark-interacted")]
    [HttpPost("/_h/notifications/v2/stream-notifications/mark-interacted")]
    public async Task<object> MarkInteracted([FromBody] JsonElement body)
    {
        var me = HttpContext.RequireUser();
        if (body.TryGetProperty("eventId", out var id) && id.TryGetInt64(out var eventId))
        {
            var n = await db.Notifications.FirstOrDefaultAsync(x => x.Id == eventId && x.UserId == me.Id);
            if (n is not null) { n.ReadAt ??= DateTime.UtcNow; await db.SaveChangesAsync(); }
        }
        return new { statusMessage = "Success" };
    }

    [HttpPost("/v2/stream-notifications/clear-unread")]
    [HttpPost("/_h/notifications/v2/stream-notifications/clear-unread")]
    public async Task<object> ClearUnread()
    {
        var me = HttpContext.RequireUser();
        var n = await db.Notifications.Where(x => x.UserId == me.Id && x.ReadAt == null && Renderable.Contains(x.Category))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.ReadAt, DateTime.UtcNow));
        return new { statusMessage = "Success", marked = n };
    }

    [HttpPost("/v2/stream-notifications/{id:long}/read")]
    [HttpPost("/_h/notifications/v2/stream-notifications/{id:long}/read")]
    public async Task<object> MarkRead(long id)
    {
        var me = HttpContext.RequireUser();
        
        var n = await db.Notifications.FirstOrDefaultAsync(x => x.Id == id && x.UserId == me.Id) ?? throw ApiException.NotFound("Notification not found.");
        n.ReadAt ??= DateTime.UtcNow;
        await db.SaveChangesAsync();
        return new { id = n.Id, isRead = true };
    }

    private static string SourceType(NotificationCategory c) => c switch
    {
        NotificationCategory.FriendRequestReceived => "FriendRequestReceived",
        NotificationCategory.FriendRequestAccepted => "FriendRequestAccepted",
        NotificationCategory.GroupJoinRequestAccepted => "GroupJoinRequestAccepted",
        _ => "Test",
    };
}


[ApiController]
public class PremiumController(AppDb db) : ControllerBase
{
    
    [HttpGet("/v1/users/{userId:long}/validate-membership")]
    [HttpGet("/_h/premiumfeatures/v1/users/{userId:long}/validate-membership")]
    public async Task<bool> Validate(long userId)
    {
        if (!await db.Users.AnyAsync(u => u.Id == userId)) throw ApiException.NotFound("The user id is invalid.");
        return await db.PremiumMemberships.AnyAsync(p => p.UserId == userId && p.ExpiresAt > DateTime.UtcNow);
    }

    
    [HttpGet("/v1/users/{userId:long}/subscriptions")]
    public async Task<object> Subscription(long userId)
    {
        var me = HttpContext.RequireUser();
        if (me.Id != userId) throw ApiException.Forbidden(0, "You can only view your own membership.");
        var m = await db.PremiumMemberships.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == userId);
        var now = DateTime.UtcNow;
        if (m is null || m.ExpiresAt <= now) return new { subscriptionProductModel = (object?)null };
        return new
        {
            subscriptionProductModel = new
            {
                premiumFeatureId = m.Tier, robuxStipendAmount = m.Tier, isLapsed = false, renewal = m.RenewalEnabled ? m.ExpiresAt : (DateTime?)null,
                expiration = m.ExpiresAt, created = m.StartedAt, currentPeriodStart = m.CurrentPeriodStart, renewalEnabled = m.RenewalEnabled,
            },
        };
    }

    
    [HttpPost("/v1/users/{userId:long}/subscriptions/cancel-renewal")]
    public async Task<object> CancelRenewal(long userId)
    {
        var me = HttpContext.RequireUser();
        if (me.Id != userId) throw ApiException.Forbidden(0, "You can only change your own membership.");
        var n = await db.PremiumMemberships.Where(p => p.UserId == userId && p.ExpiresAt > DateTime.UtcNow).ExecuteUpdateAsync(s => s.SetProperty(p => p.RenewalEnabled, false));
        if (n == 0) throw ApiException.BadRequest(1, "You do not have an active membership.");
        return new { renewalEnabled = false };
    }
}
