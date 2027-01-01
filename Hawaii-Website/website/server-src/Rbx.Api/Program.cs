using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Controllers;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;
using Rbx.Api.Notifications;
using Rbx.Api.Premium;

var builder = WebApplication.CreateBuilder(args);

var cs = builder.Configuration.GetConnectionString("Default")
    ?? throw new InvalidOperationException("ConnectionStrings__Default is not set (see .env.example).");
builder.Services.AddDbContext<AppDb>(o => o.UseNpgsql(cs));
builder.Services.AddScoped<SessionService>();
builder.Services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();
builder.Services.AddSingleton<LoginLimiter>();
builder.Services.AddSingleton<CreatorStore>();
builder.Services.AddSingleton<GameJobs>();
builder.Services.AddHostedService(s => s.GetRequiredService<GameJobs>());
builder.Services.AddSingleton<Rbx.Api.Site.GroupImageStore>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.Configure<GroupOptions>(builder.Configuration.GetSection("Groups"));
builder.Services.Configure<EconomyOptions>(builder.Configuration.GetSection("Economy"));
builder.Services.AddScoped<NotificationService>();
builder.Services.AddScoped<PremiumService>();
if (builder.Configuration.GetValue("Premium:RenewalWorkerEnabled", true)) builder.Services.AddHostedService<PremiumRenewalWorker>();
builder.Services.AddHttpClient("cdn");
builder.Services.AddHttpClient("render");
builder.Services.AddSingleton<Rbx.Api.Site.AvatarRender>();
builder.Services.AddSingleton<Rbx.Api.Site.PlatformConfig>();
builder.Services.AddSingleton<Rbx.Api.Site.SiteShell>();
builder.Services.AddSignalR();
builder.Services.AddSingleton<Rbx.Api.Realtime.RealtimePublisher>();
builder.Services.AddSingleton<Rbx.Api.Infrastructure.PresenceService>();
builder.Services.AddHostedService<Rbx.Api.Realtime.PresenceBroadcaster>();
builder.Services.AddControllers(o => o.Filters.Add<ApiExceptionFilter>())
    .ConfigureApiBehaviorOptions(o => o.InvalidModelStateResponseFactory = ValidationResponse.Factory);

builder.Services.AddRequestDecompression(); 

var app = builder.Build();
app.UseRequestDecompression();

if (app.Configuration.GetValue("Database:MigrateOnStartup", false))
{
    using var scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<AppDb>().Database.Migrate();
}




var adminAnyHost = app.Configuration.GetValue("Admin:AllowAnyHost", false);
app.Use((ctx, next) =>
{
    var adminHost = ctx.Request.Host.Host.StartsWith("admin.", StringComparison.OrdinalIgnoreCase);
    var path = ctx.Request.Path;
    if (path.StartsWithSegments("/__admin"))
    {
        if (!adminHost && !adminAnyHost) { ctx.Response.StatusCode = 404; return Task.CompletedTask; }
        
        if (path == "/__admin") { ctx.Response.Redirect("/__admin/" + ctx.Request.QueryString); return Task.CompletedTask; }
    }
    else if (adminHost) ctx.Request.Path = "/__admin" + (path == "/" ? "" : path.Value);
    return next();
});



var siteDomain = app.Configuration["Site:Domain"];
if (!string.IsNullOrEmpty(siteDomain))
    app.Use((ctx, next) =>
    {
        var host = ctx.Request.Host.Host;
        if (host.EndsWith("." + siteDomain, StringComparison.OrdinalIgnoreCase))
        {
            var service = host[..^(siteDomain.Length + 1)].ToLowerInvariant();
            if (service == "creator")
            {
                if (!ctx.Request.Path.StartsWithSegments("/creator-hub"))
                    ctx.Request.Path = "/creator-hub" + (ctx.Request.Path == "/" ? "" : ctx.Request.Path.Value);
            }
            else if (service is not ("www" or "admin") && !ctx.Request.Path.StartsWithSegments("/_h") && !ctx.Request.Path.StartsWithSegments("/__admin"))
                ctx.Request.Path = $"/_h/{service}" + ctx.Request.Path.Value;
        }
        return next();
    });


app.Use((ctx, next) =>
{
    var p = ctx.Request.Path.Value;
    if (p is not null && p.StartsWith("/_h/", StringComparison.Ordinal))
        while (p.Contains("//")) ctx.Request.Path = p = p.Replace("//", "/");
    return next();
});


app.Use((ctx, next) => { if (ctx.Request.Path.StartsWithSegments("/_h/www", out var rest)) ctx.Request.Path = rest.HasValue ? rest : "/"; return next(); });
if (Environment.GetEnvironmentVariable("Api__LogRequests") == "1")
    app.Use(async (ctx, next) =>
    {
        if (ctx.Request.Method == "POST" && new[] { "thumbnails", "get-profiles", "widgets/hydrate", "assets/batch" }.Any(s => ctx.Request.Path.Value?.Contains(s) == true))
        {
            ctx.Request.EnableBuffering();
            using var r = new StreamReader(ctx.Request.Body, leaveOpen: true);
            Console.WriteLine($"REQ {ctx.Request.Method} {ctx.Request.Path}{ctx.Request.QueryString} BODY {await r.ReadToEndAsync()}");
            ctx.Request.Body.Position = 0;
        }
        else Console.WriteLine($"REQ {ctx.Request.Method} {ctx.Request.Path}{ctx.Request.QueryString}");
        await next();
    });
app.UseWebSockets();

app.UseStatusCodePagesWithReExecute("/_404", "?path={0}");
app.UseRouting(); 
app.UseMiddleware<SessionMiddleware>();
app.MapControllers();

app.MapHub<Rbx.Api.Realtime.UserHub>("/_h/realtime", o => o.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.WebSockets);
app.MapHub<Rbx.Api.Realtime.UserHub>("/_h/realtime-signalr/userhub", o => o.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.WebSockets);
app.MapGet("/health", () => Results.Ok(new { ok = true }));

if (await OperatorCommands.TryRunAsync(app.Services, args)) return;

app.Run();

public partial class Program;
