using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

             
                                                                                                                    
                                                                                                                               
                                                                                                             
              
[ApiController]
public class WebClientController(IConfiguration cfg, AppDb db) : ControllerBase
{
    string Root => cfg["WebClient:Root"] ?? Path.Combine(cfg["Pages:Root"] ?? AppContext.BaseDirectory, "webclient");
    static readonly string ShimPath = Path.Combine(AppContext.BaseDirectory, "Site", "webclient", "shim.js");

    void Isolate()
    {
                                                                                 
        Response.Headers["Cross-Origin-Opener-Policy"] = "same-origin";
        Response.Headers["Cross-Origin-Embedder-Policy"] = "require-corp";
        Response.Headers["Cross-Origin-Resource-Policy"] = "cross-origin";
    }

    string? Current()
    {
        var f = Path.Combine(Root, "current");
        return System.IO.File.Exists(f) ? System.IO.File.ReadAllText(f).Trim() : null;
    }

    [HttpGet("/webclient/shim.js")]
    public IActionResult Shim() { Isolate(); Response.Headers.CacheControl = "no-cache"; return PhysicalFile(ShimPath, "text/javascript"); }

    // True when a game server backend is installed that the real Roblox web client can join.
    // The official WASM client needs a game job on a UDP port (RyzonRCC or an RCC arbiter).
    bool RealClientAvailable()
    {
        var backend = cfg["Rcc:Backend"];
        if (string.Equals(backend, "Off", StringComparison.OrdinalIgnoreCase)) return false;
        if (cfg["Rcc:Arbiter"] is { Length: > 0 }) return true;
        return RyzonRcc.Executable(cfg) is not null;
    }

    // Real Roblox experiences launched for each Rikorl place when playing on the live Roblox engine.
    // All three offer free private servers, so solo play lands in an empty server owned by the account.
    static readonly Dictionary<long, long> LivePlaces = new()
    {
        [1] = 6516141723,  // DOORS
        [2] = 920587237,   // Adopt Me!
        [3] = 277751860,   // Epic Minigames
    };
    const long DefaultLivePlace = 6516141723;

    static long LivePlaceFor(long placeId, string? explicitPlace)
    {
        if (long.TryParse(explicitPlace, out var chosen) && chosen > 0) return chosen;
        if (LivePlaces.TryGetValue(placeId, out var mapped)) return mapped;
        // Unknown ids above the fixture range are treated as real Roblox place ids directly.
        return placeId > 100000 ? placeId : DefaultLivePlace;
    }

    async Task<IActionResult> RealClient(bool live)
    {
        var page = Path.Combine(Root, "site", "start.html");
        if (!System.IO.File.Exists(page)) return StatusCode(503, "The web client files are not installed.");
        // Remember which Rikorl account is playing; the /live/ proxy serves this user's Rikorl avatar
        // when the client asks Roblox for its character appearance.
        if (HttpContext.CurrentUserOrNull() is { } ryzonMe)
        {
            LiveRobloxProxy.ActiveRyzonUser = ryzonMe.Id;
            Response.Cookies.Append("ryzon_av", ryzonMe.Id.ToString(), new CookieOptions
            {
                Path = "/", SameSite = SameSiteMode.Lax, HttpOnly = false, Secure = Request.IsHttps, IsEssential = true,
            });
        }
        if (live)
        {
            // The official start page only lets the client boot when the wasmJoinId cookie verifies
            // against the signed-in Roblox account id; without it, it bounces back to www.roblox.com.
            var uid = await LiveRobloxProxy.GetUserIdAsync(cfg, HttpContext.RequestServices.GetRequiredService<IHostEnvironment>(), HttpContext.RequestAborted);
            var joinId = uid > 0 ? LiveRobloxProxy.JoinIdFor(uid) : null;
            if (joinId is not null)
                Response.Cookies.Append("wasmJoinId", joinId, new CookieOptions
                {
                    Path = "/", SameSite = SameSiteMode.Lax, HttpOnly = false, Secure = Request.IsHttps, IsEssential = true,
                });
            if (joinId is not null && string.IsNullOrEmpty(Request.Query["wasmJoinId"]))
            {
                // The real site passes the join id as a query parameter (Play button -> /games/start?wasmJoinId=...).
                var qs = string.Join("&", Request.Query
                    .Where(kv => kv.Key != "wasmJoinId")
                    .Select(kv => Uri.EscapeDataString(kv.Key) + "=" + Uri.EscapeDataString(kv.Value.ToString()))
                    .Append("wasmJoinId=" + joinId));
                Response.Headers.CacheControl = "no-store";
                return Redirect(Request.Path + "?" + qs);
            }
        }
        var html = System.IO.File.ReadAllText(page);
        html = html.Replace("<head>", "<head><script src=\"/webclient/shim.js\"></script>", StringComparison.Ordinal);
        Response.Headers.CacheControl = "no-store";
        return Content(html, "text/html; charset=utf-8");
    }

