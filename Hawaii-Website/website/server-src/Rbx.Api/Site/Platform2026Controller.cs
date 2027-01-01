using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;






[ApiController]
public class Platform2026Controller : ControllerBase
{
    static readonly Lazy<JsonObject> Config = new(() =>
        JsonNode.Parse(System.IO.File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Site", "platform-config-2026.json")))!.AsObject());

    IActionResult Recorded(string key, string fallback = "{}") =>
        Content(Config.Value[key]?.ToJsonString() ?? fallback, "application/json");

    
    [HttpGet("/_h/apis/guac-v2/v1/bundles/{name}")]
    public IActionResult Guac(string name) => Recorded("/guac-v2/v1/bundles/" + name);

    [HttpGet("/_h/apis/realtime-replay-api/v1/config")] public IActionResult Replay() => Recorded("/realtime-replay-api/v1/config");
    [HttpGet("/_h/apis/upsellCard/type")] public IActionResult Upsell() => Recorded("/upsellCard/type");
    [HttpGet("/_h/apis/credit-balance/v1/get-credit-balance-for-navigation")] public IActionResult Credit() => Recorded("/credit-balance/v1/get-credit-balance-for-navigation");
    [HttpGet("/_h/apis/robuxbadge/v1/robuxbadge")] public IActionResult RobuxBadge() => Recorded("/robuxbadge/v1/robuxbadge");
    [HttpGet("/_h/usermoderation/v1/reminder")] public IActionResult Reminder() => Recorded("/usermoderation/v1/reminder");

    
    [HttpGet("/_h/apis/subscriptions/v2/referrals")] public IActionResult Referrals() => Recorded("/subscriptions/v2/referrals");
    [HttpGet("/_h/privatemessages/v1/announcements/metadata")] public IActionResult Announcements() => Recorded("/privatemessages/v1/announcements/metadata");
    [HttpGet("/_h/apis/gift-card/v1/get-local-credit-redemption-consent")] public IActionResult GiftConsent() => Recorded("/gift-card/v1/get-local-credit-redemption-consent");
    [HttpGet("/_h/apis/credit-balance/v1/get-conversion-metadata")] public IActionResult Conversion() => Recorded("/credit-balance/v1/get-conversion-metadata");
    [HttpGet("/_h/billing/v1/gamecard/redeem/metadata")] public IActionResult GameCard() => Recorded("/billing/v1/gamecard/redeem/metadata");
    [HttpGet("/_h/apis/payments-gateway/v1/get-quick-pay-metadata")] public IActionResult QuickPay() => Recorded("/payments-gateway/v1/get-quick-pay-metadata");
    [HttpGet("/_h/apis/test-pilot-api/v1/beta-programs")] public IActionResult Betas() => Recorded("/test-pilot-api/v1/beta-programs");
    [HttpGet("/_h/apis/parental-controls-api/v1/parental-controls/get-linked-parents")] public IActionResult Parents() => Recorded("/parental-controls-api/v1/parental-controls/get-linked-parents");
    [HttpGet("/_h/auth/v1/username/change/price")] public IActionResult UsernamePrice() => Recorded("/auth/v1/username/change/price");
    [HttpGet("/_h/auth/v1/metadata")] public IActionResult AuthMeta() => Recorded("/auth/v1/metadata");
    [HttpGet("/_h/economy/v2/metadata")] public IActionResult EconomyMeta() => Recorded("/economy/v2/metadata");
    [HttpGet("/_h/apis/user-settings-api/v1/user-settings/metadata")] public IActionResult SettingsMeta() => Recorded("/user-settings-api/v1/user-settings/metadata");
    [HttpGet("/_h/apis/user-settings-api/v1/user-settings/settings-and-options")] public IActionResult SettingsOptions() => Recorded("/user-settings-api/v1/user-settings/settings-and-options");
    [HttpGet("/_h/apis/user-settings-api/v2/user-settings/settings-and-options-subset")] public IActionResult SettingsSubset() => Recorded("/user-settings-api/v2/user-settings/settings-and-options-subset");
    [HttpGet("/_h/apis/age-verification-service/v1/age-verification/undo-age-verification-eligibility")] public object UndoAge() => false;
    
    [HttpPost("/_h/apis/payments-gateway/v1/payment-sessions")]
    public IActionResult PaymentSessions() => StatusCode(503, new { errors = new[] { new { code = 0, message = "Payments are not available." } } });

    [HttpGet("/_h/apis/payments-gateway/v1/feature/metadata")]
    public object PayFeature() => new { personalizedBonusMetadata = new { isUserEligibleForPersonalizedBonus = false, bonusMessageTranslationKey = "Message.BonusItemWithRobux" } };

    
    [HttpGet("/_h/apis/otp-service/v1/metadata")] public object Otp() => new { OtpCodeLength = 6, IsOtpEnabled = false };
    [HttpGet("/_h/apis/auth-token-service/v1/login/metadata")]
    public object LoginMeta() => new { IsLoginCodeButtonDisplayed = false, IsCodeValidationDisplayed = false, ShouldEnableCrossDeviceLoginInitiatorExperiments = false, ShouldEnableCrossDeviceLoginConfirmerExperiments = false };
    [HttpGet("/_h/apis/phone-number-api/v1/phone-prefix-list")] public object PhonePrefixes() => Array.Empty<object>();

    
    [HttpGet("/_h/apis/modals-api/v1/prompts")]
    public IActionResult Prompts() => File(Array.Empty<byte>(), "application/x-protobuf");

    
    [HttpPost("/_h/apis/account-security-service/v1/metrics/record")]
    [HttpPost("/_h/apis/experience-signals-ingest/{**rest}")]
    [HttpPost("/_h/apis/modals-api/v1/prompts/impression")]
    [HttpPost("/_h/tracing/v1/traces")]
    [HttpPost("/_h/lms/report")]
    [HttpPost("/_h/metrics/v1/games/report-event")]
    [HttpPost("/_h/metrics/v1/bundle-metrics/report")]
    [HttpPost("/_h/apis/rotating-client-service/v1/submit")]
    [HttpGet("/_h/apis/rotating-client-service/v1/heartbeat")]
    [HttpPost("/_h/ecsv2/client/pbe")]
    [HttpPost("/_h/ecsv2/mobile/pbe")]
    [HttpPost("/_h/ecsv2/timespent/pbe")]
    [HttpPost("/_h/apis/attribution/v1/events/post-authentication")]
    [HttpPost("/_h/apis/user-heartbeats-api/action-report")]
    [HttpPost("/_h/metrics/v1/performance/measurements")]
    [HttpGet("/_h/ecsv2/pe")]
    public IActionResult Sink() => NoContent();

    
    [HttpGet("/_h/apis/challenge-dialog-service/v1/dialogs")] public object Dialogs() => new { dialogs = Array.Empty<object>() };
    [HttpPost("/_h/apis/profile-insights-api/v1/multiProfileInsights")] public object ProfileInsights() => new { userInsights = Array.Empty<object>() };
    [HttpPost("/_h/apis/platform-chat-api/v1/clear-global-unread-count")] public object ClearUnread() => new { };

    
    [HttpPost("/_h/apis/validate-machine")]
    public object ValidateMachine() => new { success = true };

    
    [HttpGet("/_h/apis/modals-api/v1/modal")]
    public object Modal() => new { modalType = "None", modalId = "" };

    
    [HttpGet("/_h/apis/player-policy-service/v1/player-policy-client")]
    public object PlayerPolicy() => new
    {
        isSubjectToChinaPolicies = false, arePaidRandomItemsRestricted = false, isPaidItemTradingAllowed = true,
        allowedExternalLinkReferences = new[] { "Discord", "X", "Facebook", "YouTube", "Twitch", "Guilded" },
        isContentSharingAllowed = true, areAdsAllowed = false,
    };

    [HttpGet("/_h/apis/maintenance-status/v1/alerts/alert-info")]
    public IActionResult MaintenanceAlert() =>
        Content("""{"IsVisible":false,"Text":"","LinkUrl":""}""", "application/json");

    
    [HttpPost("/_h/apis/browser-tracker-api/device/initialize")]
    public object DeviceInitialize() => new { browserTrackerId = Random.Shared.NextInt64(1, 1L << 50) };

    
    [HttpPost("/_h/apis/rotating-client-service/v1/register")]
    public object Register() => new { };
}
