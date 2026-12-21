using Microsoft.AspNetCore.Identity;
using ProductionTracker.Api.Common;
using ProductionTracker.Domain.Entities;
using ProductionTracker.Infrastructure;

namespace ProductionTracker.Api.Auth;

// Kullanıcı yönetimi: yalnızca Admin yeni kullanıcı (örn. Worker) oluşturabilir.
// Kayıt (register) ucu bilerek yok: kimse kendi kendine hesap açamasın.
public static class UserEndpoints
{
    private const int MinPasswordLength = 12;

    public record CreateUserRequest(string Username, string Password, string Role);

    public static void MapUserEndpoints(this WebApplication app)
    {
        app.MapPost("/users", Create).RequireAuthorization("AdminOnly");
    }

    private static async Task<IResult> Create(CreateUserRequest req, AppDbContext db, HttpContext http)
    {
        var errors = new ErrorBag().NotEmpty("username", req.Username, 50);

        if (req.Password is null || req.Password.Length < MinPasswordLength)
            errors.Add("password", $"Şifre en az {MinPasswordLength} karakter olmalı.");

        if (!Enum.TryParse<UserRole>(req.Role, ignoreCase: true, out var role) || !Enum.IsDefined(role))
            errors.Add("role", "Rol Admin ya da Worker olmalı.");

        if (errors.HasErrors) return errors.ToResult();

        var user = new User { Username = req.Username.Trim(), PasswordHash = "", Role = role };
        user.PasswordHash = new PasswordHasher<User>().HashPassword(user, req.Password!);

        db.Users.Add(user);
        db.AddAudit(http, "user_created");

        // Aynı kullanıcı adı varsa unique index 409 döndürür
        // Cevapta şifre ya da özet YOK
        return await db.TrySaveAsync() ?? Results.Ok(new { user.Id, user.Username, Role = user.Role.ToString() });
    }
}
