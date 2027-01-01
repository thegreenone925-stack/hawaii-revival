using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;









[ApiController]
public class GameJoinController(AppDb db, IConfiguration config, GameJobs jobs, CreatorStore store) : ControllerBase
{
    const int Loading = 1, Ready = 2, CannotJoin = 12;

    public record JoinRequest(long PlaceId, string? GameJoinAttemptId, string? GameId, string? AccessCode = null, string? LinkCode = null);

    [HttpPost("/_h/gamejoin/v1/join-game")]
    [HttpPost("/_h/gamejoin/v1/join-game-instance")]
    [HttpPost("/_h/gamejoin/v1/join-play-together-game")]
    [HttpPost("/_h/gamejoin/v1/join-private-game")]
    public async Task<object> Join(JoinRequest req)
    {
        var me = HttpContext.RequireUser();
        object Refuse(string message) => new { jobId = (string?)null, status = CannotJoin, message };
        PrivateServer? room = null;
        if (!string.IsNullOrEmpty(req.AccessCode) || !string.IsNullOrEmpty(req.LinkCode))
        {
            room = store.Shared().PrivateServers.FirstOrDefault(p => p.AccessCode.ToString() == req.AccessCode || (p.LinkCode.Length > 0 && p.LinkCode == req.LinkCode));
            if (room is null || !room.Active) return Refuse("That private server is not available.");
            var allowed = room.OwnerId == me.Id || (room.LinkCode.Length > 0 && room.LinkCode == req.LinkCode) || room.Users.Contains(me.Id)
                || room.FriendsAllowed && await db.Friendships.AnyAsync(f => (f.UserA == me.Id && f.UserB == room.OwnerId) || (f.UserA == room.OwnerId && f.UserB == me.Id));
            if (!allowed) return Refuse("You have not been invited to this private server.");
        }
        var placeId = room?.PlaceId ?? req.PlaceId;
        var shared = store.Shared();
        
        var sub = shared.SubPlaces.TryGetValue(placeId, out var owner) ? owner : 0;
        var game = await db.Experiences.AsNoTracking().FirstOrDefaultAsync(e => (sub == 0 ? e.RootPlaceId == placeId : e.Id == sub)
            && (e.IsPublic || room != null || (e.CreatorType == CreatorType.User && e.CreatorTargetId == me.Id)));
        if (game is null) return Refuse("You cannot join this experience.");
        var data = store.Read(game.Id);
        if (data.IsBanned(me.Id)) return Refuse("You are banned from this experience.");
        var part = sub == 0 ? null : data.Places.FirstOrDefault(p => p.PlaceId == placeId);
        var placeFile = part is not null ? (part.Published > 0 ? store.PlaceFile(game.Id, placeId, part.Published) : null)
            : data.Published > 0 ? store.PlaceFile(game.Id, data.Published) : null;
        var job = jobs.Join(placeId, game.MaxPlayers, placeFile, Guid.TryParse(req.GameId, out var wanted) ? wanted : null,
            Path.Combine(store.Root, "datastores", game.Id.ToString()), room?.Id);
        if (job is null) return Refuse("This experience has no server.");
        
        if (!GameJobs.Listening(job.Port)) return new { jobId = job.Id.ToString(), status = Loading, message = (string?)null };

        var user = await db.Users.AsNoTracking().FirstAsync(u => u.Id == me.Id);
        if (await Endpoint(job.Port) is not { } endpoint) return Refuse("This server cannot be reached from outside its network yet.");
        var (address, serverPort) = endpoint;
        var jobId = job.Id.ToString();
        var site = $"https://www.{config["Site:Domain"]}/";
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return new
        {
            jobId,
            status = Ready,
            message = (string?)null,
            joinScriptUrl = "",
            authenticationUrl = "",
            authenticationTicket = "",
            
            joinScript = new Dictionary<string, object>
            {
                ["ClientPort"] = 0,
                ["MachineAddress"] = address,
                ["ServerPort"] = serverPort,
                ["ServerConnections"] = new[] { new Dictionary<string, object> { ["Address"] = address, ["Port"] = serverPort } },
                ["UdmuxEndpoints"] = Array.Empty<object>(),
                ["DirectServerReturn"] = true,
                ["PingUrl"] = "",
                ["PingInterval"] = 120,
                ["UserName"] = user.Username,
                ["DisplayName"] = user.DisplayName,
                ["UserId"] = user.Id,
                ["CharacterAppearanceId"] = user.Id,
                ["ClientTicket"] = JoinTickets.Issue(user.Id),
                ["GameId"] = jobId,
                ["PlaceId"] = placeId,
                ["UniverseId"] = game.Id,
                ["BaseUrl"] = site,
                ["ChatStyle"] = "ClassicAndBubble",
                ["GameChatType"] = "AllUsers",
                ["CreatorId"] = game.CreatorTargetId,
                ["CreatorTypeEnum"] = game.CreatorType.ToString(),
                ["MembershipType"] = "None",
                ["AccountAge"] = Math.Max(0, today.DayNumber - DateOnly.FromDateTime(user.CreatedAt).DayNumber),
                ["IsUnknownOrUnder13"] = user.IsUnder13,
                ["SuperSafeChat"] = false,
                ["SessionId"] = Guid.NewGuid().ToString(),
                ["DataCenterId"] = 0,
                ["FollowUserId"] = 0,
                ["IsRobloxPlace"] = false,
                ["GenerateTeleportJoin"] = false,
            },
        };
    }

    
    async Task<(string Address, int Port)?> Endpoint(int port)
    {
        var address = config.GetValue("Rcc:Address", "127.0.0.1")!;
        
        var tunnelled = Request.Headers["CF-Connecting-IP"].FirstOrDefault();
        var from = tunnelled ?? HttpContext.Connection.RemoteIpAddress?.ToString();
        var sameHost = tunnelled is null && HttpContext.Connection.RemoteIpAddress is { } direct && System.Net.IPAddress.IsLoopback(direct);
        var localClients = (config["Rcc:LocalClients"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var onNetwork = sameHost || localClients.Contains(from);
        
        var usable = !System.Net.IPAddress.TryParse(address, out var parsed) || !(System.Net.IPAddress.IsLoopback(parsed) || parsed.Equals(System.Net.IPAddress.Any));
        var outside = config["Rcc:PublicAddress"];
        if (onNetwork || string.IsNullOrWhiteSpace(outside))
        {
            
            if (!sameHost && (!usable || localClients.Length > 0 && !onNetwork)) return null;
            return (address, port);
        }
        var offset = port - config.GetValue("Rcc:Port", 53640);
        if (offset < 0 || offset >= config.GetValue("Rcc:PublicPorts", 1)) return null;
        
        var ip = (await System.Net.Dns.GetHostAddressesAsync(outside, System.Net.Sockets.AddressFamily.InterNetwork)).FirstOrDefault();
        return (ip?.ToString() ?? outside, config.GetValue("Rcc:PublicPort", config.GetValue("Rcc:Port", 53640)) + offset);
    }

    
    [HttpPost("/_h/gamejoin/v1/leave-game")]
    public object Leave()
    {
        var me = HttpContext.RequireUser();
        return new { left = jobs.Leave(me.Id) };
    }

    public record TicketCheck(long UserId, string? Ticket);

    
    [HttpPost("/_h/gamejoin/v1/verify-ticket")]
    public object VerifyTicket(TicketCheck check) => new { valid = JoinTickets.Valid(check.UserId, check.Ticket) };

    public record Heartbeat(int Port, long[]? Players);

    
    
    [HttpPost("/_h/gamejoin/v1/job-heartbeat")]
    public async Task<IActionResult> Beat(Heartbeat beat)
    {
        if (Request.Headers.ContainsKey("CF-Connecting-IP") || HttpContext.Connection.RemoteIpAddress is not { } ip || !System.Net.IPAddress.IsLoopback(ip))
            return NotFound();
        if (jobs.Beat(beat.Port, (beat.Players ?? []).Distinct().Take(700).ToArray()) is not { } seen) return Ok(new { known = false });
        var owning = store.Shared().SubPlaces.GetValueOrDefault(seen.PlaceId);
        var game = await db.Experiences.FirstOrDefaultAsync(e => owning == 0 ? e.RootPlaceId == seen.PlaceId : e.Id == owning);
        if (game is null) return Ok(new { known = false });
        var ids = seen.Joined.Concat(seen.Stayed).ToList();
        var real = await db.Users.Where(u => ids.Contains(u.Id)).Select(u => u.Id).ToListAsync();
        var plays = await db.ExperiencePlays.Where(p => p.ExperienceId == game.Id && real.Contains(p.UserId)).ToDictionaryAsync(p => p.UserId);
        foreach (var id in real)
        {
            if (!plays.TryGetValue(id, out var play)) db.ExperiencePlays.Add(play = new ExperiencePlay { UserId = id, ExperienceId = game.Id });
            play.LastPlayedAt = DateTime.UtcNow;
            if (seen.Stayed.Contains(id)) play.SecondsPlayed += (long)seen.Since.TotalSeconds;
            else game.Visits++;
        }
        await db.SaveChangesAsync();
        return Ok(new { known = true });
    }

    [HttpGet("/_h/apis/universes/v1/places/{placeId:long}/universe")]
    public async Task<object> PlaceUniverse(long placeId) =>
        new { universeId = store.Shared().SubPlaces.TryGetValue(placeId, out var of) ? of
            : await db.Experiences.AsNoTracking().Where(e => e.RootPlaceId == placeId).Select(e => (long?)e.Id).FirstOrDefaultAsync() };
}
