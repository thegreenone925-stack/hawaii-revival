using System.Text.RegularExpressions;

namespace Rbx.Api.Site;





public static partial class SiteRewrite
{
    [GeneratedRegex(@"(?:https?:)?(?<s>\\?/\\?/)(?:(?<h>[a-z0-9-]+)\.)?roblox\.com(?![a-z0-9.-])", RegexOptions.IgnoreCase)]
    private static partial Regex ApiHost();

    [GeneratedRegex(@"(?:https?:)?(?<s>\\?/\\?/)(?<h>js|css|static|images)\.rbxcdn\.com", RegexOptions.IgnoreCase)]
    private static partial Regex CdnHost();

    [GeneratedRegex(@"(?:https?:)?(?<s>\\?/\\?/)(?<h>www-assets|cms-media)\.roblox\.com", RegexOptions.IgnoreCase)]
    private static partial Regex RobloxStaticHost();

    
    [GeneratedRegex(@"(?<q>[""'])https?://(?<h>[a-z0-9-]+)\.\k<q>\.concat\((?<v>[A-Za-z_$][\w$.]*)(?=[,)])", RegexOptions.IgnoreCase)]
    private static partial Regex ConcatHost();

    
    
    [GeneratedRegex(@"(?<q>[""'])https?://(?<h>[a-z0-9-]+)\.\k<q>\+(?<v>\([A-Za-z_$][\w$]*=[A-Za-z_$][\w$.]*\)|[A-Za-z_$][\w$.]*)", RegexOptions.IgnoreCase)]
    private static partial Regex PlusHost();

    
    [GeneratedRegex(@"(?:https?:)?(?<s>\\?/\\?/)apis\.rbxcdn\.com", RegexOptions.IgnoreCase)]
    private static partial Regex ApisCdnHost();

    [GeneratedRegex(@"new URL\((""""\.concat\(this\.baseUrl,""/e\.png""\))\)")]
    private static partial Regex EventStreamUrl();

    [GeneratedRegex(@"(\b(?:eF|em\(eF)|\b[A-Za-z$]{1,3})\(new URL\(e\)\)")]
    private static partial Regex CoreLibNewUrl();

    [GeneratedRegex(@"if\(!(?<a>[A-Za-z$]{1,3})\.some\(function\((?<t>[A-Za-z$]{1,3})\)\{return \k<t>\.startsWith\(""\.""\)\?(?<u>[A-Za-z$]{1,3})\.hostname")]
    private static partial Regex CoreLibAllowlist();

    [GeneratedRegex(@"!(?<f>[A-Za-z$]{1,3})\((?<r>[A-Za-z$]{1,3}),(?<u>[A-Za-z$]{1,3})\.protocol\)\)return (?<y>[A-Za-z$]{1,3})\(\{code:""ForbiddenScheme""")]
    private static partial Regex CoreLibScheme();

    [GeneratedRegex(@"(?<pre>\{key:""withPath"",value:function\((?<e>[A-Za-z$]{1,3})\)\{var (?<n>[A-Za-z$]{1,3})=[A-Za-z$]{1,3}\(this\.url\);return )\k<n>\.pathname=\k<e>,")]
    private static partial Regex CoreLibWithPath();

    [GeneratedRegex(@"(?:https?:)?//[a-z0-9]+\.ingest(?:\.[a-z]+)?\.sentry\.io", RegexOptions.IgnoreCase)]
    private static partial Regex Sentry();

    
    [GeneratedRegex(@"""https://[0-9a-f]{16,}@(?:[a-z0-9]+\.ingest(?:\.[a-z]+)?\.sentry\.io|sentry[a-z0-9.-]*\.(?:rbxinfra|rbx)\.com)/\d+""", RegexOptions.IgnoreCase)]
    private static partial Regex SentryDsn();

    [GeneratedRegex(@"(?:https?:)?//c\.ns1p\.net", RegexOptions.IgnoreCase)]
    private static partial Regex Ns1p();

    
    
