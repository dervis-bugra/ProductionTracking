using ProductionTracker.Application.Production;
using ProductionTracker.Domain.Entities;

namespace ProductionTracker.UnitTests;

// Testlerde kullanılan küçük kurucu yardımcılar
internal static class TestData
{
    // 10x10x10 = 1000 hacimli levha
    public static RawMaterial Sheet(int stock, string name = "Levha", int id = 1) => new()
    {
        Id = id, Name = name, Width = 10, Length = 10, Height = 10, Stock = stock, RemainingVolume = 0
    };

    // Levhadan kesilen parça; hacim = 10 x 10 x height
    public static Part CutPart(RawMaterial raw, int height, int stock = 0, string name = "Parça", int id = 1) => new()
    {
        Id = id, Name = name, RawMaterial = raw, RawMaterialId = raw.Id,
        Width = 10, Length = 10, Height = height, Stock = stock
    };

    public static Part PurchasedPart(int stock, string name = "Vida", int id = 100) => new()
    {
        Id = id, Name = name, Stock = stock
    };

    public static Product ProductOf(params (Part part, int quantity)[] recipe)
    {
        var product = new Product { Id = 1, Name = "Dolap", Price = 100 };
        foreach (var (part, quantity) in recipe)
            product.Parts.Add(new ProductPart { Product = product, ProductId = 1, Part = part, PartId = part.Id, Quantity = quantity });
        return product;
    }

    public static Order OrderOf(params (Product product, int quantity)[] items)
    {
        var order = new Order { Id = 7 };
        foreach (var (product, quantity) in items)
            order.Items.Add(new OrderItem { ProductId = product.Id, Product = product, Quantity = quantity, UnitPrice = product.Price });
        return order;
    }
}

// Sırayla verilen cevapları döner; liste bitince "then" değerini döner (deterministik hata kuralı)
internal sealed class SequenceDefectPolicy(bool then, params bool[] sequence) : IDefectPolicy
{
    private int _next;
    public bool IsDefective(Part part) => _next < sequence.Length ? sequence[_next++] : then;
}
