using System.Net;
using System.Net.Http.Json;

namespace ProductionTracker.IntegrationTests;

[Collection("api")]
public class ProductionTests(ApiFactory factory)
{
    // Levha 10x10x10 = 1000 hacim, parça 10x10x3 = 300 hacim, hata oranı testte 0
    private static async Task<(int rawId, int partId, int productId)> SetupAsync(HttpClient admin, int sheetStock)
    {
        var raw = await (await admin.PostAsJsonAsync("/raw-materials",
            new { name = $"Levha-{Guid.NewGuid():N}", width = 10, length = 10, height = 10, stock = sheetStock })).IdAsync();
        var part = await (await admin.PostAsJsonAsync("/parts",
            new { name = $"Panel-{Guid.NewGuid():N}", rawMaterialId = raw, width = 10, length = 10, height = 3, stock = 0 })).IdAsync();
        var product = await Seed.ProductAsync(admin, stock: 0, (part, 1));
        return (raw, part, product);
    }

    [Fact]
    public async Task Uretim_levhadan_keser_artigi_hurda_yazar_ve_urun_stogunu_artirir()
    {
        using var admin = factory.Admin();
        var (raw, part, product) = await SetupAsync(admin, sheetStock: 2);

        var run = await admin.PostAsJsonAsync("/production", new { productId = product, quantity = 5 });

        Assert.Equal(HttpStatusCode.Created, run.StatusCode);
        var body = await run.ReadAsync();
        var scraps = body.GetProperty("scraps");
        Assert.Equal(1, scraps.GetArrayLength());
        Assert.Equal("Offcut", scraps[0].GetProperty("type").GetString());
        Assert.Equal(100m, scraps[0].GetProperty("volume").GetDecimal());   // ilk levhadan kalan 100

        Assert.Equal(5, await Seed.StockOfProductAsync(admin, product));
        var rawAfter = await (await admin.GetAsync($"/raw-materials/{raw}")).ReadAsync();
        Assert.Equal(0, rawAfter.GetProperty("stock").GetInt32());
        Assert.Equal(400m, rawAfter.GetProperty("remainingVolume").GetDecimal());
        var partAfter = await (await admin.GetAsync($"/parts/{part}")).ReadAsync();
        Assert.Equal(0, partAfter.GetProperty("stock").GetInt32());

        var report = await (await admin.GetAsync("/reports/scrap")).ReadAsync();
        Assert.True(report.GetProperty("byType").GetArrayLength() >= 1);
    }

    [Fact]
    public async Task Ham_madde_yetmezse_409_doner_ve_hicbir_sey_degismez()
    {
        using var admin = factory.Admin();
        var (raw, _, product) = await SetupAsync(admin, sheetStock: 1);

        var run = await admin.PostAsJsonAsync("/production", new { productId = product, quantity = 50 });

        Assert.Equal(HttpStatusCode.Conflict, run.StatusCode);
        Assert.Contains("Ham madde yetersiz", await run.Content.ReadAsStringAsync());
        Assert.Equal(0, await Seed.StockOfProductAsync(admin, product));
        var rawAfter = await (await admin.GetAsync($"/raw-materials/{raw}")).ReadAsync();
        Assert.Equal(1, rawAfter.GetProperty("stock").GetInt32());          // levha açılmadı, işlem geri alındı
        Assert.Equal(0m, rawAfter.GetProperty("remainingVolume").GetDecimal());
    }