    [GeneratedRegex(@"""https://t""\.concat\(\([A-Za-z_$][\w$]*%8\)\.toString\(\),""\.rbxcdn\.com/""\)")]
    private static partial Regex Thumbnails3dHost();

    
    [GeneratedRegex(@"return""https://create\.""\.concat\([\w$]+\.includes\([\w$]+\)\?""roblox\.com"":[\w$]+,""/""\)")]
    private static partial Regex CreateLink();

    
    [GeneratedRegex(@"(?:©|\\u00[aA]9|&copy;|&#169;) ?(?:\{\w+\}|\d{4}) Roblox Corporation\. Roblox, the Roblox logo and Powering Imagination[^""<\\]*")]
    private static partial Regex FooterLegal();

    public static string Text(string s)
    {
        s = CreateLink().Replace(s, "return\"/creator-hub\""); 
        s = FooterLegal().Replace(s, "ryzon.wtf"); 
        
        s = s.Replace("\"roblox-player\"", "\"ryzonx-player\"");
        s = Ns1p().Replace(s, "/_h/ns1p"); 
        s = SentryDsn().Replace(s, "\"\""); 
        
        
        s = s.Replace("shouldShowUpsell:!c,isOutOfTrades", "shouldShowUpsell:!1,isOutOfTrades");
        s = Sentry().Replace(s, "/_h/sentry");
        s = ConcatHost().Replace(s, m => $"{m.Groups["q"].Value}{HostPath(m.Groups["h"].Value)}{m.Groups["q"].Value}.concat(\"\"");
        s = PlusHost().Replace(s, m => $"{m.Groups["q"].Value}{HostPath(m.Groups["h"].Value)}{m.Groups["q"].Value}+(({m.Groups["v"].Value}),\"\")");
        
        s = s.Replace("location.protocol+\"//\"+window.location.hostname", "location.protocol+\"//\"+window.location.host");
        s = s.Replace(".concat(window.location.protocol,\"//\").concat(window.location.hostname)", ".concat(window.location.protocol,\"//\").concat(window.location.host)");
        
        s = s.Replace(":\"People You May Know\"", ":\"People You Should Add\"");
        
        
        s = s.Replace("function(e){return e.hasVerifiedBadge}",
            "function(e){return e.hasVerifiedBadge||!0===(window.Roblox&&window.Roblox.CurrentUser&&window.Roblox.CurrentUser.hasVerifiedBadge)}");
        
        s = Thumbnails3dHost().Replace(s, "\"/thumbs/3d/\"");
        
        s = EventStreamUrl().Replace(s, "new URL($1,window.location.href)");
        
        
        s = CoreLibNewUrl().Replace(s, "$1(new URL(e,window.location.href))");
        
        
        s = s.Replace("{key:\"new\",value:function(e,n){return e.port=\"\",new t(e,n)}",
                      "{key:\"new\",value:function(e,n){return e.hostname!==window.location.hostname&&(e.port=\"\"),new t(e,n)}");
        s = CoreLibWithPath().Replace(s, m => $"{m.Groups["pre"].Value}{m.Groups["n"].Value}.pathname=((/^\\/_h\\/[^/]+/.exec({m.Groups["n"].Value}.pathname)||[\"\"])[0])+{m.Groups["e"].Value},");
        s = CoreLibScheme().Replace(s, "!(${u}.protocol===window.location.protocol||${f}(${r},${u}.protocol)))return ${y}({code:\"ForbiddenScheme\"");
        s = CoreLibAllowlist().Replace(s, "if(${u}.hostname!==window.location.hostname&&!${a}.some(function(${t}){return ${t}.startsWith(\".\")?${u}.hostname");
        s = ApisCdnHost().Replace(s, m => Prefix(m, "/_h/apis"));
        s = CdnHost().Replace(s, m => Prefix(m, "/cdn/" + m.Groups["h"].Value.ToLowerInvariant()));
        s = RobloxStaticHost().Replace(s, m => Prefix(m, "/cdn/" + m.Groups["h"].Value.ToLowerInvariant())); 
        
        
        return ApiHost().Replace(s, m =>
        {
            if (!m.Groups["h"].Success || m.Groups["h"].Value.Equals("www", StringComparison.OrdinalIgnoreCase)) return "";
            var h = m.Groups["h"].Value.ToLowerInvariant();
            return ExternalSites.Contains(h) ? m.Value : Prefix(m, "/_h/" + h); 
        });
    }

    
    
    
    
    public static readonly string Stamp = DateTime.UtcNow.ToString("yyMMddHHmmss");

    [GeneratedRegex(@"([""']/cdn/(?:js|css)/[^""'?#]+)(?=[""'])")]
    private static partial Regex CdnReference();

    
    public static string Html(string s) => InjectSiteCss(Brand(CdnReference().Replace(Text(s), "$1?v=" + Stamp)));

    [GeneratedRegex(@"<link\b[^>]*\brel=""(?:shortcut )?(?:apple-touch-)?icon[^""]*""[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex IconLink();

    [GeneratedRegex(@"<title>[^<]*</title>", RegexOptions.IgnoreCase)]
    private static partial Regex Title();

    
    
    static string Brand(string html)
    {
        html = IconLink().Replace(html, "");
        return Title().Replace(html, m => m.Value.Replace("Roblox", "Rikorl"));
    }

    
    
    
    
    
    const string SiteCss =
        "<style id=\"rbx-site-css\">" +
        "li.age-bracket-label>a>section{display:flex;align-items:center;align-self:center}" +
        "</style>" +
        "<link rel=\"icon\" type=\"image/png\" href=\"/brand/favicon.png\">" +
        "<link rel=\"apple-touch-icon\" href=\"/brand/icon.png\">" +
        "<link rel=\"stylesheet\" href=\"/brand/brand.css\">" +
        "<script src=\"/brand/brand.js\" defer></script>";

    static string InjectSiteCss(string html)
    {
        var i = html.IndexOf("</head>", StringComparison.Ordinal);
        return i < 0 ? html : html[..i] + SiteCss + html[i..];
    }

    
    static string HostPath(string host) => host.Equals("www", StringComparison.OrdinalIgnoreCase) ? "" : "/_h/" + host.ToLowerInvariant();

    
    static readonly HashSet<string> ExternalSites = ["blog", "en.help", "help", "corp", "devforum", "about", "careers", "investor"];

    static string Prefix(Match m, string path) => m.Groups["s"].Value.Contains('\\') ? path.Replace("/", "\\/") : path;

    public static bool IsText(string? contentType) =>
        contentType is not null && (contentType.Contains("javascript") || contentType.Contains("css") || contentType.Contains("json") || contentType.Contains("html"));
}
