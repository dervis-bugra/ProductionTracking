using ProductionTracker.Domain;
using ProductionTracker.Domain.Entities;

namespace ProductionTracker.Application.Orders;

// Sipariş onayı: stoğu kontrol eder, yeterliyse düşer, siparişi "Onaylı" yapar.
// Veritabanını bilmez; verilen nesneleri değiştirir. Kaydetmek çağıranın (Api) işi, tek işlemde.
public static class OrderFulfillment
{
    public static List<StockChange> Confirm(Order order, IReadOnlyDictionary<int, Product> products)
    {
        if (order.Status != OrderStatus.Draft)
            throw new DomainRuleException($"Yalnızca taslak sipariş onaylanabilir (şu an: {order.Status}).");
        if (order.Items.Count == 0)
            throw new DomainRuleException("Boş sipariş onaylanamaz.");

        // Aynı ürün birden fazla satırda olabilir: ihtiyaç ürün başına toplanır
        var needed = order.Items
            .GroupBy(i => i.ProductId)
            .ToDictionary(g => g.Key, g => g.Sum(i => (long)i.Quantity));

        // 1) ÖNCE hepsini kontrol et, hiçbir şeyi değiştirme (ya hep ya hiç)
        var lacking = new List<string>();
        foreach (var (productId, quantity) in needed)
        {
            if (!products.TryGetValue(productId, out var product))
                throw new DomainRuleException($"Ürün bulunamadı (id: {productId}).");

            // >= kuralı: stok tam yetiyorsa (stok == istenen) sipariş onaylanır
            if (product.Stock < quantity)
                lacking.Add($"{product.Name}: {quantity - product.Stock} adet eksik");
        }
        if (lacking.Count > 0)
            throw new DomainRuleException("Stok yetersiz, " + string.Join("; ", lacking));

        // 2) Hepsi yeterli: şimdi düş ve hareket kaydı hazırla
        var changes = new List<StockChange>();
        foreach (var (productId, quantity) in needed)
        {
            var product = products[productId];
            product.Stock -= (int)quantity;
            changes.Add(new StockChange(product, null, null, -(int)quantity, $"Sipariş #{order.Id} onaylandı"));
        }

        order.Confirm();
        return changes;
    }
}
