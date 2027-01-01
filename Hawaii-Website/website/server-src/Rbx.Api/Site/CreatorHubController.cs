using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;






[ApiController]
public partial class CreatorHubController(AppDb db, IConfiguration config, CreatorStore store) : ControllerBase
{
    const int MaxExperiences = 50;
    static readonly string[] Visibilities = ["public", "private"];

    string Root => Path.Combine(config["Pages:Root"] ?? Path.Combine(AppContext.BaseDirectory, "pages"), "creator-hub");

    string StudioUrl()
    {
        var d = config["Site:Domain"];
        return string.IsNullOrEmpty(d) ? "/creator-hub" : $"https://creator.{d}/";
    }

    string MainUrl()
    {
        var d = config["Site:Domain"];
        return string.IsNullOrEmpty(d) ? "/" : $"https://www.{d}/";
    }

    [HttpGet("/creator-hub")]
    [HttpGet("/creator-hub/{**path}", Order = 1)]
    public IActionResult App(string? path = null)
    {
        var siteDomain = config["Site:Domain"];
        var host = Request.Host.Host;
        if (!string.IsNullOrEmpty(siteDomain) && (host.Equals(siteDomain, StringComparison.OrdinalIgnoreCase) || host.Equals("www." + siteDomain, StringComparison.OrdinalIgnoreCase)))
            return Redirect(StudioUrl());

        if (HttpContext.CurrentUserOrNull() is null && string.IsNullOrEmpty(path)) return Redirect(MainUrl());
        
        if (path is not null && path.StartsWith("api/", StringComparison.OrdinalIgnoreCase)) return NotFound();
        var asset = path is not null && SafePath().IsMatch(path) && !path.Contains("..") ? Path.Combine(Root, path) : null;
        var file = asset is not null && System.IO.File.Exists(asset) ? asset : Path.Combine(Root, "index.html");
        if (!System.IO.File.Exists(file)) return NotFound();
        var type = new FileExtensionContentTypeProvider().TryGetContentType(file, out var t) ? t : "application/octet-stream";
        Response.Headers.CacheControl = file == asset && path!.Contains("/immutable/") ? "public, max-age=31536000, immutable" : "no-cache";
        return PhysicalFile(file, type);
    }

    
    [HttpGet("/_h/create")]
    [HttpGet("/_h/create/{**path}")]
    public IActionResult CreateHost() => Redirect(StudioUrl());

    [HttpGet("/creator-studio")]
    [HttpGet("/creator-studio/{**path}")]
    public IActionResult CreatorStudio() => Redirect(StudioUrl());

    [GeneratedRegex(@"^[\w./-]+$")]
    private static partial Regex SafePath();

    [HttpGet("/creator-hub/api/session")]
    public object Session()
    {
        var me = HttpContext.CurrentUserOrNull();
        return new { user = me is null ? null : new { id = me.Id, name = me.Username, displayName = me.DisplayName } };
    }

    IQueryable<Experience> Mine(long userId) =>
        db.Experiences.Where(e => e.CreatorType == CreatorType.User && e.CreatorTargetId == userId);

    async Task<object> Project(Experience e) => new
    {
        id = e.Id, placeId = e.RootPlaceId, name = e.Name, description = e.Description,
        visibility = e.IsPublic ? "public" : "private", maxPlayers = e.MaxPlayers, genre = e.Genre, visits = e.Visits,
        likes = await db.ExperienceVotes.CountAsync(v => v.ExperienceId == e.Id && v.Up),
        
        playable = store.Read(e.Id).Published > 0,
        createdAt = e.CreatedAt, updatedAt = e.UpdatedAt,
    };

    [HttpGet("/creator-hub/api/projects")]
    public async Task<object> Projects()
    {
        var me = HttpContext.RequireUser();
        var rows = await Mine(me.Id).AsNoTracking().OrderByDescending(e => e.UpdatedAt).ToListAsync();
        var projects = new List<object>();
        foreach (var e in rows) projects.Add(await Project(e));
        return new { projects, genres = Genres.All };
    }

    [HttpGet("/creator-hub/api/projects/{id:long}")]
    public async Task<object> One(long id) => await Project(await Own(id));

