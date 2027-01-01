using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Site;








[ApiController]
public partial class LandingAssetsController(IConfiguration cfg, IHttpClientFactory http, ILogger<LandingAssetsController> log, AppDb db, Rbx.Api.Infrastructure.CreatorStore store) : ControllerBase
{
    string Root => Path.Combine(cfg["Pages:Root"] ?? Path.Combine(AppContext.BaseDirectory, "pages"), "landing-assets");

    static long? Id(HttpRequest r) =>
        long.TryParse(r.Query.FirstOrDefault(q => q.Key.Equals("id", StringComparison.OrdinalIgnoreCase)).Value.ToString(), out var v) && v > 0 ? v : null;

    [HttpGet("/_h/assetdelivery/v1/asset")]
    public async Task<IActionResult> V1()
    {
        if (Id(Request) is not { } id) return BadRequest(new { errors = new[] { new { code = 0, message = "Invalid asset id." } } });
        var dir = Path.Combine(Root, id.ToString());
        var img = Directory.Exists(dir) ? Directory.GetFiles(dir, "image.*").FirstOrDefault() : null;
        if (img is not null) return Redirect($"/landing-assets/{id}/{Path.GetFileName(img)}");
        if (System.IO.File.Exists(CreatorUploadController.FileOf(store, id)))
            return Redirect(Own($"uploaded-assets/{id}") + (HasPlayerForm(id, Form().GetValueOrDefault("assetResolutionMode")) ? "?form=mpha" : ""));
        
        
        if (await LocationOf(id) is not null) return Redirect(Own($"asset-content/{id}") + Options());
        return NotFound(new { errors = new[] { new { code = 404, message = "Request asset was not found" } } });
    }

    
    string Own(string path) => cfg["Site:Domain"] is { Length: > 0 } domain && Request.Host.Host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase)
        ? $"https://{Request.Host}/{path}" : $"{Request.Scheme}://{Request.Host}/_h/assetdelivery/{path}";

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string Url, DateTime Until)> Locations = new();

    
    
    static readonly string[] Forms = ["serverPlaceId", "scriptInsert", "clientInsert", "assetResolutionMode", "expectedAssetType",
        "contentRepresentationPriorityList", "doNotFallbackToBaselineRepresentation"];

    Dictionary<string, string> Form() => Forms.Select(name => (name, value: Request.Query.FirstOrDefault(q => q.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value.ToString()))
        .Where(x => x.value.Length is > 0 and <= 600 && x.value.All(c => char.IsAsciiLetterOrDigit(c) || c is '+' or '/' or '=')).ToDictionary(x => x.name, x => x.value);

    string Options() => Form() is { Count: > 0 } form ? "?" + string.Join("&", form.Select(x => x.Key + "=" + Uri.EscapeDataString(x.Value))) : "";

    async Task<string?> LocationOf(long id)
    {
        var key = id + Options();
        if (Locations.TryGetValue(key, out var known) && known.Until > DateTime.UtcNow) return known.Url;
        var item = new Dictionary<string, object> { ["requestId"] = "v1", ["assetId"] = id };
        foreach (var (name, value) in Form())
        {
            if (name == "expectedAssetType") item["assetType"] = value;
            else if (name == "serverPlaceId") item[name] = long.TryParse(value, out var place) ? place : 0;
            else if (name == "doNotFallbackToBaselineRepresentation") item[name] = value is "1" or "true";
            else if (name is "scriptInsert" or "clientInsert") item[name] = value is "1" or "true" ? "true" : "false";
            else item[name] = value;
        }
        var found = await FromRoblox([JsonSerializer.SerializeToElement(item)]);
        if (!found.TryGetValue("v1", out var answer) || !answer.TryGetProperty("location", out var location)) return null;
        if (Locations.Count > 5000) Locations.Clear();
        Locations[key] = (location.GetString()!, DateTime.UtcNow.AddMinutes(10));
        return location.GetString();
    }

    
    [HttpGet("/_h/assetdelivery/v2/assetId/{id:long}")]
    public async Task<IActionResult> V2ById(long id)
    {
        var path = System.IO.File.Exists(CreatorUploadController.FileOf(store, id)) ? $"uploaded-assets/{id}"
            : await LocationOf(id) is not null ? $"asset-content/{id}" : null;
        if (path is null) return NotFound(new { errors = new[] { new { code = 404, message = "Request asset was not found" } } });
        return Ok(new { locations = new[] { new { assetFormat = "source", location = Own(path) } }, requestId = Guid.NewGuid().ToString("N") });
    }

    [HttpGet("/_h/assetdelivery/asset-content/{id:long}")]
    public async Task<IActionResult> AssetContent(long id)
    {
        if (await LocationOf(id) is not { } location || await Download(location) is not { } bytes) return NotFound();
        Response.Headers.CacheControl = "public, max-age=3600";
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(bytes, "application/octet-stream");
    }

    const int MaxAsset = 40 * 1024 * 1024;

    
    
    async Task<byte[]?> Download(string location)
    {
        if (!Uri.TryCreate(location, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps || !url.Host.EndsWith(".rbxcdn.com")) return null;
        try
        {
            var client = http.CreateClient("cdn"); client.Timeout = TimeSpan.FromSeconds(30); client.MaxResponseContentBufferSize = MaxAsset;
            var bytes = await client.GetByteArrayAsync(url);
            if (bytes.Length < 2 || bytes[0] != 0x1f || bytes[1] != 0x8b) return bytes;
            using var unpacked = new MemoryStream();
            using (var gzip = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress))
            {
                var buffer = new byte[81920]; int read;
                while ((read = await gzip.ReadAsync(buffer)) > 0)
                {
                    unpacked.Write(buffer, 0, read);
                    if (unpacked.Length > MaxAsset) return null;
                }
            }
            return unpacked.ToArray();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidDataException) { log.LogWarning("asset content: {Error}", e.Message); return null; }
    }

    
    async Task<Dictionary<string, JsonElement>> FromRoblox(List<JsonElement> items)
    {
        var result = new Dictionary<string, JsonElement>();
        if (items.Count == 0 || !cfg.GetValue("Assets:RobloxFallback", false)) return result;
        items = await AsRobloxIds(items);
        try
        {
            var client = http.CreateClient("cdn"); client.Timeout = TimeSpan.FromSeconds(15);
            using var request = new HttpRequestMessage(HttpMethod.Post, "https://assetdelivery.roblox.com/v1/assets/batch") { Content = JsonContent.Create(items) };
            request.Headers.UserAgent.ParseAdd("Roblox/WinInet");
            using var response = await client.SendAsync(request);
            if (!response.IsSuccessStatusCode) { log.LogWarning("asset batch: {Status}", (int)response.StatusCode); return result; }
            foreach (var answer in (await response.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray())
                if (answer.TryGetProperty("requestId", out var r)) result[r.ToString()] = answer.Clone();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException) { log.LogWarning("asset batch: {Error}", e.Message); }
        return result;
    }

    
    
    async Task<List<JsonElement>> AsRobloxIds(List<JsonElement> items)
    {
        long? IdOf(JsonElement item) => item.TryGetProperty("assetId", out var a) ? JsonIds.Id(a) : null;
        var ids = items.Select(IdOf).OfType<long>().Distinct().ToList();
        var sources = await db.CatalogItems.AsNoTracking().Where(i => ids.Contains(i.Id) && i.SourceAssetId != null)
            .ToDictionaryAsync(i => i.Id, i => i.SourceAssetId!.Value);
        
        
        foreach (var id in ids)
            if (!sources.ContainsKey(id) && cfg.GetValue<long?>($"Assets:Substitutes:{id}") is { } instead) sources[id] = instead;
        if (sources.Count == 0) return items;
        return items.Select(item =>
        {
            if (IdOf(item) is not long id || !sources.TryGetValue(id, out var source)) return item;
            var copy = JsonNode.Parse(item.GetRawText())!.AsObject();
            foreach (var key in copy.Select(p => p.Key).Where(k => k.Equals("assetId", StringComparison.OrdinalIgnoreCase)).ToList()) copy[key] = source;
            return JsonSerializer.SerializeToElement(copy);
        }).ToList();
    }

    
    
    [HttpPost("/_h/assetdelivery/v1/assets/batch")]
    public async Task<IActionResult> Batch([FromBody] JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Array || body.GetArrayLength() > 256)
            return BadRequest(new { errors = new[] { new { code = 0, message = "Invalid batch request." } } });
        var upstream = await FromRoblox(body.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.Object
            && item.TryGetProperty("requestId", out _) && item.TryGetProperty("assetId", out var a) && JsonIds.Id(a) is long n && n > 0
            && !Directory.Exists(Path.Combine(Root, n.ToString())) && !System.IO.File.Exists(CreatorUploadController.FileOf(store, n))).ToList());
        return Ok(body.EnumerateArray().Select(item =>
        {
            var isObject = item.ValueKind == JsonValueKind.Object;
            var requestId = isObject && item.TryGetProperty("requestId", out var r) ? r.ToString() : null;
            long? id = isObject && item.TryGetProperty("assetId", out var a) ? JsonIds.Id(a) : null;
            var dir = id is > 0 ? Path.Combine(Root, id.Value.ToString()) : null;
            var img = dir is not null && Directory.Exists(dir) ? Directory.GetFiles(dir, "image.*").FirstOrDefault() : null;
            if (img is null && id is > 0 && System.IO.File.Exists(CreatorUploadController.FileOf(store, id.Value)))
            {
                var mode = item.TryGetProperty("assetResolutionMode", out var m) ? m.ToString() : null;
                return new { requestId, location = $"https://{Request.Host}/uploaded-assets/{id}{(HasPlayerForm(id.Value, mode) ? "?form=mpha" : "")}", isArchived = false };
            }
            if (img is null && requestId is not null && upstream.TryGetValue(requestId, out var answer)) return (object)answer;
            return img is null
                ? (object)new { requestId, errors = new[] { new { code = 404, message = "Request asset was not found" } } }
                : new { requestId, location = $"https://{Request.Host}/landing-assets/{id}/{Path.GetFileName(img)}", isArchived = false };
        }).ToList());
    }

    [HttpGet("/_h/assetdelivery/v2/asset")]
    [HttpGet("/_h/assetdelivery.robloxlabs.com/v2/asset")]
    public IActionResult V2()
    {
        if (Id(Request) is not { } id) return BadRequest(new { errors = new[] { new { code = 0, message = "Invalid asset id." } } });
        var dir = Path.Combine(Root, id.ToString());
        string? file = System.IO.File.Exists(Path.Combine(dir, "master.m3u8")) ? "master.m3u8"
            : Directory.Exists(dir) ? Directory.GetFiles(dir, "image.*").Select(Path.GetFileName).FirstOrDefault() : null;
        if (file is null) return NotFound(new { errors = new[] { new { code = 404, message = "Request asset was not found" } } });
        var loc = $"{Request.Scheme}://{Request.Host}/landing-assets/{id}/{file}";
        return Ok(new { locations = new[] { new { assetFormat = "source", location = loc } }, requestId = Guid.NewGuid().ToString("N") });
    }

    
    
    string PlayerForm(long id) => CreatorUploadController.FileOf(store, id) + ".mpha";
    bool HasPlayerForm(long id, string? mode) => string.Equals(mode, "MPHA", StringComparison.OrdinalIgnoreCase) && System.IO.File.Exists(PlayerForm(id));

    
    [HttpGet("/uploaded-assets/{id:long}")]
    [HttpGet("/_h/{service}/uploaded-assets/{id:long}")]
    public IActionResult Uploaded(long id, [FromQuery] string? form = null)
    {
        var f = form == "mpha" && HasPlayerForm(id, "MPHA") ? PlayerForm(id) : CreatorUploadController.FileOf(store, id);
        if (!System.IO.File.Exists(f)) return NotFound();
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.AccessControlAllowOrigin = "*";
        return PhysicalFile(f, "application/octet-stream", enableRangeProcessing: true);
    }

    [HttpGet("/landing-assets/{id:long}/{**path}")]
    public IActionResult File(long id, string path)
    {
        if (!SafePath().IsMatch(path)) return NotFound();
        var f = Path.Combine(Root, id.ToString(), path);
        if (!System.IO.File.Exists(f)) return NotFound();
        var type = path.EndsWith(".m3u8") ? "application/vnd.apple.mpegurl" : path.EndsWith(".webm") ? "video/webm"
            : new FileExtensionContentTypeProvider().TryGetContentType(f, out var ct) ? ct : "application/octet-stream";
        Response.Headers.CacheControl = "public, max-age=86400";
        Response.Headers.AccessControlAllowOrigin = "*";
        return PhysicalFile(f, type, enableRangeProcessing: true);
    }

    
    [GeneratedRegex(@"^(?:\w+/)?\w[\w-]*\.(?:m3u8|webm|png|jpg|webp)$")]
    private static partial Regex SafePath();
}
