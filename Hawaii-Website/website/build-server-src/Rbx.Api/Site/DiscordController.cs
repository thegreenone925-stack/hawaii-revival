using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

[ApiController]
public class DiscordController(AppDb db, SessionService sessions, IConfiguration cfg, IHttpClientFactory http, Notifications.NotificationService notes, IPasswordHasher<User> hasher, ILogger<DiscordController> log) : ControllerBase
{
    const string DefaultGuildId = "1363553262682378422";
    const string DefaultInvite = "https://discord.gg/YFBkMDbUMq";
    const string DefaultBoosterRoleId = "1568275706084073665";
    string GuildId => cfg["Discord:GuildId"] ?? DefaultGuildId;
    string Invite => cfg["Discord:InviteUrl"] ?? DefaultInvite;
    string TesterRoleId => cfg["Discord:TesterRoleId"] ?? "";
    string BoosterRoleId => cfg["Discord:BoosterRoleId"] ?? DefaultBoosterRoleId;
    string BotToken => cfg["Discord:BotToken"] ?? "";
    const string StateCookie = "ryzon_discord_oauth";

    record OAuthState(string Nonce, long? UserId, DateTime Expires, string? Return = null);

    static bool IsLocalHost(string host) => host is "localhost" or "127.0.0.1" or "::1" or "[::1]";

    // Explicit Discord:RedirectUri wins; otherwise localhost derives it from the request (so local login works
    // out of the box) and production keeps the canonical ryzon.wtf callback.
    string RedirectUri => cfg["Discord:RedirectUri"] is { Length: > 0 } configured
        ? configured
        : IsLocalHost(Request.Host.Host) ? $"{Request.Scheme}://{Request.Host}/auth/discord/callback" : "https://ryzon.wtf/auth/discord/callback";
    string Key => DiscordToken.RequireKey(cfg);

    bool Configured => !string.IsNullOrEmpty(cfg["Discord:ClientId"]) && !string.IsNullOrEmpty(cfg["Discord:ClientSecret"]);
    // Discord endpoints (overridable for local/offline testing).
    string ApiBase => (cfg["Discord:ApiBase"] ?? "https://discord.com/api/v10").TrimEnd('/');
    string AuthorizeUrl => cfg["Discord:AuthorizeUrl"] ?? "https://discord.com/oauth2/authorize";
    // Production requires membership of the Rikorl Discord; local/dev can turn that off (Discord:RequireGuild=false).
    bool RequireGuild => cfg.GetValue("Discord:RequireGuild", false);

    CookieOptions Cookie(DateTime? expires = null, string path = "/auth/discord")
    {
        var opts = new CookieOptions
        {
            HttpOnly = true,
            Secure = cfg.GetValue("Cookies:Secure", !IsLocalHost(Request.Host.Host)),
            SameSite = SameSiteMode.Lax,
            Path = path,
            Expires = expires
        };
        var site = cfg["Discord:SiteDomain"] ?? "ryzon.wtf";
        var host = Request.Host.Host;
        if (host.Equals(site, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + site, StringComparison.OrdinalIgnoreCase))
            opts.Domain = "." + site;
        return opts;
    }

