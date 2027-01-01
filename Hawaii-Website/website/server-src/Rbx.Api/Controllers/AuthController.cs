using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Controllers;


public record SignupRequest([Required] string Username, [Required, MaxLength(200)] string Password, [Required] string Birthday, string? InviteKey = null);
public record UsernameCheck(string? Username, string? Birthday, string? Context);
public record PasswordCheck(string? Username, string? Password);
public record LoginRequest([Required] string Ctype, [Required, MaxLength(50)] string Cvalue, [Required, MaxLength(200)] string Password);

[ApiController]
public partial class AuthController(AppDb db, SessionService sessions, IPasswordHasher<User> hasher, LoginLimiter limiter, TimeProvider clock) : ControllerBase
{
    [GeneratedRegex("^[A-Za-z0-9_]{3,20}$")] private static partial Regex UsernameChars();

    
    public static bool ValidUsername(string u) =>
        UsernameChars().IsMatch(u) && !u.StartsWith('_') && !u.EndsWith('_') && u.Count(c => c == '_') <= 1;

    public static int AgeOn(DateOnly birth, DateOnly today)
    {
        var age = today.Year - birth.Year;
        if (today < birth.AddYears(age)) age--;
        return age;
    }

    
    public static DateOnly? ParseBirthday(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        if (DateOnly.TryParseExact(s, "yyyy-MM-dd", out var d)) return d;
        if (!DateTimeOffset.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var t)) return null;
        var u = t.UtcDateTime; return DateOnly.FromDateTime(u.Hour >= 12 ? u.Date.AddDays(1) : u.Date);
    }

    
    
    [HttpPost("/v1/signup")]
    [HttpPost("/_h/auth/v2/signup")]
    public async Task<object> Signup(SignupRequest req)
    {
        if (!ValidUsername(req.Username)) throw ApiException.BadRequest(5, "Username is not valid.");
        if (req.Password.Length < 8) throw ApiException.BadRequest(7, "Password must be at least 8 characters.");
        if (string.Equals(req.Password, req.Username, StringComparison.OrdinalIgnoreCase)) throw ApiException.BadRequest(8, "Password cannot match username.");
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        if (ParseBirthday(req.Birthday) is not { } birth || birth > today || AgeOn(birth, today) > 120) throw ApiException.BadRequest(4, "Birthday is not valid.");
        var now = clock.GetUtcNow().UtcDateTime;
        var inviteCode = (req.InviteKey ?? "").Trim();
        if (inviteCode.Length == 0) throw ApiException.BadRequest(9, "An invite key is required.");
        var invite = await db.InviteKeys.FirstOrDefaultAsync(k => k.Code == inviteCode);
        if (invite is null || invite.IsRevoked || (invite.ExpiresAt is { } exp && exp <= now) || invite.Uses >= invite.MaxUses)
            throw ApiException.BadRequest(10, "Invite key is invalid, expired, or already used.");
        if (await db.Users.AnyAsync(u => u.Username == req.Username)) throw ApiException.BadRequest(6, "Username already taken.");

        var user = new User { Username = req.Username, DisplayName = req.Username, Birthdate = birth, IsUnder13 = AgeOn(birth, today) < 13 };
        user.PasswordHash = hasher.HashPassword(user, req.Password);
        db.Users.Add(user);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException) { throw ApiException.BadRequest(6, "Username already taken."); } 
        invite.Uses += 1;
        invite.UsedByUserId = user.Id;
        invite.UsedAt = now;
        await db.SaveChangesAsync();
        Site.MessagesController.Send(db, user.Id, Site.MessagesController.WelcomeSubject, Site.MessagesController.WelcomeBody);
        await db.SaveChangesAsync();
        await StartSession(user.Id);
        return new { userId = user.Id, starterPlaceId = 0, returnUrl = "/home?nu=true" };
    }

    
    [HttpPost("/_h/auth/v1/usernames/validate")]
    public async Task<object> ValidateUsername(UsernameCheck req)
    {
        var u = req.Username ?? "";
        if (!ValidUsername(u)) return new { code = 2, message = "Username not appropriate for Roblox" };
        if (await db.Users.AnyAsync(x => x.Username == u)) return new { code = 1, message = "Username is already in use" };
        return new { code = 0, message = "Username is valid" };
    }

    
    [HttpPost("/_h/auth/v2/passwords/validate")]
    public object ValidatePassword(PasswordCheck req)
    {
        var p = req.Password ?? "";
        if (p.Length < 8 || string.Equals(p, req.Username, StringComparison.OrdinalIgnoreCase)) return new { code = 5, message = "Password is too simple." };
        return new { code = 0, message = "Password is valid" };
    }

    
    [HttpGet("/_h/auth/v2/metadata")]
    public object SignupMetadata() => new { };

    [HttpPost("/v2/login")]
    [HttpPost("/_h/auth/v2/login")]
    public async Task<object> Login(LoginRequest req)
    {
        if (req.Ctype != "Username") throw ApiException.BadRequest(0, "Unsupported credential type.");
        if (limiter.Blocked(req.Cvalue)) throw new ApiException(429, 0, "Too many attempts. Please wait a bit.");
        var user = await db.Users.FirstOrDefaultAsync(u => u.Username == req.Cvalue);
        if (user is null || hasher.VerifyHashedPassword(user, user.PasswordHash, req.Password) == PasswordVerificationResult.Failed)
        {
            limiter.Fail(req.Cvalue);
            throw ApiException.Forbidden(1, "Incorrect username or password. Please try again.");
        }
        limiter.Reset(req.Cvalue);
        await StartSession(user.Id);
        return new { user = new { id = user.Id, name = user.Username, displayName = user.DisplayName } };
    }

    [HttpPost("/v2/logout")]
    [HttpPost("/_h/auth/v2/logout")]
    public async Task<object> Logout()
    {
        if (HttpContext.CurrentUserOrNull() is { } u) await sessions.EndAsync(u.TokenHash);
        Response.Cookies.Delete(SessionService.CookieName, CookieOptions(null));
        if (ClientCookieDomain() is { } domain) Response.Cookies.Delete(SessionService.ClientCookieName, ClientCookieOptions(domain, null));
        return new { };
    }

    
    
    
    
    [HttpPost("/_h/auth/v1/authentication-ticket/")] 
    public object AuthenticationTicket()
    {
        var me = HttpContext.RequireUser();
        Response.Headers["RBX-Authentication-Ticket"] = LaunchTickets.Issue(me, clock.GetUtcNow().UtcDateTime);
        return new { };
    }

    public record RedeemRequest(string? AuthenticationTicket);

    
    
    [HttpPost("/_h/auth/v1/authentication-ticket/redeem")]
    public async Task<object> RedeemTicket(RedeemRequest req)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        if (LaunchTickets.Redeem(req.AuthenticationTicket, now) is not { } ticket
            || !await db.Sessions.AnyAsync(x => x.TokenHash == ticket.Session && x.UserId == ticket.UserId && x.ExpiresAt > now))
            throw ApiException.Forbidden(1, "Invalid authentication ticket.");
        await StartSession(ticket.UserId);
        return new { };
    }

    
    [HttpGet("/v1/users/authenticated")]
    [HttpGet("/_h/users/v1/users/authenticated")]
    public async Task<object> Authenticated()
    {
        var me = HttpContext.RequireUser();
        var u = await db.Users.AsNoTracking().FirstAsync(x => x.Id == me.Id);
        return new { id = u.Id, name = u.Username, displayName = u.DisplayName, hasVerifiedBadge = u.HasVerifiedBadge, robux = u.Robux };
    }

    
    
    [HttpGet("/_h/users/v1/users/authenticated/app-launch-info")]
    public async Task<object> AppLaunchInfo()
    {
        var me = HttpContext.RequireUser();
        var u = await db.Users.AsNoTracking().FirstAsync(x => x.Id == me.Id);
        var premium = await db.PremiumMemberships.AnyAsync(m => m.UserId == me.Id && m.ExpiresAt > DateTime.UtcNow);
        return new
        {
            id = u.Id, name = u.Username, displayName = u.DisplayName, hasVerifiedBadge = u.HasVerifiedBadge,
            ageBracket = u.IsUnder13 ? 1 : 0, countryCode = "US", isPremium = premium,
        };
    }

    [HttpGet("/_h/users/v1/users/authenticated/roles")]
    public object Roles() { HttpContext.RequireUser(); return new { roles = Array.Empty<string>() }; }

    async Task StartSession(long userId)
    {
        var (token, s) = await sessions.CreateAsync(userId);
        Response.Cookies.Append(SessionService.CookieName, token, CookieOptions(s.ExpiresAt));
        
        if (ClientCookieDomain() is { } domain)
            Response.Cookies.Append(SessionService.ClientCookieName, token, ClientCookieOptions(domain, s.ExpiresAt));
        Response.Headers["x-csrf-token"] = s.Csrf;
    }

    
    string? ClientCookieDomain()
    {
        var domain = HttpContext.RequestServices.GetRequiredService<IConfiguration>()["Site:Domain"];
        var host = Request.Host.Host;
        if (string.IsNullOrEmpty(domain) || !host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase)) return null;
        return host[..^(domain.Length + 1)].ToLowerInvariant() is "www" or "admin" ? null : domain;
    }

    static CookieOptions ClientCookieOptions(string domain, DateTime? expires) => new()
    {
        Domain = domain, HttpOnly = true, SameSite = SameSiteMode.Lax, Path = "/", Expires = expires, Secure = true,
    };

    CookieOptions CookieOptions(DateTime? expires) => new()
    {
        HttpOnly = true, SameSite = SameSiteMode.Lax, Path = "/", Expires = expires,
        Secure = HttpContext.RequestServices.GetRequiredService<IConfiguration>().GetValue("Cookies:Secure", false),
    };
}
