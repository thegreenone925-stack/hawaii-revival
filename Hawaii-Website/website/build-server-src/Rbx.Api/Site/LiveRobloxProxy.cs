using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Rbx.Api.Site;

// Live mode for the official Roblox web client: forwards the client's API / asset requests
// straight to the real Roblox services, attaching the configured alt-account cookie.
public static class LiveRobloxProxy
{
    const string BrowserUa = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

    // Rikorl account currently playing through the live web client (set when /games/start serves it).
    public static long ActiveRyzonUser;

    static readonly Regex HostPattern = new(
        @"^(?<sub>[a-z0-9-]+(?:\.[a-z0-9-]+)*?)\.(?<dom>roblox\.com|robloxlabs\.com|rbxinfra\.com|rbxcdn\.com)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    static readonly HttpClient Http = Create();

    static HttpClient Create()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 10,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.None,
            ConnectTimeout = TimeSpan.FromSeconds(15),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        };
        return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(120) };
    }

    static string? _cookiePath;
    static string? _cookieValue;
    static DateTime _cookieStamp;
    static readonly object CookieGate = new();

    static long _userId;
    static string? _userIdCookie;

    // The Roblox account id behind the configured cookie (used for the web client's wasmJoinId check).
    public static async Task<long> GetUserIdAsync(IConfiguration cfg, IHostEnvironment env, CancellationToken ct = default)
    {
        var cookie = Cookie(cfg, env);
        if (string.IsNullOrEmpty(cookie)) return 0;
        if (_userId > 0 && _userIdCookie == cookie) return _userId;
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "https://users.roblox.com/v1/users/authenticated");
            req.Headers.TryAddWithoutValidation("User-Agent", BrowserUa);
            req.Headers.TryAddWithoutValidation("Cookie", ".ROBLOSECURITY=" + cookie);
            using var res = await Http.SendAsync(req, ct);
            if (res.IsSuccessStatusCode)
            {
                using var doc = System.Text.Json.JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
                if (doc.RootElement.TryGetProperty("id", out var id) && id.TryGetInt64(out var uid))
                {
                    _userId = uid;
                    _userIdCookie = cookie;
                    return uid;
                }
            }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException) { }
        return 0;
    }

    // Value of the wasmJoinId cookie the official web client's start page expects:
    // "3f" + first 16 hex chars of sha256("wasm-hash-v1:<userId>").
    public static string JoinIdFor(long userId)
    {
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("wasm-hash-v1:" + userId));
        return "3f" + Convert.ToHexString(hash)[..16].ToLowerInvariant();
    }

    public static bool HasCookie(IConfiguration cfg, IHostEnvironment env) => !string.IsNullOrEmpty(Cookie(cfg, env));

    // ---- Solo play: private server lookup/creation and empty-server preference ----------------

    public sealed class PrivateServerInfo
    {
        public long PlaceId { get; set; }
        public long UniverseId { get; set; }
        public long VipServerId { get; set; }
        public string AccessCode { get; set; } = "";
        public string Name { get; set; } = "";
    }

    static readonly SemaphoreSlim ServerGate = new(1, 1);
    static Dictionary<long, PrivateServerInfo>? _privateServers;
    static string? _privateServersPath;
    static DateTime _privateServersStamp;

    static string PrivateServersFile(IConfiguration cfg)
    {
        var f = cfg["RealRoblox:PrivateServersFile"];
        if (!string.IsNullOrWhiteSpace(f)) return f;
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ryzon-local", "live-private-servers.json");
    }

    static Dictionary<long, PrivateServerInfo> LoadPrivateServers(IConfiguration cfg)
    {
        var path = PrivateServersFile(cfg);
        var stamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : default;
        if (_privateServers is not null && _privateServersPath == path && _privateServersStamp == stamp) return _privateServers;
        var map = new Dictionary<long, PrivateServerInfo>();
        try
        {
            if (File.Exists(path))
            {
                var opts = new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true, ReadCommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true };
                var loaded = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, PrivateServerInfo>>(File.ReadAllText(path), opts);
                if (loaded is not null)
                    foreach (var kv in loaded)
                        if (kv.Value is { AccessCode.Length: > 0 } info)
                        {
                            if (info.PlaceId <= 0 && long.TryParse(kv.Key, out var pid)) info.PlaceId = pid;
                            map[info.PlaceId] = info;
                        }
            }
        }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException or UnauthorizedAccessException or NotSupportedException) { }
        _privateServers = map;
        _privateServersPath = path;
        _privateServersStamp = stamp;
        return map;
    }

    static void SavePrivateServers(IConfiguration cfg, Dictionary<long, PrivateServerInfo> map)
    {
        try
        {
            var path = PrivateServersFile(cfg);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var json = System.Text.Json.JsonSerializer.Serialize(map.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value), new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(path, json);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException) { }
    }

    static HttpRequestMessage Api(HttpMethod method, string url, string cookie, string? csrf = null, string? body = null)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.TryAddWithoutValidation("User-Agent", "Roblox/WinInet");
        req.Headers.TryAddWithoutValidation("Cookie", ".ROBLOSECURITY=" + cookie);
        req.Headers.TryAddWithoutValidation("Origin", "https://www.roblox.com");
        req.Headers.TryAddWithoutValidation("Referer", "https://www.roblox.com/");
        req.Headers.TryAddWithoutValidation("Accept", "application/json");
        if (csrf is not null) req.Headers.TryAddWithoutValidation("X-CSRF-Token", csrf);
        if (body is not null) req.Content = new StringContent(body, Encoding.UTF8, "application/json");
        return req;
    }

    // Access code of a private server owned by the account for this place. Creates a free private server
    // when the game offers one (priced 0 Robux); returns null when the game has no free private servers.
    static async Task<string?> EnsurePrivateServerAsync(IConfiguration cfg, string cookie, long placeId, CancellationToken ct)
    {
        await ServerGate.WaitAsync(ct);
        try
        {
            var map = LoadPrivateServers(cfg);
            if (map.TryGetValue(placeId, out var known) && known.AccessCode.Length > 0) return known.AccessCode;

            long universeId = 0;
            using (var req = Api(HttpMethod.Get, $"https://apis.roblox.com/universes/v1/places/{placeId}/universe", cookie))
            using (var res = await Http.SendAsync(req, ct))
            {
                if (!res.IsSuccessStatusCode) return null;
                using var doc = System.Text.Json.JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
                if (!doc.RootElement.TryGetProperty("universeId", out var u) || !u.TryGetInt64(out universeId) || universeId <= 0) return null;
            }

            using (var req = Api(HttpMethod.Get, $"https://apis.roblox.com/private-servers-api/Universe-Private-Server-Settings?universeId={universeId}", cookie))
            using (var res = await Http.SendAsync(req, ct))
            {
                if (!res.IsSuccessStatusCode) return null;
                using var doc = System.Text.Json.JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
                if (!doc.RootElement.TryGetProperty("privateServerData", out var ps) || ps.ValueKind != System.Text.Json.JsonValueKind.Object) return null;
                var available = ps.TryGetProperty("isAvailable", out var a) && a.ValueKind == System.Text.Json.JsonValueKind.True;
                var price = ps.TryGetProperty("price", out var p) && p.TryGetInt64(out var priceValue) ? priceValue : -1;
                if (!available || price != 0) return null;
            }

            string? csrf = null;
            using (var req = Api(HttpMethod.Post, "https://auth.roblox.com/v2/logout", cookie))
            using (var res = await Http.SendAsync(req, ct))
            {
                res.Headers.TryGetValues("x-csrf-token", out var vals);
                csrf = vals?.FirstOrDefault();
            }
            if (string.IsNullOrEmpty(csrf)) return null;

            var payload = System.Text.Json.JsonSerializer.Serialize(new { name = "Rikorl", expectedPrice = 0, isPurchaseConfirmed = true, idempotencyKey = Guid.NewGuid().ToString() });
            using (var req = Api(HttpMethod.Post, $"https://games.roblox.com/v1/games/vip-servers/{universeId}", cookie, csrf, payload))
            using (var res = await Http.SendAsync(req, ct))
            {
                if (!res.IsSuccessStatusCode) return null;
                using var doc = System.Text.Json.JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
                var root = doc.RootElement;
                var code = root.TryGetProperty("accessCode", out var c) ? c.GetString() : null;
                if (string.IsNullOrEmpty(code)) return null;
                var vip = root.TryGetProperty("vipServerId", out var v) && v.TryGetInt64(out var vv) ? vv : 0;
                var name = root.TryGetProperty("name", out var n) ? (n.GetString() ?? "Rikorl") : "Rikorl";
                map = LoadPrivateServers(cfg);
                map[placeId] = new PrivateServerInfo { PlaceId = placeId, UniverseId = universeId, VipServerId = vip, AccessCode = code, Name = name };
                SavePrivateServers(cfg, map);
                Console.WriteLine($"[live] created private server for place {placeId} (universe {universeId})");
                return code;
            }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or IOException)
        {
            return null;
        }
        finally { ServerGate.Release(); }
    }

    // Least populated public server: fallback for games without free private servers.
    static async Task<string?> LeastPopulatedServerAsync(string cookie, long placeId, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://games.roblox.com/v1/games/{placeId}/servers/Public?sortOrder=Asc&excludeFullGames=true&limit=100");
            req.Headers.TryAddWithoutValidation("User-Agent", "Roblox/WinInet");
            req.Headers.TryAddWithoutValidation("Accept", "application/json");
            using var res = await Http.SendAsync(req, ct);
            if (!res.IsSuccessStatusCode) return null;
            using var doc = System.Text.Json.JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
            if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != System.Text.Json.JsonValueKind.Array) return null;
            string? best = null;
            var bestPlaying = int.MaxValue;
            var bestPing = double.MaxValue;
            foreach (var s in data.EnumerateArray())
            {
                if (!s.TryGetProperty("id", out var idEl) || idEl.GetString() is not { Length: > 0 } id) continue;
                var playing = s.TryGetProperty("playing", out var pl) && pl.TryGetInt32(out var pv) ? pv : 0;
                var ping = s.TryGetProperty("ping", out var pg) && pg.TryGetDouble(out var gv) ? gv : 9999;
                if (playing < bestPlaying || (playing == bestPlaying && ping < bestPing)) { best = id; bestPlaying = playing; bestPing = ping; }
            }
            return best;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException) { return null; }
    }

    static bool HasText(System.Text.Json.Nodes.JsonNode? node) =>
        node is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrEmpty(s);

    static string? Cookie(IConfiguration cfg, IHostEnvironment env)
    {
        lock (CookieGate)
        {
            if (_cookiePath is not null && _cookieValue is not null && File.Exists(_cookiePath) && File.GetLastWriteTimeUtc(_cookiePath) == _cookieStamp)
                return _cookieValue;

            string? path = cfg["RealRoblox:CookieFile"];
            var configured = cfg["RealRoblox:Cookie"];
            if (string.IsNullOrWhiteSpace(configured))
            {
                foreach (var c in new[]
                {
                    Environment.GetEnvironmentVariable("RBX_COOKIE_FILE"),
                    Environment.GetEnvironmentVariable("ROBLOX_COOKIE_FILE"),
                    Environment.GetEnvironmentVariable("Assets__CookieFile"),
                    Environment.GetEnvironmentVariable("ASSETS_COOKIE_FILE"),
                    Path.Combine(env.ContentRootPath, "render", "node", ".secrets", "alt.cookie"),
                    Path.Combine(Directory.GetCurrentDirectory(), "render", "node", ".secrets", "alt.cookie"),
                })
                {
                    if (!string.IsNullOrWhiteSpace(c) && File.Exists(c)) { path = c; break; }
                }
                if ((string.IsNullOrWhiteSpace(path) || !File.Exists(path)) && !string.IsNullOrWhiteSpace(cfg["Assets:CookieFile"]))
                    path = cfg["Assets:CookieFile"];
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
                configured = File.ReadAllText(path).Trim();
                _cookiePath = path;
            }
            else
            {
                _cookiePath = "";
            }
            if (configured.StartsWith(".ROBLOSECURITY=", StringComparison.Ordinal)) configured = configured[".ROBLOSECURITY=".Length..].Trim();
            _cookieValue = configured;
            _cookieStamp = _cookiePath.Length > 0 && File.Exists(_cookiePath) ? File.GetLastWriteTimeUtc(_cookiePath) : default;
            return _cookieValue;
        }
    }

    static readonly HashSet<string> SkipResponseHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "transfer-encoding", "connection", "keep-alive", "set-cookie", "content-length", "access-control-allow-origin",
        "access-control-allow-credentials", "access-control-expose-headers", "access-control-allow-headers", "access-control-allow-methods",
        "alt-svc", "traceparent", "tracestate", "date", "server",
    };

    // Serve the signed-in Rikorl account's avatar (DB appearance + worn items) in place of Roblox's
    // avatar-fetch, so the real Roblox web client renders the player's Rikorl avatar in game.
    static async Task<bool> TryServeRyzonAvatarAsync(HttpContext ctx, long userId, CancellationToken ct)
    {
        try
        {
            var db = ctx.RequestServices.GetRequiredService<Rbx.Api.Data.AppDb>();
            if (!await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AnyAsync(db.Users, u => u.Id == userId, ct)) return false;
            var (a, worn) = await AvatarRender.StateAsync(db, userId);
            string H(int c) => AvatarEditorApiController.HexOf(c);
            var (shirt, pants) = AvatarRender.DefaultClothing(a, worn.Select(w => w.Item));
            var dressed = new[] { (Id: shirt, Type: 11), (Id: pants, Type: 12) }.Where(d => d.Id is not null).Select(d => new { assetId = d.Id!.Value, assetTypeId = d.Type }).ToList();
            var assets = worn.Select(w => new
            {
                id = w.Item.SourceAssetId ?? w.Item.Id,
                name = w.Item.Name,
                assetType = new { id = w.Item.AssetTypeId, name = AvatarController.TypeNames.GetValueOrDefault(w.Item.AssetTypeId, "Unknown") },
                currentVersionId = 0,
            }).Concat(dressed.Select(d => new
            {
                id = d.assetId,
                name = d.assetTypeId == 11 ? "Default Shirt" : "Default Pants",
                assetType = new { id = d.assetTypeId, name = d.assetTypeId == 11 ? "Shirt" : "Pants" },
                currentVersionId = 0,
            })).ToArray();
            var payload = new
            {
                resolvedAvatarType = a.AvatarType,
                playerAvatarType = a.AvatarType,
                scales = new { height = a.Height, width = a.Width, head = a.Head, depth = a.Depth, proportion = a.Proportion, bodyType = a.BodyType },
                bodyColors = new { headColorId = a.HeadColorId, torsoColorId = a.TorsoColorId, rightArmColorId = a.RightArmColorId, leftArmColorId = a.LeftArmColorId, rightLegColorId = a.RightLegColorId, leftLegColorId = a.LeftLegColorId },
                bodyColor3s = new { headColor3 = H(a.HeadColorId), torsoColor3 = H(a.TorsoColorId), rightArmColor3 = H(a.RightArmColorId), leftArmColor3 = H(a.LeftArmColorId), rightLegColor3 = H(a.RightLegColorId), leftLegColor3 = H(a.LeftLegColorId) },
                assets,
                assetAndAssetTypeIds = worn.Select(w => new { assetId = w.Item.SourceAssetId ?? w.Item.Id, assetTypeId = w.Item.AssetTypeId }).Concat(dressed).ToArray(),
                defaultShirtApplied = shirt is not null,
                defaultPantsApplied = pants is not null,
                emotes = Array.Empty<object>(),
            };
            var json = System.Text.Json.JsonSerializer.Serialize(payload);
            Console.WriteLine($"[live] served Rikorl avatar for user {userId} ({a.AvatarType}, {worn.Count()} items)");
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentType = "application/json";
            ctx.Response.Headers.CacheControl = "no-store";
            await ctx.Response.WriteAsync(json, ct);
            return true;
        }
        catch (Exception e) when (e is not OperationCanceledException) { return false; }
    }

    public static async Task ProxyAsync(HttpContext ctx, string target)
    {
        if (!Uri.TryCreate(target, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            ctx.Response.StatusCode = 404;
            return;
        }
        var host = uri.Host.ToLowerInvariant();
        if (!HostPattern.IsMatch(host))
        {
            ctx.Response.StatusCode = 404;
            return;
        }

        var cfg = ctx.RequestServices.GetRequiredService<IConfiguration>();
        var env = ctx.RequestServices.GetRequiredService<IHostEnvironment>();
        // The live web client asks for the character appearance at avatar-fetch; answer it with the
        // signed-in Rikorl account's avatar instead of Roblox's own avatar data. Engine fetches inside the
        // worker may omit cookies, so fall back to the last Rikorl account that launched the live client.
        if (uri.AbsolutePath.Contains("avatar-fetch", StringComparison.OrdinalIgnoreCase))
        {
            var ryzonAvatarUser = long.TryParse(ctx.Request.Cookies["ryzon_av"], out var cookieUser) && cookieUser > 0 ? cookieUser : ActiveRyzonUser;
            if (ryzonAvatarUser > 0 && await TryServeRyzonAvatarAsync(ctx, ryzonAvatarUser, ctx.RequestAborted)) return;
        }
        var isCdn = host.EndsWith(".rbxcdn.com", StringComparison.Ordinal);
        var isJoin = host is "gamejoin.roblox.com" or "auth.roblox.com";

        var method = ctx.Request.Method;
        byte[]? bodyBytes = null;
        if (!HttpMethods.IsGet(method) && !HttpMethods.IsHead(method) && !HttpMethods.IsDelete(method) && !HttpMethods.IsTrace(method))
        {
            using var ms = new MemoryStream();
            await ctx.Request.Body.CopyToAsync(ms, ctx.RequestAborted);
            bodyBytes = ms.ToArray();
        }

        // Solo play: when the web client asks to join a place, route it into our own private server
        // (no other players). Games without free private servers fall back to the emptiest public server.
        if (host == "gamejoin.roblox.com" && HttpMethods.IsPost(method) && uri.AbsolutePath.StartsWith("/v1/join", StringComparison.Ordinal)
            && bodyBytes is { Length: > 0 } && cfg.GetValue("RealRoblox:Solo", true) && Cookie(cfg, env) is { Length: > 0 } soloCookie)
        {
            try
            {
                if (System.Text.Json.Nodes.JsonNode.Parse(bodyBytes) is System.Text.Json.Nodes.JsonObject node
                    && !HasText(node["accessCode"]) && !HasText(node["linkCode"]) && !HasText(node["gameId"])
                    && !(node["isTeleport"] is System.Text.Json.Nodes.JsonValue tv && tv.TryGetValue<bool>(out var tp) && tp)
                    && long.TryParse(node["placeId"]?.ToString(), out var joinPlace) && joinPlace > 0)
                {
                    var code = await EnsurePrivateServerAsync(cfg, soloCookie, joinPlace, ctx.RequestAborted);
                    if (code is not null)
                    {
                        // join-private-game is the endpoint that actually honours accessCode
                        // (/v1/join-game silently ignores it and matchmakes a public server).
                        node["placeId"] = joinPlace;
                        node["accessCode"] = code;
                        bodyBytes = Encoding.UTF8.GetBytes(node.ToJsonString());
                        uri = new Uri("https://gamejoin.roblox.com/v1/join-private-game");
                    }
                    else if (await LeastPopulatedServerAsync(soloCookie, joinPlace, ctx.RequestAborted) is { Length: > 0 } jobId)
                    {
                        node["placeId"] = joinPlace;
                        node["gameId"] = jobId;
                        bodyBytes = Encoding.UTF8.GetBytes(node.ToJsonString());
                        uri = new Uri("https://gamejoin.roblox.com/v1/join-game-instance");
                    }
                }
            }
            catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException or FormatException) { }
        }

        using var req = new HttpRequestMessage(new HttpMethod(method), uri);
        if (bodyBytes is not null)
        {
            var content = new ByteArrayContent(bodyBytes);
            if (ctx.Request.ContentType is { Length: > 0 } ct && System.Net.Http.Headers.MediaTypeHeaderValue.TryParse(ct, out var mt))
                content.Headers.ContentType = mt;
            req.Content = content;
        }
        foreach (var name in new[]
        {
            "accept", "accept-language", "range", "if-none-match", "if-modified-since", "if-range",
            "x-csrf-token", "x-requested-with", "cache-control", "pragma", "requester",
            // rbx-* / x-roblox-* / roblox-* headers (rbx-user-agent, roblox-place-id, ...) are copied once by the loop below.
        })
        {
            if (ctx.Request.Headers.TryGetValue(name, out var value) && value.Count > 0)
                req.Headers.TryAddWithoutValidation(name, (IEnumerable<string?>)value);
        }
        foreach (var h in ctx.Request.Headers)
        {
            if (h.Key.StartsWith("rbx-", StringComparison.OrdinalIgnoreCase) || h.Key.StartsWith("x-roblox-", StringComparison.OrdinalIgnoreCase) || h.Key.StartsWith("roblox-", StringComparison.OrdinalIgnoreCase))
                req.Headers.TryAddWithoutValidation(h.Key, (IEnumerable<string?>)h.Value);
        }
        // Requests coming from the web client's engine carry `rbx-user-agent`; assetdelivery (and other
        // content hosts) only authorize those when they also look like the Roblox client, so present
        // Roblox/WinInet as the User-Agent instead of the browser UA for them.
        var hasRbxUa = ctx.Request.Headers.ContainsKey("rbx-user-agent");
        var ua = isJoin || hasRbxUa ? "Roblox/WinInet" : BrowserUa;
        req.Headers.TryAddWithoutValidation("User-Agent", ua);
        if (!isCdn)
        {
            req.Headers.TryAddWithoutValidation("Origin", "https://www.roblox.com");
            req.Headers.TryAddWithoutValidation("Referer", "https://www.roblox.com/");
            if (Cookie(cfg, env) is { Length: > 0 } cookie)
                req.Headers.TryAddWithoutValidation("Cookie", ".ROBLOSECURITY=" + cookie);
        }

        HttpResponseMessage res;
        try
        {
            res = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ctx.RequestAborted);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException)
        {
            Console.Error.WriteLine($"[live] {ctx.Request.Method} {uri} -> {e.GetType().Name}: {e.Message}");
            if (!ctx.Response.HasStarted) ctx.Response.StatusCode = 502;
            try { await ctx.Response.WriteAsync("live proxy error: " + e.Message); } catch (Exception) { }
            return;
        }
        using (res)
        {
            var isJoinCall = host == "gamejoin.roblox.com";
            if (host == "gamejoin.roblox.com" && uri.AbsolutePath.StartsWith("/v1/join", StringComparison.Ordinal))
                Console.WriteLine($"[live] {uri.Host}{uri.AbsolutePath} -> {(int)res.StatusCode}");
            ctx.Response.StatusCode = (int)res.StatusCode;
            foreach (var h in res.Headers)
            {
                if (SkipResponseHeaders.Contains(h.Key)) continue;
                ctx.Response.Headers[h.Key] = h.Value.ToArray();
            }
            foreach (var h in res.Content.Headers)
            {
                if (SkipResponseHeaders.Contains(h.Key)) continue;
                ctx.Response.Headers[h.Key] = h.Value.ToArray();
            }
            var declaredLength = res.Content.Headers.ContentLength;
            if (isJoinCall)
            {
                // Join responses are small; buffer them so they are forwarded with an exact Content-Length.
                var body = await res.Content.ReadAsByteArrayAsync(ctx.RequestAborted);
                if (res.StatusCode is not HttpStatusCode.NoContent and not HttpStatusCode.NotModified)
                {
                    ctx.Response.ContentLength = body.Length;
                    ctx.Response.Headers.CacheControl = "no-store";
                    if (!HttpMethods.IsHead(ctx.Request.Method)) await ctx.Response.Body.WriteAsync(body, ctx.RequestAborted);
                }
                return;
            }
            if (declaredLength is long length && !ctx.Response.Headers.ContainsKey("Content-Encoding") && res.StatusCode is not HttpStatusCode.NoContent and not HttpStatusCode.NotModified)
                ctx.Response.ContentLength = length;
            ctx.Response.Headers.CacheControl = "no-store";
            if (HttpMethods.IsHead(ctx.Request.Method)) return;
            try
            {
                await using var stream = await res.Content.ReadAsStreamAsync(ctx.RequestAborted);
                await stream.CopyToAsync(ctx.Response.Body, 81920, ctx.RequestAborted);
            }
            catch (Exception e) when (e is OperationCanceledException or IOException or HttpRequestException)
            {
            }
        }
    }
}