    async Task<Experience> Own(long id)
    {
        var me = HttpContext.RequireUser();
        return await Mine(me.Id).FirstOrDefaultAsync(e => e.Id == id) ?? throw ApiException.NotFound("Experience not found.");
    }

    
    static void Apply(Experience e, JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Object) throw ApiException.BadRequest(1, "Invalid request.");
        string? Text(string key) => !body.TryGetProperty(key, out var v) ? null
            : v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim() : throw ApiException.BadRequest(1, $"Invalid {key}.");
        if (Text("name") is { } name)
            e.Name = name.Length is >= 1 and <= 50 ? name : throw ApiException.BadRequest(2, "The name must be 1-50 characters.");
        if (Text("description") is { } description)
            e.Description = description.Length <= 1000 ? description : throw ApiException.BadRequest(3, "The description is limited to 1000 characters.");
        if (Text("visibility") is { } visibility)
            e.IsPublic = Visibilities.Contains(visibility) ? visibility == "public" : throw ApiException.BadRequest(4, "Visibility is public or private.");
        if (body.TryGetProperty("maxPlayers", out var m))
            e.MaxPlayers = m.ValueKind == JsonValueKind.Number && m.TryGetInt32(out var n) && n is >= 1 and <= 700
                ? n : throw ApiException.BadRequest(5, "Max players must be 1-700.");
        if (body.TryGetProperty("genre", out var g))
            e.Genre = g.ValueKind == JsonValueKind.Null || g.ValueKind == JsonValueKind.String && g.GetString() == "" ? null
                : g.ValueKind == JsonValueKind.String && Genres.All.Contains(g.GetString()!) ? g.GetString() : throw ApiException.BadRequest(6, "Unknown genre.");
    }

    [HttpPost("/creator-hub/api/projects")]
    public async Task<object> Create([FromBody] JsonElement body)
    {
        var me = HttpContext.RequireUser();
        if (await Mine(me.Id).CountAsync() >= MaxExperiences) throw ApiException.Conflict(7, $"You can have at most {MaxExperiences} experiences.");
        var e = new Experience { CreatorType = CreatorType.User, CreatorTargetId = me.Id, IsPublic = false, Source = RowSource.User };
        Apply(e, body);
        if (e.Name.Length == 0) throw ApiException.BadRequest(2, "The name must be 1-50 characters.");
        db.Experiences.Add(e);
        await db.SaveChangesAsync();
        return await Project(e);
    }

    [HttpPatch("/creator-hub/api/projects/{id:long}")]
    public async Task<object> Update(long id, [FromBody] JsonElement body)
    {
        var e = await Own(id);
        Apply(e, body);
        e.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return await Project(e);
    }

    [HttpDelete("/creator-hub/api/projects/{id:long}")]
    public async Task<object> Delete(long id)
    {
        var e = await Own(id);
        db.Experiences.Remove(e);
        await db.SaveChangesAsync();
        return new { ok = true };
    }

    
    [HttpGet("/creator-hub/api/assets")]
    public async Task<object> Assets()
    {
        var me = HttpContext.RequireUser();
        var rows = await db.CatalogItems.AsNoTracking()
            .Where(i => i.CreatorType == CreatorType.User && i.CreatorTargetId == me.Id)
            .OrderByDescending(i => i.CreatedAt).Take(200).ToListAsync();
        return new
        {
            assets = rows.Select(i => new
            {
                id = i.Id, name = i.Name, kind = AvatarController.TypeNames.GetValueOrDefault(i.AssetTypeId, i.ItemType.ToString()),
                price = i.IsForSale ? i.PriceRobux : null, forSale = i.IsForSale, createdAt = i.CreatedAt,
            }),
        };
    }

    [HttpGet("/creator-hub/api/transactions")]
    public async Task<object> Transactions()
    {
        var me = HttpContext.RequireUser();
        var rows = await db.Transactions.AsNoTracking().Where(t => t.UserId == me.Id).OrderByDescending(t => t.Id).Take(100).ToListAsync();
        return new
        {
            balance = await db.Users.Where(u => u.Id == me.Id).Select(u => u.Robux).SingleAsync(),
            transactions = rows.Select(t => new { id = t.Id, kind = t.Kind.ToString(), description = t.Description, amount = t.Amount, createdAt = t.CreatedAt }),
        };
    }

    [HttpGet("/creator-hub/api/summary")]
    public async Task<object> Summary()
    {
        var me = HttpContext.RequireUser();
        var mine = Mine(me.Id);
        var ids = mine.Select(e => e.Id);
        var since = DateTime.UtcNow.AddDays(-7);
        return new
        {
            experiences = await mine.CountAsync(),
            visits = await mine.SumAsync(e => (long?)e.Visits) ?? 0,
            likes = await db.ExperienceVotes.CountAsync(v => v.Up && ids.Contains(v.ExperienceId)),
            players7d = await db.ExperiencePlays.Where(p => p.LastPlayedAt >= since && ids.Contains(p.ExperienceId)).Select(p => p.UserId).Distinct().CountAsync(),
            items = await db.CatalogItems.CountAsync(i => i.CreatorType == CreatorType.User && i.CreatorTargetId == me.Id),
        };
    }

    
    [HttpGet("/creator-hub/api/analytics/{id:long}")]
    public async Task<object> Analytics(long id, [FromQuery] int days = 14)
    {
        var e = await Own(id);
        days = Math.Clamp(days, 1, 60);
        var first = DateTime.UtcNow.Date.AddDays(1 - days);
        var plays = await db.ExperiencePlays.AsNoTracking().Where(p => p.ExperienceId == e.Id && p.LastPlayedAt >= first).Select(p => p.LastPlayedAt).ToListAsync();
        var votes = await db.ExperienceVotes.AsNoTracking().Where(v => v.ExperienceId == e.Id && v.Up && v.CreatedAt >= first).Select(v => v.CreatedAt).ToListAsync();
        var dates = Enumerable.Range(0, days).Select(i => first.AddDays(i)).ToList();
        return new
        {
            days,
            labels = dates.Select(d => d.ToString("MMM d", System.Globalization.CultureInfo.InvariantCulture)),
            players = dates.Select(d => plays.Count(p => p.Date == d)),
            likes = dates.Select(d => votes.Count(v => v.Date == d)),
        };
    }
}
