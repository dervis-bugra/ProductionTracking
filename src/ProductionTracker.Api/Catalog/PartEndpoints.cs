using Microsoft.EntityFrameworkCore;
using ProductionTracker.Api.Common;
using ProductionTracker.Domain.Entities;
using ProductionTracker.Infrastructure;

namespace ProductionTracker.Api.Catalog;

// Parça uçları. RawMaterialId boşsa parça satın alınır, doluysa o levhadan kesilir.
public static class PartEndpoints
{
    public record PartCreate(string Name, int? RawMaterialId, decimal Width, decimal Length, decimal Height, int Stock);
    public record PartUpdate(string Name, int? RawMaterialId, decimal Width, decimal Length, decimal Height);
    public record PartResponse(int Id, string Name, int? RawMaterialId, bool IsPurchased,
        decimal Width, decimal Length, decimal Height, int Stock, decimal Volume);

    public static void MapPartEndpoints(this WebApplication app)
    {
        var g = app.MapGroup("/parts").RequireAuthorization();

        g.MapGet("/", List);
        g.MapGet("/{id:int}", Get);
        g.MapPost("/", Create).RequireAuthorization("AdminOnly");
        g.MapPut("/{id:int}", Update).RequireAuthorization("AdminOnly");
        g.MapDelete("/{id:int}", Delete).RequireAuthorization("AdminOnly");
    }

    private static PartResponse ToResponse(Part p) =>
        new(p.Id, p.Name, p.RawMaterialId, p.IsPurchased, p.Width, p.Length, p.Height, p.Stock, p.Volume);

    private static async Task<IResult> List(AppDbContext db)
    {
        var items = await db.Parts.AsNoTracking().OrderBy(p => p.Id).ToListAsync();
        return Results.Ok(items.Select(ToResponse));
    }

    private static async Task<IResult> Get(int id, AppDbContext db)
    {
        var item = await db.Parts.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id);
        return item is null ? Results.NotFound() : Results.Ok(ToResponse(item));
    }

    // Kutu başka bir kutuya sığar mı: boyutlar büyükten küçüğe sıralanıp tek tek karşılaştırılır
    // (döndürmeye izin verilir)
    private static bool Fits(decimal w, decimal l, decimal h, RawMaterial sheet)
    {
        var part = new[] { w, l, h }.OrderDescending().ToArray();
        var big = new[] { sheet.Width, sheet.Length, sheet.Height }.OrderDescending().ToArray();
        return part.Zip(big).All(x => x.First <= x.Second);
    }

    private static async Task<ErrorBag> ValidateAsync(
        string name, int? rawMaterialId, decimal w, decimal l, decimal h, AppDbContext db)
    {
        var errors = new ErrorBag().NotEmpty("name", name);

        if (rawMaterialId is null)
        {
            // Satın alınan parçanın ölçüsü bilinmeyebilir, ama eksi olamaz
            return errors.NotNegative("width", w).NotNegative("length", l).NotNegative("height", h);
        }

        errors.Positive("width", w).Positive("length", l).Positive("height", h);
        if (errors.HasErrors) return errors;

        var sheet = await db.RawMaterials.AsNoTracking().FirstOrDefaultAsync(r => r.Id == rawMaterialId);
        if (sheet is null) errors.Add("rawMaterialId", "Böyle bir ham madde yok.");
        else if (!Fits(w, l, h, sheet)) errors.Add("dimensions", "Parça bu levhadan çıkamaz: levhaya sığmıyor.");
        return errors;
    }

    private static async Task<IResult> Create(PartCreate req, AppDbContext db, HttpContext http)
    {
        var errors = (await ValidateAsync(req.Name, req.RawMaterialId, req.Width, req.Length, req.Height, db))
            .NotNegative("stock", req.Stock);
        if (errors.HasErrors) return errors.ToResult();

        var entity = new Part
        {
            Name = req.Name.Trim(), RawMaterialId = req.RawMaterialId,
            Width = req.Width, Length = req.Length, Height = req.Height, Stock = req.Stock
        };
        db.Parts.Add(entity);

        if (req.Stock > 0)
            db.StockMovements.Add(new StockMovement { Part = entity, Change = req.Stock, Reason = "Başlangıç stoku" });

        db.AddAudit(http, "part_created");
        return await db.TrySaveAsync() ?? Results.Created($"/parts/{entity.Id}", ToResponse(entity));
    }

    private static async Task<IResult> Update(int id, PartUpdate req, AppDbContext db, HttpContext http)
    {
        var errors = await ValidateAsync(req.Name, req.RawMaterialId, req.Width, req.Length, req.Height, db);
        if (errors.HasErrors) return errors.ToResult();

        var entity = await db.Parts.FindAsync(id);
        if (entity is null) return Results.NotFound();

        entity.Name = req.Name.Trim();
        entity.RawMaterialId = req.RawMaterialId;
        entity.Width = req.Width;
        entity.Length = req.Length;
        entity.Height = req.Height;
        db.AddAudit(http, "part_updated");

        return await db.TrySaveAsync() ?? Results.Ok(ToResponse(entity));
    }

    private static async Task<IResult> Delete(int id, AppDbContext db, HttpContext http)
    {
        var entity = await db.Parts.FindAsync(id);
        if (entity is null) return Results.NotFound();

        db.Parts.Remove(entity);
        db.AddAudit(http, "part_deleted");
        return await db.TrySaveAsync() ?? Results.NoContent();
    }
}
