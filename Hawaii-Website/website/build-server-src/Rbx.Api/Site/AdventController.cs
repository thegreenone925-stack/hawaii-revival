using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

[ApiController]
public class AdventController(AppDb db, AvatarRender render) : ControllerBase
{
    const int LastDay = 25;

    sealed record Gift(string Kind, int Amount = 0, long ItemId = 0);

    // Day -> reward. The 25th door is the grand prize.
    static readonly Dictionary<int, Gift> Schedule = new()
    {
        [1] = new("item", ItemId: 1),   // Dev Fixture Hat
        [2] = new("item", ItemId: 2),   // Dev Fixture Shirt
        [3] = new("item", ItemId: 3),   // Dev Fixture Free Face
        [4] = new("item", ItemId: 4),   // Dev Fixture Offsale Hair
        [5] = new("item", ItemId: 6),   // Dev Fixture Premium Hat
        [6] = new("robux", Amount: 50),
        [7] = new("item", ItemId: 16),  // Anime - Mood
        [8] = new("robux", Amount: 75),
        [9] = new("item", ItemId: 13),  // Headless Horseman Torso
        [10] = new("item", ItemId: 9),  // Headless Horseman Left Arm
        [11] = new("robux", Amount: 100),
        [12] = new("item", ItemId: 10), // Headless Horseman Right Arm
        [13] = new("item", ItemId: 11), // Headless Horseman Left Leg
        [14] = new("item", ItemId: 12), // Headless Horseman Right Leg
        [15] = new("robux", Amount: 150),
        [16] = new("item", ItemId: 15), // Headless Head
        [17] = new("item", ItemId: 14), // Headless Horseman's New Head
        [18] = new("robux", Amount: 200),
        [19] = new("item", ItemId: 22), // Eth's RIKORL Tablet
        [20] = new("item", ItemId: 20), // grey scene hair
        [21] = new("item", ItemId: 21), // Anime Hair V2
        [22] = new("robux", Amount: 300),
        [23] = new("robux", Amount: 400),
        [24] = new("robux", Amount: 500),
        [25] = new("item", ItemId: 8),  // Frozen Horns of the Frigid Planes
    };

    static bool OpenFor(DateTime now) => now.Month == 12;
    static int OpenDay(DateTime now) => OpenFor(now) ? Math.Min(now.Day, LastDay) : 0;
    static string GiftName(Gift gift, CatalogItem? item) => gift.Kind == "robux" ? $"{gift.Amount:N0} Robux" : item?.Name ?? "Mystery Item";

