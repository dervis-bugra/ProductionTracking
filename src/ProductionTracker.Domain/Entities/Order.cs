namespace ProductionTracker.Domain.Entities;

public enum OrderStatus { Draft, Confirmed, Shipped }

public class Order
{
    public int Id { get; set; }

    public int CustomerId { get; set; }
    public Customer? Customer { get; set; }

    // Siparişi giren kullanıcı
    public int UserId { get; set; }
    public User? User { get; set; }

    // Durum dışarıdan atanamaz (private set): yalnızca Confirm() ve Ship() ile, kurala uyarak değişir.
    // Böylece "gönderilmiş siparişi taslağa çevirmek" gibi bir hata koddan yapılamaz.
    public OrderStatus Status { get; private set; } = OrderStatus.Draft;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public List<OrderItem> Items { get; set; } = [];

    // Taslak -> Onaylı
    public void Confirm()
    {
        if (Status != OrderStatus.Draft)
            throw new DomainRuleException($"Yalnızca taslak sipariş onaylanabilir (şu an: {Status}).");
        Status = OrderStatus.Confirmed;
    }

    // Onaylı -> Gönderildi
    public void Ship()
    {
        if (Status != OrderStatus.Confirmed)
            throw new DomainRuleException($"Yalnızca onaylı sipariş gönderilebilir (şu an: {Status}).");
        Status = OrderStatus.Shipped;
    }
}
