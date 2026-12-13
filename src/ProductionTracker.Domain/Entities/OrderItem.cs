namespace ProductionTracker.Domain.Entities;

public class OrderItem
{
    public int Id { get; set; }

    public int OrderId { get; set; }
    public Order? Order { get; set; }

    public int ProductId { get; set; }
    public Product? Product { get; set; }

    public int Quantity { get; set; }

    // Sipariş anındaki fiyat; ürün fiyatı sonradan değişse de bu kalır
    public decimal UnitPrice { get; set; }
}
