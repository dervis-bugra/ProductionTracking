using ProductionTracker.Domain.Entities;

namespace ProductionTracker.Application;

// Bir işlemin (sipariş onayı, üretim) bir stok kalemini ne kadar değiştirdiği.
// Üçünden yalnızca biri dolu olur (veritabanındaki CK_StockMovements_OneItem kuralıyla aynı).
public record StockChange(Product? Product, Part? Part, RawMaterial? RawMaterial, int Change, string Reason)
{
    public StockMovement ToMovement() => new()
    {
        Product = Product,
        Part = Part,
        RawMaterial = RawMaterial,
        Change = Change,
        Reason = Reason
    };
}
