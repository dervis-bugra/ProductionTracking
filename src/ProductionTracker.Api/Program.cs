using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using ProductionTracker.Api;
using ProductionTracker.Api.Auth;
using ProductionTracker.Api.Catalog;
using ProductionTracker.Api.Production;
using ProductionTracker.Api.Reports;
using ProductionTracker.Api.Sales;
using ProductionTracker.Application.Production;
using ProductionTracker.Domain;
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

// Yetki kuralları:
// - Varsayılan (fallback) politika: yetki belirtilmemiş HER uç giriş ister. Yeni eklenen bir ucun
//   korumasız kalması mümkün olmaz; herkese açık uçlar (/health, /login) açıkça AllowAnonymous yazar.
// - "AdminOnly" yalnızca Admin rolündeki kullanıcıya izin verir.
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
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

// Üretimde hatalı parça oranı (0 ile 1 arası; 0.02 = yüzde 2). Random.Shared: tek, iş parçacığı güvenli örnek.
var defectRate = builder.Configuration.GetValue("Production:DefectRate", 0.02);
builder.Services.AddSingleton<IDefectPolicy>(new RandomDefectPolicy(defectRate, Random.Shared));
builder.Services.AddTransient(sp => new ProductionPlanner(sp.GetRequiredService<IDefectPolicy>()));

var app = builder.Build();

// ---------- 2) AÇILIŞ: ilk yöneticiyi ekle ----------

await AdminSeeder.SeedAsync(app.Services, app.Configuration);

// ---------- 3) İSTEK HATTI: sıra önemli ----------

// Hata yönetimi en dışta: iş kuralı hatası 409 olur, beklenmeyen hata ayrıntı sızdırmadan 500 olur
app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
{
    var error = context.Features.Get<IExceptionHandlerFeature>()?.Error;
    if (error is DomainRuleException)
    {
        context.Response.StatusCode = StatusCodes.Status409Conflict;
        await context.Response.WriteAsJsonAsync(new { message = error.Message });
    }
    else
    {
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await context.Response.WriteAsJsonAsync(new { message = "Beklenmeyen bir hata oluştu." });
    }
}));

// Canlıda: yalnızca HTTPS ve tarayıcıya "hep HTTPS kullan" bilgisi
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
    app.UseHttpsRedirection();
}

// Güvenlik başlıkları: tarayıcının içeriği yanlış yorumlamasını, sayfanın çerçeveye gömülmesini engeller
app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    headers["X-Content-Type-Options"] = "nosniff";
    headers["X-Frame-Options"] = "DENY";
    headers["Referrer-Policy"] = "no-referrer";
    headers["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'";
    headers["Cache-Control"] = "no-store";
    await next();
});

app.UseRateLimiter();      // önce: çok sık istek atanı geri çevir
app.UseAuthentication();   // sonra: "bu kim?" (token'ı oku)
app.UseAuthorization();    // en son: "bu kişinin yetkisi var mı?"

// ---------- 4) UÇLAR ----------

// Veritabanına ulaşılabiliyor mu (herkese açık: izleme araçları token'sız çağırır)
app.MapGet("/health", async (AppDbContext db) =>
    await db.Database.CanConnectAsync() ? Results.Ok("Healthy") : Results.StatusCode(503))
    .AllowAnonymous();

app.MapAuthEndpoints();          // POST /login, GET /me
app.MapUserEndpoints();          // POST /users (Admin)
app.MapRawMaterialEndpoints();   // /raw-materials
app.MapPartEndpoints();          // /parts
app.MapProductEndpoints();       // /products
app.MapCustomerEndpoints();      // /customers
app.MapOrderEndpoints();         // /orders (taslak -> onaylı -> gönderildi)
app.MapProductionEndpoints();    // /production
app.MapReportEndpoints();        // /reports/scrap, /reports/low-stock
app.MapAuditEndpoints();         // /audit-logs (Admin)

app.Run();

// Entegrasyon testlerinin uygulamayı başlatabilmesi için (üst düzey deyimli Program sınıfını görünür yapar)
public partial class Program;
