using Microsoft.EntityFrameworkCore;
using ProductionTracker.Domain.Entities;

namespace ProductionTracker.Infrastructure;

// AppDbContext = C# sınıfları ile PostgreSQL tabloları arasındaki köprü.
// "Hangi sınıf hangi tablo olacak" ve "veritabanı hangi kuralları uygulayacak" burada yazılır.
public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    // Her DbSet = bir tablo. Örn. db.Users üzerinden Users tablosuna erişilir.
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

    // Tablo kuralları burada tanımlanır; migration bu tanımdan tabloları üretir.
    protected override void OnModelCreating(ModelBuilder b)
    {
        // Reçete satırını ürün + parça çifti tanımlar (aynı çift iki kez olamaz)
        b.Entity<ProductPart>().HasKey(x => new { x.ProductId, x.PartId });

        // Aynı kullanıcı adı iki kez olamaz
        b.Entity<User>().HasIndex(x => x.Username).IsUnique();

        // Enum'lar veritabanında sayı yerine okunur metin olarak saklansın (Admin, Draft...)
        b.Entity<User>().Property(x => x.Role).HasConversion<string>();
        b.Entity<Order>().Property(x => x.Status).HasConversion<string>();
        b.Entity<ScrapRecord>().Property(x => x.Type).HasConversion<string>();

        // Stok eksiye düşemez: kod bir şeyi atlasa bile veritabanı kaydı reddeder
        b.Entity<RawMaterial>().ToTable(t => t.HasCheckConstraint("CK_RawMaterials_Stock", "\"Stock\" >= 0"));
        b.Entity<Part>().ToTable(t => t.HasCheckConstraint("CK_Parts_Stock", "\"Stock\" >= 0"));
        b.Entity<Product>().ToTable(t => t.HasCheckConstraint("CK_Products_Stock", "\"Stock\" >= 0"));

        // Stok hareketi tam olarak BİR şeye ait olmalı (ham madde, parça veya ürün)
        b.Entity<StockMovement>().ToTable(t => t.HasCheckConstraint("CK_StockMovements_OneItem",
            "num_nonnulls(\"RawMaterialId\", \"PartId\", \"ProductId\") = 1"));

        // Eşzamanlılık (concurrency): PostgreSQL'in her satırda tuttuğu xmin sütunu.
        // İki işlem aynı satırı değiştirmeye çalışırsa ikincisi reddedilir.
        b.Entity<RawMaterial>().Property<uint>("Version").IsRowVersion();
        b.Entity<Part>().Property<uint>("Version").IsRowVersion();
        b.Entity<Product>().Property<uint>("Version").IsRowVersion();

        // Bağlı kaydı olan satır silinmesin (örn. siparişi olan ürün yanlışlıkla silinemesin)
        foreach (var fk in b.Model.GetEntityTypes().SelectMany(e => e.GetForeignKeys()))
            fk.DeleteBehavior = DeleteBehavior.Restrict;
    }
}
