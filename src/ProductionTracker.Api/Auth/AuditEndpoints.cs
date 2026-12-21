using Microsoft.EntityFrameworkCore;
using ProductionTracker.Infrastructure;

namespace ProductionTracker.Api.Auth;

// Denetim kaydı (AuditLog) görüntüleme: yalnızca Admin.
// Basit bir log analizi sağlar: kim, ne zaman, hangi IP'den ne yaptı ve şüpheli giriş denemeleri.
public static class AuditEndpoints
{
    // Başarısız giriş sayılan eylemler (AuthEndpoints.cs içindeki Action değerleriyle aynı)
    private static readonly string[] FailedLoginActions = ["login_failed", "login_unknown_user", "login_locked"];

    public static void MapAuditEndpoints(this WebApplication app)
    {
        var g = app.MapGroup("/audit-logs").RequireAuthorization("AdminOnly");

        g.MapGet("/", List);
        g.MapGet("/suspicious", Suspicious);
    }

    // Son kayıtlar; action ve failedOnly ile süzülebilir. En fazla 500 kayıt.
    private static async Task<IResult> List(AppDbContext db, string? action = null, bool failedOnly = false, int take = 100)
    {
        take = Math.Clamp(take, 1, 500);

        var query = db.AuditLogs.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(action)) query = query.Where(a => a.Action == action);
        if (failedOnly) query = query.Where(a => !a.Succeeded);

        var items = await query.OrderByDescending(a => a.Id).Take(take)
            .Select(a => new { a.Id, a.Action, a.Succeeded, a.IpAddress, a.CreatedAt, a.UserId, Username = a.User!.Username })
            .ToListAsync();
        return Results.Ok(items);
    }

    // Şüpheli IP'ler: son N saatte en az M başarısız giriş yapan adresler (kaba kuvvet / şifre deneme işareti)
    private static async Task<IResult> Suspicious(AppDbContext db, int hours = 24, int minFailures = 5)
    {
        hours = Math.Clamp(hours, 1, 24 * 30);
        minFailures = Math.Clamp(minFailures, 1, 10_000);
        var since = DateTime.UtcNow.AddHours(-hours);

        var items = await db.AuditLogs.AsNoTracking()
            .Where(a => a.CreatedAt >= since && FailedLoginActions.Contains(a.Action))
            .GroupBy(a => a.IpAddress)
            .Select(g => new { ipAddress = g.Key, failures = g.Count(), lastAttempt = g.Max(a => a.CreatedAt) })
            .Where(x => x.failures >= minFailures)
            .OrderByDescending(x => x.failures)
            .ToListAsync();

        return Results.Ok(new { hours, minFailures, items });
    }
}
