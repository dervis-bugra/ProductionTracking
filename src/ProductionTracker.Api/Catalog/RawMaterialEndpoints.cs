using Microsoft.EntityFrameworkCore;
using ProductionTracker.Api.Common;
using ProductionTracker.Domain.Entities;
using ProductionTracker.Infrastructure;

namespace ProductionTracker.Api.Catalog;

// Ham madde (levha) uçları. Okumak için giriş yeterli, yazmak için Admin gerekir.
// Stok doğrudan düzenlenmez: başlangıç stoku oluştururken girilir ve StockMovement'a yazılır.
public static class RawMaterialEndpoints
{
    public record RawMaterialCreate(string Name, decimal Width, decimal Length, decimal Height, int Stock);
    public record RawMaterialUpdate(string Name, decimal Width, decimal Length, decimal Height);
    public record RawMaterialResponse(int Id, string Name, decimal Width, decimal Length, decimal Height,
        int Stock, decimal RemainingVolume, decimal Volume);

    public static void MapRawMaterialEndpoints(this WebApplication app)
    {
        var g = app.MapGroup("/raw-materials").RequireAuthorization();

        g.MapGet("/", List);
        g.MapGet("/{id:int}", Get);
        g.MapPost("/", Create).RequireAuthorization("AdminOnly");
        g.MapPut("/{id:int}", Update).RequireAuthorization("AdminOnly");
        g.MapDelete("/{id:int}", Delete).RequireAuthorization("AdminOnly");
    }

    private static RawMaterialResponse ToResponse(RawMaterial r) =>
        new(r.Id, r.Name, r.Width, r.Length, r.Height, r.Stock, r.RemainingVolume, r.Volume);

    // Volume veritabanında yok (hesaplanan özellik), o yüzden önce listeyi çekip sonra dönüştürüyoruz
    private static async Task<IResult> List(AppDbContext db)
    {
        var items = await db.RawMaterials.AsNoTracking().OrderBy(r => r.Id).ToListAsync();
        return Results.Ok(items.Select(ToResponse));
    }

    private static async Task<IResult> Get(int id, AppDbContext db)
    {
        var item = await db.RawMaterials.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id);
        return item is null ? Results.NotFound() : Results.Ok(ToResponse(item));
    }

    private static ErrorBag Validate(string name, decimal width, decimal length, decimal height) =>
        new ErrorBag().NotEmpty("name", name)
            .Positive("width", width).Positive("length", length).Positive("height", height);

    private static async Task<IResult> Create(RawMaterialCreate req, AppDbContext db, HttpContext http)
    {
        var errors = Validate(req.Name, req.Width, req.Length, req.Height).NotNegative("stock", req.Stock);
        if (errors.HasErrors) return errors.ToResult();

        var entity = new RawMaterial
        {
            Name = req.Name.Trim(), Width = req.Width, Length = req.Length, Height = req.Height, Stock = req.Stock
        };
        db.RawMaterials.Add(entity);

        if (req.Stock > 0)
            db.StockMovements.Add(new StockMovement { RawMaterial = entity, Change = req.Stock, Reason = "Başlangıç stoku" });

        db.AddAudit(http, "rawmaterial_created");

        // Hepsi tek SaveChanges: ya hepsi kaydolur ya hiçbiri
        return await db.TrySaveAsync() ?? Results.Created($"/raw-materials/{entity.Id}", ToResponse(entity));
    }

    private static async Task<IResult> Update(int id, RawMaterialUpdate req, AppDbContext db, HttpContext http)
    {
        var errors = Validate(req.Name, req.Width, req.Length, req.Height);
        if (errors.HasErrors) return errors.ToResult();

        var entity = await db.RawMaterials.FindAsync(id);
        if (entity is null) return Results.NotFound();

        entity.Name = req.Name.Trim();
        entity.Width = req.Width;
        entity.Length = req.Length;
        entity.Height = req.Height;
        db.AddAudit(http, "rawmaterial_updated");

        return await db.TrySaveAsync() ?? Results.Ok(ToResponse(entity));
    }

    private static async Task<IResult> Delete(int id, AppDbContext db, HttpContext http)
    {
        var entity = await db.RawMaterials.FindAsync(id);
        if (entity is null) return Results.NotFound();

        db.RawMaterials.Remove(entity);
        db.AddAudit(http, "rawmaterial_deleted");

        // Bağlı parça ya da stok hareketi varsa veritabanı silmeyi reddeder (409)
        return await db.TrySaveAsync() ?? Results.NoContent();
    }
}
