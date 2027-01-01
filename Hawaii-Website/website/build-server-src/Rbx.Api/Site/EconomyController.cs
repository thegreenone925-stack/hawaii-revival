using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

[ApiController]
public class EconomyController(AppDb db, IConfiguration cfg, Notifications.NotificationService notes, IPasswordHasher<User> hasher) : ControllerBase
{
    public static readonly int[] DailyRewards = [30, 45, 60, 75, 90, 120, 180];
    public const string DefaultGuildId = "1363553262682378422";
    public const string DefaultInvite = "https://discord.gg/qJT2P7JsNg";
    string GuildId => cfg["Discord:GuildId"] ?? DefaultGuildId;
    string Invite => cfg["Discord:InviteUrl"] ?? DefaultInvite;
    public static bool FreshMember(EconomyAccount? a, DateTime now) => a is { DiscordMember: true, DiscordVerifiedAt: { } verified } && verified > now.AddMinutes(-5);
    Task<bool> IsAdmin(long id) => db.Users.AnyAsync(u => u.Id == id && u.IsAdmin);

    public static bool Booster(EconomyAccount? a, DateTime now) => FreshMember(a, now) && a!.DiscordBooster;
    public static int NextDay(EconomyAccount? a, DateTime now) => a?.LastDailyClaimAt?.Date == now.Date.AddDays(-1) ? a.DailyStreak % 7 + 1 : 1;

