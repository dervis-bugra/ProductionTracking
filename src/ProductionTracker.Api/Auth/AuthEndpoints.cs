using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ProductionTracker.Domain.Entities;
using ProductionTracker.Infrastructure;

namespace ProductionTracker.Api.Auth;

// Giriş ile ilgili uçlar (endpoint = istek alan adres): POST /login ve GET /me.
// Program.cs kısa kalsın diye ayrı dosyada.
public static class AuthEndpoints
{
    // Art arda kaç yanlış şifreden sonra hesap kilitlensin
    private const int MaxFailedAttempts = 5;

    // Kilit ne kadar sürsün
    private static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(15);

    public static void MapAuthEndpoints(this WebApplication app)
    {
        // POST /login isteği gelince LoginAsync metodu çalışır
        // "login" istek sınırı Program.cs'te tanımlı: IP başına dakikada 10 deneme
        // Giriş ucu doğal olarak herkese açıktır (varsayılan "giriş şart" kuralının istisnası)
        app.MapPost("/login", LoginAsync).AllowAnonymous().RequireRateLimiting("login");

        // GET /me: token ile gelen kişinin kim olduğunu döner. Token yoksa 401.
        app.MapGet("/me", (ClaimsPrincipal user) =>
                Results.Ok(new { name = user.Identity?.Name, role = user.FindFirstValue(ClaimTypes.Role) }))
            .RequireAuthorization();
    }

    // Giriş akışı: kullanıcıyı bul -> kilitli mi -> şifre doğru mu -> token ver.
    // AppDbContext, TokenService ve HttpContext'i sistem kendisi verir (dependency injection).
    private static async Task<IResult> LoginAsync(
        LoginRequest request, AppDbContext db, TokenService tokens, HttpContext http)
    {
        var ip = http.Connection.RemoteIpAddress?.ToString();
        var hasher = new PasswordHasher<User>();

        // 1) Kullanıcı adına göre kullanıcıyı bul (yoksa null gelir)
        var user = await db.Users.FirstOrDefaultAsync(u => u.Username == request.Username);

        if (user is null)
        {
            // Kullanıcı olmasa bile özet hesapla: cevap süresi aynı kalsın,
            // süre farkına bakıp "bu kullanıcı var" diye anlaşılmasın (timing attack).
            hasher.HashPassword(new User { Username = "", PasswordHash = "" }, request.Password);
            return await RejectAsync(db, null, "login_unknown_user", ip);
        }

        // 2) Hesap kilitliyse doğru şifre bile kabul edilmez
        if (user.LockedUntil > DateTime.UtcNow)
            return await RejectAsync(db, user, "login_locked", ip);

        // 3) Şifre doğru mu: girilen şifre yeniden özetlenip kayıtlı özetle karşılaştırılır
        var result = hasher.VerifyHashedPassword(user, user.PasswordHash, request.Password);
        if (result == PasswordVerificationResult.Failed)
        {
            user.FailedLoginCount++;

            if (user.FailedLoginCount >= MaxFailedAttempts)
            {
                user.LockedUntil = DateTime.UtcNow + LockDuration;
                user.FailedLoginCount = 0;
            }

            return await RejectAsync(db, user, "login_failed", ip);
        }

        // 4) Başarılı giriş: sayaç sıfırlanır, denetim kaydı yazılır, token verilir
        user.FailedLoginCount = 0;
        user.LockedUntil = null;
        db.AuditLogs.Add(new AuditLog { UserId = user.Id, Action = "login_success", Succeeded = true, IpAddress = ip });
        await db.SaveChangesAsync();

        return Results.Ok(new { token = tokens.Create(user) });
    }

    // Her başarısız giriş: denetim kaydı yaz ve HEP aynı cevabı (401) dön.
    // Cevap hep aynı olduğu için dışarıdan "kullanıcı yok mu, şifre mi yanlış" anlaşılmaz.
    private static async Task<IResult> RejectAsync(AppDbContext db, User? user, string action, string? ip)
    {
        db.AuditLogs.Add(new AuditLog { UserId = user?.Id, Action = action, Succeeded = false, IpAddress = ip });
        await db.SaveChangesAsync();   // kullanıcıdaki sayaç değişikliği de bu çağrıyla kaydedilir
        return Results.Unauthorized();
    }
}