    static string Encode(string value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    static string Decode(string value) => Encoding.UTF8.GetString(Convert.FromBase64String(value.Replace('-', '+').Replace('_', '/').PadRight((value.Length + 3) / 4 * 4, '=')));
    string Sign(string payload) => Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(Key), Encoding.UTF8.GetBytes(payload)));

    string SealState(OAuthState state)
    {
        var json = JsonSerializer.Serialize(state);
        return Encode(json) + "." + Sign(json);
    }

    OAuthState? OpenState(string? cookie)
    {
        if (string.IsNullOrEmpty(cookie)) return null;
        var parts = cookie.Split('.', 2);
        if (parts.Length != 2) return null;
        var json = Decode(parts[0]);
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(Sign(json)), Encoding.UTF8.GetBytes(parts[1]))) return null;
        return JsonSerializer.Deserialize<OAuthState>(json);
    }

    static string? SafeReturn(string? r) => Infrastructure.SafeRedirect.Local(r);

    async Task EnsureProfiles() => await db.Database.ExecuteSqlRawAsync("CREATE TABLE IF NOT EXISTS discord_profiles (\"UserId\" bigint PRIMARY KEY, \"DiscordId\" text NOT NULL, \"Username\" text NOT NULL DEFAULT '', \"DisplayName\" text NOT NULL DEFAULT '', \"Avatar\" text NULL)");

    [HttpGet("/help")]
    [HttpGet("/help/{**rest}")]
    [AllowModeratedAccount]
    public IActionResult Help() => Redirect(TestSites.Current ? "/home" : Invite);

    [HttpGet("/auth/discord/me")]
    public async Task<IActionResult> Me()
    {
        Response.Headers.CacheControl = "no-store";
        var user = HttpContext.CurrentUserOrNull();
        if (user == null) return new JsonResult(new { linked = false, configured = Configured });
        await EnsureProfiles();
        var row = await db.Database.SqlQuery<ProfileRow>($"SELECT d.\"DiscordId\" AS \"DiscordId\", d.\"Username\" AS \"Username\", d.\"DisplayName\" AS \"DisplayName\", d.\"Avatar\" AS \"Avatar\" FROM discord_profiles d WHERE d.\"UserId\" = {user.Id}").FirstOrDefaultAsync();
        if (row == null)
        {
            var id = await db.Database.SqlQuery<string>($"SELECT \"DiscordId\" AS \"Value\" FROM economy_accounts WHERE \"UserId\" = {user.Id} AND \"DiscordId\" IS NOT NULL").FirstOrDefaultAsync();
            return new JsonResult(id == null ? new { linked = false, configured = Configured } : new { linked = true, configured = Configured, discordId = id, username = "", displayName = "", avatarUrl = (string?)null });
        }
        var avatar = row.Avatar != null ? $"https://cdn.discordapp.com/avatars/{row.DiscordId}/{row.Avatar}.png?size=128" : $"https://cdn.discordapp.com/embed/avatars/{(ulong.TryParse(row.DiscordId, out var n) ? (n >> 22) % 6 : 0)}.png";
        return new JsonResult(new { linked = true, configured = Configured, discordId = row.DiscordId, username = row.Username, displayName = string.IsNullOrEmpty(row.DisplayName) ? row.Username : row.DisplayName, avatarUrl = avatar });
    }
    record ProfileRow(string DiscordId, string Username, string DisplayName, string? Avatar);

    [HttpGet("/auth/discord")]
    public IActionResult Start([FromQuery(Name = "return")] string? returnUrl)
    {
        if (TestSites.Current) return Redirect(SafeReturn(returnUrl) ?? "/home");
        if (!Configured)
        {
            log.LogWarning("Discord login requested but Discord:ClientId / Discord:ClientSecret are not configured.");
            return Content("<!doctype html><html><head><meta charset=\"utf-8\"><title>Discord login not configured</title></head>"
                + "<body style=\"font-family:system-ui,sans-serif;background:#111;color:#eee;padding:40px;line-height:1.55\">"
                + "<h2>Login with Discord isn't configured on this server yet</h2>"
                + "<p>Create an application at <a style=\"color:#7ab8ff\" href=\"https://discord.com/developers/applications\">discord.com/developers/applications</a>, "
                + "add <code style=\"background:#222;padding:2px 6px;border-radius:4px\">" + WebUtility.HtmlEncode(RedirectUri) + "</code> as an OAuth2 redirect URL, "
                + "then put its Client ID and Client Secret into <code style=\"background:#222;padding:2px 6px;border-radius:4px\">%USERPROFILE%\\ryzon-local\\discord.json</code> "
                + "as <code style=\"background:#222;padding:2px 6px;border-radius:4px\">{\"clientId\":\"…\",\"clientSecret\":\"…\"}</code> and restart the server.</p>"
                + "<p><a style=\"color:#7ab8ff\" href=\"/login\">Back to login</a></p></body></html>", "text/html; charset=utf-8");
        }

        var state = new OAuthState(Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), HttpContext.CurrentUserOrNull()?.Id, DateTime.UtcNow.AddMinutes(10), SafeReturn(returnUrl));
        Response.Cookies.Append(StateCookie, SealState(state), Cookie(state.Expires));

        var url = AuthorizeUrl
            + "?client_id=" + Uri.EscapeDataString(cfg["Discord:ClientId"]!)
            + "&response_type=code"
            + "&scope=" + Uri.EscapeDataString("identify guilds.members.read guilds.join")
            + "&redirect_uri=" + Uri.EscapeDataString(RedirectUri)
            + "&state=" + state.Nonce;
        return Redirect(url);
    }

    [NotOnTestSite]
    [HttpGet("/auth/discord/callback")]
    public async Task<IActionResult> Callback([FromQuery] string? code, [FromQuery] string? state)
    {
        var saved = OpenState(Request.Cookies[StateCookie]);
        Response.Cookies.Delete(StateCookie, Cookie());

        if (saved == null || saved.Expires < DateTime.UtcNow || saved.Nonce != state || string.IsNullOrEmpty(code))
            throw ApiException.BadRequest(1, "Discord verification expired. Please try again.");

        using var client = http.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(20);

        using var token = await client.PostAsync(ApiBase + "/oauth2/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = cfg["Discord:ClientId"]!,
            ["client_secret"] = cfg["Discord:ClientSecret"]!,
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = RedirectUri
        }));
        if (!token.IsSuccessStatusCode) throw ApiException.BadRequest(2, "Discord verification could not be completed.");

        using var td = JsonDocument.Parse(await token.Content.ReadAsStringAsync());
        client.DefaultRequestHeaders.Authorization = new("Bearer", td.RootElement.GetProperty("access_token").GetString());

        using var identity = await client.GetAsync(ApiBase + "/users/@me");
        if (!identity.IsSuccessStatusCode) throw ApiException.BadRequest(2, "Discord identity could not be verified.");
        using var me = JsonDocument.Parse(await identity.Content.ReadAsStringAsync());
        var discordId = me.RootElement.GetProperty("id").GetString()!;

        using var memberRes = await client.GetAsync($"{ApiBase}/users/@me/guilds/{GuildId}/member");
        var member = memberRes.IsSuccessStatusCode;
        // If the user is not yet in the guild but the bot token is configured and guilds.join was granted,
        // add them to the guild automatically instead of redirecting to the invite.
        if (!member && !string.IsNullOrEmpty(BotToken))
        {
            try
            {
                using var joinClient = http.CreateClient();
                joinClient.DefaultRequestHeaders.Authorization = new("Bot", BotToken);
                var joinBody = new Dictionary<string, string> { ["access_token"] = td.RootElement.GetProperty("access_token").GetString()! };
                using var joinRes = await joinClient.PutAsync($"{ApiBase}/guilds/{GuildId}/members/{discordId}", new StringContent(JsonSerializer.Serialize(joinBody), Encoding.UTF8, "application/json"));
                if (joinRes.IsSuccessStatusCode) { member = true; log.LogInformation("Added Discord user {DiscordId} to guild {GuildId}.", discordId, GuildId); }
            }
            catch (Exception ex) { log.LogWarning(ex, "Failed to auto-join Discord user {DiscordId} to guild {GuildId}.", discordId, GuildId); }
        }
        if (!member)
        {
            if (RequireGuild) return Redirect(Invite);
            log.LogInformation("Discord user {DiscordId} is not in guild {GuildId}; continuing without guild roles.", discordId, GuildId);
        }
        var roles = new HashSet<string?>();
        if (memberRes.IsSuccessStatusCode)
        {
            using var md = JsonDocument.Parse(await memberRes.Content.ReadAsStringAsync());
            if (md.RootElement.TryGetProperty("roles", out var roleList) && roleList.ValueKind == JsonValueKind.Array)
                roles = roleList.EnumerateArray().Select(r => r.GetString()).ToHashSet(StringComparer.Ordinal);
        }
        var booster = roles.Contains(BoosterRoleId);
        var tester = roles.Contains(TesterRoleId);

        var discordUsername = me.RootElement.TryGetProperty("username", out var un) ? un.GetString() ?? "" : "";
        var globalName = me.RootElement.TryGetProperty("global_name", out var gn) && gn.ValueKind == JsonValueKind.String ? gn.GetString() ?? "" : "";
        var avatar = me.RootElement.TryGetProperty("avatar", out var ap) && ap.ValueKind == JsonValueKind.String ? ap.GetString() : null;

        var verified = new DiscordIdentity(discordId, member, booster, tester, DateTime.UtcNow.AddMinutes(30), discordUsername, string.IsNullOrEmpty(globalName) ? discordUsername : globalName, avatar);
        Response.Cookies.Append(DiscordToken.Cookie, DiscordToken.Seal(cfg, verified), Cookie(verified.Expires, "/"));

        if (saved.UserId is { } stateUser && HttpContext.CurrentUserOrNull()?.Id != stateUser)
            throw ApiException.BadRequest(1, "Discord verification expired. Please try again.");

        long? accountUser = saved.UserId;
        if (saved.UserId is { } userId)
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext({discordId}))");
            var taken = await db.Database.SqlQuery<long>($"SELECT \"UserId\" FROM economy_accounts WHERE \"DiscordId\" = {discordId}").ToListAsync();
            if (taken.Any(x => x != userId)) throw ApiException.Conflict(3, "This Discord account is already linked.");
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO economy_accounts ("UserId", "DiscordId", "DiscordMember", "DiscordBooster", "DiscordVerifiedAt")
                VALUES ({userId}, {discordId}, {member}, {booster}, {DateTime.UtcNow})
                ON CONFLICT ("UserId") DO UPDATE SET "DiscordId" = EXCLUDED."DiscordId", "DiscordMember" = EXCLUDED."DiscordMember",
                  "DiscordBooster" = EXCLUDED."DiscordBooster", "DiscordVerifiedAt" = EXCLUDED."DiscordVerifiedAt";
                """);
            await tx.CommitAsync();
        }
        else
        {
            var linked = await db.Database.SqlQuery<long>($"SELECT \"UserId\" FROM economy_accounts WHERE \"DiscordId\" = {discordId}").ToListAsync();
            if (linked.Count == 1 && !await db.Users.AnyAsync(u => u.Id == linked[0] && u.IsAdmin)) accountUser = linked[0];
            else if (linked.Count == 0 && cfg.GetValue("Discord:AutoProvision", false))
            {
                // Local/dev only: first Discord login creates a Rikorl account for that Discord user.
                accountUser = await CreateDiscordUserAsync(discordId, discordUsername, globalName, member, booster);
                if (accountUser is null) throw ApiException.BadRequest(3, "Could not create an account for this Discord user.");
            }
        }

        if (accountUser is { } profileUser)
        {
            await EnsureProfiles();
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO discord_profiles (\"UserId\", \"DiscordId\", \"Username\", \"DisplayName\", \"Avatar\") VALUES ({profileUser}, {discordId}, {discordUsername}, {globalName}, {avatar}) ON CONFLICT (\"UserId\") DO UPDATE SET \"DiscordId\" = EXCLUDED.\"DiscordId\", \"Username\" = EXCLUDED.\"Username\", \"DisplayName\" = EXCLUDED.\"DisplayName\", \"Avatar\" = EXCLUDED.\"Avatar\"");
        }

        if (saved.UserId is { } boostUser && booster) await EconomyController.AutoGrantBoostPlus(db, notes, boostUser, DateTime.UtcNow);

        if (saved.UserId is null && accountUser is { } loginUser)
        {
            log.LogInformation("Discord login: signed in Rikorl user {UserId} via Discord {DiscordId}.", loginUser, discordId);
            await SessionCookies.StartAsync(HttpContext, sessions, loginUser);
            return Redirect("/home");
        }
        if (saved.UserId is null) log.LogInformation("Discord verified {DiscordId} but no Rikorl account is linked to it.", discordId);

        if (saved.UserId != null && saved.Return != null) return Redirect(saved.Return);
        return Redirect("/?discord=verified");
    }

    async Task<long?> CreateDiscordUserAsync(string discordId, string discordUsername, string globalName, bool member, bool booster)
    {
        var cleaned = new string((discordUsername ?? "").Where(c => char.IsAsciiLetterOrDigit(c) || c == '_').ToArray());
        if (cleaned.Length > 20) cleaned = cleaned[..20];
        cleaned = cleaned.Trim('_');
        if (cleaned.Count(c => c == '_') > 1) cleaned = cleaned.Replace("_", "");
        if (cleaned.Length < 3 || !Rbx.Api.Controllers.AuthController.ValidUsername(cleaned))
            cleaned = "discord" + (discordId.Length >= 4 ? discordId[^4..] : "user");
        var name = cleaned;
        for (var i = 2; await db.Users.AnyAsync(u => u.Username == name); i++)
        {
            var suffix = i.ToString();
            name = (cleaned.Length + suffix.Length > 20 ? cleaned[..(20 - suffix.Length)] : cleaned) + suffix;
        }
        var now = DateTime.UtcNow;
        var user = new User
        {
            Username = name,
            DisplayName = string.IsNullOrWhiteSpace(globalName) ? (string.IsNullOrWhiteSpace(discordUsername) ? name : discordUsername) : globalName,
            Birthdate = new DateOnly(2000, 1, 1),
            IsUnder13 = false,
            Source = RowSource.User,
            CreatedAt = now,
        };
        user.PasswordHash = hasher.HashPassword(user, Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)));
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext({discordId}))");
        if (await db.Database.SqlQuery<int>($"""SELECT 1 AS "Value" FROM economy_accounts WHERE "DiscordId" = {discordId}""").AnyAsync())
        {
            await tx.RollbackAsync();
            return await db.Database.SqlQuery<long>($"SELECT \"UserId\" FROM economy_accounts WHERE \"DiscordId\" = {discordId}").FirstOrDefaultAsync();
        }
        db.Users.Add(user);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException) { await tx.RollbackAsync(); return null; }
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO economy_accounts ("UserId", "DiscordId", "DiscordMember", "DiscordBooster", "DiscordVerifiedAt")
            VALUES ({user.Id}, {discordId}, {member}, {booster}, {now})
            ON CONFLICT ("UserId") DO UPDATE SET "DiscordId" = EXCLUDED."DiscordId", "DiscordMember" = EXCLUDED."DiscordMember",
              "DiscordBooster" = EXCLUDED."DiscordBooster", "DiscordVerifiedAt" = EXCLUDED."DiscordVerifiedAt";
            """);
        await tx.CommitAsync();
        log.LogInformation("Discord login: created Rikorl account {Username} (user {UserId}) for Discord {DiscordId}.", user.Username, user.Id, discordId);
        return user.Id;
    }

    [HttpGet("/auth/discord/verified")]
    public IActionResult Verified()
    {
        Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        var saved = DiscordToken.Read(cfg, HttpContext);
        if (saved == null) return new JsonResult(new { verified = false, configured = Configured });
        return new JsonResult(new { verified = true, configured = Configured, discordId = saved.DiscordId, member = saved.Member, booster = saved.Booster, tester = saved.Tester, username = saved.Username, displayName = saved.DisplayName, avatar = saved.Avatar });
    }
}
