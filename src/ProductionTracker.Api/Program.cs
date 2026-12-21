using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using ProductionTracker.Api;
using ProductionTracker.Api.Auth;
using ProductionTracker.Api.Catalog;
using ProductionTracker.Domain.Entities;
using ProductionTracker.Infrastructure;

// ---------- 1) HAZIRLIK: ayarlar ve servisler ----------

var builder = WebApplication.CreateBuilder(args);

// Ayarlar user-secrets'tan okunur (kodda şifre yok). Yoksa uygulama hemen durur.
var connectionString = builder.Configuration.GetConnectionString("Default")
    ?? throw new InvalidOperationException("Bağlantı dizesi bulunamadı.");
var jwtKey = builder.Configuration["Jwt:Key"]
    ?? throw new InvalidOperationException("Jwt:Key tanımlı değil.");

// "Biri AppDbContext isterse PostgreSQL ile hazırla ve ver"
builder.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(connectionString));
builder.Services.AddScoped<TokenService>();

// Gelen isteklerdeki JWT token'ın nasıl doğrulanacağı
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o => o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidIssuer = TokenService.Issuer,       // token'ı kim üretti
        ValidAudience = TokenService.Issuer,     // token kimin için
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),  // imza anahtarı
        ClockSkew = TimeSpan.FromMinutes(1)      // saat farkı toleransı
    });

// Yetki kuralları: "AdminOnly" yalnızca Admin rolündeki kullanıcıya izin verir
builder.Services.AddAuthorizationBuilder()
    .AddPolicy("AdminOnly", p => p.RequireRole(nameof(UserRole.Admin)));

// İstek sınırlama: aynı IP'den dakikada en fazla 10 giriş denemesi (şifre deneme saldırısını yavaşlatır).
// Not: bir ters vekil (proxy) arkasında IP hep vekilin IP'si görünür; canlıda ayrıca ayarlanmalı.
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("login", http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "bilinmiyor",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 10,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        }));
});

var app = builder.Build();

// ---------- 2) AÇILIŞ: ilk yöneticiyi ekle ----------

await AdminSeeder.SeedAsync(app.Services, app.Configuration);

// ---------- 3) İSTEK HATTI: sıra önemli ----------

app.UseRateLimiter();      // önce: çok sık istek atanı geri çevir
app.UseAuthentication();   // sonra: "bu kim?" (token'ı oku)
app.UseAuthorization();    // en son: "bu kişinin yetkisi var mı?"

// ---------- 4) UÇLAR ----------

// Veritabanına ulaşılabiliyor mu
app.MapGet("/health", async (AppDbContext db) =>
    await db.Database.CanConnectAsync() ? Results.Ok("Healthy") : Results.StatusCode(503));

app.MapAuthEndpoints();          // POST /login, GET /me
app.MapUserEndpoints();          // POST /users (Admin)
app.MapRawMaterialEndpoints();   // /raw-materials
app.MapPartEndpoints();          // /parts
app.MapProductEndpoints();       // /products

app.Run();
