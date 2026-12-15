using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using ProductionTracker.Api;
using ProductionTracker.Api.Auth;
using ProductionTracker.Domain.Entities;
using ProductionTracker.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Default")
    ?? throw new InvalidOperationException("Bağlantı dizesi bulunamadı.");
var jwtKey = builder.Configuration["Jwt:Key"]
    ?? throw new InvalidOperationException("Jwt:Key tanımlı değil.");

builder.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(connectionString));
builder.Services.AddScoped<TokenService>();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o => o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidIssuer = TokenService.Issuer,
        ValidAudience = TokenService.Issuer,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
        ClockSkew = TimeSpan.FromMinutes(1)
    });
builder.Services.AddAuthorization();

var app = builder.Build();
await AdminSeeder.SeedAsync(app.Services, app.Configuration);

app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", async (AppDbContext db) =>
    await db.Database.CanConnectAsync() ? Results.Ok("Healthy") : Results.StatusCode(503));

app.MapPost("/login", async (LoginRequest req, AppDbContext db, TokenService tokens, HttpContext http) =>
{
    var ip = http.Connection.RemoteIpAddress?.ToString();
    var hasher = new PasswordHasher<User>();
    var user = await db.Users.FirstOrDefaultAsync(u => u.Username == req.Username);

    // Her başarısızlıkta aynı cevap: kullanıcının var olup olmadığı anlaşılmasın
    async Task<IResult> Fail(string action)
    {
        db.AuditLogs.Add(new AuditLog { UserId = user?.Id, Action = action, Succeeded = false, IpAddress = ip });
        await db.SaveChangesAsync();
        return Results.Unauthorized();
    }

    if (user is null)
    {
        // Süre farkından kullanıcı varlığı anlaşılmasın diye boşuna özetle
        hasher.HashPassword(new User { Username = "", PasswordHash = "" }, req.Password);
        return await Fail("login_unknown_user");
    }

    if (user.LockedUntil > DateTime.UtcNow) return await Fail("login_locked");

    var result = hasher.VerifyHashedPassword(user, user.PasswordHash, req.Password);
    if (result == PasswordVerificationResult.Failed)
    {
        user.FailedLoginCount++;
        if (user.FailedLoginCount >= 5)
        {
            user.LockedUntil = DateTime.UtcNow.AddMinutes(15);
            user.FailedLoginCount = 0;
        }
        return await Fail("login_failed");
    }

    user.FailedLoginCount = 0;
    user.LockedUntil = null;
    db.AuditLogs.Add(new AuditLog { UserId = user.Id, Action = "login_success", Succeeded = true, IpAddress = ip });
    await db.SaveChangesAsync();

    return Results.Ok(new { token = tokens.Create(user) });
});

app.MapGet("/me", (ClaimsPrincipal user) =>
    Results.Ok(new { name = user.Identity?.Name, role = user.FindFirstValue(ClaimTypes.Role) }))
    .RequireAuthorization();

app.Run();

record LoginRequest(string Username, string Password);