    [HttpGet("/games/start")]
    public async Task<IActionResult> Start()
    {
        Isolate();
        var raw = Request.Query["placeId"].FirstOrDefault() ?? Request.Query["placeid"].FirstOrDefault() ?? "";
        if (!long.TryParse(raw, out var placeId)) return Redirect(HttpContext.CurrentUserOrNull() is null ? "/login" : "/home");
        var me = HttpContext.CurrentUserOrNull();
        if (me is null) return Redirect("/login?returnUrl=" + Uri.EscapeDataString(Request.Path + Request.QueryString));

        // Play modes:
        //  - default: the Rikorl client (play.html / play.js) connected to the Rikorl game server (/gameserver).
        //  - ?client=roblox|webclient: opt-in real Roblox web client joined to a real Roblox experience via /live/.
        //  - ?client=local: the real web client joined to a local RyzonRCC job when one is installed.
        var forced = Request.Query["client"].FirstOrDefault();
        var env = HttpContext.RequestServices.GetRequiredService<IHostEnvironment>();
        // Default Play = the Rikorl client connected to the Rikorl game server (/gameserver rooms) — no roblox.com,
        // no Roblox account. The official Roblox web client is opt-in only (?client=roblox / ?client=webclient).
        if (forced is "roblox" or "live" or "webclient" or "real")
        {
            if (LiveRobloxProxy.HasCookie(cfg, env))
            {
                var realPlace = LivePlaceFor(placeId, Request.Query["place"].FirstOrDefault());
                if (forced != "webclient" || placeId != realPlace || Request.Query.ContainsKey("place"))
                {
                    Response.Headers.CacheControl = "no-store";
                    return Redirect($"/games/start?placeId={realPlace}&client=webclient");
                }
                return await RealClient(live: true);
            }
        }
        else if ((forced is null or "local") && RealClientAvailable())
        {
            // RyzonRCC is installed: Play automatically uses the real Roblox web client against the Rikorl game server.
            return await RealClient(live: false);
        }

        var exp = db.Experiences.AsNoTracking().FirstOrDefault(e => e.RootPlaceId == placeId && e.IsPublic);
        if (exp is null) return Redirect("/home");
        var page = Path.Combine(AppContext.BaseDirectory, "Site", "webclient", "play.html");
        if (!System.IO.File.Exists(page)) return StatusCode(503, "The browser game client is not installed.");
        var creator = exp.CreatorType == CreatorType.User
            ? db.Users.AsNoTracking().Where(u => u.Id == exp.CreatorTargetId).Select(u => u.DisplayName).FirstOrDefault()
            : db.Groups.AsNoTracking().Where(g => g.Id == exp.CreatorTargetId).Select(g => g.Name).FirstOrDefault();
        var boot = JsonSerializer.Serialize(new
        {
            placeId,
            title = exp.Name,
            creator = creator ?? "Rikorl",
            description = exp.Description,
            userId = me.Id,
            userName = me.Username,
            displayName = me.DisplayName,
        }).Replace("</", "<\\/");
        var html = System.IO.File.ReadAllText(page).Replace("__PLAY_BOOTSTRAP__", boot);
        Response.Headers.CacheControl = "no-store";
        return Content(html, "text/html; charset=utf-8");
    }

