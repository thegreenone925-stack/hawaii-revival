using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Rbx.Api.Data;

namespace Rbx.Api.Site;

public static class LocalThumbs
{
    static readonly ConcurrentDictionary<string, (byte[] Body, string Type)> Files = new();
    static readonly ConcurrentDictionary<long, (byte[]? Bytes, string Type, DateTime Until)> Remote = new();

    static readonly string[][] Palettes =
    [
        ["#4f7cff", "#7d4bff", "#ffffff"],
        ["#ff6b6b", "#ff3d81", "#ffffff"],
        ["#00b8a9", "#0077b6", "#ffffff"],
        ["#ff9f1c", "#ff4d6d", "#ffffff"],
        ["#7b2ff7", "#f107a3", "#ffffff"],
        ["#2ec4b6", "#3a86ff", "#ffffff"],
        ["#f72585", "#7209b7", "#ffffff"],
        ["#38b000", "#007f5f", "#ffffff"],
        ["#ffb703", "#fb8500", "#ffffff"],
        ["#4361ee", "#4cc9f0", "#ffffff"],
        ["#8338ec", "#3a86ff", "#ffffff"],
        ["#e63946", "#f4a261", "#ffffff"],
    ];

    public static bool Enabled(IConfiguration cfg) =>
        cfg.GetValue("Render:LocalFallback", true)
        && !string.Equals(cfg["TestSite:Name"], "tests", StringComparison.OrdinalIgnoreCase);

    public static (byte[] Body, string Type)? Find(string hash) =>
        Files.TryGetValue(hash, out var f) ? (f.Body, f.Type) : null;

    public static string Register(byte[] body, string type)
    {
        var hash = Convert.ToHexString(MD5.HashData(body)).ToLowerInvariant();
        Files[hash] = (body, CleanType(type, body));
        return "/thumbs/3d/" + hash + "?v=2";
    }

    public static string RegisterSvg(string svg) => Register(Encoding.UTF8.GetBytes(svg), "image/svg+xml");

    static string CleanType(string? header, byte[] bytes = null!)
    {
        if (bytes is { Length: >= 8 } && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47) return "image/png";
        if (bytes is { Length: >= 3 } && bytes[0] == 0xFF && bytes[1] == 0xD8) return "image/jpeg";
        if (bytes is { Length: >= 12 } && bytes[0] == 'R' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == 'F' && bytes[8] == 'W' && bytes[9] == 'E' && bytes[10] == 'B' && bytes[11] == 'P') return "image/webp";
        var t = (header ?? "").Split(';')[0].Trim().ToLowerInvariant();
        if (t == "image/jpg") t = "image/jpeg";
        return t.StartsWith("image/") ? t : "application/octet-stream";
    }

    static string Esc(string? s) => WebUtility.HtmlEncode(s ?? "");

    static string[] Palette(string seed)
    {
        var h = MD5.HashData(Encoding.UTF8.GetBytes(seed));
        return Palettes[h[0] % Palettes.Length];
    }

    static string HexOf(int id) => "#" + AvatarEditorApiController.HexOf(id);

    static string Darken(string hex, double amount = 0.18)
    {
        if (hex.Length != 7 || hex[0] != '#') return "#222222";
        try
        {
            int r = Convert.ToInt32(hex.Substring(1, 2), 16), g = Convert.ToInt32(hex.Substring(3, 2), 16), b = Convert.ToInt32(hex.Substring(5, 2), 16);
            r = (int)Math.Round(r * (1 - amount)); g = (int)Math.Round(g * (1 - amount)); b = (int)Math.Round(b * (1 - amount));
            return $"#{r:X2}{g:X2}{b:X2}";
        }
        catch { return "#222222"; }
    }

    static string AccentOf(CatalogItem item) => Palette("item:" + item.Id + ":" + item.Name)[0];

    static bool IsVisualAttachment(int assetTypeId) => assetTypeId is 8 or 11 or 12 or 18 or 19 or 2 or 64 or 65 or 66 or 67 or 68 or 69 or 70 or 71 or 72
        or 41 or 42 or 43 or 44 or 45 or 46 or 47 or 57 or 58 or 76 or 77 or 79;

    public static string Avatar(UserAvatar a, IReadOnlyList<CatalogItem> worn, string type, int size) =>
        AvatarSvg(a, worn, type, size, new Dictionary<long, (byte[] Bytes, string Type)>());

