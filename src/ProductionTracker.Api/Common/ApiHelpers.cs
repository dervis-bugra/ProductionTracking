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

    public IResult ToResult() => Results.ValidationProblem(_errors);
}

public static class DbExtensions
{
    // Kaydet; bilinen veritabanı hatalarını anlaşılır HTTP cevabına çevir.
    // Başarılıysa null döner, hata varsa dönülecek cevabı verir.
    public static async Task<IResult?> TrySaveAsync(this AppDbContext db)
    {
        try
        {
            await db.SaveChangesAsync();
            return null;
        }
        catch (DbUpdateConcurrencyException)
        {
            // xmin: kayıt, biz okuduktan sonra başkası tarafından değiştirilmiş
            return Results.Conflict(new { message = "Kayıt başka biri tarafından değiştirildi, yeniden deneyin." });
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException pg
            && pg.SqlState is PostgresErrorCodes.UniqueViolation
                or PostgresErrorCodes.ForeignKeyViolation
                or PostgresErrorCodes.RestrictViolation   // DeleteBehavior.Restrict ile silme engeli bu kodla gelir
                or PostgresErrorCodes.CheckViolation)
        {
            return pg.SqlState switch
            {
                PostgresErrorCodes.UniqueViolation => Results.Conflict(new { message = "Bu değer zaten kayıtlı." }),
                PostgresErrorCodes.ForeignKeyViolation or PostgresErrorCodes.RestrictViolation =>
                    Results.Conflict(new { message = "Bu kayda bağlı başka kayıtlar var." }),
                _ => Results.BadRequest(new { message = "Değer veritabanı kuralına uymuyor (örn. stok eksi olamaz)." })
            };
        }
    }

    // Başarılı bir işlemi denetim kaydına ekler (kaydetmez: işlemle aynı SaveChanges içinde yazılsın).
    public static void AddAudit(this AppDbContext db, HttpContext http, string action)
    {
        var idText = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
        db.AuditLogs.Add(new AuditLog
        {
            UserId = int.TryParse(idText, out var id) ? id : null,
            Action = action,
            Succeeded = true,
            IpAddress = http.Connection.RemoteIpAddress?.ToString()
        });
    }
}
