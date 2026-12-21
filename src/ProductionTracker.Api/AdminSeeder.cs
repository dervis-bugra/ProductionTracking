using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ProductionTracker.Domain.Entities;
using ProductionTracker.Infrastructure;

namespace ProductionTracker.Api;

// Seed = ilk veriyi ekleme. Uygulama ilk açıldığında hiç kullanıcı yoksa "admin" oluşturulur.
public static class AdminSeeder
{
    public static async Task SeedAsync(IServiceProvider services, IConfiguration config)
    {
        // Açılışta bir HTTP isteği yok; AppDbContext'i almak için geçici bir kapsam (scope) açılır
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // Kullanıcı varsa hiçbir şey yapma (her açılışta yeni admin eklenmesin)
        if (await db.Users.AnyAsync()) return;

        // Şifre kodda değil, user-secrets içinde
        var password = config["Seed:AdminPassword"]
            ?? throw new InvalidOperationException("Seed:AdminPassword tanımlı değil.");

        var admin = new User { Username = "admin", PasswordHash = "", Role = UserRole.Admin };

        // Düz şifre saklanmaz: salt (tuz) ve çok turlu özet (hash) üretilir
        admin.PasswordHash = new PasswordHasher<User>().HashPassword(admin, password);

        db.Users.Add(admin);
        await db.SaveChangesAsync();
    }
}
