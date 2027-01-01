using Microsoft.AspNetCore.Mvc;

namespace Rbx.Api.Site;


[ApiController]
public class BrandController : ControllerBase
{
    static readonly Dictionary<string, string> Files = new(StringComparer.Ordinal)
    {
        ["wordmark.png"] = "image/png", ["mark.png"] = "image/png", ["icon.png"] = "image/png", ["favicon.png"] = "image/png",
        ["brand.js"] = "text/javascript; charset=utf-8", ["brand.css"] = "text/css; charset=utf-8",
    };

    [HttpGet("/brand/{name}")]
    public IActionResult Get(string name)
    {
        if (!Files.TryGetValue(name, out var type)) return NotFound();
        Response.Headers.CacheControl = "no-cache";
        return PhysicalFile(Path.Combine(AppContext.BaseDirectory, "Site", "brand", name), type);
    }
}
