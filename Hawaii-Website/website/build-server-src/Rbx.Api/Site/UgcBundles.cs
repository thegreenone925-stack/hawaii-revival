using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;
using Rbx.Api.Controllers;

namespace Rbx.Api.Site;

public partial class UgcController
{
    sealed record BundlePart(long Id, string Type, string Name, int? AssetType);
    sealed record SourceBundle(long Id, string Name, string BundleType, BundlePart[] Items);

    async Task<(SourceBundle Source, int Type, BundlePart[] Parts)> ResolveBundle(long id)
    {
        SourceBundle? source;
        try
        {
            source = await http.CreateClient().GetFromJsonAsync<SourceBundle>(
                $"https://catalog.roblox.com/v1/bundles/{id}/details", HttpContext.RequestAborted);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
        {
            throw ApiException.BadRequest(1, "Could not load this Roblox bundle. Check the link and try again.");
        }
        if (source?.Id != id || source.Items == null) throw ApiException.NotFound("Bundle not found.");
        var type = BundlesController.TypeNames.FirstOrDefault(x => x.Value == source.BundleType).Key;
        var parts = source.Items.Where(p => p.Type == "Asset").DistinctBy(p => p.Id).ToArray();
        if (type == 0 || parts.Length is 0 or > 100 || parts.Any(p => p.Id <= 0 || p.AssetType is null or <= 0))
            throw ApiException.BadRequest(2, "This bundle has missing or unsupported item information.");
        return (source, type, parts);
    }

    [HttpGet("/_h/create-api/ugc/bundles/{id:long}/preview")]
    public async Task<object> PreviewBundle(long id)
    {
        await Whitelisted();
        var (source, _, parts) = await ResolveBundle(id);
        return new { source.Name, count = parts.Length };
    }

    async Task<object> ImportBundle(User user, long id, FetchRequest request)
    {
        var (source, type, parts) = await ResolveBundle(id);
        var title = string.IsNullOrWhiteSpace(request.Name) ? source.Name : request.Name.Trim();
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({id})");
        var imports = db.CatalogItems.Where(i => i.ItemType == ItemType.Bundle && i.SourceAssetId == id);
        if (await imports.AnyAsync(i => i.TakenDownAt != null)) throw ApiException.Forbidden(4, "This bundle is unavailable.");
        var bundle = await imports.FirstOrDefaultAsync(i => i.CreatorType == CreatorType.User && i.CreatorTargetId == user.Id);
        if (bundle != null)
        {
            if (bundle.TakenDownAt != null) throw ApiException.Forbidden(4, "This bundle is unavailable.");
            var owned = await db.BundleItems.Where(b => b.BundleId == bundle.Id).Select(b => b.CatalogItemId).ToListAsync();
            await PurchasedBundleOutfits.GrantContentsAsync(db,user.Id,[..owned,bundle.Id],AcquisitionKind.CreatorCopy);
        }
        else
        {
            var items = new List<CatalogItem>();
            foreach (var part in parts)
            {
                var item = await db.CatalogItems.FirstOrDefaultAsync(i => i.ItemType == ItemType.Asset && i.SourceAssetId == part.Id && i.AssetTypeId == part.AssetType);
                if (item?.TakenDownAt != null) throw ApiException.Forbidden(4, "This bundle includes an unavailable item.");
                if (item == null)
                {
                    item = new CatalogItem { AssetTypeId = part.AssetType!.Value, SourceAssetId = part.Id,
                        CreatorType = CreatorType.User, CreatorTargetId = user.Id, Source = RowSource.Operator,
                        Name = part.Name[..Math.Min(60,part.Name.Length)] };
                    db.CatalogItems.Add(item);
                }
                items.Add(item);
            }
            await db.SaveChangesAsync();
            bundle = await OperatorCommands.CreateBundleAsync(db, title[..Math.Min(50,title.Length)], request.Description ?? "", type, null, items.Select(i => i.Id).ToList(),user.Id);
            bundle.SourceAssetId = id;
            db.AdminAudit.Add(new AdminAuditEntry { AdminUserId = user.Id, Action = "bundle-import", TargetType = "CatalogItem", TargetId = bundle.Id, Details = $"Roblox bundle {id}" });
            await db.SaveChangesAsync();
        }
        await tx.CommitAsync();
        return new { bundleId = bundle.Id, canConfigure = bundle.CreatorType == CreatorType.User && bundle.CreatorTargetId == user.Id, status = "Approved" };
    }
}