    [Fact]
    public async Task Satin_alinan_parca_eksikse_eksik_adedi_soyler()
    {
        using var admin = factory.Admin();
        var screw = await Seed.PurchasedPartAsync(admin, stock: 3);
        var product = await Seed.ProductAsync(admin, stock: 0, (screw, 4));

        var run = await admin.PostAsJsonAsync("/production", new { productId = product, quantity = 2 });   // 8 gerek, 3 var

        Assert.Equal(HttpStatusCode.Conflict, run.StatusCode);
        Assert.Contains("5 adet eksik", await run.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(10_001)]
    public async Task Gecersiz_uretim_adedi_reddedilir(int quantity)
    {
        using var admin = factory.Admin();
        var response = await admin.PostAsJsonAsync("/production", new { productId = 1, quantity });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Olmayan_urun_icin_uretim_404_doner()
    {
        using var admin = factory.Admin();
        var response = await admin.PostAsJsonAsync("/production", new { productId = 999_999, quantity = 1 });
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}

[Collection("api")]
public class SecurityTests(ApiFactory factory)
{
    [Theory]
    [InlineData("/orders")]
    [InlineData("/products")]
    [InlineData("/raw-materials")]
    [InlineData("/parts")]
    [InlineData("/customers")]
    [InlineData("/production")]
    [InlineData("/reports/scrap")]
    [InlineData("/audit-logs")]
    [InlineData("/me")]
    public async Task Tokensiz_istekler_401_alir(string path)
    {
        using var anonymous = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(path)).StatusCode);
    }

    [Fact]
    public async Task Worker_okuyabilir_ama_yonetim_islemleri_403_alir()
    {
        using var worker = factory.Worker();

        Assert.Equal(HttpStatusCode.OK, (await worker.GetAsync("/products")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await worker.PostAsJsonAsync("/raw-materials", new { name = "X", width = 1, length = 1, height = 1, stock = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await worker.PostAsJsonAsync("/users", new { username = "x", password = "Worker-Pass-12345", role = "Worker" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await worker.GetAsync("/audit-logs")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await worker.DeleteAsync("/products/1")).StatusCode);
    }

    [Fact]
    public async Task Worker_siparis_ve_uretim_yapabilir()
    {
        using var worker = factory.Worker();
        using var admin = factory.Admin();
        var product = await Seed.ProductAsync(admin, stock: 5, (await Seed.PurchasedPartAsync(admin, 100), 1));

        var customer = await Seed.CustomerAsync(worker);
        var order = await Seed.OrderAsync(worker, customer, product, 1);
        Assert.Equal(HttpStatusCode.OK, (await worker.PostAsync($"/orders/{order}/confirm", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await worker.PostAsJsonAsync("/production", new { productId = product, quantity = 1 })).StatusCode);
    }

    [Fact]
    public async Task Admin_denetim_kayitlarini_ve_supheli_ipleri_gorur()
    {
        using var admin = factory.Admin();

        var logs = await (await admin.GetAsync("/audit-logs?take=50")).ReadAsync();
        Assert.Contains(logs.EnumerateArray(), l => l.GetProperty("action").GetString() == "login_success");
        Assert.Contains(logs.EnumerateArray(), l => l.GetProperty("action").GetString() == "user_created");

        var suspicious = await admin.GetAsync("/audit-logs/suspicious?hours=1&minFailures=1");
        Assert.Equal(HttpStatusCode.OK, suspicious.StatusCode);
    }

    [Fact]
    public async Task Cevaplarda_guvenlik_basliklari_vardir()
    {
        using var anonymous = factory.CreateClient();
        var response = await anonymous.GetAsync("/health");

        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Contains("default-src 'none'", response.Headers.GetValues("Content-Security-Policy").Single());
    }

    [Fact]
    public async Task Yanlis_sifre_401_doner_cok_sayida_deneme_istek_sinirina_takilir_ve_denetim_kaydi_yazilir()
    {
        // Bu testten başka hiçbir test /login çağırmaz (istek sınırı IP başınadır); kurulumda yalnızca 2 giriş yapıldı
        using var anonymous = factory.CreateClient();

        var first = await anonymous.PostAsJsonAsync("/login", new { username = "admin", password = "yanlis-sifre" });
        Assert.Equal(HttpStatusCode.Unauthorized, first.StatusCode);

        var unknown = await anonymous.PostAsJsonAsync("/login", new { username = "yok-boyle-biri", password = "x" });
        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);   // olmayan kullanıcı ile yanlış şifre aynı cevap

        var codes = new List<HttpStatusCode>();
        for (var i = 0; i < 15; i++)
            codes.Add((await anonymous.PostAsJsonAsync("/login", new { username = "yok-boyle-biri", password = "x" })).StatusCode);

        Assert.Contains(HttpStatusCode.TooManyRequests, codes);   // dakikada 10 sınırı aşıldı

        using var admin = factory.Admin();
        var failed = await (await admin.GetAsync("/audit-logs?failedOnly=true&take=200")).ReadAsync();
        Assert.Contains(failed.EnumerateArray(), l => l.GetProperty("action").GetString() == "login_failed");
        Assert.Contains(failed.EnumerateArray(), l => l.GetProperty("action").GetString() == "login_unknown_user");
    }
}
