using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Infrastructure;

public record CurrentUser(long Id, string Username, string DisplayName, bool IsUnder13, string Csrf, string TokenHash);


public class SessionService(AppDb db)
{
    public const string CookieName = "rbx_session";
    
    public const string ClientCookieName = ".ROBLOSECURITY";
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(30);

    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    public async Task<(string Token, Session Session)> CreateAsync(long userId)
    {
        var token = Base64Url(RandomNumberGenerator.GetBytes(32));
        var s = new Session { TokenHash = Hash(token), UserId = userId, Csrf = Base64Url(RandomNumberGenerator.GetBytes(16)), ExpiresAt = DateTime.UtcNow + Lifetime };
        db.Sessions.Add(s);
        await db.SaveChangesAsync();
        return (token, s);
    }

    public async Task<CurrentUser?> LookupAsync(string? token)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 200) return null;
        var h = Hash(token);
        var s = await db.Sessions.AsNoTracking().Include(x => x.User).FirstOrDefaultAsync(x => x.TokenHash == h);
        if (s is null || s.ExpiresAt < DateTime.UtcNow) return null;
        return new CurrentUser(s.User.Id, s.User.Username, s.User.DisplayName, s.User.IsUnder13, s.Csrf, h);
    }

    public Task EndAsync(string tokenHash) => db.Sessions.Where(x => x.TokenHash == tokenHash).ExecuteDeleteAsync();

    static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}





public class SessionMiddleware(RequestDelegate next)
{
    public const string ItemKey = "rbx.user";

    public async Task InvokeAsync(HttpContext ctx, SessionService sessions)
    {
        var user = await sessions.LookupAsync(ctx.Request.Cookies[SessionService.CookieName]);
        
        if (user is null && !ctx.Request.Path.StartsWithSegments("/__admin"))
            user = await sessions.LookupAsync(ctx.Request.Cookies[SessionService.ClientCookieName]);
        if (user is not null)
        {
            ctx.Items[ItemKey] = user;
            
            var cutoff = DateTime.UtcNow.AddMinutes(-1);
            var db = ctx.RequestServices.GetRequiredService<Rbx.Api.Data.AppDb>();
            await db.Users.Where(u => u.Id == user.Id && (u.LastOnlineAt == null || u.LastOnlineAt < cutoff))
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.LastOnlineAt, DateTime.UtcNow));
        }

        var write = !(HttpMethods.IsGet(ctx.Request.Method) || HttpMethods.IsHead(ctx.Request.Method) || HttpMethods.IsOptions(ctx.Request.Method));
        
        var exempt = ctx.Request.Path.StartsWithSegments("/_h/metrics") || ctx.Request.Path.StartsWithSegments("/_h/assetgame")
            || ctx.Request.Path.StartsWithSegments("/_h/apis/product-experimentation-platform")
            || ctx.Request.Path.StartsWithSegments("/_h/apis/user-profile-api/v1/user/profiles/get-profiles")
            
            || ctx.Request.Path.StartsWithSegments("/_h/apis/browser-tracker-api/device/initialize")
            || ctx.Request.Path.StartsWithSegments("/_h/apis/experience-signals-ingest")
            || ctx.Request.Path.StartsWithSegments("/_h/ecsv2")
            || ctx.Request.Path.StartsWithSegments("/_h/apis/profile-insights-api/v1/multiProfileInsights") 
            || ctx.Request.Path.StartsWithSegments("/_h/apis/marketplace-widgets/v1/widgets/hydrate")   
            || ctx.Request.Path.StartsWithSegments("/_h/apis/validate-machine")        
            || ctx.Request.Path.StartsWithSegments("/_h/assetdelivery/v1/assets/batch") 
            
            || Rbx.Api.Site.GameServicesController.IsLookup(ctx.Request.Path)
            || ctx.Request.Path.StartsWithSegments("/_h/thumbnails/v1/measurements") 
            || ctx.Request.Path.StartsWithSegments("/_h/presence")                    
            || ctx.Request.Path.StartsWithSegments("/_h/apis/user-heartbeats-api")
            || ctx.Request.Path.StartsWithSegments("/_h/gamejoin")                    
            || ctx.Request.Path.StartsWithSegments("/_h/avatar/v1/avatar/render");   
        if (write && !exempt && user is not null && !CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(ctx.Request.Headers["x-csrf-token"].ToString()), Encoding.UTF8.GetBytes(user.Csrf)))
        {
            ctx.Response.StatusCode = 403;
            ctx.Response.Headers["x-csrf-token"] = user.Csrf;
            await ctx.Response.WriteAsJsonAsync(ApiErrorEnvelope.One(0, "Token Validation Failed"));
            return;
        }
        await next(ctx);
    }
}

public static class HttpContextUserExtensions
{
    public static CurrentUser? CurrentUserOrNull(this HttpContext ctx) => ctx.Items[SessionMiddleware.ItemKey] as CurrentUser;
    public static CurrentUser RequireUser(this HttpContext ctx) => ctx.CurrentUserOrNull() ?? throw ApiException.Unauthorized();
}


public class LoginLimiter
{
    readonly Dictionary<string, (int N, DateTime Start)> _m = new(StringComparer.OrdinalIgnoreCase);
    readonly object _lock = new();
    public int Max { get; init; } = 5;
    public TimeSpan Window { get; init; } = TimeSpan.FromMinutes(1);

    public bool Blocked(string key) { lock (_lock) return _m.TryGetValue(key, out var e) && e.N >= Max && DateTime.UtcNow - e.Start < Window; }
    public void Fail(string key)
    {
        lock (_lock)
            _m[key] = _m.TryGetValue(key, out var e) && DateTime.UtcNow - e.Start < Window ? (e.N + 1, e.Start) : (1, DateTime.UtcNow);
    }
    public void Reset(string key) { lock (_lock) _m.Remove(key); }
}
