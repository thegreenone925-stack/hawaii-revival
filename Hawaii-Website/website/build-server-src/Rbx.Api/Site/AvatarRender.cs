using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;






public class AvatarRender(IHttpClientFactory http, IConfiguration cfg, ILogger<AvatarRender> log, CreatorStore store)
{
    string Base => (cfg["Render:Url"] ?? "http://127.0.0.1:5098").TrimEnd('/');

    public static async Task<(UserAvatar Avatar, List<(CatalogItem Item, string? Meta)> Worn)> StateAsync(AppDb db, long userId)
    {
        var av = await db.UserAvatars.AsNoTracking().FirstOrDefaultAsync(a => a.UserId == userId) ?? new UserAvatar { UserId = userId };
        var worn = await db.UserWornItems.AsNoTracking().Where(w => w.UserId == userId).OrderBy(w => w.CatalogItemId).Select(w => new { w.Item, w.Meta }).ToListAsync();
        return (av, worn.Select(w => (w.Item, w.Meta)).ToList());
    }

                                                                                                                                                   
    public static Dictionary<long, string> Metas(IEnumerable<(CatalogItem Item, string? Meta)> worn) =>
        worn.Where(w => w.Meta is not null && w.Item.SourceAssetId is not null).GroupBy(w => w.Item.SourceAssetId!.Value).ToDictionary(g => g.Key, g => g.First().Meta!);

    
    static readonly long[] DefaultShirts = [855776103, 855760101, 855766176, 855777286, 855768342, 855779323, 855773575, 855778084];
    static readonly long[] DefaultPants = [855783877, 855780360, 855781078, 855782781, 855781508, 855785499, 855782253, 855784936];

    
    
    
    public static (long? Shirt, long? Pants) DefaultClothing(UserAvatar a, IEnumerable<CatalogItem> worn)
    {
        if (a.UserId <= 0) return (null, null);
        var types = worn.Select(i => i.AssetTypeId).ToHashSet();
        if (types.Any(t => t is >= 27 and <= 31 or >= 41 and <= 49 or >= 61 and <= 72)) return (null, null);
        var pick = (int)(a.UserId % DefaultShirts.Length);
        long? pants = !types.Contains(12) && a.LeftLegColorId == a.TorsoColorId && a.RightLegColorId == a.TorsoColorId ? DefaultPants[pick] : null;
        long? shirt = !types.Contains(11) && a.TorsoColorId == a.HeadColorId ? DefaultShirts[pick] : null;
        return (shirt, pants);
    }

    
    public static IEnumerable<(long Id, int Type)> Assets(UserAvatar a, IEnumerable<CatalogItem> worn)
    {
        var list = worn.ToList();
        var (shirt, pants) = DefaultClothing(a, list);
        
        foreach (var i in list)
        {
            if (i.Source == RowSource.User && (i.SourceAssetId is null || i.SourceAssetId == i.Id) && i.AssetTypeId is 2 or 11 or 12)
                yield return (8_000_000_000_000_000L + i.Id, i.AssetTypeId);
            else if (i.SourceAssetId is { } id && i.AssetTypeId != ProfileBackgrounds.AssetType) yield return (id, i.AssetTypeId);
        }
        if (shirt is { } s) yield return (s, 11);
        if (pants is { } p) yield return (p, 12);
    }

    
    
