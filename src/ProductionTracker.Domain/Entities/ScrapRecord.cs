namespace ProductionTracker.Domain.Entities;

public enum ScrapType { Offcut, Defect }

public class ScrapRecord
{
    public int Id { get; set; }

    public int ProductionRunId { get; set; }
    public ProductionRun? ProductionRun { get; set; }

    public ScrapType Type { get; set; }

    // Offcut (kesim artığı) için dolu
    public int? RawMaterialId { get; set; }
    public RawMaterial? RawMaterial { get; set; }

    // Defect (hatalı parça) için dolu
    public int? PartId { get; set; }
    public Part? Part { get; set; }

    public decimal Volume { get; set; }
    public int Quantity { get; set; }
}