    [HttpGet("/webclient/play-assets/{file}")]
    public IActionResult PlayAsset(string file)
    {
        var types = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["play.js"] = "text/javascript; charset=utf-8",
            ["three.module.js"] = "text/javascript; charset=utf-8",
            ["three.core.js"] = "text/javascript; charset=utf-8",
        };
        if (!types.TryGetValue(file, out var type)) return NotFound();
        var path = Path.Combine(AppContext.BaseDirectory, "Site", "webclient", file);
        if (!System.IO.File.Exists(path)) return NotFound();
        Response.Headers.CacheControl = "no-cache";
        return PhysicalFile(path, type);
    }

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string?> Patched = new();
    static readonly System.Text.RegularExpressions.Regex Leave = new(
        @"(?:window\.)?location\.(?:replace|assign)\(\s*""https://www\.""\.concat\(\w+\)\.concat\((?<path>[^()]+)\)\s*\)", System.Text.RegularExpressions.RegexOptions.Compiled);
    static readonly System.Text.RegularExpressions.Regex Params = new(@"function\s+\w*\s*\(\s*(\w+)\s*,", System.Text.RegularExpressions.RegexOptions.Compiled);

                                                                                   
    [HttpGet("/{build:regex(^[[0-9a-f]]{{40}}$)}/{**rest}")]
    public IActionResult Site(string build, string rest)
    {
        if (SafeFiles.Under(Path.Combine(Root, "site", build), rest) is not { } path) return NotFound();
        if (!rest.EndsWith(".js", StringComparison.Ordinal) || !System.IO.File.Exists(path)) return Serve(path);
        if (rest.EndsWith("assets/webclient/stub.js", StringComparison.Ordinal))
        {
            // Allow the worker stub to boot the engine in live mode (?client=webclient): the engine script
            // URL is /live/https://setup.rbxcdn.com/... and is switched to the local engine route /proxy/...
            // with the live flag set before the prepended shim runs inside the worker.
            var stub = System.IO.File.ReadAllText(path);
            const string check = "  if (!ALLOWED_ENGINE_PREFIXES.some((prefix) => engineScriptUrl.startsWith(prefix)))\n    throw new Error(`[stub] refusing to load engine script from ${engineScriptUrl}`);\n  importScripts(engineScriptUrl);";
            const string patchedCheck = "  var livePrefix = self.location.origin + \"/live/\";\n  if (engineScriptUrl.indexOf(livePrefix) === 0) {\n    self.__RYZON_LIVE__ = true;\n    engineScriptUrl = self.location.origin + \"/proxy/\" + engineScriptUrl.slice(livePrefix.length);\n  } else if (!ALLOWED_ENGINE_PREFIXES.some((prefix) => engineScriptUrl.startsWith(prefix)))\n    throw new Error(`[stub] refusing to load engine script from ${engineScriptUrl}`);\n  importScripts(engineScriptUrl);";
            if (stub.Contains(check)) stub = stub.Replace(check, patchedCheck);
            Isolate();
            Response.Headers.CacheControl = "no-cache";
            return Content(stub, "text/javascript", Encoding.UTF8);
        }
                                                                                                                                                     
                                                                                                                                                    
                                                                                                                                                  
        var patched = Patched.GetOrAdd(path + "|" + System.IO.File.GetLastWriteTimeUtc(path).Ticks, _ =>
        {
            var js = System.IO.File.ReadAllText(path);
            var hit = Leave.Match(js);
            if (!hit.Success) return null;
            return Leave.Replace(js, m =>
            {
                var head = js.LastIndexOf("function ", m.Index, StringComparison.Ordinal);
                var reason = head >= 0 && Params.Match(js, head) is { Success: true, Index: var at } pm && at == head ? pm.Groups[1].Value : "undefined";
                return "window.__ryzonRedirect(String(" + reason + ")," + m.Groups["path"].Value + ")";
            });
        });
        if (patched is null) return Serve(path);
        Isolate();
        Response.Headers.CacheControl = "no-cache";
        return Content(patched, "text/javascript", Encoding.UTF8);
    }

                                                                                                                                                           
    [HttpGet("/_h/setup/webclient/{dir}/{**file}", Order = -100)]
    public IActionResult Engine(string dir, string file)
    {
        var upload = dir.EndsWith("-RobloxWebClient", StringComparison.Ordinal) ? dir[..^"-RobloxWebClient".Length] : "";
        var cur = Current();
        if (upload.Length == 0 || cur is null || upload != cur && (SafeFiles.Under(Path.Combine(Root, "engine"), upload) is not { } u || !System.IO.Directory.Exists(u))) upload = cur ?? "";
        if (upload.Length == 0 || SafeFiles.Under(Path.Combine(Root, "engine", upload), file) is not { } path) return NotFound();
        if (file == "WebClient.js" && System.IO.File.Exists(path))
        {
            Isolate();
            var shim = System.IO.File.ReadAllText(ShimPath);
            return Content(shim + "\n" + System.IO.File.ReadAllText(path), "text/javascript", Encoding.UTF8);
        }
        return Serve(path);
    }

    [HttpGet("/_h/clientsettings/v2/client-version/WebClientApp")]
    [HttpGet("/_h/clientsettingscdn/v2/client-version/WebClientApp")]
    public IActionResult ClientVersion()
    {
        var cur = Current();
        var f = cur is null ? null : Path.Combine(Root, "engine", cur, "client-version.json");
        return f is not null && System.IO.File.Exists(f) ? PhysicalFile(f, "application/json") : NotFound();
    }

                                                                                                                                            
    [HttpGet("/_h/apis/guac-v2/v1/playtest-access/{placeId}", Order = -100)]
    public object PlaytestAccess(string placeId) => new { hasAccess = true };

                                                                                                                   
    // Only the web client app is served here; other names stay 404 in ClientSettingsController.
    [HttpGet("/_h/clientsettings/v2/settings/application/WebClientApp", Order = -100)]
    [HttpGet("/_h/clientsettingscdn/v2/settings/application/WebClientApp", Order = -100)]
    [HttpGet("/_h/clientsettings/v2/settings/application/WebClientApp/bucket/{bucket}", Order = -100)]
    [HttpGet("/_h/clientsettingscdn/v2/settings/application/WebClientApp/bucket/{bucket}", Order = -100)]
    public IActionResult WebFlags(string? bucket = null)
    {
        var f = Path.Combine(Root, "flags.json");
        Response.Headers.CacheControl = "no-cache";
        return System.IO.File.Exists(f) ? PhysicalFile(f, "application/json") : Content("{\"applicationSettings\":{}}", "application/json");
    }

    IActionResult Serve(string path)
    {
        Isolate();
        var full = Path.GetFullPath(path);
        if (!full.StartsWith(Path.GetFullPath(Root) + Path.DirectorySeparatorChar, StringComparison.Ordinal) || !System.IO.File.Exists(full)) return NotFound();
        new Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider { Mappings = { [".wasm"] = "application/wasm", [".webm"] = "video/webm", [".woff2"] = "font/woff2" } }
            .TryGetContentType(full, out var ct);
        Response.Headers.CacheControl = "public, max-age=3600";
        return PhysicalFile(full, ct ?? "application/octet-stream", enableRangeProcessing: true);
    }

                 
                                                                                                                                       
                                                                                                                                           
                  
    [HttpGet("/local-relay")]
    public async Task Relay()
    {
        if (!HttpContext.WebSockets.IsWebSocketRequest) { Response.StatusCode = 400; return; }
        if (HttpContext.CurrentUserOrNull() is null) { Response.StatusCode = 401; return; }
        var first = cfg.GetValue("Rcc:FirstJobPort", 53640);
        using var ws = await HttpContext.WebSockets.AcceptWebSocketAsync();
        using var udp = new UdpClient(AddressFamily.InterNetwork);
        var ct = HttpContext.RequestAborted;
        IPEndPoint? dest = null;
        Task? pump = null;
        var buf = new byte[65536];
        try
        {
            while (ws.State == WebSocketState.Open)
            {
                using var ms = new MemoryStream();
                WebSocketReceiveResult r;
                do { r = await ws.ReceiveAsync(buf, ct); ms.Write(buf, 0, r.Count); } while (!r.EndOfMessage);
                if (r.MessageType == WebSocketMessageType.Close) break;
                if (r.MessageType == WebSocketMessageType.Text)
                {
                    var m = System.Text.RegularExpressions.Regex.Match(Encoding.UTF8.GetString(ms.ToArray()), @"^forward (.+):(\d+)$");
                    if (!m.Success) continue;
                    var port = int.Parse(m.Groups[2].Value);
                    if (port < first || port > first + 200) break;
                    dest = new IPEndPoint(IPAddress.Loopback, port);
                    pump ??= Task.Run(async () =>
                    {
                        while (!ct.IsCancellationRequested)
                        {
                            var res = await udp.ReceiveAsync(ct);
                            await ws.SendAsync(res.Buffer, WebSocketMessageType.Binary, true, ct);
                        }
                    }, ct);
                    await ws.SendAsync(Encoding.UTF8.GetBytes("forwarding"), WebSocketMessageType.Text, true, ct);
                }
                else if (dest is not null) await udp.SendAsync(ms.ToArray(), dest, ct);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or WebSocketException or ObjectDisposedException or SocketException) { }
    }
}

             
                                                                                                                                                  
                                                                                                                           
              