    [HttpGet("/advent", Order = -1)]
    public IActionResult Page()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Site", "advent.html");
        var html = System.IO.File.ReadAllText(path);
        var me = HttpContext.CurrentUserOrNull();
        var boot = JsonSerializer.Serialize(new
        {
            signedIn = me is not null,
            user = me is null ? null : new { id = me.Id, name = me.Username, displayName = me.DisplayName },
        });
        Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        return Content(html.Replace("__ADVENT_BOOTSTRAP__", boot), "text/html; charset=utf-8");
    }

    [HttpGet("/v1/advent/status")]
    public async Task<object> Status()
    {
        var now = DateTime.UtcNow;
        var me = HttpContext.CurrentUserOrNull();
        var claimed = me is null
            ? new Dictionary<int, AdventClaim>()
            : await db.AdventClaims.AsNoTracking().Where(c => c.UserId == me.Id).ToDictionaryAsync(c => c.Day);
        var itemIds = Schedule.Values.Where(g => g.Kind == "item").Select(g => g.ItemId).Distinct().ToList();
        var items = await db.CatalogItems.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id);
        var thumbs = new ConcurrentDictionary<long, string?>();
        await Task.WhenAll(items.Values.Select(async item => thumbs[item.Id] = await render.Item2dUrl(item, 150)));

        var openDay = OpenDay(now);
        var days = Enumerable.Range(1, LastDay).Select(day =>
        {
            var gift = Schedule[day];
            var item = gift.Kind == "item" && items.TryGetValue(gift.ItemId, out var it) ? it : null;
            return new
            {
                day,
                unlocked = day <= openDay,
                claimed = claimed.ContainsKey(day),
                grand = day == LastDay,
                reward = new
                {
                    kind = gift.Kind,
                    amount = gift.Kind == "robux" ? gift.Amount : (int?)null,
                    itemId = item?.Id,
                    name = GiftName(gift, item),
                    description = item?.Description,
                    thumbUrl = item is null ? null : thumbs.GetValueOrDefault(item.Id),
                },
            };
        }).ToList();

        return new
        {
            today = OpenFor(now) ? now.Day : (int?)null,
            month = now.Month,
            year = now.Year,
            openDay,
            open = OpenFor(now),
            now,
            nextUnlockAt = OpenFor(now) && now.Day < LastDay ? now.Date.AddDays(1) : (DateTime?)null,
            user = me is null ? null : new { id = me.Id, name = me.Username, displayName = me.DisplayName },
            days,
        };
    }

    [HttpPost("/v1/advent/claim/{day:int}")]
    public async Task<object> Claim(int day)
    {
        var me = HttpContext.RequireUser();
        var now = DateTime.UtcNow;
        if (!OpenFor(now)) throw ApiException.BadRequest(1, "The advent calendar is only available in December.");
        if (!Schedule.TryGetValue(day, out var gift)) throw ApiException.BadRequest(2, "That door does not exist.");
        if (day > now.Day) throw ApiException.BadRequest(3, $"This door unlocks on December {day}.");
        if (await db.AdventClaims.AnyAsync(c => c.UserId == me.Id && c.Day == day))
            throw ApiException.Conflict(1, "You already opened this door.");

        CatalogItem? item = null;
        if (gift.Kind == "item")
        {
            item = await db.CatalogItems.FirstOrDefaultAsync(i => i.Id == gift.ItemId);
            if (item is null) throw ApiException.BadRequest(4, "This reward is not available right now.");
        }

        await using var tx = await db.Database.BeginTransactionAsync();
        if (await db.AdventClaims.AnyAsync(c => c.UserId == me.Id && c.Day == day))
            throw ApiException.Conflict(1, "You already opened this door.");

        db.AdventClaims.Add(new AdventClaim
        {
            UserId = me.Id,
            Day = day,
            CatalogItemId = item?.Id,
            Robux = gift.Kind == "robux" ? gift.Amount : 0,
            ClaimedAt = now,
        });

        string message;
        if (item is not null)
        {
            var limited = item.Limited != LimitedKind.None || item.TotalQuantity is not null;
            var already = await db.UserAssets.AnyAsync(a => a.UserId == me.Id && a.CatalogItemId == item.Id);
            if (limited || !already)
            {
                int? serial = null;
                if (limited && (item.Limited == LimitedKind.LimitedUnique || item.TotalQuantity is not null))
                {
                    serial = (await db.UserAssets.Where(a => a.CatalogItemId == item.Id).MaxAsync(a => (int?)a.SerialNumber) ?? 0) + 1;
                    if (item.TotalQuantity is { } total && serial > total)
                        throw ApiException.BadRequest(5, "This reward is out of stock.");
                }
                db.UserAssets.Add(new UserAsset
                {
                    UserId = me.Id,
                    CatalogItemId = item.Id,
                    Acquisition = AcquisitionKind.Grant,
                    SerialNumber = serial,
                    Collectible = limited,
                    PricePaid = 0,
                });
            }
            message = already && !limited
                ? $"You already owned {item.Name}. The door is marked as opened."
                : $"{item.Name} was added to your inventory.";
        }
        else
        {
            await db.Users.Where(u => u.Id == me.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.Robux, u => u.Robux + gift.Amount));
            db.Transactions.Add(new Transaction
            {
                UserId = me.Id,
                Kind = TransactionKind.Adjustment,
                Amount = gift.Amount,
                Description = $"Advent calendar: day {day}",
            });
            message = $"{gift.Amount:N0} Robux was added to your balance.";
        }

        try
        {
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch (DbUpdateException)
        {
            await tx.RollbackAsync();
            throw ApiException.Conflict(1, "You already opened this door.");
        }

        return new
        {
            ok = true,
            day,
            message,
            reward = new
            {
                kind = gift.Kind,
                amount = gift.Kind == "robux" ? gift.Amount : (int?)null,
                itemId = item?.Id,
                name = GiftName(gift, item),
                description = item?.Description,
                thumbUrl = item is null ? null : await render.Item2dUrl(item, 150),
            },
        };
    }
}
