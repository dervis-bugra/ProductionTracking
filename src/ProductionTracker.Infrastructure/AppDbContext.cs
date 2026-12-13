using Microsoft.EntityFrameworkCore;
using ProductionTracker.Domain.Entities;

namespace ProductionTracker.Infrastructure;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<RawMaterial> RawMaterials => Set<RawMaterial>();
    public DbSet<Part> Parts => Set<Part>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<ProductPart> ProductParts => Set<ProductPart>();
    public DbSet<ProductionRun> ProductionRuns => Set<ProductionRun>();
    public DbSet<ScrapRecord> ScrapRecords => Set<ScrapRecord>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<ProductPart>().HasKey(x => new { x.ProductId, x.PartId });
        b.Entity<User>().HasIndex(x => x.Username).IsUnique();

        // Enum'lar veritabanında okunur metin olsun
        b.Entity<User>().Property(x => x.Role).HasConversion<string>();
        b.Entity<Order>().Property(x => x.Status).HasConversion<string>();
        b.Entity<ScrapRecord>().Property(x => x.Type).HasConversion<string>();

        // Stok eksiye düşemez
        b.Entity<RawMaterial>().ToTable(t => t.HasCheckConstraint("CK_RawMaterials_Stock", "\"Stock\" >= 0"));
        b.Entity<Part>().ToTable(t => t.HasCheckConstraint("CK_Parts_Stock", "\"Stock\" >= 0"));
        b.Entity<Product>().ToTable(t => t.HasCheckConstraint("CK_Products_Stock", "\"Stock\" >= 0"));
        b.Entity<StockMovement>().ToTable(t => t.HasCheckConstraint("CK_StockMovements_OneItem",
            "num_nonnulls(\"RawMaterialId\", \"PartId\", \"ProductId\") = 1"));

        // Eşzamanlılık: PostgreSQL'in xmin sütunu
        b.Entity<RawMaterial>().Property<uint>("Version").IsRowVersion();
        b.Entity<Part>().Property<uint>("Version").IsRowVersion();
        b.Entity<Product>().Property<uint>("Version").IsRowVersion();

        // Bağlı kaydı olan satır yanlışlıkla silinmesin
        foreach (var fk in b.Model.GetEntityTypes().SelectMany(e => e.GetForeignKeys()))
            fk.DeleteBehavior = DeleteBehavior.Restrict;
    }
}