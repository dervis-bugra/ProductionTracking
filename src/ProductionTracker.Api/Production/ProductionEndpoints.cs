using Microsoft.EntityFrameworkCore;
using ProductionTracker.Api.Common;
using ProductionTracker.Application.Production;
using ProductionTracker.Domain.Entities;
using ProductionTracker.Infrastructure;

namespace ProductionTracker.Api.Production;

// Üretim: ürünün reçetesine göre parçaları hazırlar (gerekirse levhadan keser), hurdayı kaydeder, ürün stoğunu artırır.
// Algoritma Application/Production/ProductionPlanner.cs içinde; burası yalnızca veriyi okur ve tek işlemde kaydeder.
public static class ProductionEndpoints
{
    private const int MaxQuantity = 10_000;

    public record ProductionRequest(int ProductId, int Quantity);
    public record ScrapResponse(string Type, int? RawMaterialId, int? PartId, decimal Volume, int Quantity);
    public record ProductionResponse(int Id, int ProductId, string? ProductName, int Quantity, DateTime CreatedAt,
        List<ScrapResponse> Scraps);

    public static void MapProductionEndpoints(this WebApplication app)
    {
        var g = app.MapGroup("/production").RequireAuthorization();

        g.MapGet("/", List);
        g.MapPost("/", Run);
    }

    private static ProductionResponse ToResponse(ProductionRun r) =>
        new(r.Id, r.ProductId, r.Product?.Name, r.Quantity, r.CreatedAt,
            r.Scraps.OrderBy(s => s.Id).Select(s => new ScrapResponse(s.Type.ToString(), s.RawMaterialId, s.PartId, s.Volume, s.Quantity)).ToList());

    private static async Task<IResult> List(AppDbContext db)
    {
        var runs = await db.ProductionRuns.AsNoTracking().Include(r => r.Product).Include(r => r.Scraps)
            .OrderByDescending(r => r.Id).Take(100).ToListAsync();
        return Results.Ok(runs.Select(ToResponse));
    }

    // Tüm üretim tek SaveChanges'te kaydedilir (tek işlem): ya hepsi (stok, hurda, hareketler) ya hiçbiri.
    private static async Task<IResult> Run(ProductionRequest req, AppDbContext db, ProductionPlanner planner, HttpContext http)
    {
        var errors = new ErrorBag().InRange("quantity", req.Quantity, 1, MaxQuantity);
        if (errors.HasErrors) return errors.ToResult();

        return await db.ExecuteWithRetryAsync(async () =>
        {
            var product = await db.Products
                .Include(p => p.Parts).ThenInclude(pp => pp.Part).ThenInclude(part => part!.RawMaterial)
                .FirstOrDefaultAsync(p => p.Id == req.ProductId);
            if (product is null) return Results.NotFound();

            var result = planner.Produce(product, req.Quantity, $"Üretim: {product.Name} x{req.Quantity}");

            var run = new ProductionRun
            {
                Product = product,
                UserId = http.GetUserId() ?? throw new InvalidOperationException("Kullanıcı kimliği yok."),
                Quantity = req.Quantity
            };
            db.ProductionRuns.Add(run);
            foreach (var scrap in result.Scraps) db.ScrapRecords.Add(scrap.ToRecord(run));
            foreach (var change in result.Changes) db.StockMovements.Add(change.ToMovement());
            db.AddAudit(http, "production_run");

            await db.SaveChangesAsync();

            return Results.Created($"/production/{run.Id}", ToResponse(run));
        });
    }
}