    public static async Task<string> AvatarAsync(IHttpClientFactory http, UserAvatar a, IReadOnlyList<CatalogItem> worn, string type, int size)
    {
        var images = new Dictionary<long, (byte[] Bytes, string Type)>();
        foreach (var item in worn.Where(i => i.SourceAssetId is > 0 && IsVisualAttachment(i.AssetTypeId)).Take(12))
        {
            if (await RobloxAssetDataAsync(http, item.SourceAssetId!.Value) is { } data) images[item.Id] = data;
        }
        return RegisterSvg(AvatarSvg(a, worn, type, size, images));
    }

    static string AvatarSvg(UserAvatar a, IReadOnlyList<CatalogItem> worn, string type, int size,
        IReadOnlyDictionary<long, (byte[] Bytes, string Type)> images)
    {
        var px = Math.Clamp(size, 48, 1024);
        var pal = Palette("avatar:" + a.UserId);
        var accent = pal[0];
        var head = HexOf(a.HeadColorId); var torso = HexOf(a.TorsoColorId);
        var leftArm = HexOf(a.LeftArmColorId); var rightArm = HexOf(a.RightArmColorId);
        var leftLeg = HexOf(a.LeftLegColorId); var rightLeg = HexOf(a.RightLegColorId);

        var shirt = worn.FirstOrDefault(i => i.AssetTypeId is 11 or 2 or 64 or 65);
        var pants = worn.FirstOrDefault(i => i.AssetTypeId is 12 or 66 or 67 or 68 or 69 or 72);
        var face = worn.FirstOrDefault(i => i.AssetTypeId == 18);
        var shirtCol = shirt is null ? torso : AccentOf(shirt);
        var pantsCol = pants is null ? null : AccentOf(pants);
        var headshot = !string.Equals(type, "Avatar", StringComparison.OrdinalIgnoreCase);

        string Img(CatalogItem item, double cx, double cy, double s)
        {
            if (!images.TryGetValue(item.Id, out var img)) return "";
            var uri = $"data:{img.Type};base64,{Convert.ToBase64String(img.Bytes)}";
            return $"<image href=\"{uri}\" x=\"{cx - s / 2:0.#}\" y=\"{cy - s / 2:0.#}\" width=\"{s:0.#}\" height=\"{s:0.#}\" preserveAspectRatio=\"xMidYMid meet\"/>";
        }

        var sb = new StringBuilder();
        sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{px}\" height=\"{px}\" viewBox=\"0 0 420 420\">");
        sb.Append("<defs>")
          .Append("<linearGradient id=\"shade\" x1=\"0\" y1=\"0\" x2=\"1\" y2=\"0\"><stop offset=\"0\" stop-color=\"#fff\" stop-opacity=\".18\"/><stop offset=\".55\" stop-color=\"#fff\" stop-opacity=\"0\"/><stop offset=\"1\" stop-color=\"#000\" stop-opacity=\".16\"/></linearGradient>")
          .Append("<linearGradient id=\"vshade\" x1=\"0\" y1=\"0\" x2=\"0\" y2=\"1\"><stop offset=\"0\" stop-color=\"#fff\" stop-opacity=\".16\"/><stop offset=\"1\" stop-color=\"#000\" stop-opacity=\".14\"/></linearGradient>")
          .Append("<filter id=\"soft\" x=\"-25%\" y=\"-25%\" width=\"150%\" height=\"150%\"><feDropShadow dx=\"0\" dy=\"7\" stdDeviation=\"7\" flood-color=\"#000\" flood-opacity=\".24\"/></filter>")
          .Append("</defs>");

        var back = worn.Where(i => i.AssetTypeId is 46 or 47 or 19 && images.ContainsKey(i.Id)).ToList();
        var hats = worn.Where(i => i.AssetTypeId == 8).ToList();
        var hairs = worn.Where(i => i.AssetTypeId is 41 or 57 or 58 or 76 or 77 or 79 or 42 or 43 or 44 or 45).ToList();

