using System.Net;
using System.Net.Http;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Catalog;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

[ApiController]
public class DropsController(AppDb db, IConfiguration cfg, IHttpClientFactory http, AvatarRender render) : ControllerBase
{
    string BotSecret => cfg["Drops:BotSecret"] ?? cfg["Drops__BotSecret"] ?? "";

    static bool BotAuthorized(HttpContext ctx, string secret)
    {
        if (string.IsNullOrEmpty(secret)) return false;
        var h = ctx.Request.Headers["X-Drop-Bot-Secret"].ToString();
        if (string.Equals(h, secret, StringComparison.Ordinal)) return true;
        // allow query param for convenience
        if (ctx.Request.Query.TryGetValue("secret", out var q) && string.Equals(q.ToString(), secret, StringComparison.Ordinal)) return true;
        return false;
    }

    async Task EnsureTables()
    {
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS drops (
                "Id" bigserial PRIMARY KEY,
                "UgcAssetId" bigint NOT NULL,
                "CatalogItemId" bigint NOT NULL,
                "Name" text NOT NULL,
                "AssetTypeId" int NOT NULL,
                "ClaimLimit" int NULL,
                "ClaimedCount" int NOT NULL DEFAULT 0,
                "CreatedBy" text NOT NULL DEFAULT '',
                "CreatedAt" timestamptz NOT NULL DEFAULT now()
            );
            """);
        await db.Database.ExecuteSqlRawAsync("""CREATE UNIQUE INDEX IF NOT EXISTS ux_drops_ugc ON drops("UgcAssetId");""");
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS drop_claims (
                "Id" bigserial PRIMARY KEY,
                "DropId" bigint NOT NULL,
                "UserId" bigint NOT NULL,
                "ClaimedAt" timestamptz NOT NULL DEFAULT now(),
                UNIQUE("DropId","UserId")
            );
            """);
    }

    record DropRow(long Id, long UgcAssetId, long CatalogItemId, string Name, int AssetTypeId, int? ClaimLimit, int ClaimedCount, string CreatedBy, DateTime CreatedAt);

    [HttpPost("/_h/drops/v1/bot/add")]
    public async Task<object> BotAdd([FromBody] BotAddBody body)
    {
        await EnsureTables();
        if (!BotAuthorized(HttpContext, BotSecret)) throw ApiException.Forbidden(1, "Bot secret invalid.");
        var ugcId = body.UgcId > 0 ? body.UgcId : body.Id;
        if (ugcId <= 0) throw ApiException.BadRequest(2, "ugcId is required.");

        // fetch Roblox details
        JsonElement d;
        try
        {
            using var res = await http.CreateClient().GetAsync($"https://economy.roblox.com/v2/assets/{ugcId}/details");
            if (!res.IsSuccessStatusCode) throw ApiException.NotFound("Roblox has no item with that id.");
            d = JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement.Clone();
        }
        catch (HttpRequestException) { throw ApiException.BadRequest(3, "Could not reach Roblox."); }

        if (!d.TryGetProperty("Creator", out var creator) || creator.ValueKind != JsonValueKind.Object ||
            !creator.TryGetProperty("Id", out var ci) || !long.TryParse(ci.ToString(), out var creatorId) || creatorId <= 0)
            throw ApiException.BadRequest(4, "The asset creator could not be verified.");

        var typeId = d.TryGetProperty("AssetTypeId", out var t) ? t.GetInt32() : 0;
        var name = (body.Name ?? (d.TryGetProperty("Name", out var nm) ? nm.GetString() : null) ?? "").Trim();
        if (string.IsNullOrEmpty(name)) name = "Limited Drop";
        if (name.Length > 60) name = name[..60];
        var desc = (body.Description ?? (d.TryGetProperty("Description", out var ds) ? ds.GetString() : "") ?? "").Trim();
        var creatorType = creator.TryGetProperty("CreatorType", out var ct) && ct.GetString() == "Group" ? CreatorType.Group : CreatorType.User;

        // create catalog item
        var item = new CatalogItem
        {
            AssetTypeId = typeId,
            Name = name,
            Description = desc,
            CreatorType = creatorType,
            CreatorTargetId = creatorId,
            Source = RowSource.User,
            SourceAssetId = ugcId,
            IsForSale = false,
        };
        db.CatalogItems.Add(item);
        await db.SaveChangesAsync();

        // create drop
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO drops ("UgcAssetId","CatalogItemId","Name","AssetTypeId","CreatedBy")
            VALUES ({ugcId}, {item.Id}, {name}, {typeId}, {body.CreatedBy ?? ""})
            """);

        var dropId = await db.Database.SqlQuery<long>($"SELECT \"Id\" AS \"Value\" FROM drops WHERE \"UgcAssetId\" = {ugcId}").FirstAsync();
        return new { ok = true, dropId, itemId = item.Id, name, assetTypeId = typeId, type = Taxonomy.AssetTypes.GetValueOrDefault(typeId, "Unknown") };
    }

    public class BotAddBody { public long UgcId { get; set; } public long Id { get; set; } public string? Name { get; set; } public string? Description { get; set; } public string? CreatedBy { get; set; } }

    [HttpPost("/_h/drops/v1/bot/setuse")]
    public async Task<object> BotSetUse([FromBody] BotSetUseBody body)
    {
        await EnsureTables();
        if (!BotAuthorized(HttpContext, BotSecret)) throw ApiException.Forbidden(1, "Bot secret invalid.");
        if (body.Amount <= 0) throw ApiException.BadRequest(2, "amount must be positive.");

        long dropId = body.DropId;
        if (dropId <= 0 && body.UgcId > 0)
        {
            dropId = await db.Database.SqlQuery<long>($"SELECT \"Id\" AS \"Value\" FROM drops WHERE \"UgcAssetId\" = {body.UgcId}").FirstOrDefaultAsync();
        }
        if (dropId <= 0)
        {
            // latest drop without a limit
            dropId = await db.Database.SqlQuery<long>($"SELECT \"Id\" AS \"Value\" FROM drops WHERE \"ClaimLimit\" IS NULL ORDER BY \"Id\" DESC LIMIT 1").FirstOrDefaultAsync();
        }
        if (dropId <= 0) throw ApiException.NotFound("No drop found.");

        await db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE drops SET "ClaimLimit" = {body.Amount} WHERE "Id" = {dropId}""");
        return new { ok = true, dropId, amount = body.Amount };
    }

    public class BotSetUseBody { public long DropId { get; set; } public long UgcId { get; set; } public int Amount { get; set; } }

    [HttpGet("/_h/drops/v1/drops")]
    public async Task<object> List()
    {
        await EnsureTables();
        var me = HttpContext.CurrentUserOrNull();
        var rows = await db.Database.SqlQuery<DropRow>($"""
            SELECT "Id","UgcAssetId","CatalogItemId","Name","AssetTypeId","ClaimLimit","ClaimedCount","CreatedBy","CreatedAt"
            FROM drops ORDER BY "Id" DESC
            """).ToListAsync();

        var claimedByMe = new HashSet<long>();
        if (me is not null)
        {
            var ids = rows.Select(r => r.Id).ToList();
            if (ids.Count > 0)
            {
                // query claims for this user
                var claims = await db.Database.SqlQuery<long>($"""
                    SELECT "DropId" AS "Value" FROM drop_claims WHERE "UserId" = {me.Id}
                    """).ToListAsync();
                foreach (var c in claims) claimedByMe.Add(c);
            }
        }

        return rows.Select(r => new
        {
            id = r.Id,
            ugcAssetId = r.UgcAssetId,
            catalogItemId = r.CatalogItemId,
            name = r.Name,
            assetTypeId = r.AssetTypeId,
            type = Taxonomy.AssetTypes.GetValueOrDefault(r.AssetTypeId, "Unknown"),
            claimLimit = r.ClaimLimit,
            claimedCount = r.ClaimedCount,
            expired = r.ClaimLimit is not null && r.ClaimedCount >= r.ClaimLimit.Value,
            claimedByMe = claimedByMe.Contains(r.Id),
            createdAt = r.CreatedAt,
        }).ToList();
    }

    [HttpPost("/_h/drops/v1/drops/{id:long}/claim")]
    public async Task<object> Claim(long id)
    {
        await EnsureTables();
        var me = HttpContext.RequireUser();
        var row = await db.Database.SqlQuery<DropRow>($"""
            SELECT "Id","UgcAssetId","CatalogItemId","Name","AssetTypeId","ClaimLimit","ClaimedCount","CreatedBy","CreatedAt"
            FROM drops WHERE "Id" = {id}
            """).FirstOrDefaultAsync();
        if (row is null) throw ApiException.NotFound("Drop not found.");
        if (row.ClaimLimit is null) throw ApiException.BadRequest(5, "This drop is not open for claims yet.");

        // already claimed?
        var already = await db.Database.SqlQuery<int>($"""
            SELECT 1 AS "Value" FROM drop_claims WHERE "DropId" = {id} AND "UserId" = {me.Id}
            """).AnyAsync();
        if (already) throw ApiException.Conflict(6, "You already claimed this drop.");

        if (row.ClaimedCount >= row.ClaimLimit.Value) throw ApiException.BadRequest(7, "This drop has expired.");

        // grant item
        var catalogItem = await db.CatalogItems.FirstOrDefaultAsync(i => i.Id == row.CatalogItemId);
        if (catalogItem is null) throw ApiException.BadRequest(8, "Reward item missing.");

        await using var tx = await db.Database.BeginTransactionAsync();
        // re-check
        var cur = await db.Database.SqlQuery<int>($"""SELECT "ClaimedCount" AS "Value" FROM drops WHERE "Id" = {id}""").FirstOrDefaultAsync();
        if (cur >= row.ClaimLimit.Value) { await tx.RollbackAsync(); throw ApiException.BadRequest(7, "This drop has expired."); }
        var userAlready = await db.Database.SqlQuery<int>($"""SELECT 1 AS "Value" FROM drop_claims WHERE "DropId" = {id} AND "UserId" = {me.Id}""").AnyAsync();
        if (userAlready) { await tx.RollbackAsync(); throw ApiException.Conflict(6, "You already claimed this drop."); }

        var serial = cur + 1;
        db.UserAssets.Add(new UserAsset
        {
            UserId = me.Id,
            CatalogItemId = catalogItem.Id,
            Acquisition = AcquisitionKind.Grant,
            SerialNumber = serial,
            Collectible = true,
            PricePaid = 0,
        });
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO drop_claims ("DropId","UserId") VALUES ({id}, {me.Id})
            """);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE drops SET "ClaimedCount" = "ClaimedCount" + 1 WHERE "Id" = {id}
            """);
        await db.SaveChangesAsync();
        await tx.CommitAsync();

        var expired = serial >= row.ClaimLimit.Value;
        return new { ok = true, message = expired ? $"{catalogItem.Name} claimed. This drop is now expired." : $"{catalogItem.Name} added to your inventory.", serial, expired };
    }
}
