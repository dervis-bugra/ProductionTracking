namespace ProductionTracker.Domain.Entities;

public class StockMovement
{
    public int Id { get; set; }

    // Üçünden yalnızca biri dolu olur
    public int? RawMaterialId { get; set; }
    public RawMaterial? RawMaterial { get; set; }
    public int? PartId { get; set; }
    public Part? Part { get; set; }
    public int? ProductId { get; set; }
    public Product? Product { get; set; }

    // Artı giriş, eksi çıkış
    public int Change { get; set; }
    public required string Reason { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
