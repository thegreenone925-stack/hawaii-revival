using System.Net;
using Microsoft.AspNetCore.Mvc;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

// Roblox asset delivery for the Rikorl game client: /webclient/asset/{assetId}
// Fetches from Roblox's official assetdelivery endpoint with the project's configured account cookie
// (the same account used for avatar rendering), using the engine identity headers Roblox requires.
// Responses are cached on disk; nothing is bypassed - assets the account may not access stay 403.
[ApiController]
public class GameAssetController(IConfiguration cfg, IHostEnvironment env) : ControllerBase
{
    static readonly HttpClient Http = Create();
    static readonly Dictionary<long, (byte[] Bytes, string Type, string Ext)> Mem = new();
    static readonly object Gate = new();

    static HttpClient Create()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression = DecompressionMethods.None,
            UseCookies = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectTimeout = TimeSpan.FromSeconds(15),
        };
        return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(90) };
    }

    static string? Cookie(IConfiguration cfg, IHostEnvironment env)
    {
        var path = cfg["RealRoblox:CookieFile"] ?? cfg["Assets:CookieFile"];
        if (string.IsNullOrWhiteSpace(path) || !System.IO.File.Exists(path))
        {
            foreach (var c in new[]
            {
                Path.Combine(env.ContentRootPath, "render", "node", ".secrets", "alt.cookie"),
                Path.Combine(Directory.GetCurrentDirectory(), "render", "node", ".secrets", "alt.cookie"),
            }) { if (System.IO.File.Exists(c)) { path = c; break; } }
        }
        if (string.IsNullOrWhiteSpace(path) || !System.IO.File.Exists(path)) return null;
        var value = System.IO.File.ReadAllText(path).Trim();
        const string prefix = ".ROBLOSECURITY=";
        if (value.StartsWith(prefix, StringComparison.Ordinal)) value = value[prefix.Length..].Trim();
        return value.Length == 0 ? null : value;
    }

    static string CacheDir(IConfiguration cfg)
    {
        var dir = cfg["RealRoblox:AssetCacheDir"];
        if (!string.IsNullOrWhiteSpace(dir)) return dir;
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ryzon-local", "game-asset-cache");
    }

    static byte[] Decompress(byte[] data, string encoding)
    {
        try
        {
            using var input = new MemoryStream(data);
            Stream? zip = encoding switch
            {
                "br" => new System.IO.Compression.BrotliStream(input, System.IO.Compression.CompressionMode.Decompress),
                "gzip" or "x-gzip" => new System.IO.Compression.GZipStream(input, System.IO.Compression.CompressionMode.Decompress),
                "deflate" => new System.IO.Compression.ZLibStream(input, System.IO.Compression.CompressionMode.Decompress),
                _ => null,
            };
            if (zip is null) return data;
            using (zip)
            {
                using var output = new MemoryStream();
                zip.CopyTo(output);
                return output.ToArray();
            }
        }
        catch (Exception e) when (e is InvalidDataException or IOException) { return data; }
    }

    static (string Type, string Ext) Describe(byte[] bytes)
    {
        if (bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47) return ("image/png", ".png");
        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF) return ("image/jpeg", ".jpg");
        if (bytes.Length >= 12 && bytes[0] == (byte)'O' && bytes[1] == (byte)'g' && bytes[2] == (byte)'g' && bytes[3] == (byte)'S') return ("audio/ogg", ".ogg");
        if (bytes.Length >= 4 && bytes[0] == (byte)'R' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'F') return ("audio/wav", ".wav");
        if (bytes.Length >= 4 && bytes[0] == 0x1B && bytes[1] == (byte)'L' && bytes[2] == (byte)'u' && bytes[3] == (byte)'a') return ("application/octet-stream", ".luac");
        if (bytes.Length >= 13 && System.Text.Encoding.ASCII.GetString(bytes, 0, 13).StartsWith("version ", StringComparison.Ordinal)) return ("application/octet-stream", ".mesh");
        if (bytes.Length >= 4 && bytes[0] == (byte)'<' && (bytes[1] == (byte)'r' || bytes[1] == (byte)'R')) return ("application/xml", ".rbxmx");
        if (bytes.Length >= 8 && bytes[0] == 0x3C && bytes[1] == 0x72 && bytes[2] == 0x6F) return ("application/octet-stream", ".rbxm");
        return ("application/octet-stream", ".bin");
    }

    async Task<(byte[] Bytes, string Type, string Ext)?> FetchAsync(long id, string? placeId, CancellationToken ct)
    {
        var cookie = Cookie(cfg, env);
        var attempts = new List<(bool Auth, bool EngineHeaders)> { (cookie is not null, true), (false, false) };
        foreach (var (auth, engine) in attempts)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://assetdelivery.roblox.com/v1/asset?id={id}");
            if (auth)
            {
                req.Headers.TryAddWithoutValidation("Cookie", ".ROBLOSECURITY=" + cookie);
                req.Headers.TryAddWithoutValidation("User-Agent", "Roblox/WinInet");
                req.Headers.TryAddWithoutValidation("rbx-user-agent", "Roblox/Web Windows Desktop (16384MB; 1280x800; 96x96; 1280x800; ; Windows 19.0.0) Browser/Edg/159.0.4402.72 RobloxApp/0.751.11.7511593 (GlobalDist; RobloxDirectDownload)");
                if (!string.IsNullOrWhiteSpace(placeId)) req.Headers.TryAddWithoutValidation("roblox-place-id", placeId);
            }
            else
            {
                req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
            }
            try
            {
                using var res = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
                if (!res.IsSuccessStatusCode) continue;
                var bytes = await res.Content.ReadAsByteArrayAsync(ct);
                // Roblox's edge may return compressed payloads (br/gzip) even when no Accept-Encoding was sent;
                // AutomaticDecompression is disabled, so decode them here before sniffing/serving.
                var encoding = res.Content.Headers.ContentEncoding.FirstOrDefault()?.ToLowerInvariant();
                if (!string.IsNullOrEmpty(encoding)) bytes = Decompress(bytes, encoding);
                if (bytes.Length == 0 || bytes.Length > 32 * 1024 * 1024) continue;
                var (type, ext) = Describe(bytes);
                var ctHeader = res.Content.Headers.ContentType?.MediaType;
                if (!string.IsNullOrEmpty(ctHeader) && ctHeader.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) { type = ctHeader; ext = type == "image/jpeg" ? ".jpg" : type == "image/png" ? ".png" : ext; }
                return (bytes, type, ext);
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException) { }
        }
        return null;
    }

    [HttpGet("/webclient/asset/{id:long}")]
    public async Task<IActionResult> Get(long id, [FromQuery] string? placeId = null)
    {
        if (id <= 0) return NotFound();
        if (HttpContext.CurrentUserOrNull() is null) return Unauthorized();

        lock (Gate)
        {
            if (Mem.TryGetValue(id, out var hit))
            {
                Response.Headers.CacheControl = "private, max-age=86400";
                return File(hit.Bytes, hit.Type);
            }
        }

        var dir = CacheDir(cfg);
        var index = Path.Combine(dir, id.ToString());
        if (System.IO.File.Exists(index + ".bin") && System.IO.File.Exists(index + ".meta"))
        {
            var meta = System.IO.File.ReadAllText(index + ".meta").Split('\n');
            var bytes = await System.IO.File.ReadAllBytesAsync(index + ".bin", HttpContext.RequestAborted);
            var type = meta.Length > 0 && meta[0].Length > 0 ? meta[0] : "application/octet-stream";
            lock (Gate) Mem[id] = (bytes, type, meta.Length > 1 ? meta[1] : ".bin");
            Response.Headers.CacheControl = "private, max-age=86400";
            return File(bytes, type);
        }

        var fetched = await FetchAsync(id, placeId, HttpContext.RequestAborted);
        if (fetched is not { } asset) return StatusCode(404, "asset unavailable for this account");
        try
        {
            Directory.CreateDirectory(dir);
            await System.IO.File.WriteAllBytesAsync(index + ".bin", asset.Bytes, HttpContext.RequestAborted);
            await System.IO.File.WriteAllTextAsync(index + ".meta", asset.Type + "\n" + asset.Ext, HttpContext.RequestAborted);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        lock (Gate) Mem[id] = asset;
        Response.Headers.CacheControl = "private, max-age=86400";
        return File(asset.Bytes, asset.Type);
    }
}
