using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;
using Rbx.Api.Premium;

namespace Rbx.Api.Site;







[ApiController]
public class SubscriptionsController(AppDb db, PremiumService premium) : ControllerBase
{
    
    public const string PlusProductId = "8043080260230709445";
    
    public const int PlusTier = 450;

    static readonly Lazy<JsonObject> Recorded = new(() =>
        JsonNode.Parse(System.IO.File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Site", "platform-config-2026.json")))!["/subscriptions/v2/products"]!.AsObject());

    static JsonObject FreePrice() => new() { ["currencyCode"] = "USD", ["units"] = 0, ["nanos"] = 0 };

    [HttpGet("/_h/apis/subscriptions/v2/products")]
    public async Task<object> Products([FromQuery(Name = "IncludePurchased")] bool includePurchased = false)
    {
        var o = FreeProducts();
        
        if (!includePurchased && HttpContext.CurrentUserOrNull() is { } me && await db.PremiumMemberships.AnyAsync(p => p.UserId == me.Id && p.ExpiresAt > DateTime.UtcNow))
            return new { productKeys = Array.Empty<object>(), products = Array.Empty<object>() };
        return o;
    }

    
    static JsonObject FreeProducts()
    {
        var o = Recorded.Value.DeepClone().AsObject();
        foreach (var p in o["products"]?.AsArray() ?? [])
        {
            p!["localizedPrice"] = FreePrice(); p["localizedPriceDisplayString"] = "Free";
            p["localizedStrikethroughPrice"] = null; p["localizedStrikethroughPriceDisplayString"] = null;
        }
        return o;
    }

    [HttpGet("/_h/apis/subscriptions/v2/user/subscriptions")]
    public async Task<object> Mine()
    {
        var me = HttpContext.RequireUser();
        var m = await db.PremiumMemberships.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == me.Id && p.ExpiresAt > DateTime.UtcNow);
        if (m is null) return new { subscriptions = Array.Empty<object>(), hasMore = false, cursor = (string?)null };
        var features = Recorded.Value["products"]?[0]?["productTypeDetails"]?["robloxSubscriptionProductDetails"]?["featureConfig"];
        long Ms(DateTime d) => new DateTimeOffset(DateTime.SpecifyKind(d, DateTimeKind.Utc)).ToUnixTimeMilliseconds();
        return new
        {
            subscriptions = new[]
            {
                new
                {
                    subscriptionId = $"plus-{m.UserId}", productKey = new { type = "Blackbird", id = PlusProductId }, periodType = "Month",
                    productInfo = FreeProducts()["products"]![0], 
                    displayPrice = FreePrice(), recurringDisplayPrice = FreePrice(),
                    activationTimestampMs = Ms(m.StartedAt), paidTenureStartTimestampMs = Ms(m.StartedAt), expirationTimestampMs = Ms(m.ExpiresAt),
                    nextRenewalTimestampMs = m.RenewalEnabled ? Ms(m.ExpiresAt) : (long?)null,
                    paymentProvider = "RobloxCredit", purchasePlatform = "Desktop", paymentProfile = (object?)null, activeOffers = Array.Empty<object>(),
                    productTypeMembershipDetails = new
                    {
                        robloxSubscriptionMembershipDetails = new
                        {
                            features = new
                            {
                                productType = "Blackbird", virtualTransactionDiscountTierId = "percent_10", isRobuxTransferEnabled = true, isTradingEnabled = true,
                                isUgcPublishingEnabled = true, privateServerDiscountTierId = "free", isCoreContentPublishingEnabled = true,
                                isAppThemesEnabled = features?["isAppThemesEnabled"]?.GetValue<bool>() ?? true, isProfileFrameEnabled = true, isAiBackgroundEnabled = true,
                                isRobuxTransferElevatedLimitEnabled = false,
                            },
                            currencySubscriptionBenefit = new { currencyType = "Robux", entitledAmount = m.Tier },
                        },
                    },
                },
            },
            hasMore = false, cursor = (string?)null,
        };
    }

    
    [HttpGet("/_h/apis/subscriptions/v2/subscriptions/{id}/plan-changes")]
    public object PlanChanges(string id) { HttpContext.RequireUser(); return new { planChanges = Array.Empty<object>(), nextCursor = (string?)null, hasMore = false }; }

    
    [HttpGet("/_h/apis/subscriptions/v2/referral-eligibility")]
    public object ReferralEligibility() { HttpContext.RequireUser(); return new { eligibility = "Ineligible", ineligibilityReason = "NotOffered" }; }

    
    [HttpGet("/_h/apis/roblox-subscriptions/v1/roblox-plus/benefits")]
    public async Task<object> Benefits()
    {
        var me = HttpContext.RequireUser();
        var since = await db.PremiumMemberships.Where(p => p.UserId == me.Id).Select(p => (DateTime?)p.StartedAt).FirstOrDefaultAsync() ?? DateTime.UtcNow;
        var sent = await db.Transactions.Where(t => t.UserId == me.Id && t.Kind == TransactionKind.Trade && t.Amount < 0 && t.CreatedAt >= since).SumAsync(t => (long?)-t.Amount) ?? 0;
        return new { robuxSavedWithPlus = 0, itemsBoughtWithPlusDiscount = 0, robuxSentToFriends = sent, privateServersCreatedForFree = 0, referralsCount = 0, robuxEarnedFromReferrals = 0, pendingRobuxEarnedFromReferrals = 0 };
    }

    
    
    
    
    [HttpGet("/upgrades/paymentmethods", Order = -1)]
    public async Task<IActionResult> Checkout([FromQuery] string? ctx, [FromQuery] string? type)
    {
        var me = HttpContext.CurrentUserOrNull();
        if (me is null) return Redirect("/login?ReturnUrl=" + Uri.EscapeDataString(Request.Path + Request.QueryString));
        if (ctx is "subscription" or "premium" && type is null or "RobloxPlus" or "Premium" or "Blackbird")
            await premium.GrantAsync(me.Id, PlusTier, DateTime.UtcNow);
        return Redirect("/plus");
    }
}
