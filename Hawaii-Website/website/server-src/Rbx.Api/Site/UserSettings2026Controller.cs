using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;






[ApiController]
public class UserSettings2026Controller(AppDb db) : ControllerBase
{
    static readonly string Defaults = """
    {"phoneNumberDiscoverability":"Unset","contentAgeRestriction":"ThirteenPlus","privateServerJoinRestriction":"Friends","themeType":"Light","canUploadContacts":null,
     "whoCanChatWithMe":"AllUsers","whoCanWhisperChatWithMeInExperiences":"AllUsers","whoCanChatWithMeInApp":"Friends","whoCanGroupChatWithMeInApp":"AllUsers",
     "whoCanJoinMeInExperiences":"Following","voiceChatOptIn":false,"whoCanSeeMyInventory":"AllUsers","privateMessagePrivacy":"AllUsers","whoCanTradeWithMe":"All","tradeQualityFilter":"None",
     "privateServerInvitePrivacy":"Friends","privateServerPrivacy":"Friends","boundAuthTokenValidation":"Enabled","friendSuggestions":"Enabled",
     "updateFriendsAboutMyActivity":"Yes","allowSellShareData":"Enabled","allowPersonalizedAdvertising":"Enabled","dailyScreenTimeLimit":null,"enablePurchases":"Enabled",
     "whoCanSeeMySocialNetworks":"NoOne","allowAnnouncementsEmailNotifications":"Enabled","allowMarketingEmailNotifications":"Disabled","allowVoiceDataUsage":"Enabled",
     "doNotDisturb":"Disabled","doNotDisturbTimeWindow":{"startTimeMinutes":1320,"endTimeMinutes":420},"eppEnrollmentStatus":"Unenrolled","allowSensitiveIssues":"Enabled",
     "allowFacialAgeEstimation":"Disabled","allowCrossAgeGroupStudioCollaboration":"NoOne","whoCanPartyWithMe":"AllConnections","whoCanUsePartyChatWithMe":"AllConnections",
     "whoCanUsePartyVoiceWithMe":"AllConnections","allowAIRephrase":"Enabled","allowThirdPartySummary":"Enabled","accountTheme":"Default"}
    """;

    internal static JsonObject Effective(User u)
    {
        var o = JsonNode.Parse(Defaults)!.AsObject();
        foreach (var (k, v) in JsonNode.Parse(string.IsNullOrWhiteSpace(u.Settings) ? "{}" : u.Settings)!.AsObject()) o[k] = v?.DeepClone();
        o["xboxCrossPlaySetting"] = new JsonObject { ["userId"] = u.Id, ["isEnabled"] = true, ["created"] = "0001-01-01T00:00:00", ["updated"] = "0001-01-01T00:00:00" };
        return o;
    }

    [HttpGet("/_h/apis/user-settings-api/v1/user-settings")]
    public async Task<IActionResult> Get()
    {
        var me = HttpContext.RequireUser();
        var u = await db.Users.AsNoTracking().SingleAsync(x => x.Id == me.Id);
        return Content(Effective(u).ToJsonString(), "application/json");
    }

    
    [HttpPost("/_h/apis/user-settings-api/v1/user-settings")]
    public async Task<object> Update([FromBody] JsonElement body)
    {
        var me = HttpContext.RequireUser();
        if (body.ValueKind != JsonValueKind.Object) throw ApiException.BadRequest(1, "Invalid request.");
        var defaults = JsonNode.Parse(Defaults)!.AsObject();
        var u = await db.Users.SingleAsync(x => x.Id == me.Id);
        var stored = JsonNode.Parse(string.IsNullOrWhiteSpace(u.Settings) ? "{}" : u.Settings)!.AsObject();
        foreach (var p in body.EnumerateObject())
        {
            if (!defaults.ContainsKey(p.Name)) throw ApiException.BadRequest(2, $"Unknown setting: {p.Name}.");
            var d = defaults[p.Name];
            var ok = d is null || p.Value.ValueKind == d.GetValueKind() || (p.Value.ValueKind is JsonValueKind.True or JsonValueKind.False && d.GetValueKind() is JsonValueKind.True or JsonValueKind.False);
            if (!ok || (p.Value.ValueKind == JsonValueKind.String && p.Value.GetString()!.Length > 64)) throw ApiException.BadRequest(3, $"Invalid value for {p.Name}.");
            stored[p.Name] = JsonNode.Parse(p.Value.GetRawText());
        }
        u.Settings = stored.ToJsonString();
        
        if (body.TryGetProperty("whoCanSeeMyInventory", out var inventory) && inventory.ValueKind == JsonValueKind.String)
            u.InventoryPublic = inventory.GetString() != "NoOne";
        await db.SaveChangesAsync();
        return new { };
    }

    
    [HttpGet("/_h/accountsettings/v1/themes/{consumerType}/{id:long}")]
    public async Task<IActionResult> Theme(long id)
    {
        var u = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        return u is null ? NotFound() : Ok(new { themeType = Effective(u)["themeType"]!.GetValue<string>() });
    }

    [HttpGet("/_h/apis/user-settings-api/v1/account-insights/age-group")]
    public object AgeGroup()
    {
        var me = HttpContext.RequireUser();
        return new { ageGroupTranslationKey = me.IsUnder13 ? "Label.AgeGroupUnder13" : "Label.AgeGroupOver13", isChecked = false, ageVerificationDeadline = (string?)null,
            isPendingWithUnknownDeadline = false, estimatedAgeGroupTranslationKey = (string?)null, estimatedAge = (int?)null };
    }
}