    public static object Description(UserAvatar a, IEnumerable<CatalogItem> worn, string[]? bodyColor3s = null, IReadOnlyDictionary<long, string>? metas = null) => new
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
        assets = Assets(a, worn).Select(i => new { id = i.Id, assetType = new { id = i.Type }, meta = metas is not null && metas.TryGetValue(i.Id, out var m) ? System.Text.Json.Nodes.JsonNode.Parse(m) : null }),
    };

    static bool? clothingTexture; static DateTime clothingTextureChecked;
    async Task<bool> SupportsClothingTextureAsync()
    {
        if (clothingTexture is { } known && DateTime.UtcNow - clothingTextureChecked < TimeSpan.FromMinutes(5)) return known;
        clothingTextureChecked = DateTime.UtcNow;
        try
        {
            var c = http.CreateClient("render"); c.Timeout = TimeSpan.FromSeconds(10);
            using var res = await c.GetAsync(Base + "/health");
            using var doc = JsonDocument.Parse(res.IsSuccessStatusCode ? await res.Content.ReadAsStringAsync() : "{}");
            clothingTexture = doc.RootElement.TryGetProperty("clothingTexture", out var flag) && flag.ValueKind == JsonValueKind.True;
        }
        catch (Exception e) { log.LogDebug("render health: {Msg}", e.Message); clothingTexture = false; }
        return clothingTexture.Value;
    }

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
        var h = await Post("/v1/avatar-3d", new { description = Description(a, worn.Select(w => w.Item), metas: Metas(worn)) });
        if (h is not null) return "/thumbs/3d/" + h + "?v=2";
        if (LocalThumbs.Enabled(cfg)) return await LocalThumbs.AvatarAsync(http, a, worn.Select(w => w.Item).ToList(), "Avatar", 420);
        return null;
    }

    
    public async Task<string?> AdjustmentPreview(UserAvatar avatar, List<(CatalogItem Item, string? Meta)> worn, int orbit = 0)
    {
        var hash = await Post("/v1/avatar-2d", new { description = Description(avatar, worn.Select(w => w.Item), metas: Metas(worn)), type = "Avatar", size = 720, orbit });
        return hash == null ? null : "/thumbs/3d/" + hash + "?v=2";
    }

    public async Task<string?> Avatar2dUrl(AppDb db, long userId, string type, int size)
    {
        var (a, worn) = await StateAsync(db, userId);
        var customization = AvatarEditorApiController.ThumbnailCustomizationsOf(a)
            .FirstOrDefault(x => x?["thumbnailType"]?.GetValue<int>() == (type == "AvatarHeadshot" ? 1 : 2));
        if (type == "AvatarHeadshot" && customization?["camera"] is { } crop && crop["cropZoom"] is not null)
        {
            var hash = await Post("/v1/avatar-2d", new { description = Description(a, worn.Select(w => w.Item), metas: Metas(worn)), type = "Avatar", size = 720, customization = (object?)null });
            if (hash != null && await File(hash) is { } image)
            {
                using var src = SkiaSharp.SKBitmap.Decode(image.Body);
                if (src != null)
                {
                    var side = (float)(src.Width / Math.Clamp(crop["cropZoom"]!.GetValue<double>(), 1, 5));
                    float Offset(string key) => Math.Clamp((float)(crop[key]?.GetValue<double>() ?? .5) * src.Width - side / 2, 0, src.Width - side);
                    using var dst = new SkiaSharp.SKBitmap(size, size);
                    using var canvas = new SkiaSharp.SKCanvas(dst);
                    canvas.Clear(SkiaSharp.SKColors.Transparent);
                    using var original = SkiaSharp.SKImage.FromBitmap(src);
                    canvas.DrawImage(original, SkiaSharp.SKRect.Create(Offset("cropX"), Offset("cropY"), side, side),
                        SkiaSharp.SKRect.Create(size, size), new SkiaSharp.SKSamplingOptions(SkiaSharp.SKFilterMode.Linear));
                    using var png = dst.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
                    return LocalThumbs.Register(png.ToArray(), "image/png");
                }
            }
        }
        if (customization?["emoteAssetId"]?.GetValue<long>() is long emoteItem)
            customization["emoteSourceAssetId"] = await db.CatalogItems.AsNoTracking().Where(i => i.Id == emoteItem).Select(i => i.SourceAssetId).FirstOrDefaultAsync();
        var h = await Post("/v1/avatar-2d", new { description = Description(a, worn.Select(w => w.Item), metas: Metas(worn)), type, size, customization });
        if (h is not null) return "/thumbs/3d/" + h + "?v=2";
        if (LocalThumbs.Enabled(cfg)) return await LocalThumbs.AvatarAsync(http, a, worn.Select(w => w.Item).ToList(), type, size);
        return null;
    }

    
    
    static async Task<(UserAvatar Avatar, List<CatalogItem> Items, string[]? Colors)> OutfitStateAsync(AppDb db, UserOutfit o)
    {
        var a = new UserAvatar { AvatarType = o.AvatarType, HeadColorId = o.BodyColorIds[0], TorsoColorId = o.BodyColorIds[1], RightArmColorId = o.BodyColorIds[2],
            LeftArmColorId = o.BodyColorIds[3], RightLegColorId = o.BodyColorIds[4], LeftLegColorId = o.BodyColorIds[5],
            Height = o.Height, Width = o.Width, Head = o.Head, Depth = o.Depth,
            Proportion = o.Proportion, BodyType = o.BodyType };
        var items = await db.CatalogItems.AsNoTracking().Where(i => o.CatalogItemIds.Contains(i.Id)).OrderBy(i => i.Id).ToListAsync();
        return (a, items, o.BodyColor3s);
    }

    
    public async Task<string?> Outfit2dUrl(AppDb db, UserOutfit o, int size, bool bundle = false)
    {
        var (a, items, colors) = await OutfitStateAsync(db, o);
        var h = await Post("/v1/avatar-2d", new { description = Description(a, items, colors), type = "Avatar", size, bundle });
        if (h is not null) return "/thumbs/3d/" + h + "?v=2";
        if (LocalThumbs.Enabled(cfg)) return await LocalThumbs.AvatarAsync(http, a, items, "Avatar", size);
        return null;
    }

    
    public async Task<string?> Outfit3dUrl(AppDb db, UserOutfit o)
    {
        var (a, items, colors) = await OutfitStateAsync(db, o);
        var h = await Post("/v1/avatar-3d", new { description = Description(a, items, colors) });
        if (h is not null) return "/thumbs/3d/" + h + "?v=2";
        if (LocalThumbs.Enabled(cfg)) return await LocalThumbs.AvatarAsync(http, a, items, "Avatar", 420);
        return null;
    }

    
    public async Task<string?> ImageUrl(long imageAssetId)
    {
        var h = await Post("/v1/image", new { assetId = imageAssetId.ToString() });
        if (h is not null) return "/thumbs/3d/" + h + "?v=2";
        if (LocalThumbs.Enabled(cfg)) return LocalThumbs.RegisterSvg(LocalThumbs.Generic("image", imageAssetId));
        return null;
    }

    
    public async Task<string?> Avatar2dFromItems(UserAvatar a, IEnumerable<CatalogItem> items, int size, bool bundle = false)
    {
        var list = items.Where(i => i.SourceAssetId is not null || LocalThumbs.Enabled(cfg)).ToList(); if (list.Count == 0) return null;
        var h = await Post("/v1/avatar-2d", new { description = Description(a, list), type = "Avatar", size, bundle });
        if (h is not null) return "/thumbs/3d/" + h + "?v=2";
        if (LocalThumbs.Enabled(cfg)) return await LocalThumbs.AvatarAsync(http, a, list, "Avatar", size);
        return null;
    }

    
    public async Task<string?> Animated3dUrl(UserAvatar a, IEnumerable<CatalogItem> items, long? animation)
    {
        var list = items.Where(i => i.SourceAssetId is not null).ToList();
        var h = await Post("/v1/animated-3d", new { description = Description(a, list), animation });
        if (h is not null) return "/thumbs/3d/" + h + "?v=2";
        if (LocalThumbs.Enabled(cfg)) return await LocalThumbs.AvatarAsync(http, a, list, "Avatar", 420);
        return null;
    }

    
    public async Task<string?> Avatar3dFromDescription(object description)
    {
        var h = await Post("/v1/avatar-3d", new { description });
        if (h is not null) return h;
        if (!LocalThumbs.Enabled(cfg)) return null;
        var path = LocalThumbs.RegisterSvg(LocalThumbs.AvatarFromDescription(description, "Avatar", 420));
        return path[(path.LastIndexOf('/') + 1)..];
    }

    
    public async Task<string?> Avatar2dFromDescription(object description, int size)
    {
        var h = await Post("/v1/avatar-2d", new { description, type = "Avatar", size });
        if (h is not null) return h;
        if (!LocalThumbs.Enabled(cfg)) return null;
        var path = LocalThumbs.RegisterSvg(LocalThumbs.AvatarFromDescription(description, "Avatar", size));
        return path[(path.LastIndexOf('/') + 1)..];
    }

    async Task<string?> LocalItemAsync(CatalogItem item, int size)
    {
        if (item.SourceAssetId is long source && source > 0)
            if (await LocalThumbs.RobloxAssetAsync(http, source, size) is { } remote) return remote;
        if (!LocalThumbs.Enabled(cfg)) return null;
        return LocalThumbs.RegisterSvg(LocalThumbs.Item(item, size));
    }

    
    public async Task<string?> Item2dUrl(CatalogItem item, int size)
    {
        if (item.AssetTypeId == ProfileBackgrounds.AssetType)
        {
            var imageId = ProfileBackgrounds.ImageAssetId(item.Id);
            var file = CreatorUploadController.FileOf(store, imageId);
            if (System.IO.File.Exists(file) && new FileInfo(file).Length > 0) return $"/uploaded-assets/{imageId}";
            return await LocalItemAsync(item, size);
        }
        if (item.Source == RowSource.User)
        {
            if (item.AssetTypeId == 3)
            {
                var audio = await Post("/v1/asset-2d", new { assetId = item.Id.ToString(), assetTypeId = 3, size });
                return audio is null ? await LocalItemAsync(item, size) : "/thumbs/3d/" + audio + "?v=2";
            }
            var file = CreatorUploadController.FileOf(store, item.Id);
            long? textureId = null;
            if (System.IO.File.Exists(file) && new FileInfo(file).Length >= 4)
            {
                var head = new byte[4];
                using (var fs = System.IO.File.OpenRead(file)) fs.ReadExactly(head, 0, 4);
                if (head is [0x89, 0x50, 0x4E, 0x47] or [0xFF, 0xD8, 0xFF, _]) textureId = item.Id;
                else
                {
                    var m = System.Text.RegularExpressions.Regex.Match(System.IO.File.ReadAllText(file), @"rbxassetid://(\d+)");
                    if (m.Success) textureId = long.Parse(m.Groups[1].Value);
                }
            }
            if (textureId is not { } tex) return await LocalItemAsync(item, size);
            // T-shirt graphics are already finished images, unlike shirt and pants templates.
            if (item.AssetTypeId == 2 && System.IO.File.Exists(CreatorUploadController.FileOf(store, tex)))
                return $"/uploaded-assets/{tex}?preview=graphic";
            if (item.AssetTypeId is 11 or 12 && await SupportsClothingTextureAsync())
            {
                var texture = CreatorUploadController.FileOf(store, tex);
                if (System.IO.File.Exists(texture))
                {
                    var rendered = await Post("/v1/asset-2d", new { assetId = item.Id.ToString(), assetTypeId = item.AssetTypeId, size,
                        textureBase64 = Convert.ToBase64String(await System.IO.File.ReadAllBytesAsync(texture)) });
                    if (rendered is not null) return "/thumbs/3d/" + rendered + "?v=2";
                }
            }
            return $"/uploaded-assets/{tex}";
        }
        if (item.SourceAssetId is null) return await LocalItemAsync(item, size);
        var h = await Post("/v1/asset-2d", new { assetId = item.SourceAssetId.ToString(), assetTypeId = item.AssetTypeId, size });
        if (h is not null) return "/thumbs/3d/" + h + "?v=2";
        return await LocalItemAsync(item, size);
    }

    public async Task<string?> Item3dUrl(CatalogItem item)
    {
        if (item.SourceAssetId is null || item.AssetTypeId is 2 or 18) return await LocalItemAsync(item, 420);
        var h = await Post("/v1/asset-3d", new { assetId = item.SourceAssetId.ToString(), assetTypeId = item.AssetTypeId });
        if (h is not null) return "/thumbs/3d/" + h + "?v=2";
        return await LocalItemAsync(item, 420);
    }

                                                                                                                                                                   
    public async Task<byte[]?> BackgroundImage(long sourceAssetId)
    {
        try
        {
            var client = http.CreateClient("render"); client.Timeout = TimeSpan.FromSeconds(60);
            client.MaxResponseContentBufferSize = 12 * 1024 * 1024;
            using var response = await client.PostAsJsonAsync(Base + "/v1/background-image", new { assetId = sourceAssetId });
            return response.IsSuccessStatusCode ? await response.Content.ReadAsByteArrayAsync() : null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            log.LogWarning("Original background image unavailable: {Type}", e.GetType().Name);
            return null;
        }
    }

    public async Task<System.Text.Json.Nodes.JsonNode?> Studio(object description, long? emoteSourceAssetId, bool preview = false)
    {
        try
        {
            var c = http.CreateClient("render"); c.Timeout = TimeSpan.FromSeconds(90);
            using var res = await c.PostAsJsonAsync(Base + "/v1/avatar-studio", new { description, emote = emoteSourceAssetId, preview });
            if (!res.IsSuccessStatusCode) { log.LogWarning("render studio: {Status}", res.StatusCode); return null; }
            return System.Text.Json.Nodes.JsonNode.Parse(await res.Content.ReadAsStringAsync());
        }
        catch (Exception e) { log.LogWarning("render studio failed: {Msg}", e.Message); return null; }
    }

    public async Task<(byte[] Body, string Type)?> NativeResource(string resource, string query)
    {
        if (resource is not ("" or "shader" or "sky" or "brdf")) return null;
        try
        {
            using var res = await http.CreateClient("render").GetAsync(Base + "/native" + (resource.Length == 0 ? "" : "/" + resource) + query);
            if (!res.IsSuccessStatusCode) return null;
            return (await res.Content.ReadAsByteArrayAsync(), res.Content.Headers.ContentType?.ToString() ?? "application/octet-stream");
        }
        catch { return null; }
    }

    public async Task<(byte[] Body, string Type)?> File(string hash)
    {
        if (LocalThumbs.Find(hash) is { } local) return local;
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
