namespace ProductionTracker.Domain.Entities;

public class RawMaterial
{
    public int Id { get; set; }
    public required string Name { get; set; }

    // Ölçüler (mm)
    public decimal Width { get; set; }
    public decimal Length { get; set; }
    public decimal Height { get; set; }

    // Açılmamış levha adedi
    public int Stock { get; set; }

    // Açık levhadan kalan hacim (mm³), 0 ise açık levha yok
    public decimal RemainingVolume { get; set; }

    // Bir levhanın hacmi (mm³), veritabanında tutulmaz
    public decimal Volume => Width * Length * Height;
}