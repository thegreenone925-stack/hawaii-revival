using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Site;






public class AvatarRender(IHttpClientFactory http, IConfiguration cfg, ILogger<AvatarRender> log)
{
    string Base => (cfg["Render:Url"] ?? "http://127.0.0.1:5098").TrimEnd('/');

    public static async Task<(UserAvatar Avatar, List<(CatalogItem Item, bool _)> Worn)> StateAsync(AppDb db, long userId)
    {
        var av = await db.UserAvatars.AsNoTracking().FirstOrDefaultAsync(a => a.UserId == userId) ?? new UserAvatar { UserId = userId };
        var worn = await db.UserWornItems.AsNoTracking().Where(w => w.UserId == userId).Select(w => w.Item).OrderBy(i => i.Id).ToListAsync();
        return (av, worn.Select(i => (i, false)).ToList());
    }

    
    static readonly long[] DefaultShirts = [855776103, 855760101, 855766176, 855777286, 855768342, 855779323, 855773575, 855778084];
    static readonly long[] DefaultPants = [855783877, 855780360, 855781078, 855782781, 855781508, 855785499, 855782253, 855784936];

    
    
    
    public static (long? Shirt, long? Pants) DefaultClothing(UserAvatar a, IEnumerable<CatalogItem> worn)
    {
        if (a.UserId <= 0) return (null, null);
        var types = worn.Select(i => i.AssetTypeId).ToHashSet();
        var pick = (int)(a.UserId % DefaultShirts.Length);
        long? pants = !types.Contains(12) && a.LeftLegColorId == a.TorsoColorId && a.RightLegColorId == a.TorsoColorId ? DefaultPants[pick] : null;
        long? shirt = !types.Contains(11) && a.TorsoColorId == a.HeadColorId ? DefaultShirts[pick] : null;
        return (shirt, pants);
    }

    
    public static IEnumerable<(long Id, int Type)> Assets(UserAvatar a, IEnumerable<CatalogItem> worn)
    {
        var list = worn.ToList();
        var (shirt, pants) = DefaultClothing(a, list);
        
        foreach (var i in list) if (i.SourceAssetId is { } id && i.AssetTypeId != ProfileBackgrounds.AssetType) yield return (id, i.AssetTypeId);
        if (shirt is { } s) yield return (s, 11);
        if (pants is { } p) yield return (p, 12);
    }

    
    
    public static object Description(UserAvatar a, IEnumerable<CatalogItem> worn, string[]? bodyColor3s = null) => new
    {
        playerAvatarType = a.AvatarType,
        scales = new { height = a.Height, width = a.Width, head = a.Head, depth = a.Depth, proportion = a.Proportion, bodyType = a.BodyType },
        bodyColors = bodyColor3s is { Length: 6 }
            ? (object)new
            {
                headColor3 = bodyColor3s[0], torsoColor3 = bodyColor3s[1], rightArmColor3 = bodyColor3s[2],
                leftArmColor3 = bodyColor3s[3], rightLegColor3 = bodyColor3s[4], leftLegColor3 = bodyColor3s[5],
            }
            : new
            {
                headColorId = a.HeadColorId, torsoColorId = a.TorsoColorId, rightArmColorId = a.RightArmColorId,
                leftArmColorId = a.LeftArmColorId, rightLegColorId = a.RightLegColorId, leftLegColorId = a.LeftLegColorId,
            },
        assets = Assets(a, worn).Select(i => new { id = i.Id, assetType = new { id = i.Type } }),
    };

    async Task<string?> Post(string path, object body)
    {
        try
        {
            var c = http.CreateClient("render"); c.Timeout = TimeSpan.FromSeconds(60);
            using var res = await c.PostAsJsonAsync(Base + path, body);
            if (!res.IsSuccessStatusCode) { log.LogWarning("render {Path}: {Status} {Body}", path, res.StatusCode, await res.Content.ReadAsStringAsync()); return null; }
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            return doc.RootElement.GetProperty("hash").GetString();
        }
        catch (Exception e) { log.LogWarning("render {Path} failed: {Msg}", path, e.Message); return null; }
    }

    public async Task<string?> Avatar3dUrl(AppDb db, long userId)
    {
        var (a, worn) = await StateAsync(db, userId);
        var h = await Post("/v1/avatar-3d", new { description = Description(a, worn.Select(w => w.Item)) });
        return h is null ? null : "/thumbs/3d/" + h;
    }

    
    public async Task<string?> Avatar2dUrl(AppDb db, long userId, string type, int size)
    {
        var (a, worn) = await StateAsync(db, userId);
        var h = await Post("/v1/avatar-2d", new { description = Description(a, worn.Select(w => w.Item)), type, size });
        return h is null ? null : "/thumbs/3d/" + h;
    }

    
    
