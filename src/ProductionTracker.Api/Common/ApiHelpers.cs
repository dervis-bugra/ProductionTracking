using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using ProductionTracker.Domain.Entities;
using ProductionTracker.Infrastructure;

namespace ProductionTracker.Api.Common;

// Uçlarda ortak kullanılan küçük yardımcılar (doğrulama, kaydetme, denetim kaydı).

// Doğrulama hatalarını toplar; hepsi birden 400 olarak döner.
public sealed class ErrorBag
{
    private readonly Dictionary<string, string[]> _errors = new();

    public bool HasErrors => _errors.Count > 0;

    public ErrorBag Add(string field, string message)
    {
        _errors[field] = [message];
        return this;
    }

    public ErrorBag NotEmpty(string field, string? value, int maxLength = 100)
    {
        if (string.IsNullOrWhiteSpace(value)) Add(field, "Boş olamaz.");
        else if (value.Trim().Length > maxLength) Add(field, $"En fazla {maxLength} karakter olabilir.");
        return this;
    }

    public ErrorBag Positive(string field, decimal value)
    {
        if (value <= 0) Add(field, "Sıfırdan büyük olmalı.");
        return this;
    }

    public ErrorBag NotNegative(string field, decimal value)
    {
        if (value < 0) Add(field, "Eksi olamaz.");
        return this;
    }

    public ErrorBag InRange(string field, int value, int min, int max)
    {
        if (value < min || value > max) Add(field, $"{min} ile {max} arasında olmalı.");
        return this;
    }

    public IResult ToResult() => Results.ValidationProblem(_errors);
}

public static class DbExtensions
{
    private const string ConcurrencyMessage = "Kayıt başka biri tarafından değiştirildi, yeniden deneyin.";

    // PostgreSQL'in bilinen kural hatalarını anlaşılır HTTP cevabına çevirir; bilinmeyen hatada null döner.
    public static IResult? MapDatabaseError(DbUpdateException ex)
    {
        if (ex is DbUpdateConcurrencyException)
            return Results.Conflict(new { message = ConcurrencyMessage });

        if (ex.InnerException is not PostgresException pg) return null;

        return pg.SqlState switch
        {
            PostgresErrorCodes.UniqueViolation => Results.Conflict(new { message = "Bu değer zaten kayıtlı." }),
            // DeleteBehavior.Restrict ile silme engeli 23001 koduyla gelir
            PostgresErrorCodes.ForeignKeyViolation or PostgresErrorCodes.RestrictViolation =>
                Results.Conflict(new { message = "Bu kayda bağlı başka kayıtlar var." }),
            PostgresErrorCodes.CheckViolation =>
                Results.BadRequest(new { message = "Değer veritabanı kuralına uymuyor (örn. stok eksi olamaz)." }),
            _ => null
        };
    }

    // Kaydet; bilinen veritabanı hatalarını cevaba çevir. Başarılıysa null, hata varsa dönülecek cevabı verir.
    public static async Task<IResult?> TrySaveAsync(this AppDbContext db)
    {
        try
        {
            await db.SaveChangesAsync();
            return null;
        }
        catch (DbUpdateException ex) when (MapDatabaseError(ex) is not null)
        {
            return MapDatabaseError(ex);
        }
    }

    // Eşzamanlılık çakışmasında (iki istek aynı satırı değiştirmeye çalıştı) işlemi baştan dener:
    // her denemede veri yeniden okunur, kurallar yeniden işletilir. Kaybeden istek güncel stoku görür.
    // Deneme sayısı bitince 409 döner.
    public static async Task<IResult> ExecuteWithRetryAsync(
        this AppDbContext db, Func<Task<IResult>> attempt, int maxAttempts = 5)
    {
        for (var i = 1; ; i++)
        {
            db.ChangeTracker.Clear();
            try
            {
                return await attempt();
            }
            catch (DbUpdateConcurrencyException) when (i < maxAttempts)
            {
                // yeniden dene
            }
            catch (DbUpdateException ex) when (MapDatabaseError(ex) is not null)
            {
                return MapDatabaseError(ex)!;
            }
        }
    }

    // Başarılı bir işlemi denetim kaydına ekler (kaydetmez: işlemle aynı SaveChanges içinde yazılsın).
    public static void AddAudit(this AppDbContext db, HttpContext http, string action)
    {
        db.AuditLogs.Add(new AuditLog
        {
            UserId = http.GetUserId(),
            Action = action,
            Succeeded = true,
            IpAddress = http.Connection.RemoteIpAddress?.ToString()
        });
    }

    // Token'daki kullanıcı kimliği (giriş yapmamışsa null)
    public static int? GetUserId(this HttpContext http) =>
        int.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
}
