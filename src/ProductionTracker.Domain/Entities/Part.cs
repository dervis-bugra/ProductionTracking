namespace ProductionTracker.Domain.Entities;

public class Part
{
    public int Id { get; set; }
    public required string Name { get; set; }

    // Boşsa parça satın alınıyor
    public int? RawMaterialId { get; set; }
    public RawMaterial? RawMaterial { get; set; }

    // Ölçüler (mm)
    public decimal Width { get; set; }
    public decimal Length { get; set; }
    public decimal Height { get; set; }

    public int Stock { get; set; }

    public decimal Volume => Width * Length * Height;

    public bool IsPurchased => RawMaterialId is null;
}