        if (headshot)
        {
            // Bust / headshot framing — Roblox avatar thumbnail style on a transparent background.
            foreach (var b in back) sb.Append(Img(b, 210, 190, 330));
            sb.Append("<g filter=\"url(#soft)\">");
            sb.Append($"<path d=\"M70 420 Q74 322 142 296 L278 296 Q346 322 350 420 Z\" fill=\"{shirtCol}\"/>");
            sb.Append($"<path d=\"M70 420 Q74 322 142 296 L278 296 Q346 322 350 420 Z\" fill=\"url(#shade)\"/>");
            sb.Append($"<path d=\"M176 292 L210 336 L244 292\" fill=\"none\" stroke=\"{Darken(shirtCol, 0.26)}\" stroke-width=\"8\" opacity=\".5\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/>");
            sb.Append($"<rect x=\"188\" y=\"248\" width=\"44\" height=\"56\" rx=\"14\" fill=\"{Darken(head, 0.1)}\"/>");
            sb.Append($"<rect x=\"134\" y=\"112\" width=\"152\" height=\"166\" rx=\"36\" fill=\"{head}\"/>");
            sb.Append($"<rect x=\"134\" y=\"112\" width=\"152\" height=\"166\" rx=\"36\" fill=\"url(#shade)\"/>");
            sb.Append($"<path d=\"M134 150 Q134 112 170 112 L250 112 Q286 112 286 150\" fill=\"none\" stroke=\"#fff\" stroke-opacity=\".16\" stroke-width=\"6\"/>");
            sb.Append($"<circle cx=\"130\" cy=\"194\" r=\"16\" fill=\"{Darken(head, 0.08)}\"/><circle cx=\"290\" cy=\"194\" r=\"16\" fill=\"{Darken(head, 0.08)}\"/>");
            if (face is not null && images.ContainsKey(face.Id)) sb.Append(Img(face, 210, 196, 172));
            else
            {
                sb.Append("<ellipse cx=\"180\" cy=\"182\" rx=\"10.5\" ry=\"14.5\" fill=\"#1c1c22\"/><ellipse cx=\"240\" cy=\"182\" rx=\"10.5\" ry=\"14.5\" fill=\"#1c1c22\"/>");
                sb.Append("<circle cx=\"183.5\" cy=\"177\" r=\"3.6\" fill=\"#fff\" opacity=\".95\"/><circle cx=\"243.5\" cy=\"177\" r=\"3.6\" fill=\"#fff\" opacity=\".95\"/>");
                sb.Append("<path d=\"M184 224 Q210 244 236 224\" fill=\"none\" stroke=\"#1c1c22\" stroke-width=\"7.5\" stroke-linecap=\"round\"/>");
            }
            sb.Append("</g>");
            foreach (var h in hairs) sb.Append(images.ContainsKey(h.Id) ? Img(h, 210, 190, 330) : HairVector(h, 210, 188, 1.0));
            foreach (var h in hats) sb.Append(images.ContainsKey(h.Id) ? Img(h, 210, 190, 330) : HatVector(h, 210, 186, 1.0));
        }
        else
        {
            // Full avatar — blocky R15/R6 body with shaded 3D blocks.
            var legL = pantsCol ?? leftLeg; var legR = pantsCol ?? rightLeg;
            foreach (var b in back) sb.Append(Img(b, 210, 215, 230));
            sb.Append("<ellipse cx=\"210\" cy=\"394\" rx=\"118\" ry=\"20\" fill=\"#000\" opacity=\".16\"/>");
            sb.Append("<g filter=\"url(#soft)\">");
            // Legs
            sb.Append($"<rect x=\"150\" y=\"268\" width=\"52\" height=\"106\" rx=\"14\" fill=\"{legL}\"/><rect x=\"150\" y=\"268\" width=\"52\" height=\"106\" rx=\"14\" fill=\"url(#vshade)\"/>");
            sb.Append($"<rect x=\"218\" y=\"268\" width=\"52\" height=\"106\" rx=\"14\" fill=\"{legR}\"/><rect x=\"218\" y=\"268\" width=\"52\" height=\"106\" rx=\"14\" fill=\"url(#vshade)\"/>");
            sb.Append($"<rect x=\"146\" y=\"356\" width=\"62\" height=\"26\" rx=\"11\" fill=\"{Darken(legL, 0.3)}\"/><rect x=\"212\" y=\"356\" width=\"62\" height=\"26\" rx=\"11\" fill=\"{Darken(legR, 0.3)}\"/>");
            // Arms
            var armL = shirt is null ? leftArm : shirtCol; var armR = shirt is null ? rightArm : shirtCol;
            sb.Append($"<rect x=\"86\" y=\"178\" width=\"46\" height=\"116\" rx=\"14\" fill=\"{armL}\"/><rect x=\"86\" y=\"178\" width=\"46\" height=\"116\" rx=\"14\" fill=\"url(#vshade)\"/>");
            sb.Append($"<rect x=\"288\" y=\"178\" width=\"46\" height=\"116\" rx=\"14\" fill=\"{armR}\"/><rect x=\"288\" y=\"178\" width=\"46\" height=\"116\" rx=\"14\" fill=\"url(#vshade)\"/>");
            sb.Append($"<circle cx=\"109\" cy=\"300\" r=\"20\" fill=\"{leftArm}\"/><circle cx=\"311\" cy=\"300\" r=\"20\" fill=\"{rightArm}\"/>");
            // Torso
            sb.Append($"<rect x=\"134\" y=\"174\" width=\"152\" height=\"114\" rx=\"18\" fill=\"{shirtCol}\"/>");
            sb.Append($"<rect x=\"134\" y=\"174\" width=\"152\" height=\"114\" rx=\"18\" fill=\"url(#shade)\"/>");
            if (shirt is not null)
            {
                sb.Append($"<path d=\"M148 190 H272\" stroke=\"{Darken(shirtCol, 0.25)}\" stroke-width=\"8\" opacity=\".55\"/>");
                sb.Append($"<path d=\"M210 200 V280\" stroke=\"{Darken(shirtCol, 0.3)}\" stroke-width=\"6\" opacity=\".35\"/>");
            }
            // Neck + Head
            sb.Append($"<rect x=\"188\" y=\"158\" width=\"44\" height=\"38\" rx=\"12\" fill=\"{Darken(head, 0.1)}\"/>");
            sb.Append($"<rect x=\"148\" y=\"54\" width=\"124\" height=\"124\" rx=\"32\" fill=\"{head}\"/>");
            sb.Append($"<rect x=\"148\" y=\"54\" width=\"124\" height=\"124\" rx=\"32\" fill=\"url(#shade)\"/>");
            sb.Append($"<path d=\"M148 86 Q148 54 180 54 L240 54 Q272 54 272 86\" fill=\"none\" stroke=\"#fff\" stroke-opacity=\".16\" stroke-width=\"5\"/>");
            sb.Append($"<circle cx=\"144\" cy=\"122\" r=\"13\" fill=\"{Darken(head, 0.08)}\"/><circle cx=\"276\" cy=\"122\" r=\"13\" fill=\"{Darken(head, 0.08)}\"/>");
            if (face is not null && images.ContainsKey(face.Id)) sb.Append(Img(face, 210, 120, 134));
            else
            {
                sb.Append("<ellipse cx=\"186\" cy=\"116\" rx=\"8.5\" ry=\"12\" fill=\"#1c1c22\"/><ellipse cx=\"234\" cy=\"116\" rx=\"8.5\" ry=\"12\" fill=\"#1c1c22\"/>");
                sb.Append("<circle cx=\"188.5\" cy=\"112\" r=\"3\" fill=\"#fff\" opacity=\".95\"/><circle cx=\"236.5\" cy=\"112\" r=\"3\" fill=\"#fff\" opacity=\".95\"/>");
                sb.Append("<path d=\"M188 146 Q210 162 232 146\" fill=\"none\" stroke=\"#1c1c22\" stroke-width=\"6.5\" stroke-linecap=\"round\"/>");
            }
            sb.Append("</g>");
            foreach (var h in hairs) sb.Append(images.ContainsKey(h.Id) ? Img(h, 210, 112, 210) : HairVector(h, 210, 112, 0.66));
            foreach (var h in hats) sb.Append(images.ContainsKey(h.Id) ? Img(h, 210, 112, 210) : HatVector(h, 210, 110, 0.66));
        }
        sb.Append("</svg>");
        return sb.ToString();
    }

    static string HairVector(CatalogItem item, double cx, double cy, double scale)
    {
        var col = AccentOf(item);
        var dx = cx - 210 * scale; var dy = cy - 186 * scale;
        return $"<g transform=\"translate({dx:0.#} {dy:0.#}) scale({scale:0.##})\"><path d=\"M118 178 Q108 60 210 52 Q312 60 302 178 Q280 122 244 104 Q210 94 176 104 Q140 122 118 178 Z\" fill=\"{col}\"/><path d=\"M132 120 Q210 78 288 120\" fill=\"none\" stroke=\"{Darken(col, 0.2)}\" stroke-width=\"10\" stroke-linecap=\"round\" opacity=\".5\"/></g>";
    }

    static string HatVector(CatalogItem item, double cx, double cy, double scale)
    {
        var col = AccentOf(item);
        var dx = cx - 210 * scale; var dy = cy - 122 * scale;
        return $"<g transform=\"translate({dx:0.#} {dy:0.#}) scale({scale:0.##})\"><path d=\"M130 122 Q142 26 210 24 Q278 26 290 122 Z\" fill=\"{col}\"/><rect x=\"88\" y=\"108\" width=\"244\" height=\"36\" rx=\"18\" fill=\"{Darken(col, 0.14)}\"/><rect x=\"132\" y=\"96\" width=\"156\" height=\"20\" rx=\"7\" fill=\"{Darken(col, 0.28)}\" opacity=\".65\"/></g>";
    }

    public static string AvatarFromDescription(object description, string type, int size)
    {
        try
        {
            var json = JsonSerializer.SerializeToElement(description);
            var a = new UserAvatar { UserId = 0, AvatarType = "R15" };
            string? Color(string name) => json.TryGetProperty("bodyColor3s", out var b) && b.ValueKind == JsonValueKind.Object && b.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            var assets = json.TryGetProperty("assets", out var arr) && arr.ValueKind == JsonValueKind.Array
                ? arr.EnumerateArray().Select(x => x.TryGetProperty("assetType", out var at) && at.TryGetProperty("id", out var id) && id.TryGetInt32(out var tid) ? tid : 0).Where(x => x > 0).ToList()
                : [];
            var worn = assets.Select((t, i) => new CatalogItem { Id = i + 1, AssetTypeId = t, Name = "Asset " + i }).ToList();
            var head = Color("headColor3") ?? "#A3A2A5"; var torso = Color("torsoColor3") ?? head;
            var la = Color("leftArmColor3") ?? head; var ra = Color("rightArmColor3") ?? head;
            var ll = Color("leftLegColor3") ?? head; var rl = Color("rightLegColor3") ?? head;
            return AvatarColors(head, torso, la, ra, ll, rl, worn, type, size);
        }
        catch { return Avatar(new UserAvatar(), [], type, size); }
    }

    static string AvatarColors(string head, string torso, string leftArm, string rightArm, string leftLeg, string rightLeg,
        IReadOnlyList<CatalogItem> worn, string type, int size)
    {
        var pal = Palette("avatar:0");
        var accent = pal[2];
        var shirt = worn.FirstOrDefault(i => i.AssetTypeId is 11 or 2 or 64 or 65);
        var pants = worn.FirstOrDefault(i => i.AssetTypeId is 12 or 66 or 67 or 68 or 69 or 72);
        var hat = worn.FirstOrDefault(i => i.AssetTypeId is 8 or 41 or 42 or 43 or 44 or 45 or 46 or 47 or 57 or 58 or 76 or 77 or 79);
        var shirtCol = shirt is null ? torso : AccentOf(shirt);
        var pantsCol = pants is null ? null : AccentOf(pants);
        var hatCol = hat is null ? accent : AccentOf(hat);
        var hatIsHair = hat is not null && hat.AssetTypeId is not 8;
        var headshot = !string.Equals(type, "Avatar", StringComparison.OrdinalIgnoreCase);
        var px = Math.Clamp(size, 48, 1024);
        var sb = new StringBuilder();
        sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{px}\" height=\"{px}\" viewBox=\"0 0 420 420\">");
        sb.Append($"<defs><linearGradient id=\"shade\" x1=\"0\" y1=\"0\" x2=\"1\" y2=\"0\"><stop offset=\"0\" stop-color=\"#fff\" stop-opacity=\".18\"/><stop offset=\".55\" stop-color=\"#fff\" stop-opacity=\"0\"/><stop offset=\"1\" stop-color=\"#000\" stop-opacity=\".16\"/></linearGradient></defs>");
        if (headshot)
        {
            sb.Append($"<path d=\"M70 420 Q74 322 142 296 L278 296 Q346 322 350 420 Z\" fill=\"{shirtCol}\"/><path d=\"M70 420 Q74 322 142 296 L278 296 Q346 322 350 420 Z\" fill=\"url(#shade)\"/>");
            sb.Append($"<rect x=\"188\" y=\"248\" width=\"44\" height=\"56\" rx=\"14\" fill=\"{Darken(head, 0.1)}\"/>");
            sb.Append($"<rect x=\"134\" y=\"112\" width=\"152\" height=\"166\" rx=\"36\" fill=\"{head}\"/><rect x=\"134\" y=\"112\" width=\"152\" height=\"166\" rx=\"36\" fill=\"url(#shade)\"/>");
            sb.Append("<ellipse cx=\"180\" cy=\"182\" rx=\"10.5\" ry=\"14.5\" fill=\"#1c1c22\"/><ellipse cx=\"240\" cy=\"182\" rx=\"10.5\" ry=\"14.5\" fill=\"#1c1c22\"/>");
            sb.Append("<path d=\"M184 224 Q210 244 236 224\" fill=\"none\" stroke=\"#1c1c22\" stroke-width=\"7.5\" stroke-linecap=\"round\"/>");
            if (hat is not null)
            {
                if (hatIsHair) sb.Append($"<path d=\"M118 178 Q108 60 210 52 Q312 60 302 178 Q280 122 244 104 Q210 94 176 104 Q140 122 118 178 Z\" fill=\"{hatCol}\"/>");
                else { sb.Append($"<path d=\"M130 122 Q142 26 210 24 Q278 26 290 122 Z\" fill=\"{hatCol}\"/><rect x=\"88\" y=\"110\" width=\"244\" height=\"34\" rx=\"17\" fill=\"{Darken(hatCol, 0.12)}\"/>"); }
            }
        }
        else
        {
            var legL = pantsCol ?? leftLeg; var legR = pantsCol ?? rightLeg;
            sb.Append($"<rect x=\"150\" y=\"268\" width=\"52\" height=\"106\" rx=\"14\" fill=\"{legL}\"/><rect x=\"218\" y=\"268\" width=\"52\" height=\"106\" rx=\"14\" fill=\"{legR}\"/>");
            sb.Append($"<rect x=\"86\" y=\"178\" width=\"46\" height=\"116\" rx=\"14\" fill=\"{(shirt is null ? leftArm : shirtCol)}\"/><rect x=\"288\" y=\"178\" width=\"46\" height=\"116\" rx=\"14\" fill=\"{(shirt is null ? rightArm : shirtCol)}\"/>");
            sb.Append($"<circle cx=\"109\" cy=\"300\" r=\"20\" fill=\"{leftArm}\"/><circle cx=\"311\" cy=\"300\" r=\"20\" fill=\"{rightArm}\"/>");
            sb.Append($"<rect x=\"134\" y=\"174\" width=\"152\" height=\"114\" rx=\"18\" fill=\"{shirtCol}\"/><rect x=\"134\" y=\"174\" width=\"152\" height=\"114\" rx=\"18\" fill=\"url(#shade)\"/>");
            sb.Append($"<rect x=\"188\" y=\"158\" width=\"44\" height=\"38\" rx=\"12\" fill=\"{Darken(head, 0.1)}\"/>");
            sb.Append($"<rect x=\"148\" y=\"54\" width=\"124\" height=\"124\" rx=\"32\" fill=\"{head}\"/><rect x=\"148\" y=\"54\" width=\"124\" height=\"124\" rx=\"32\" fill=\"url(#shade)\"/>");
            sb.Append("<ellipse cx=\"186\" cy=\"116\" rx=\"8.5\" ry=\"12\" fill=\"#1c1c22\"/><ellipse cx=\"234\" cy=\"116\" rx=\"8.5\" ry=\"12\" fill=\"#1c1c22\"/>");
            sb.Append("<path d=\"M188 146 Q210 162 232 146\" fill=\"none\" stroke=\"#1c1c22\" stroke-width=\"6.5\" stroke-linecap=\"round\"/>");
            if (hat is not null)
            {
                if (hatIsHair) sb.Append($"<path d=\"M140 122 Q132 32 210 26 Q288 32 280 122 Q260 78 230 66 Q210 60 190 66 Q160 78 140 122 Z\" fill=\"{hatCol}\"/>");
                else { sb.Append($"<path d=\"M152 74 Q162 -4 210 -6 Q258 -4 268 74 Z\" fill=\"{hatCol}\"/><rect x=\"122\" y=\"64\" width=\"176\" height=\"26\" rx=\"13\" fill=\"{Darken(hatCol, 0.12)}\"/>"); }
            }
        }
        sb.Append("</svg>");
        return sb.ToString();
    }

    public static string Item(CatalogItem item, int size)
    {
        var px = Math.Clamp(size, 48, 1024);
        var pal = Palette("item:" + item.Id + ":" + item.Name);
        var c1 = pal[0]; var c2 = pal[1]; var ink = pal[2];
        var type = item.ItemType == ItemType.Bundle ? -1 : item.AssetTypeId;
        var icon = type switch
        {
            8 => "<path d=\"M142 205 Q150 88 210 84 Q270 88 278 205 Z\" fill=\"" + ink + "\"/><rect x=\"92\" y=\"196\" width=\"236\" height=\"36\" rx=\"18\" fill=\"" + ink + "\"/><rect x=\"142\" y=\"178\" width=\"136\" height=\"22\" rx=\"8\" fill=\"#000\" opacity=\".18\"/>",
            41 or 57 or 58 or 79 => "<path d=\"M122 232 Q108 84 210 76 Q312 84 298 232 Q272 158 242 132 Q210 120 178 132 Q148 158 122 232 Z\" fill=\"" + ink + "\"/><path d=\"M132 150 Q210 96 288 150\" fill=\"none\" stroke=\"#000\" stroke-width=\"10\" opacity=\".15\" stroke-linecap=\"round\"/>",
            42 or 43 or 44 or 45 or 46 or 47 or 76 or 77 => "<circle cx=\"210\" cy=\"200\" r=\"104\" fill=\"none\" stroke=\"" + ink + "\" stroke-width=\"18\"/><rect x=\"112\" y=\"168\" width=\"86\" height=\"58\" rx=\"26\" fill=\"none\" stroke=\"" + ink + "\" stroke-width=\"14\"/><rect x=\"222\" y=\"168\" width=\"86\" height=\"58\" rx=\"26\" fill=\"none\" stroke=\"" + ink + "\" stroke-width=\"14\"/><path d=\"M198 192 H222\" stroke=\"" + ink + "\" stroke-width=\"12\"/>",
            2 or 11 or 64 or 65 => "<path d=\"M150 112 L260 112 L326 172 L288 224 L258 198 L258 312 L142 312 L142 198 L112 224 L74 172 Z\" fill=\"" + ink + "\"/><path d=\"M176 112 Q210 162 244 112\" fill=\"none\" stroke=\"#000\" stroke-width=\"10\" opacity=\".16\"/>",
            12 or 66 or 67 or 68 or 69 or 70 or 71 or 72 => "<path d=\"M144 92 H276 L286 326 H222 L210 190 L198 326 H134 Z\" fill=\"" + ink + "\"/><rect x=\"144\" y=\"104\" width=\"132\" height=\"18\" rx=\"6\" fill=\"#000\" opacity=\".18\"/>",
            18 => "<circle cx=\"210\" cy=\"205\" r=\"112\" fill=\"" + ink + "\"/><ellipse cx=\"172\" cy=\"180\" rx=\"13\" ry=\"18\" fill=\"#1d1d24\"/><ellipse cx=\"248\" cy=\"180\" rx=\"13\" ry=\"18\" fill=\"#1d1d24\"/><path d=\"M160 236 Q210 282 260 236\" fill=\"none\" stroke=\"#1d1d24\" stroke-width=\"12\" stroke-linecap=\"round\"/>",
            17 or 27 or 28 or 29 or 30 or 31 => "<rect x=\"176\" y=\"62\" width=\"88\" height=\"80\" rx=\"18\" fill=\"" + ink + "\"/><rect x=\"142\" y=\"154\" width=\"136\" height=\"92\" rx=\"18\" fill=\"" + ink + "\" opacity=\".85\"/><rect x=\"158\" y=\"252\" width=\"44\" height=\"108\" rx=\"14\" fill=\"" + ink + "\" opacity=\".7\"/><rect x=\"218\" y=\"252\" width=\"44\" height=\"108\" rx=\"14\" fill=\"" + ink + "\" opacity=\".7\"/>",
            19 => "<path d=\"M210 62 L252 112 L318 104 L294 166 L344 204 L282 230 L274 294 L210 262 L146 294 L138 230 L76 204 L126 166 L102 104 L168 112 Z\" fill=\"" + ink + "\"/><circle cx=\"210\" cy=\"186\" r=\"34\" fill=\"#000\" opacity=\".16\"/>",
            3 => "<rect x=\"236\" y=\"104\" width=\"22\" height=\"156\" rx=\"10\" fill=\"" + ink + "\"/><path d=\"M236 104 Q300 112 300 158 Q292 190 258 188 Z\" fill=\"" + ink + "\"/><circle cx=\"208\" cy=\"276\" r=\"36\" fill=\"" + ink + "\"/><circle cx=\"286\" cy=\"250\" r=\"36\" fill=\"" + ink + "\"/>",
            -1 => "<rect x=\"112\" y=\"146\" width=\"196\" height=\"156\" rx=\"22\" fill=\"" + ink + "\"/><rect x=\"194\" y=\"118\" width=\"32\" height=\"184\" fill=\"#000\" opacity=\".18\"/><rect x=\"112\" y=\"178\" width=\"196\" height=\"28\" fill=\"#000\" opacity=\".18\"/><path d=\"M170 118 Q210 62 250 118\" fill=\"none\" stroke=\"" + ink + "\" stroke-width=\"22\" stroke-linecap=\"round\"/>",
            92 => "<rect x=\"84\" y=\"112\" width=\"252\" height=\"188\" rx=\"26\" fill=\"#000\" opacity=\".18\"/><circle cx=\"280\" cy=\"164\" r=\"28\" fill=\"" + ink + "\"/><path d=\"M84 282 L166 198 L224 254 L268 212 L336 282 Z\" fill=\"" + ink + "\"/>",
            _ => "<path d=\"M210 88 L318 146 L318 268 L210 330 L102 268 L102 146 Z\" fill=\"" + ink + "\"/><path d=\"M102 146 L210 204 L318 146 M210 204 V330\" fill=\"none\" stroke=\"#000\" stroke-width=\"8\" opacity=\".18\"/>",
        };
        return $"""
<svg xmlns="http://www.w3.org/2000/svg" width="{px}" height="{px}" viewBox="0 0 420 420">
  <defs>
    <linearGradient id="bg" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="{c1}"/><stop offset="1" stop-color="{c2}"/></linearGradient>
    <radialGradient id="glow" cx="50%" cy="35%" r="70%"><stop offset="0" stop-color="#fff" stop-opacity=".28"/><stop offset="1" stop-color="#fff" stop-opacity="0"/></radialGradient>
    <filter id="sh" x="-20%" y="-20%" width="140%" height="140%"><feDropShadow dx="0" dy="9" stdDeviation="9" flood-color="#000" flood-opacity=".25"/></filter>
  </defs>
  <rect width="420" height="420" rx="36" fill="url(#bg)"/>
  <rect width="420" height="420" rx="36" fill="url(#glow)"/>
  <g filter="url(#sh)">{icon}</g>
</svg>
""";
    }

    public static string Generic(string label, long id, int size = 420)
    {
        var px = Math.Clamp(size, 48, 1024);
        var pal = Palette(label + ":" + id);
        var icon = label.Contains("avatar", StringComparison.OrdinalIgnoreCase)
            ? "<rect x=\"168\" y=\"98\" width=\"84\" height=\"84\" rx=\"26\" fill=\"#fff\"/><rect x=\"142\" y=\"198\" width=\"136\" height=\"118\" rx=\"32\" fill=\"#fff\" opacity=\".9\"/>"
            : "<path d=\"M210 92 L320 152 L320 268 L210 328 L100 268 L100 152 Z\" fill=\"#fff\"/><path d=\"M100 152 L210 212 L320 152 M210 212 V328\" fill=\"none\" stroke=\"#000\" stroke-width=\"9\" opacity=\".18\"/>";
        return $"""
<svg xmlns="http://www.w3.org/2000/svg" width="{px}" height="{px}" viewBox="0 0 420 420">
  <defs><linearGradient id="bg" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="{pal[0]}"/><stop offset="1" stop-color="{pal[1]}"/></linearGradient></defs>
  <rect width="420" height="420" rx="36" fill="url(#bg)"/>{icon}
</svg>
""";
    }

    static async Task<(byte[] Bytes, string Type)?> RobloxAssetDataAsync(IHttpClientFactory http, long sourceAssetId)
    {
        if (Remote.TryGetValue(sourceAssetId, out var known) && known.Until > DateTime.UtcNow)
            return known.Bytes is null ? null : (known.Bytes, known.Type);
        try
        {
            using var client = http.CreateClient("cdn");
            client.Timeout = TimeSpan.FromSeconds(4);
            using var meta = await client.GetAsync($"https://thumbnails.roblox.com/v1/assets?assetIds={sourceAssetId}&size=420x420&format=Png&isCircular=false");
            if (!meta.IsSuccessStatusCode) { Remember(sourceAssetId, null, ""); return null; }
            using var doc = JsonDocument.Parse(await meta.Content.ReadAsStringAsync());
            var url = doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array && data.GetArrayLength() > 0
                && data[0].TryGetProperty("imageUrl", out var iu) && iu.ValueKind == JsonValueKind.String ? iu.GetString() : null;
            if (string.IsNullOrWhiteSpace(url)) { Remember(sourceAssetId, null, ""); return null; }
            using var image = await client.GetAsync(url);
            if (!image.IsSuccessStatusCode) { Remember(sourceAssetId, null, ""); return null; }
            var bytes = await image.Content.ReadAsByteArrayAsync();
            if (bytes.Length < 32) { Remember(sourceAssetId, null, ""); return null; }
            var type = CleanType(image.Content.Headers.ContentType?.ToString(), bytes);
            Remember(sourceAssetId, bytes, type);
            return (bytes, type);
        }
        catch
        {
            Remember(sourceAssetId, null, "");
            return null;
        }
    }

    public static async Task<string?> RobloxAssetAsync(IHttpClientFactory http, long sourceAssetId, int size)
    {
        var data = await RobloxAssetDataAsync(http, sourceAssetId);
        return data is null ? null : Register(data.Value.Bytes, data.Value.Type);
    }

    static void Remember(long sourceAssetId, byte[]? bytes, string type)
    {
        if (Remote.Count > 4000) Remote.Clear();
        Remote[sourceAssetId] = (bytes, type, DateTime.UtcNow.Add(bytes is null ? TimeSpan.FromMinutes(2) : TimeSpan.FromHours(6)));
    }
}