    static async Task<(UserAvatar Avatar, List<CatalogItem> Items, string[]? Colors)> OutfitStateAsync(AppDb db, UserOutfit o)
    {
        var known = BundleOutfits.Find(o.Name);
        var a = new UserAvatar { AvatarType = known?.AvatarType ?? o.AvatarType, HeadColorId = o.BodyColorIds[0], TorsoColorId = o.BodyColorIds[1], RightArmColorId = o.BodyColorIds[2],
            LeftArmColorId = o.BodyColorIds[3], RightLegColorId = o.BodyColorIds[4], LeftLegColorId = o.BodyColorIds[5],
            Height = known?.Height ?? o.Height, Width = known?.Width ?? o.Width, Head = known?.Head ?? o.Head, Depth = known?.Depth ?? o.Depth,
            Proportion = known?.Proportion ?? o.Proportion, BodyType = known?.BodyType ?? o.BodyType };
        var items = await db.CatalogItems.AsNoTracking().Where(i => o.CatalogItemIds.Contains(i.Id)).OrderBy(i => i.Id).ToListAsync();
        return (a, items, known?.BodyColor3s);
    }

    
    public async Task<string?> Outfit2dUrl(AppDb db, UserOutfit o, int size, bool bundle = false)
    {
        var (a, items, colors) = await OutfitStateAsync(db, o);
        var h = await Post("/v1/avatar-2d", new { description = Description(a, items, colors), type = "Avatar", size, bundle });
        return h is null ? null : "/thumbs/3d/" + h;
    }

    
    public async Task<string?> Outfit3dUrl(AppDb db, UserOutfit o)
    {
        var (a, items, colors) = await OutfitStateAsync(db, o);
        var h = await Post("/v1/avatar-3d", new { description = Description(a, items, colors) });
        return h is null ? null : "/thumbs/3d/" + h;
    }

    
    public async Task<string?> ImageUrl(long imageAssetId)
    {
        var h = await Post("/v1/image", new { assetId = imageAssetId.ToString() });
        return h is null ? null : "/thumbs/3d/" + h;
    }

    
    public async Task<string?> Avatar2dFromItems(UserAvatar a, IEnumerable<CatalogItem> items, int size, bool bundle = false)
    {
        var list = items.Where(i => i.SourceAssetId is not null).ToList(); if (list.Count == 0) return null;
        var h = await Post("/v1/avatar-2d", new { description = Description(a, list), type = "Avatar", size, bundle });
        return h is null ? null : "/thumbs/3d/" + h;
    }

    
    public async Task<string?> Animated3dUrl(UserAvatar a, IEnumerable<CatalogItem> items, long? animation)
    {
        var list = items.Where(i => i.SourceAssetId is not null).ToList();
        var h = await Post("/v1/animated-3d", new { description = Description(a, list), animation });
        return h is null ? null : "/thumbs/3d/" + h;
    }

    
    public Task<string?> Avatar3dFromDescription(object description) => Post("/v1/avatar-3d", new { description });

    
    public Task<string?> Avatar2dFromDescription(object description, int size) => Post("/v1/avatar-2d", new { description, type = "Avatar", size });

    
    public async Task<string?> Item2dUrl(CatalogItem item, int size)
    {
        if (item.SourceAssetId is null) return null;
        var h = await Post("/v1/asset-2d", new { assetId = item.SourceAssetId.ToString(), assetTypeId = item.AssetTypeId, size });
        return h is null ? null : "/thumbs/3d/" + h;
    }

    public async Task<string?> Item3dUrl(CatalogItem item)
    {
        if (item.SourceAssetId is null || item.AssetTypeId is 2 or 18) return null; 
        var h = await Post("/v1/asset-3d", new { assetId = item.SourceAssetId.ToString(), assetTypeId = item.AssetTypeId });
        return h is null ? null : "/thumbs/3d/" + h;
    }

    public async Task<(byte[] Body, string Type)?> File(string hash)
    {
        try
        {
            using var res = await http.CreateClient("render").GetAsync(Base + "/files/" + hash);
            if (!res.IsSuccessStatusCode) return null;
            return (await res.Content.ReadAsByteArrayAsync(), res.Content.Headers.ContentType?.ToString() ?? "application/octet-stream");
        }
        catch { return null; }
    }

    
    public static int Size(string? s) => int.TryParse((s ?? "").Split('x')[0], out var v) ? Math.Clamp(v, 48, 720) : 150;
}
