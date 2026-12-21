using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using ProductionTracker.Infrastructure;

namespace ProductionTracker.IntegrationTests;

// Uygulamayı gerçek PostgreSQL üzerinde, her test çalıştırması için YENİ ve geçici bir veritabanıyla ayağa kaldırır.
// Bağlantı: TEST_DB_CONNECTION ortam değişkeni (yoksa yerel PostgreSQL, kullanıcı "app").
// Test bitince geçici veritabanı silinir; geliştirme veritabanına dokunulmaz.
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string AdminPassword = "Test-Pass-123!";
    public const string WorkerPassword = "Worker-Pass-12345";

    private readonly string _baseConnection =
        Environment.GetEnvironmentVariable("TEST_DB_CONNECTION") ?? "Host=localhost;Port=5432;Username=app";
    private readonly string _dbName = $"pt_test_{Guid.NewGuid():N}";

    public string AdminToken { get; private set; } = "";
    public string WorkerToken { get; private set; } = "";

    public async Task InitializeAsync()
    {
        await using (var conn = new NpgsqlConnection($"{_baseConnection};Database=postgres"))
        {
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand($"CREATE DATABASE \"{_dbName}\"", conn);
            await cmd.ExecuteNonQueryAsync();
        }

        var connectionString = $"{_baseConnection};Database={_dbName}";

        // Tabloları, uygulama açılmadan ÖNCE kur: açılışta yönetici ekleme (seed) tablo ister
        var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connectionString).Options;
        await using (var db = new AppDbContext(options))
            await db.Database.MigrateAsync();

        // Uygulama ayarları ortam değişkeniyle verilir (Program.cs bunları açılışta okur)
        Environment.SetEnvironmentVariable("ConnectionStrings__Default", connectionString);
        Environment.SetEnvironmentVariable("Jwt__Key", Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(48)));
        Environment.SetEnvironmentVariable("Seed__AdminPassword", AdminPassword);
        Environment.SetEnvironmentVariable("Production__DefectRate", "0");   // testlerde hatalı parça yok: sonuçlar kesin

        using var anonymous = CreateClient();
        AdminToken = await LoginAsync(anonymous, "admin", AdminPassword);

        using var admin = ClientWith(AdminToken);
        var created = await admin.PostAsJsonAsync("/users", new { username = "ayse", password = WorkerPassword, role = "Worker" });
        created.EnsureSuccessStatusCode();
        WorkerToken = await LoginAsync(anonymous, "ayse", WorkerPassword);
    }

    // xunit'in DisposeAsync'i ile WebApplicationFactory'nin DisposeAsync'i çakışmasın diye açık arayüz
    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();

        NpgsqlConnection.ClearAllPools();
        await using var conn = new NpgsqlConnection($"{_baseConnection};Database=postgres");
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_dbName}\" WITH (FORCE)", conn);
        await cmd.ExecuteNonQueryAsync();
    }

    public HttpClient Admin() => ClientWith(AdminToken);
    public HttpClient Worker() => ClientWith(WorkerToken);

    private HttpClient ClientWith(string token)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static async Task<string> LoginAsync(HttpClient client, string username, string password)
    {
        var response = await client.PostAsJsonAsync("/login", new { username, password });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
    }
}

[CollectionDefinition("api")]
public class ApiCollection : ICollectionFixture<ApiFactory>;

// Testlerde sık kullanılan kurulum adımları
public static class Seed
{
    public static async Task<JsonElement> ReadAsync(this HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();

    public static async Task<int> IdAsync(this HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"Beklenmeyen cevap: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.ReadAsync()).GetProperty("id").GetInt32();
    }

    public static async Task<int> PurchasedPartAsync(HttpClient admin, int stock) =>
        await (await admin.PostAsJsonAsync("/parts", new
        {
            name = $"Vida-{Guid.NewGuid():N}", rawMaterialId = (int?)null, width = 0, length = 0, height = 0, stock
        })).IdAsync();

    public static async Task<int> ProductAsync(HttpClient admin, int stock, params (int partId, int quantity)[] recipe) =>
        await (await admin.PostAsJsonAsync("/products", new
        {
            name = $"Ürün-{Guid.NewGuid():N}", price = 100m, stock,
            recipe = recipe.Select(r => new { partId = r.partId, quantity = r.quantity }).ToArray()
        })).IdAsync();

    public static async Task<int> CustomerAsync(HttpClient client) =>
        await (await client.PostAsJsonAsync("/customers", new { name = "Test Müşteri", email = "musteri@example.com" })).IdAsync();

    public static async Task<int> OrderAsync(HttpClient client, int customerId, int productId, int quantity) =>
        await (await client.PostAsJsonAsync("/orders", new
        {
            customerId, items = new[] { new { productId, quantity } }
        })).IdAsync();

    public static async Task<int> StockOfProductAsync(HttpClient client, int productId) =>
        (await (await client.GetAsync($"/products/{productId}")).ReadAsync()).GetProperty("stock").GetInt32();
}
