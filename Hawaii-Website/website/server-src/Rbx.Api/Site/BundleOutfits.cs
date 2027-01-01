using System.Text.Json;

namespace Rbx.Api.Site;







public static class BundleOutfits
{
    public sealed record Definition(string AvatarType, string[]? BodyColor3s,
        double? Height, double? Width, double? Head, double? Depth, double? Proportion, double? BodyType);

    static readonly Dictionary<string, Definition> ByName = Load();

    static Dictionary<string, Definition> Load()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Site", "bundle-outfits.json");
        if (!File.Exists(path)) return [];
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var map = new Dictionary<string, Definition>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in doc.RootElement.EnumerateObject())
        {
            var v = p.Value;
            var colors = v.TryGetProperty("bodyColor3s", out var c) ? c.EnumerateArray().Select(x => x.GetString() ?? "").ToArray() : null;
            map[p.Name] = new Definition(v.TryGetProperty("avatarType", out var t) ? t.GetString() ?? "R15" : "R15", colors,
                Num(v, "height"), Num(v, "width"), Num(v, "head"), Num(v, "depth"), Num(v, "proportion"), Num(v, "bodyType"));
        }
        return map;
    }

    static double? Num(JsonElement v, string name)
    {
        if (!v.TryGetProperty("scale", out var s) || !s.TryGetProperty(name, out var x)) return null;
        return x.TryGetDouble(out var d) ? d : null;
    }

    public static Definition? Find(string name) => ByName.GetValueOrDefault(name);
}
