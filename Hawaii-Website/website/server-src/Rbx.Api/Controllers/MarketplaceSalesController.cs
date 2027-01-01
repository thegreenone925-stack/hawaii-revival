using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Catalog;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Controllers;






[ApiController]
public class MarketplaceSalesController(AppDb db) : ControllerBase
{
    static object Instance(CatalogItem item, UserAsset a) => new
    {
        collectibleItemId = Collectibles.IdFor(item.Id),
        collectibleInstanceId = a.Id.ToString(),
        collectibleItemInstanceId = a.Id.ToString(),
        collectibleProductId = item.Id.ToString(),
        serialNumber = a.SerialNumber,
        price = a.ResalePrice,
        saleState = a.ResalePrice is null ? "OffSale" : "OnSale",
        isHeld = false,
        originalPrice = item.PriceRobux,
    };

    
    [HttpGet("/_h/apis/marketplace-sales/v1/item/{collectibleItemId}/resellable-instances")]
    [HttpGet("/_h/marketplace-sales/v1/item/{collectibleItemId}/resellable-instances")]
    [HttpGet("/marketplace-sales/v1/item/{collectibleItemId}/resellable-instances")]
    public async Task<IActionResult> OwnedInstances(string collectibleItemId, [FromQuery] string ownerType = "User", [FromQuery] long? ownerId = null, [FromQuery] int limit = 10, [FromQuery] string? cursor = null)
    {
        var itemId = Collectibles.ItemIdFor(collectibleItemId);
        var item = itemId is { } id ? await db.CatalogItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id) : null;
        if (item is null) return NotFound(new { errors = new[] { new { code = 3, message = "Item not found." } } });
        var owner = ownerId ?? HttpContext.CurrentUserOrNull()?.Id;
        if (owner is null || ownerType != "User") return Ok(new { itemInstances = Array.Empty<object>(), nextPageCursor = (string?)null, previousPageCursor = (string?)null });
        var skip = int.TryParse(cursor, out var c) && c > 0 ? c : 0;
        limit = limit is > 0 and <= 100 ? limit : 10;
        var copies = await db.UserAssets.AsNoTracking().Where(a => a.UserId == owner && a.CatalogItemId == item.Id)
            .OrderBy(a => a.SerialNumber ?? 0).ThenBy(a => a.Id).Skip(skip).Take(limit + 1).ToListAsync();
        var more = copies.Count > limit;
        return Ok(new
        {
            
            itemInstances = copies.Take(limit).Select(a => Instance(item, a)).ToArray(),
            nextPageCursor = more ? (skip + limit).ToString() : null,
            previousPageCursor = skip > 0 ? Math.Max(0, skip - limit).ToString() : null,
        });
    }

    
    [HttpGet("/_h/apis/marketplace-sales/v1/item/{collectibleItemId}/resale-data")]
    [HttpGet("/_h/marketplace-sales/v1/item/{collectibleItemId}/resale-data")]
    [HttpGet("/marketplace-sales/v1/item/{collectibleItemId}/resale-data")]
    public async Task<IActionResult> ResaleData(string collectibleItemId)
    {
        var itemId = Collectibles.ItemIdFor(collectibleItemId);
        var item = itemId is { } id ? await db.CatalogItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id) : null;
        if (item is null) return NotFound(new { errors = new[] { new { code = 3, message = "Item not found." } } });
        var since = DateTime.UtcNow.Date.AddDays(-180);
        var sales = await db.ResaleSales.AsNoTracking().Where(s => s.CatalogItemId == item.Id && s.CreatedAt >= since)
            .OrderBy(s => s.CreatedAt).Select(s => new { s.Price, s.CreatedAt }).ToListAsync();
        var cheapest = await db.UserAssets.AsNoTracking().Where(a => a.CatalogItemId == item.Id && a.ResalePrice != null)
            .OrderBy(a => a.ResalePrice).Select(a => new { a.Id, a.ResalePrice }).FirstOrDefaultAsync();
        return Ok(new
        {
            collectibleItemId = Collectibles.IdFor(item.Id),
            collectibleProductId = item.Id,
            originalPrice = item.PriceRobux,
            sales = sales.Count,
            recentAveragePrice = item.RecentAveragePrice,
            priceDataPoints = sales.Select(s => new { date = s.CreatedAt, value = s.Price }).ToArray(),
            volumeDataPoints = sales.GroupBy(s => s.CreatedAt.Date).Select(g => new { date = g.Key, value = g.Count() }).ToArray(),
            lowestResalePrice = cheapest?.ResalePrice ?? 0,
            lowestAvailableResaleItemInstanceId = cheapest?.Id.ToString(),
            lowestAvailableResaleProductId = cheapest is null ? null : item.Id.ToString(),
            hasResellers = cheapest is not null,
        });
    }

    
    [HttpGet("/_h/apis/marketplace-sales/v1/item/{collectibleItemId}/resellable-copies")]
    [HttpGet("/_h/marketplace-sales/v1/item/{collectibleItemId}/resellable-copies")]
    [HttpGet("/marketplace-sales/v1/item/{collectibleItemId}/resellable-copies")]
    public async Task<IActionResult> ResellableCopies(string collectibleItemId, [FromQuery] int limit = 10, [FromQuery] string? cursor = null)
    {
        var itemId = Collectibles.ItemIdFor(collectibleItemId);
        var item = itemId is { } id ? await db.CatalogItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id) : null;
        if (item is null) return NotFound(new { errors = new[] { new { code = 3, message = "Item not found." } } });
        var skip = int.TryParse(cursor, out var c) && c > 0 ? c : 0;
        limit = limit is > 0 and <= 100 ? limit : 10;
        var copies = await db.UserAssets.AsNoTracking().Where(a => a.CatalogItemId == item.Id && a.ResalePrice != null)
            .OrderBy(a => a.ResalePrice).ThenBy(a => a.Id).Skip(skip).Take(limit + 1).ToListAsync();
        var sellers = await db.Users.AsNoTracking().Where(u => copies.Select(x => x.UserId).Contains(u.Id))
            .Select(u => new { u.Id, u.Username, u.DisplayName }).ToDictionaryAsync(u => u.Id);
        var more = copies.Count > limit;
        return Ok(new
        {
            data = copies.Take(limit).Select(a => new
            {
                collectibleItemId = Collectibles.IdFor(item.Id),
                collectibleInstanceId = a.Id.ToString(),
                collectibleProductId = item.Id.ToString(),
                serialNumber = a.SerialNumber,
                price = a.ResalePrice,
                saleState = "OnSale",
                seller = sellers.TryGetValue(a.UserId, out var s) ? new { id = s.Id, name = s.Username, displayName = s.DisplayName } : null,
            }).ToArray(),
            nextPageCursor = more ? (skip + limit).ToString() : null,
            previousPageCursor = skip > 0 ? Math.Max(0, skip - limit).ToString() : null,
        });
    }

    
    [HttpGet("/_h/apis/marketplace-sales/v1/item/{collectibleItemId}/resellers")]
    [HttpGet("/_h/marketplace-sales/v1/item/{collectibleItemId}/resellers")]
    public async Task<IActionResult> Resellers(string collectibleItemId, [FromQuery] int limit = 10, [FromQuery] string? cursor = null)
    {
        var itemId = Collectibles.ItemIdFor(collectibleItemId);
        var item = itemId is { } id ? await db.CatalogItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id) : null;
        if (item is null) return NotFound(new { errors = new[] { new { code = 3, message = "Item not found." } } });
        limit = limit is > 0 and <= 100 ? limit : 10;
        var skip = int.TryParse(cursor, out var c) && c > 0 ? c : 0;
        var rows = await db.UserAssets.AsNoTracking().Where(a => a.CatalogItemId == item.Id && a.ResalePrice != null)
            .OrderBy(a => a.ResalePrice).ThenBy(a => a.Id).Skip(skip).Take(limit + 1).ToListAsync();
        var sellers = await db.Users.AsNoTracking().Where(u => rows.Select(r => r.UserId).Contains(u.Id))
            .Select(u => new { u.Id, u.Username, u.HasVerifiedBadge }).ToDictionaryAsync(u => u.Id);
        return Ok(new
        {
            data = rows.Take(limit).Select(a => new
            {
                userAssetId = a.Id, price = a.ResalePrice, serialNumber = a.SerialNumber,
                seller = sellers.TryGetValue(a.UserId, out var s) ? new { id = s.Id, type = "User", name = s.Username, hasVerifiedBadge = s.HasVerifiedBadge } : null,
            }).ToArray(),
            nextPageCursor = rows.Count > limit ? (skip + limit).ToString() : null,
            previousPageCursor = skip > 0 ? Math.Max(0, skip - limit).ToString() : null,
        });
    }
}
