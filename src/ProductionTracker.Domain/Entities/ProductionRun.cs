namespace ProductionTracker.Domain.Entities;

public class ProductionRun
{
    public int Id { get; set; }

    public int ProductId { get; set; }
    public Product? Product { get; set; }

    public int UserId { get; set; }
    public User? User { get; set; }

    public int Quantity { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public List<ScrapRecord> Scraps { get; set; } = [];
}
