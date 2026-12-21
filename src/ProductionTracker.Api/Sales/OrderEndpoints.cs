using Microsoft.EntityFrameworkCore;
using ProductionTracker.Api.Common;
using ProductionTracker.Application.Orders;
using ProductionTracker.Domain.Entities;
using ProductionTracker.Infrastructure;

namespace ProductionTracker.Api.Sales;

// Sipariş akışı: Taslak -> Onaylı -> Gönderildi.
//   POST /orders              taslak sipariş oluşturur (fiyat o anki ürün fiyatından alınır)
//   POST /orders/{id}/confirm stoğu kontrol eder, düşer, siparişi onaylar (tek işlem, eşzamanlılığa karşı korumalı)
//   POST /orders/{id}/ship    onaylı siparişi gönderildi yapar
public static class OrderEndpoints
{
    public record OrderLine(int ProductId, int Quantity);
    public record OrderCreate(int CustomerId, List<OrderLine> Items);
    public record OrderItemResponse(int ProductId, string? ProductName, int Quantity, decimal UnitPrice);
    public record OrderResponse(int Id, int CustomerId, string? CustomerName, string Status, DateTime CreatedAt,
        decimal Total, List<OrderItemResponse> Items);

    private const int MaxQuantityPerLine = 100_000;

    public static void MapOrderEndpoints(this WebApplication app)
    {
        var g = app.MapGroup("/orders").RequireAuthorization();

        g.MapGet("/", List);
        g.MapGet("/{id:int}", Get);
        g.MapPost("/", Create);
        g.MapPost("/{id:int}/confirm", Confirm);
        g.MapPost("/{id:int}/ship", Ship);
    }

    private static IQueryable<Order> WithDetails(AppDbContext db) =>
        db.Orders.Include(o => o.Customer).Include(o => o.Items).ThenInclude(i => i.Product);

    private static OrderResponse ToResponse(Order o) =>
        new(o.Id, o.CustomerId, o.Customer?.Name, o.Status.ToString(), o.CreatedAt,
            o.Items.Sum(i => i.Quantity * i.UnitPrice),
            o.Items.OrderBy(i => i.Id).Select(i => new OrderItemResponse(i.ProductId, i.Product?.Name, i.Quantity, i.UnitPrice)).ToList());

    private static async Task<IResult> List(AppDbContext db)
    {
        var orders = await WithDetails(db).AsNoTracking().OrderByDescending(o => o.Id).Take(200).ToListAsync();
        return Results.Ok(orders.Select(ToResponse));
    }

    private static async Task<IResult> Get(int id, AppDbContext db)
    {
        var order = await WithDetails(db).AsNoTracking().FirstOrDefaultAsync(o => o.Id == id);
        return order is null ? Results.NotFound() : Results.Ok(ToResponse(order));
    }

    private static async Task<IResult> Create(OrderCreate req, AppDbContext db, HttpContext http)
    {
        var items = req.Items ?? [];
        var errors = new ErrorBag();
        if (items.Count == 0) errors.Add("items", "Sipariş en az bir satır içermeli.");
        else if (items.Any(i => i.Quantity < 1 || i.Quantity > MaxQuantityPerLine))
            errors.Add("items", $"Her satırın adedi 1 ile {MaxQuantityPerLine} arasında olmalı.");
        else if (items.Select(i => i.ProductId).Distinct().Count() != items.Count)
            errors.Add("items", "Aynı ürün siparişte iki kez yazılamaz.");
        if (errors.HasErrors) return errors.ToResult();

        if (!await db.Customers.AnyAsync(c => c.Id == req.CustomerId))
            return new ErrorBag().Add("customerId", "Böyle bir müşteri yok.").ToResult();

        var ids = items.Select(i => i.ProductId).ToList();
        var products = await db.Products.AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
        if (products.Count != ids.Count)
            return new ErrorBag().Add("items", "Satırlardaki ürünlerden biri bulunamadı.").ToResult();

        var order = new Order
        {
            CustomerId = req.CustomerId,
            UserId = http.GetUserId() ?? throw new InvalidOperationException("Kullanıcı kimliği yok."),
            // Fiyat sipariş anında ürün fiyatından alınır; istemciden fiyat KABUL EDİLMEZ
            Items = items.Select(i => new OrderItem
            {
                ProductId = i.ProductId, Quantity = i.Quantity, UnitPrice = products[i.ProductId].Price
            }).ToList()
        };
        db.Orders.Add(order);
        db.AddAudit(http, "order_created");

        var failure = await db.TrySaveAsync();
        if (failure is not null) return failure;

        var saved = await WithDetails(db).AsNoTracking().FirstAsync(o => o.Id == order.Id);
        return Results.Created($"/orders/{order.Id}", ToResponse(saved));
    }

    // Onay: stok kontrolü + stok düşme + durum değişimi + hareket kayıtları TEK SaveChanges'te (tek işlem).
    // Stok yetmezse hiçbir şey kaydedilmez, sipariş taslak kalır.
    // İki istek aynı stoğa aynı anda saldırırsa xmin çakışması yakalanır, kaybeden baştan dener ve güncel stoku görür.
    private static async Task<IResult> Confirm(int id, AppDbContext db, HttpContext http) =>
        await db.ExecuteWithRetryAsync(async () =>
        {
            var order = await db.Orders.Include(o => o.Items).FirstOrDefaultAsync(o => o.Id == id);
            if (order is null) return Results.NotFound();

            var ids = order.Items.Select(i => i.ProductId).Distinct().ToList();
            var products = await db.Products.Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id);

            var changes = OrderFulfillment.Confirm(order, products);   // kural ihlalinde DomainRuleException -> 409
            foreach (var change in changes) db.StockMovements.Add(change.ToMovement());
            db.AddAudit(http, "order_confirmed");

            await db.SaveChangesAsync();

            var saved = await WithDetails(db).AsNoTracking().FirstAsync(o => o.Id == id);
            return Results.Ok(ToResponse(saved));
        });

    private static async Task<IResult> Ship(int id, AppDbContext db, HttpContext http)
    {
        var order = await db.Orders.FirstOrDefaultAsync(o => o.Id == id);
        if (order is null) return Results.NotFound();

        order.Ship();   // yalnızca onaylı sipariş gönderilebilir, yoksa DomainRuleException -> 409
        db.AddAudit(http, "order_shipped");

        var failure = await db.TrySaveAsync();
        if (failure is not null) return failure;

        var saved = await WithDetails(db).AsNoTracking().FirstAsync(o => o.Id == id);
        return Results.Ok(ToResponse(saved));
    }
}
