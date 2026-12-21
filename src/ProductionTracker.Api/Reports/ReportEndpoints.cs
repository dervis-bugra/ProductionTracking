using Microsoft.EntityFrameworkCore;
using ProductionTracker.Infrastructure;

namespace ProductionTracker.Api.Reports;

// Raporlar: yalnızca okuma. Toplamlar veritabanında hesaplanır (hepsini belleğe çekmeyiz).
public static class ReportEndpoints
{
    public static void MapReportEndpoints(this WebApplication app)
    {
        var g = app.MapGroup("/reports").RequireAuthorization();

        g.MapGet("/scrap", Scrap);
        g.MapGet("/low-stock", LowStock);
    }

    // Hurda özeti: türe göre toplam, ham maddeye göre kesim artığı, parçaya göre hatalı adet
    private static async Task<IResult> Scrap(AppDbContext db)
    {
        var byType = await db.ScrapRecords.AsNoTracking()
            .GroupBy(s => s.Type)
            .Select(g => new { type = g.Key.ToString(), totalVolume = g.Sum(s => s.Volume), pieces = g.Sum(s => s.Quantity) })
            .ToListAsync();

        var offcutByMaterial = await db.ScrapRecords.AsNoTracking()
            .Where(s => s.RawMaterialId != null)
            .GroupBy(s => new { s.RawMaterialId, s.RawMaterial!.Name })
            .Select(g => new { rawMaterialId = g.Key.RawMaterialId, name = g.Key.Name, totalVolume = g.Sum(s => s.Volume), pieces = g.Sum(s => s.Quantity) })
            .ToListAsync();

        var defectByPart = await db.ScrapRecords.AsNoTracking()
            .Where(s => s.PartId != null)
            .GroupBy(s => new { s.PartId, s.Part!.Name })
            .Select(g => new { partId = g.Key.PartId, name = g.Key.Name, defectCount = g.Sum(s => s.Quantity), totalVolume = g.Sum(s => s.Volume) })
            .ToListAsync();

        return Results.Ok(new { byType, offcutByMaterial, defectByPart });
    }

    // Stoğu verilen eşiğin altında (ya da eşit) olanlar: ham madde, parça, ürün
    private static async Task<IResult> LowStock(AppDbContext db, int threshold = 5)
    {
        if (threshold < 0 || threshold > 1_000_000)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["threshold"] = ["0 ile 1.000.000 arasında olmalı."] });

        var rawMaterials = await db.RawMaterials.AsNoTracking().Where(r => r.Stock <= threshold)
            .OrderBy(r => r.Stock).Select(r => new { r.Id, r.Name, r.Stock }).ToListAsync();
        var parts = await db.Parts.AsNoTracking().Where(p => p.Stock <= threshold)
            .OrderBy(p => p.Stock).Select(p => new { p.Id, p.Name, p.Stock }).ToListAsync();
        var products = await db.Products.AsNoTracking().Where(p => p.Stock <= threshold)
            .OrderBy(p => p.Stock).Select(p => new { p.Id, p.Name, p.Stock }).ToListAsync();

        return Results.Ok(new { threshold, rawMaterials, parts, products });
    }
}
