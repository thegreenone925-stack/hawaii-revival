using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;

namespace Rbx.Api.Site;





[ApiController]
public class CdnController(IHttpClientFactory http, IConfiguration cfg, ILogger<CdnController> log) : ControllerBase
{
    static readonly HashSet<string> Hosts = ["js", "css", "static", "images"];
    
    static readonly HashSet<string> RobloxStaticHosts = ["www-assets", "cms-media"];

    [HttpGet("/cdn/{h}/{**path}")]
    public async Task<IActionResult> Get(string h, string path)
    {
        if (!SafePath(path)) return NotFound();
        if (RobloxStaticHosts.Contains(h)) return await Serve(h, path, $"https://{h}.roblox.com/{path}{Request.QueryString}");
        if (!Hosts.Contains(h)) return NotFound();
        return await Serve(h, path, $"https://{h}.rbxcdn.com/{path}{Request.QueryString}");
    }

    
    [HttpGet("/js/{**path}")]
    public Task<IActionResult> OwnJs(string path) => OwnStatic("js", path);
    [HttpGet("/css/{**path}")]
    public Task<IActionResult> OwnCss(string path) => OwnStatic("css", path);
    [HttpGet("/worker-resources/{**path}")]
    public Task<IActionResult> OwnWorkers(string path) => OwnStatic("worker-resources", path);

    
    [HttpGet("/images/{**path}")]
    public Task<IActionResult> StaticImages(string path) =>
        !SafePath(path) ? Task.FromResult<IActionResult>(NotFound()) : Serve("static", "images/" + path, $"https://static.rbxcdn.com/images/{path}");

    async Task<IActionResult> OwnStatic(string area, string path)
    {
        if (!SafePath(path)) return NotFound();
        return await Serve("www", area + "/" + path, $"https://www.roblox.com/{area}/{path}{Request.QueryString}");
    }

    static bool SafePath(string path) =>
        path.Length > 0 && path[0] is not ('/' or '\\') && !path.Contains('\\') && !path.Contains('\0')
        && !path.Split('/').Any(seg => seg is ".." or ".");


    async Task<IActionResult> Serve(string h, string path, string upstream)
    {
        var dir = cfg["Pages:CacheDir"] ?? Path.Combine(cfg["Pages:Root"] ?? AppContext.BaseDirectory, "cache");
        
        var query = string.Join("&", Request.Query.SelectMany(kv => kv.Value.Select(v => kv.Key + "=" + v)).Where(x => !x.StartsWith("v=")));
        var suffix = query.Length > 0 ? "?" + query : "";
        
        
        var qs = Request.QueryString.ToString();
        if (qs.Length > 0) upstream = upstream.Replace(qs, suffix);
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(h + "/" + path + suffix)));
        var body = Path.Combine(dir, key + ".bin"); var meta = Path.Combine(dir, key + ".type");
        if (!System.IO.File.Exists(body))
        {
            Directory.CreateDirectory(dir);
            using var res = await http.CreateClient("cdn").GetAsync(upstream);
            if (!res.IsSuccessStatusCode)
            {   
                var archiveRoot = Path.GetFullPath(Path.Combine(cfg["Pages:Root"] ?? AppContext.BaseDirectory, "archived-static", h));
                var archived = Path.GetFullPath(Path.Combine(archiveRoot, path));
                if (archived.StartsWith(archiveRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal) && System.IO.File.Exists(archived))
                {
                    new Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider().TryGetContentType(archived, out var ct);
                    ct ??= "application/octet-stream";
                    if (!SiteRewrite.IsText(ct)) return PhysicalFile(archived, ct);
                    
                    var text = SiteRewrite.Text(await System.IO.File.ReadAllTextAsync(archived));
                    Response.Headers.CacheControl = "no-cache";
                    return Content(text, ct);
                }
                log.LogWarning("cdn {H}/{P} -> {S}", h, path, (int)res.StatusCode); return StatusCode((int)res.StatusCode);
            }
            var type = res.Content.Headers.ContentType?.ToString() ?? "application/octet-stream";
            var bytes = await res.Content.ReadAsByteArrayAsync();
            if (SiteRewrite.IsText(type)) bytes = Encoding.UTF8.GetBytes(SiteRewrite.Text(Encoding.UTF8.GetString(bytes)));
            await System.IO.File.WriteAllBytesAsync(body + ".tmp", bytes); System.IO.File.Move(body + ".tmp", body, true);
            await System.IO.File.WriteAllTextAsync(meta, type);
        }
        var ctype = await System.IO.File.ReadAllTextAsync(meta);
        
        if (SiteRewrite.IsText(ctype))
        {
            var etag = "\"" + Convert.ToHexString(SHA256.HashData(await System.IO.File.ReadAllBytesAsync(body)))[..32] + "\"";
            Response.Headers.ETag = etag;
            Response.Headers.CacheControl = "no-cache";
            Response.Headers["CDN-Cache-Control"] = "no-store"; 
            if (Request.Headers.IfNoneMatch.ToString() == etag) return StatusCode(StatusCodes.Status304NotModified);
        }
        else Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        return PhysicalFile(body, ctype);
    }
}
