using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

             
                                                                                                                                        
                                                                                                                   
              
[ApiController]
public partial class UgcController(AppDb db, IConfiguration config, IHttpClientFactory http) : ControllerBase
{
    const long MaxFile = 5 * 1024 * 1024;

                                                                    
    internal static readonly Dictionary<string, int> TypeIds = new()
    {
        ["Hat"] = 8, ["Gear"] = 19, ["HairAccessory"] = 41, ["FaceAccessory"] = 42, ["NeckAccessory"] = 43, ["ShoulderAccessory"] = 44,
        ["FrontAccessory"] = 45, ["BackAccessory"] = 46, ["WaistAccessory"] = 47, ["TShirtAccessory"] = 64, ["ShirtAccessory"] = 65,
        ["PantsAccessory"] = 66, ["JacketAccessory"] = 67, ["SweaterAccessory"] = 68, ["ShortsAccessory"] = 69, ["DressSkirtAccessory"] = 72,
        ["EyebrowAccessory"] = 76, ["EyelashAccessory"] = 77,
    };

    internal static string UgcDir(IConfiguration config) =>
        Path.Combine(Path.GetFullPath(config["Uploads:Dir"] ?? Path.Combine(AppContext.BaseDirectory, "uploads")), "ugc");

                                                                                                                                 
    internal const long SubmissionFee = 250;

                                                                                                         

    async Task<object> ApproveAccessory(UgcSubmission sub)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var admin = await db.Users.FirstAsync(x => x.Id == sub.UserId);
        if (!admin.IsAdmin) throw ApiException.Forbidden(10, "Only admins can upload accessories.");

