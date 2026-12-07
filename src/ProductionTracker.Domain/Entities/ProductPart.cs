namespace ProductionTracker.Domain.Entities;

public class ProductPart
{
    public int ProductId { get; set; }
    public Product? Product { get; set; }

    public int PartId { get; set; }
    public Part? Part { get; set; }

    public int Quantity { get; set; }
}