using System.Text.RegularExpressions;
using Rbx.Api.Controllers;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;







public static partial class ProfileBackgrounds
{
    public const int AssetType = 92;
    
    const long ImageIds = 8_000_000_000_000_000;
    const int MaxImage = 12 * 1024 * 1024;

    [GeneratedRegex(@"<string name=""Name"">ImageId</string>\s*<int(?:64)? name=""Value"">(\d+)</int")]
    private static partial Regex ImageId();

    public static async Task StoreAsync(HttpClient http, CreatorStore store, CatalogItem item)
    {
        var source = item.SourceAssetId ?? throw new InvalidOperationException("This item was not copied from Roblox.");
        var picture = await FromAsset(http, source) ?? await FromThumbnail(http, source)
            ?? throw new InvalidOperationException($"Roblox gave no picture for background {source}.");
        var image = ImageIds + item.Id;
        var model = $"""
            <roblox version="4"><Item class="Folder" referent="RBX0"><Properties><string name="Name">AvatarBackground</string></Properties>
            <Item class="IntValue" referent="RBX1"><Properties><string name="Name">ImageId</string><int64 name="Value">{image}</int64></Properties></Item></Item></roblox>
            """;
        Directory.CreateDirectory(Path.GetDirectoryName(CreatorUploadController.FileOf(store, image))!);
        await File.WriteAllBytesAsync(CreatorUploadController.FileOf(store, image), picture);
        await File.WriteAllTextAsync(CreatorUploadController.FileOf(store, item.Id), model);
    }

    
    static async Task<byte[]?> FromAsset(HttpClient http, long id)
    {
        var model = await Asset(http, id);
        if (model is null) return null;
        var match = ImageId().Match(System.Text.Encoding.UTF8.GetString(model));
        if (!match.Success || !long.TryParse(match.Groups[1].Value, out var image)) return null;
        var bytes = await Asset(http, image);
        return bytes is not null && IsPicture(bytes) ? bytes : null;
    }

    static async Task<byte[]?> Asset(HttpClient http, long id)
    {
        try
        {
            using var answer = System.Text.Json.JsonDocument.Parse(await http.GetStringAsync($"https://assetdelivery.roblox.com/v2/assetId/{id}"));
            return answer.RootElement.TryGetProperty("locations", out var l) && l.GetArrayLength() > 0
                ? await Download(http, l[0].GetProperty("location").GetString()) : null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException) { return null; }
    }

    static async Task<byte[]?> FromThumbnail(HttpClient http, long id)
    {
        try
        {
            using var answer = System.Text.Json.JsonDocument.Parse(await http.GetStringAsync(
                $"https://thumbnails.roblox.com/v1/assets?assetIds={id}&size=768x432&format=Png"));
            var data = answer.RootElement.GetProperty("data");
            if (data.GetArrayLength() == 0 || data[0].GetProperty("state").GetString() != "Completed") return null;
            var bytes = await Download(http, data[0].GetProperty("imageUrl").GetString());
            return bytes is not null && IsPicture(bytes) ? bytes : null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException) { return null; }
    }

    
    static async Task<byte[]?> Download(HttpClient http, string? location)
    {
        if (!Uri.TryCreate(location, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps || !url.Host.EndsWith(".rbxcdn.com")) return null;
        var bytes = await http.GetByteArrayAsync(url);
        if (bytes.Length > 2 && bytes[0] == 0x1f && bytes[1] == 0x8b)
        {
            using var unpacked = new MemoryStream();
            using (var gzip = new System.IO.Compression.GZipStream(new MemoryStream(bytes), System.IO.Compression.CompressionMode.Decompress))
            {
                var buffer = new byte[81920]; int read;
                while ((read = await gzip.ReadAsync(buffer)) > 0) { unpacked.Write(buffer, 0, read); if (unpacked.Length > MaxImage) return null; }
            }
            bytes = unpacked.ToArray();
        }
        return bytes.Length <= MaxImage ? bytes : null;
    }

    static bool IsPicture(byte[] b) => b.Length > 8 && (b[0] == 0x89 && b[1] == 'P' || b[0] == 0xff && b[1] == 0xd8 || b[0] == 'R' && b[1] == 'I');
}