        var item = new CatalogItem
        {
            AssetTypeId = sub.AssetTypeId, Name = sub.Name, Description = sub.Description,
            CreatorType = CreatorType.User, CreatorTargetId = admin.Id, Source = RowSource.User,
            SourceAssetId = sub.SourceAssetId, IsForSale = false
        };
        db.CatalogItems.Add(item);
        await db.SaveChangesAsync();
        db.UserAssets.Add(new UserAsset { UserId = admin.Id, CatalogItemId = item.Id, Acquisition = AcquisitionKind.CreatorCopy });
        sub.CatalogItemId = item.Id;
        sub.Status = ReviewStatus.Approved;
        sub.ReviewedByUserId = admin.Id;
        sub.ReviewedAt = DateTime.UtcNow;
        db.UgcSubmissions.Add(sub);
        await db.SaveChangesAsync();
        db.AdminAudit.Add(new AdminAuditEntry
        {
            AdminUserId = admin.Id, Action = "ugc-auto-approve", TargetType = "UgcSubmission",
            TargetId = sub.Id, Details = sub.Name
        });
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return new { id = sub.Id, status = "Approved", itemId = item.Id };
    }
    async Task<User> Whitelisted()
    {
        var me = HttpContext.RequireUser();
        var u = await db.Users.AsNoTracking().FirstAsync(x => x.Id == me.Id);
        if (!u.IsAdmin) throw ApiException.Forbidden(10, "Only admins can upload accessories.");
        return u;
    }

    [HttpGet("/_h/create-api/ugc/status")]
    public async Task<object> Status()
    {
        var me = HttpContext.RequireUser();
        var u = await db.Users.AsNoTracking().FirstAsync(x => x.Id == me.Id);
        var mine = await db.UgcSubmissions.AsNoTracking().Where(s => s.UserId == me.Id).OrderByDescending(s => s.Id).Take(50).ToListAsync();
        return new
        {
            whitelisted = u.IsAdmin, backgroundAllowed = u.IsAdmin,
            types = TypeIds.Keys, fee = u.IsAdmin ? 0 : SubmissionFee, robux = u.Robux,
            submissions = mine.Select(s => new { id = s.Id, previewUrl = s.SourceAssetId.HasValue ? $"/_h/create-api/ugc/{s.Id}/preview" : null, name = s.Name, method = s.Method, assetType = TypeIds.FirstOrDefault(t => t.Value == s.AssetTypeId).Key, status = s.Status.ToString(), reason = s.Reason, createdAt = s.CreatedAt, itemId = s.CatalogItemId }),
        };
    }

    [HttpGet("/_h/create-api/ugc/{id:long}/preview")]
    public async Task<IActionResult> Preview(long id)
    {
        var me = HttpContext.RequireUser();
        var source = await db.UgcSubmissions.AsNoTracking()
            .Where(s => s.Id == id && s.UserId == me.Id)
            .Select(s => s.SourceAssetId).FirstOrDefaultAsync();
        if (source is not > 0) return NotFound();
        var url = await LocalThumbs.RobloxAssetAsync(http, source.Value, 420);
        return url is null ? NotFound() : Redirect(url);
    }

    public class FetchRequest { public string Link { get; set; } = ""; public string? Name { get; set; } public string? Description { get; set; } }

    [GeneratedRegex(@"(?:catalog|library|bundles)/(\d+)|[?&]id=(\d+)|^\s*(\d+)\s*$")]
    private static partial Regex ItemId();

    [HttpPost("/_h/create-api/ugc/fetch")]
    public async Task<object> Fetch([FromBody] FetchRequest body)
    {
        var u = await Whitelisted();
        var m = ItemId().Match(body.Link ?? "");
        var id = m.Success && long.TryParse(m.Groups.Cast<System.Text.RegularExpressions.Group>().Skip(1).First(g => g.Success).Value, out var parsed) ? parsed : 0;
        if (id <= 0) throw ApiException.BadRequest(1, "Enter a Roblox item link or id.");
        if (Uri.TryCreate(body.Link, UriKind.Absolute, out var uri) && uri.Scheme == "https" &&
            (uri.Host == "roblox.com" || uri.Host == "www.roblox.com") &&
            Regex.IsMatch(uri.AbsolutePath, $@"^/(?:[a-z]{{2}}(?:-[a-z]{{2}})?/)?bundles/{id}(/|$)", RegexOptions.IgnoreCase))
            return await ImportBundle(u,id,body);
        if (await db.UgcSubmissions.AnyAsync(s => s.SourceAssetId == id && s.Status != ReviewStatus.Rejected)) throw ApiException.Conflict(2, "That item was already submitted.");
        if (await db.CatalogItems.AnyAsync(i => i.ItemType == ItemType.Asset && i.SourceAssetId == id)) throw ApiException.Conflict(3, "That item is already on the site.");
        JsonElement d;
        try
        {
            using var res = await http.CreateClient().GetAsync($"https://economy.roblox.com/v2/assets/{id}/details");
            if (!res.IsSuccessStatusCode) throw ApiException.NotFound("Roblox has no item with that id.");
            d = JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement.Clone();
        }
        catch (HttpRequestException) { throw ApiException.BadRequest(4, "Could not reach Roblox. Try again in a moment."); }
        if (!d.TryGetProperty("Creator", out var creator) || creator.ValueKind != JsonValueKind.Object ||
            !creator.TryGetProperty("Id", out var ci) || !long.TryParse(ci.ToString(), out var creatorId) || creatorId <= 0)
            throw ApiException.BadRequest(5, "The asset creator could not be verified. Check the item link and try again.");
        var typeId = d.TryGetProperty("AssetTypeId", out var t) ? t.GetInt32() : 0;
        if (!TypeIds.ContainsValue(typeId)) throw ApiException.BadRequest(6, "Only avatar accessories can be submitted.");
        var name = (string.IsNullOrWhiteSpace(body.Name) ? d.GetProperty("Name").GetString() : body.Name)!.Trim();
        var sub = new UgcSubmission
        {
            UserId = u.Id, Method = "Link", SourceAssetId = id, AssetTypeId = typeId, Name = name[..Math.Min(60, name.Length)],
            Description = (body.Description ?? (d.TryGetProperty("Description", out var ds) ? ds.GetString() : "") ?? "").Trim(),
            TemplateJson = JsonSerializer.Serialize(new { assetIds = new[] { id }, creator = creatorId }),
        };
        return await ApproveAccessory(sub);
    }

    [GeneratedRegex(@"(?:rbxassetid://|asset/\?id=|assetId=)(\d{4,})")]
    private static partial Regex AssetRef();

    [HttpPost("/_h/create-api/ugc/upload")]
    [RequestSizeLimit(MaxFile + 65536)]
    public async Task<object> Upload([FromForm] IFormFile file, [FromForm] string name, [FromForm] string? description, [FromForm] string assetType)
    {
        var u = await Whitelisted();
        if (!TypeIds.TryGetValue(assetType ?? "", out var typeId)) throw ApiException.BadRequest(6, "Choose an accessory type.");
        name = (name ?? "").Trim();
        if (name.Length is < 1 or > 60) throw ApiException.BadRequest(2, "The name must be 1-60 characters.");
        if (file is null || file.Length == 0 || file.Length > MaxFile) throw ApiException.BadRequest(7, "Upload a .rbxm file up to 5 MB.");
        if (!file.FileName.EndsWith(".rbxm", StringComparison.OrdinalIgnoreCase)) throw ApiException.BadRequest(8, "The file must be a .rbxm.");
        byte[] bytes;
        using (var ms = new MemoryStream()) { await file.CopyToAsync(ms); bytes = ms.ToArray(); }
                                                                                         
        var header = System.Text.Encoding.ASCII.GetString(bytes, 0, Math.Min(8, bytes.Length));
        if (header != "<roblox!" || bytes.Length < 32) throw ApiException.BadRequest(9, "That is not a valid .rbxm model.");
        var text = System.Text.Encoding.Latin1.GetString(bytes);
        var ids = AssetRef().Matches(text).Select(x => long.Parse(x.Groups[1].Value)).Distinct().Take(20).ToArray();
        var dir = UgcDir(config); Directory.CreateDirectory(dir);
        var stored = Guid.NewGuid().ToString("N") + ".rbxm";
        await System.IO.File.WriteAllBytesAsync(Path.Combine(dir, stored), bytes);
        var sub = new UgcSubmission
        {
            UserId = u.Id, Method = "File", AssetTypeId = typeId, Name = name, Description = (description ?? "").Trim(), FileName = stored,
            TemplateJson = JsonSerializer.Serialize(new { assetIds = ids, size = bytes.Length }),
        };
        return await ApproveAccessory(sub);
    }
}