public static class WebClientProxy
{
    public static void Use(WebApplication app) => app.Use((ctx, next) =>
    {
        var p = ctx.Request.Path.Value;
        if (p is not null && p.StartsWith("/live/", StringComparison.Ordinal))
        {
            var rest = p["/live/".Length..];
            // Engine files (WebClient.js, wasm, fsindex, ...) come from the local web client engine copy.
            if (rest.StartsWith("https://setup.rbxcdn.com/", StringComparison.OrdinalIgnoreCase))
                ctx.Request.Path = p = "/proxy/" + rest;
            else
                return LiveRobloxProxy.ProxyAsync(ctx, rest + ctx.Request.QueryString);
        }
        if (p is not null && p.StartsWith("/proxy/", StringComparison.Ordinal))
        {
            var rest = p["/proxy/".Length..];
            var m = System.Text.RegularExpressions.Regex.Match(rest, @"^https?:/+(?<h>[^/]+)(?<p>/.*)?$");
            if (m.Success)
            {
                var host = m.Groups["h"].Value.ToLowerInvariant();
                var path = m.Groups["p"].Success ? m.Groups["p"].Value : "/";
                var mm = System.Text.RegularExpressions.Regex.Match(host, @"^(?<sub>[a-z0-9-]+(?:\.[a-z0-9-]+)*?)\.(?<dom>roblox\.com|robloxlabs\.com|rbxinfra\.com|rbxcdn\.com)$");
                if (mm.Success)
                {
                    var sub = mm.Groups["sub"].Value;
                    if (mm.Groups["dom"].Value == "rbxcdn.com" && sub is not "setup" and not "apis") ctx.Request.Path = "/cdn/" + sub + path;
                    else if (sub is "www") ctx.Request.Path = path;
                    else ctx.Request.Path = "/_h/" + sub.Split('.')[0] + path;
                }
                else if (host is "roblox.com") ctx.Request.Path = path;
            }
        }
        return next();
    });
}
