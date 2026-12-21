using Microsoft.EntityFrameworkCore;
using ProductionTracker.Api.Common;
using ProductionTracker.Domain.Entities;
using ProductionTracker.Infrastructure;

namespace ProductionTracker.Api.Catalog;

// Ürün uçları. Ürünün reçetesi (hangi parçadan kaç adet) ürünle birlikte gelir ve güncellenir.
public static class ProductEndpoints
{
    public record RecipeLine(int PartId, int Quantity);
    public record ProductCreate(string Name, decimal Price, int Stock, List<RecipeLine> Recipe);
    public record ProductUpdate(string Name, decimal Price, List<RecipeLine> Recipe);
    public record RecipeLineResponse(int PartId, string? PartName, int Quantity);
    public record ProductResponse(int Id, string Name, decimal Price, int Stock, List<RecipeLineResponse> Recipe);

    public static void MapProductEndpoints(this WebApplication app)
    {
        var g = app.MapGroup("/products").RequireAuthorization();

        g.MapGet("/", List);
        g.MapGet("/{id:int}", Get);
        g.MapPost("/", Create).RequireAuthorization("AdminOnly");
        g.MapPut("/{id:int}", Update).RequireAuthorization("AdminOnly");
        g.MapDelete("/{id:int}", Delete).RequireAuthorization("AdminOnly");
    }

    private static ProductResponse ToResponse(Product p) =>
        new(p.Id, p.Name, p.Price, p.Stock,
            p.Parts.OrderBy(x => x.PartId).Select(x => new RecipeLineResponse(x.PartId, x.Part?.Name, x.Quantity)).ToList());

    private static IQueryable<Product> WithRecipe(AppDbContext db) =>
        db.Products.Include(p => p.Parts).ThenInclude(pp => pp.Part);

    private static async Task<IResult> List(AppDbContext db)
    {
        var items = await WithRecipe(db).AsNoTracking().OrderBy(p => p.Id).ToListAsync();
        return Results.Ok(items.Select(ToResponse));
    }

    private static async Task<IResult> Get(int id, AppDbContext db)
    {
        var item = await WithRecipe(db).AsNoTracking().FirstOrDefaultAsync(p => p.Id == id);
        return item is null ? Results.NotFound() : Results.Ok(ToResponse(item));
    }

    // Reçete kuralları: en az bir satır, adet > 0, aynı parça iki kez yazılamaz, parça var olmalı
    private static async Task<ErrorBag> ValidateAsync(string name, decimal price, List<RecipeLine>? recipe, AppDbContext db)
    {
        var errors = new ErrorBag().NotEmpty("name", name).NotNegative("price", price);

        if (recipe is null || recipe.Count == 0) return errors.Add("recipe", "Reçete en az bir satır içermeli.");
        if (recipe.Any(x => x.Quantity <= 0)) return errors.Add("recipe", "Her satırın adedi sıfırdan büyük olmalı.");
        if (recipe.Select(x => x.PartId).Distinct().Count() != recipe.Count)
            return errors.Add("recipe", "Aynı parça reçetede iki kez yazılamaz.");

        var ids = recipe.Select(x => x.PartId).ToList();
        var found = await db.Parts.CountAsync(p => ids.Contains(p.Id));
        if (found != ids.Count) errors.Add("recipe", "Reçetedeki parçalardan biri bulunamadı.");
        return errors;
    }

    private static async Task<IResult> Create(ProductCreate req, AppDbContext db, HttpContext http)
    {
        var errors = (await ValidateAsync(req.Name, req.Price, req.Recipe, db)).NotNegative("stock", req.Stock);
        if (errors.HasErrors) return errors.ToResult();

        var entity = new Product
        {
            Name = req.Name.Trim(), Price = req.Price, Stock = req.Stock,
            Parts = req.Recipe.Select(x => new ProductPart { PartId = x.PartId, Quantity = x.Quantity }).ToList()
        };
        db.Products.Add(entity);

        if (req.Stock > 0)
            db.StockMovements.Add(new StockMovement { Product = entity, Change = req.Stock, Reason = "Başlangıç stoku" });

        db.AddAudit(http, "product_created");

        var failure = await db.TrySaveAsync();
        if (failure is not null) return failure;

        // Cevapta parça adları da olsun diye reçeteyle birlikte yeniden oku
        var saved = await WithRecipe(db).AsNoTracking().FirstAsync(p => p.Id == entity.Id);
        return Results.Created($"/products/{entity.Id}", ToResponse(saved));
    }

    private static async Task<IResult> Update(int id, ProductUpdate req, AppDbContext db, HttpContext http)
    {
        var errors = await ValidateAsync(req.Name, req.Price, req.Recipe, db);
        if (errors.HasErrors) return errors.ToResult();

        var entity = await db.Products.Include(p => p.Parts).FirstOrDefaultAsync(p => p.Id == id);
        if (entity is null) return Results.NotFound();

        entity.Name = req.Name.Trim();
        entity.Price = req.Price;

        // Reçeteyi eşitle: olan satırın adedini güncelle, olmayanı ekle, istekte olmayanı sil
        foreach (var line in req.Recipe)
        {
            var existing = entity.Parts.FirstOrDefault(x => x.PartId == line.PartId);
            if (existing is null) entity.Parts.Add(new ProductPart { PartId = line.PartId, Quantity = line.Quantity });
            else existing.Quantity = line.Quantity;
        }
        var wanted = req.Recipe.Select(x => x.PartId).ToHashSet();
        foreach (var removed in entity.Parts.Where(x => !wanted.Contains(x.PartId)).ToList())
            db.ProductParts.Remove(removed);

        db.AddAudit(http, "product_updated");

        var failure = await db.TrySaveAsync();
        if (failure is not null) return failure;

        db.ChangeTracker.Clear();
        var saved = await WithRecipe(db).AsNoTracking().FirstAsync(p => p.Id == id);
        return Results.Ok(ToResponse(saved));
    }

    private static async Task<IResult> Delete(int id, AppDbContext db, HttpContext http)
    {
        var entity = await db.Products.Include(p => p.Parts).FirstOrDefaultAsync(p => p.Id == id);
        if (entity is null) return Results.NotFound();

        // Reçete satırları ürünle birlikte gider; siparişte kullanılmışsa veritabanı reddeder (409)
        db.ProductParts.RemoveRange(entity.Parts);
        db.Products.Remove(entity);
        db.AddAudit(http, "product_deleted");

        return await db.TrySaveAsync() ?? Results.NoContent();
    }
}
