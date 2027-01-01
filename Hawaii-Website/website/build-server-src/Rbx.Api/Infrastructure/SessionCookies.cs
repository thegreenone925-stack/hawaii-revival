namespace Rbx.Api.Infrastructure;

public static class SessionCookies
{
    public const string AccountsCookie = "rbx_accounts";
    public const int MaxAccounts = 5;

    static string? Domain(HttpContext ctx)
    {
        var cfg = ctx.RequestServices.GetRequiredService<IConfiguration>();
        var host = ctx.Request.Host.Host;
        var domains = (cfg["Site:Domains"] ?? cfg["Site:Domain"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var d in domains)
            if (host.Equals(d, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + d, StringComparison.OrdinalIgnoreCase)) return "." + d;
        return null;
    }

    public static CookieOptions Options(HttpContext ctx, DateTime? expires) => new()
    {
        Domain = Domain(ctx), HttpOnly = true, SameSite = SameSiteMode.Lax, Path = "/", Expires = expires,
        Secure = ctx.RequestServices.GetRequiredService<IConfiguration>().GetValue("Cookies:Secure", false),
    };

    static CookieOptions ClientOptions(string domain, DateTime? expires) => new()
    {
        Domain = domain, HttpOnly = true, SameSite = SameSiteMode.Lax, Path = "/", Expires = expires, Secure = true,
    };

    public static void SetActive(HttpContext ctx, string token, DateTime expires, bool desktopRedemption = false)
    {
        ctx.Response.Cookies.Append(SessionService.CookieName, token, Options(ctx, desktopRedemption ? expires : null));
        var cfg = ctx.RequestServices.GetRequiredService<IConfiguration>();
        if (ClientAuthentication.CookieDomain(ctx.Request, cfg, desktopRedemption) is { } domain)
            ctx.Response.Cookies.Append(SessionService.ClientCookieName, token, ClientOptions(domain, desktopRedemption ? expires : null));
    }

    public static void ClearActive(HttpContext ctx)
    {
        ctx.Response.Cookies.Delete(SessionService.CookieName, Options(ctx, null));
        var cfg = ctx.RequestServices.GetRequiredService<IConfiguration>();
        if (ClientAuthentication.CookieDomain(ctx.Request, cfg, includeWebsiteHost: true) is { } domain)
            ctx.Response.Cookies.Delete(SessionService.ClientCookieName, ClientOptions(domain, null));
    }

    public static void ClearRemembered(HttpContext ctx) =>
        ctx.Response.Cookies.Delete(AccountsCookie, Options(ctx, null));

    public static async Task StartAsync(HttpContext ctx, SessionService sessions, long userId, bool desktopRedemption = false)
    {
        var (token, s) = await sessions.CreateAsync(userId);
        SetActive(ctx, token, s.ExpiresAt, desktopRedemption);
        ClearRemembered(ctx);
        ctx.Response.Headers["x-csrf-token"] = s.Csrf;
    }
}