    async Task<EconomyAccount> Locked(long id)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO economy_accounts (\"UserId\") VALUES ({id}) ON CONFLICT DO NOTHING");
        return await db.EconomyAccounts.FromSqlInterpolated($"SELECT * FROM economy_accounts WHERE \"UserId\"={id} FOR UPDATE").SingleAsync();
    }

    [HttpGet("/v1/economy/status")]
    public async Task<object> Status()
    {
        var id = HttpContext.RequireUser().Id; var now = DateTime.UtcNow;
        var a = await db.EconomyAccounts.AsNoTracking().SingleOrDefaultAsync(x => x.UserId == id);
                                                                                                                                     
        if (Booster(a, now) && !await db.PremiumMemberships.AnyAsync(p => p.UserId == id && p.Tier == 2000 && p.ExpiresAt > now))
        {
            await AutoGrantBoostPlus(db, notes, id, now);
            a = await db.EconomyAccounts.AsNoTracking().SingleOrDefaultAsync(x => x.UserId == id);
        }
        var admin = await IsAdmin(id);
        var boostAccess = admin || Booster(a, now);
        return new { rewards = DailyRewards, day = a?.LastDailyClaimAt?.Date == now.Date ? a.DailyStreak : NextDay(a, now),
            claimed = a?.LastDailyClaimAt?.Date == now.Date, nextReset = now.Date.AddDays(1),
            balance = await db.Users.Where(u => u.Id == id).Select(u => u.Robux).SingleAsync(),
            testSite = TestSites.Current, discordLinked = a?.DiscordId != null, discordMember = FreshMember(a, now), booster = boostAccess,
            inviteUrl = Invite, guildId = GuildId, plusAmount = boostAccess ? 2000 : 150,
            plusClaimable = !TestSites.Current && (a?.PlusPeriodStart == null || a.PlusPeriodStart.Value.AddMonths(1) <= now || a.PlusPaidThisPeriod < (boostAccess ? 2000 : 150)),
            nextPlusClaim = a?.PlusPeriodStart?.AddMonths(1) };
    }

                                                                                                                                        
    [HttpGet("/v1/users/{id:long}/boost-plus")]
    public async Task<object> BoostPlus(long id)
    {
        HttpContext.RequireUser();
        return new { isBoostPlus = (await Collectibles.BoostPlus(db, [id])).Count > 0 };
    }

                                                                                                                                             
    public static async Task AutoGrantBoostPlus(AppDb db, Notifications.NotificationService notes, long id, DateTime now)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO economy_accounts (\"UserId\") VALUES ({id}) ON CONFLICT DO NOTHING");
        var a = await db.EconomyAccounts.FromSqlInterpolated($"SELECT * FROM economy_accounts WHERE \"UserId\"={id} FOR UPDATE").SingleAsync();
        if (!(a.DiscordMember && a.DiscordBooster)) return;
        if (a.PlusPeriodStart == null || a.PlusPeriodStart.Value.AddMonths(1) <= now) { a.PlusPeriodStart = now; a.PlusPaidThisPeriod = 0; }
        var amount = Math.Max(0, 2000 - a.PlusPaidThisPeriod);
        var m = await db.PremiumMemberships.SingleOrDefaultAsync(p => p.UserId == id);
        var already = m is { Tier: 2000 } && m.ExpiresAt > now;
        if (amount == 0 && already) return;
        a.PlusPaidThisPeriod += amount;
        if (m == null) { m = new PremiumMembership { UserId = id }; db.PremiumMemberships.Add(m); }
        m.Tier = 2000; m.StartedAt = a.PlusPeriodStart.Value; m.CurrentPeriodStart = a.PlusPeriodStart.Value;
        m.ExpiresAt = a.PlusPeriodStart.Value.AddMonths(1); m.LastStipendPeriodStart = a.PlusPeriodStart; m.RenewalEnabled = false;
        if (amount > 0)
        {
            await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.Robux, u => u.Robux + amount));
            db.Transactions.Add(new Transaction { UserId = id, Kind = TransactionKind.PremiumStipend, Amount = amount, Description = "Boost Plus monthly reward" });
        }
        if (!already) notes.Add(id, NotificationCategory.PremiumStarted, detail: "Boost Plus");
        if (amount > 0) notes.Add(id, NotificationCategory.PremiumStipend, amount: amount, detail: "Boost Plus");
        MessagesController.Send(db, id, "Welcome to Boost Plus", $"Thanks for boosting! Boost Plus is active until {m.ExpiresAt:yyyy-MM-dd} UTC" + (amount > 0 ? $" and {amount:N0} Robux were added to your balance." : "."));
        await db.SaveChangesAsync(); await tx.CommitAsync();
    }

    [HttpPost("/v1/economy/daily/claim")]
    public async Task<object> ClaimDaily()
    {
        var id = HttpContext.RequireUser().Id; var now = DateTime.UtcNow;
        await using var tx = await db.Database.BeginTransactionAsync();
        var a = await Locked(id);
        if (a.LastDailyClaimAt?.Date == now.Date) throw ApiException.Conflict(1, "Today's reward has already been claimed.");
        var day = NextDay(a, now); var amount = DailyRewards[day - 1];
        a.DailyStreak = day; a.LastDailyClaimAt = now;
        await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.Robux, u => u.Robux + amount));
        db.Transactions.Add(new Transaction { UserId = id, Kind = TransactionKind.Adjustment, Amount = amount, Description = $"Daily reward: day {day}" });
        await db.SaveChangesAsync(); await tx.CommitAsync();
        return new { amount, day, nextReset = now.Date.AddDays(1) };
    }

    [NotOnTestSite]
    [HttpPost("/v1/economy/plus/claim")]
    public async Task<object> ClaimPlus()
    {
        var id = HttpContext.RequireUser().Id; var now = DateTime.UtcNow;
        await using var tx = await db.Database.BeginTransactionAsync(); var a = await Locked(id);
        var admin = await IsAdmin(id);
        var boostAccess = admin || Booster(a, now);
        if (a.PlusPeriodStart == null || a.PlusPeriodStart.Value.AddMonths(1) <= now) { a.PlusPeriodStart = now; a.PlusPaidThisPeriod = 0; }
        var tier = boostAccess ? 2000 : 150; var amount = Math.Max(0, tier - a.PlusPaidThisPeriod);
        if (amount == 0) throw ApiException.Conflict(2, "This month's Plus reward has already been claimed.");
        a.PlusPaidThisPeriod += amount;
        var m = await db.PremiumMemberships.SingleOrDefaultAsync(p => p.UserId == id);
        if (m == null) { m = new PremiumMembership { UserId = id }; db.PremiumMemberships.Add(m); }
        m.Tier = tier; m.StartedAt = a.PlusPeriodStart.Value; m.CurrentPeriodStart = a.PlusPeriodStart.Value;
        m.ExpiresAt = a.PlusPeriodStart.Value.AddMonths(1); m.LastStipendPeriodStart = a.PlusPeriodStart; m.RenewalEnabled = false;
        await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.Robux, u => u.Robux + amount));
        db.Transactions.Add(new Transaction { UserId = id, Kind = TransactionKind.PremiumStipend, Amount = amount, Description = tier == 2000 ? "Boost Plus monthly reward" : "Rikorl Plus monthly reward" });
        MessagesController.Send(db, id, "Your Plus reward", $"You received {amount:N0} Rikorl currency. Your next monthly claim is available {m.ExpiresAt:yyyy-MM-dd} UTC.");
        await db.SaveChangesAsync(); await tx.CommitAsync(); return new { amount, tier, expiresAt = m.ExpiresAt };
    }

    [NotOnTestSite]
    [HttpPost("/v1/discord/link-code")]
    public async Task<object> LinkCode()
    {
        var id = HttpContext.RequireUser().Id;
        var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(12));
        await using var tx = await db.Database.BeginTransactionAsync(); var a = await Locked(id);
        a.LinkCodeHash = SessionService.Hash(code); a.LinkCodeExpiresAt = DateTime.UtcNow.AddMinutes(10);
        await db.SaveChangesAsync(); await tx.CommitAsync(); return new { code, expiresAt = a.LinkCodeExpiresAt, inviteUrl = Invite };
    }

    void AuthorizeBot()
    {
        var secret = cfg["Discord:BotApiSecret"];
        if (string.IsNullOrEmpty(secret) || secret.Length < 32 || !CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(Request.Headers.Authorization.ToString())), SHA256.HashData(Encoding.UTF8.GetBytes("Bearer " + secret))))
            throw ApiException.Forbidden(0, "Not authorized.");
    }

    public record DiscordPasswordReset(string DiscordId, string NewPassword);

    [HttpPost("/v1/discord/bot/reset-password")]
    public async Task<object> ResetPassword(DiscordPasswordReset request)
    {
        AuthorizeBot();
        if (string.IsNullOrWhiteSpace(request.DiscordId) || !ulong.TryParse(request.DiscordId, out _)) throw ApiException.BadRequest(1, "Invalid Discord id.");
        if (string.IsNullOrWhiteSpace(request.NewPassword) || request.NewPassword.Length < 6) throw ApiException.BadRequest(2, "Password must be at least 6 characters.");
        var userId = await db.EconomyAccounts.AsNoTracking().Where(a => a.DiscordId == request.DiscordId).Select(a => (long?)a.UserId).SingleOrDefaultAsync();
        if (userId is null) throw ApiException.NotFound("No linked account.");
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId.Value);
        if (user is null) throw ApiException.NotFound("User not found.");
        user.PasswordHash = hasher.HashPassword(user, request.NewPassword);
        await db.SaveChangesAsync();
        return new { reset = true, userId = user.Id };
    }

    [HttpGet("/v1/discord/bot/accounts")]
    public async Task<object> BotAccounts([FromQuery] long after = 0)
    {
        AuthorizeBot();
        return await db.EconomyAccounts.AsNoTracking().Where(a => a.DiscordId != null && a.UserId > after)
            .OrderBy(a => a.UserId).Take(500).Select(a => new { a.UserId, a.DiscordId }).ToListAsync();
    }

    public record DiscordGroupImageDecision(long Id, string Decision);
    public record DiscordUgcDecision(long Id, string Decision, string? Reason);

    [HttpGet("/v1/discord/bot/pending-group-images")]
    public async Task<object> PendingGroupImages()
    {
        AuthorizeBot();
        var rows = await db.GroupImages.AsNoTracking().Where(g => g.Status == ReviewStatus.Pending).OrderBy(g => g.Id).Take(50)
            .Join(db.Groups, i => i.GroupId, g => g.Id, (i, g) => new { i.Id, i.GroupId, GroupName = g.Name, i.Kind, i.Width, i.Height, i.FileName, i.UploadedByUserId, i.CreatedAt }).ToListAsync();
        var uploaderIds = rows.Select(r => r.UploadedByUserId).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => uploaderIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Username);
        return rows.Select(r => new { r.Id, r.GroupId, r.GroupName, Kind = r.Kind.ToString(), r.Width, r.Height, ImageUrl = "/group-images/" + r.FileName, UploaderId = r.UploadedByUserId, Uploader = names.GetValueOrDefault(r.UploadedByUserId, ""), r.CreatedAt });
    }

    [HttpPost("/v1/discord/bot/group-image/decide")]
    public async Task<object> DecideGroupImage(DiscordGroupImageDecision request)
    {
        AuthorizeBot();
        if (request.Decision is not ("approve" or "reject")) throw ApiException.BadRequest(1, "Decision must be approve or reject.");
        if (!await OperatorCommands.ReviewGroupImageAsync(db, request.Id, request.Decision == "approve")) throw ApiException.BadRequest(2, "This ticket was already handled.");
        return new { ok = true, id = request.Id, decision = request.Decision };
    }

    [HttpGet("/v1/discord/bot/pending-ugc")]
    public async Task<object> PendingUgc()
    {
        AuthorizeBot();
        var rows = await db.UgcSubmissions.AsNoTracking().Where(x => x.Status == ReviewStatus.Pending).OrderBy(x => x.Id).Take(50).ToListAsync();
        var ids = rows.Select(r => r.UserId).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Username);
        return rows.Select(r => new { r.Id, r.UserId, Uploader = names.GetValueOrDefault(r.UserId, ""), r.Method, r.Name, r.Description, AssetType = r.Method == "Clothing" ? "Clothing" : UgcController.TypeIds.FirstOrDefault(t => t.Value == r.AssetTypeId).Key, r.SourceAssetId, r.CreatedAt });
    }

    [HttpPost("/v1/discord/bot/ugc/decide")]
    public async Task<object> DecideUgc(DiscordUgcDecision request)
    {
        AuthorizeBot();
        if (request.Decision is not ("approve" or "reject")) throw ApiException.BadRequest(1, "Decision must be approve or reject.");
        var sub = await db.UgcSubmissions.FirstOrDefaultAsync(x => x.Id == request.Id && x.Status == ReviewStatus.Pending);
        if (sub is null) throw ApiException.BadRequest(2, "Submission not found or already reviewed.");
        sub.ReviewedAt = DateTime.UtcNow;
        if (request.Decision == "approve")
        {
            var item = new CatalogItem
            {
                AssetTypeId = sub.AssetTypeId, Name = sub.Name, Description = sub.Description, CreatorType = CreatorType.User, CreatorTargetId = sub.UserId,
                IsForSale = false, SourceAssetId = sub.SourceAssetId, Source = RowSource.User,
            };
            db.CatalogItems.Add(item);
            await db.SaveChangesAsync();
            sub.CatalogItemId = item.Id; sub.Status = ReviewStatus.Approved;
        }
        else
        {
            sub.Status = ReviewStatus.Rejected; sub.Reason = request.Reason ?? "Rejected";
            var owner = await db.Users.FirstOrDefaultAsync(x => x.Id == sub.UserId);
            if (owner is not null)
            {
                owner.Robux += UgcController.SubmissionFee;
                db.Transactions.Add(new Transaction { UserId = owner.Id, Kind = TransactionKind.Adjustment, Description = "UGC submission fee refunded: " + sub.Name, Amount = UgcController.SubmissionFee });
            }
        }
        await db.SaveChangesAsync();
        return new { ok = true, id = sub.Id, decision = request.Decision };
    }

    public record DiscordVerification(string DiscordId, bool IsMember, bool IsBooster, DateTime ObservedAt, string? Code);

    [HttpPost("/v1/discord/bot/verify")]
    public async Task<object> Verify(DiscordVerification request)
    {
        AuthorizeBot();
        var now = DateTime.UtcNow;
        if (!ulong.TryParse(request.DiscordId, out _) || request.ObservedAt < now.AddMinutes(-2) || request.ObservedAt > now.AddSeconds(30))
            throw ApiException.BadRequest(1, "Invalid verification.");
        await using var tx = await db.Database.BeginTransactionAsync();
                                                                                                          
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext({request.DiscordId}))");
        var hash = request.Code is { Length: <= 64 } ? SessionService.Hash(request.Code.Trim().ToUpperInvariant()) : null;
        var id = hash != null ? await db.EconomyAccounts.Where(a => a.LinkCodeHash == hash && a.LinkCodeExpiresAt > now).Select(a => (long?)a.UserId).SingleOrDefaultAsync()
            : await db.EconomyAccounts.Where(a => a.DiscordId == request.DiscordId).Select(a => (long?)a.UserId).SingleOrDefaultAsync();
        if (id == null) throw ApiException.BadRequest(2, "The link code expired or this Discord account is not linked.");
        var a = await Locked(id.Value);
        if (hash != null && (a.LinkCodeHash != hash || a.LinkCodeExpiresAt <= now)) throw ApiException.BadRequest(2, "The link code expired.");
        if (a.DiscordId != null && a.DiscordId != request.DiscordId) throw ApiException.Conflict(3, "This Rikorl account is already linked.");
        if (await db.EconomyAccounts.AnyAsync(x => x.DiscordId == request.DiscordId && x.UserId != id)) throw ApiException.Conflict(3, "This Discord account is already linked.");
        if (request.ObservedAt < a.DiscordVerifiedAt) throw ApiException.BadRequest(4, "Outdated verification.");
        a.DiscordId = request.DiscordId; a.DiscordMember = request.IsMember; a.DiscordBooster = request.IsMember && request.IsBooster;
        a.DiscordVerifiedAt = request.ObservedAt; a.LinkCodeHash = null; a.LinkCodeExpiresAt = null;
        await db.SaveChangesAsync(); await tx.CommitAsync();
        if (a.DiscordBooster) await AutoGrantBoostPlus(db, notes, id.Value, now);
        return new { linked = true, userId = id, booster = a.DiscordBooster };
    }
}
