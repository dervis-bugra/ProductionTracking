namespace ProductionTracker.Domain.Entities;

public class Product
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public decimal Price { get; set; }
    public int Stock { get; set; }
    
    // Reçete
    public List<ProductPart> Parts { get; set; } = [];
}