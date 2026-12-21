using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using ProductionTracker.Infrastructure;

namespace ProductionTracker.IntegrationTests;

[Collection("api")]
public class OrderFlowTests(ApiFactory factory)
{
    [Fact]
    public async Task Siparis_taslaktan_onaylıya_oradan_gonderildiye_gecer_ve_stok_duser()
    {
        using var admin = factory.Admin();
        var product = await Seed.ProductAsync(admin, stock: 10, (await Seed.PurchasedPartAsync(admin, 1), 1));
        var customer = await Seed.CustomerAsync(admin);
        var order = await Seed.OrderAsync(admin, customer, product, quantity: 4);

        Assert.Equal(10, await Seed.StockOfProductAsync(admin, product));   // taslak stoğa dokunmaz

        var confirm = await admin.PostAsync($"/orders/{order}/confirm", null);
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
        Assert.Equal("Confirmed", (await confirm.ReadAsync()).GetProperty("status").GetString());
        Assert.Equal(6, await Seed.StockOfProductAsync(admin, product));

        var ship = await admin.PostAsync($"/orders/{order}/ship", null);
        Assert.Equal(HttpStatusCode.OK, ship.StatusCode);
        Assert.Equal("Shipped", (await ship.ReadAsync()).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Stok_yetmezse_409_doner_siparis_taslak_kalir_stok_degismez()
    {
        using var admin = factory.Admin();
        var product = await Seed.ProductAsync(admin, stock: 3, (await Seed.PurchasedPartAsync(admin, 1), 1));
        var customer = await Seed.CustomerAsync(admin);
        var order = await Seed.OrderAsync(admin, customer, product, quantity: 5);

        var confirm = await admin.PostAsync($"/orders/{order}/confirm", null);

        Assert.Equal(HttpStatusCode.Conflict, confirm.StatusCode);
        Assert.Contains("adet eksik", await confirm.Content.ReadAsStringAsync());
        Assert.Equal(3, await Seed.StockOfProductAsync(admin, product));
        var current = await (await admin.GetAsync($"/orders/{order}")).ReadAsync();
        Assert.Equal("Draft", current.GetProperty("status").GetString());   // yarım kalmış onaylı sipariş yok
    }

    [Fact]
    public async Task Stok_tam_yetiyorsa_esitlik_durumunda_siparis_onaylanir()
    {
        using var admin = factory.Admin();
        var product = await Seed.ProductAsync(admin, stock: 5, (await Seed.PurchasedPartAsync(admin, 1), 1));
        var customer = await Seed.CustomerAsync(admin);
        var order = await Seed.OrderAsync(admin, customer, product, quantity: 5);

        var confirm = await admin.PostAsync($"/orders/{order}/confirm", null);

        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
        Assert.Equal(0, await Seed.StockOfProductAsync(admin, product));
    }

    [Fact]
    public async Task Taslak_siparis_dogrudan_gonderilemez_ve_onay_iki_kez_yapilamaz()
    {
        using var admin = factory.Admin();
        var product = await Seed.ProductAsync(admin, stock: 10, (await Seed.PurchasedPartAsync(admin, 1), 1));
        var customer = await Seed.CustomerAsync(admin);
        var order = await Seed.OrderAsync(admin, customer, product, quantity: 2);

        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync($"/orders/{order}/ship", null)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"/orders/{order}/confirm", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync($"/orders/{order}/confirm", null)).StatusCode);
        Assert.Equal(8, await Seed.StockOfProductAsync(admin, product));   // ikinci onay stoğu tekrar düşmedi
    }

    [Fact]
    public async Task Fiyat_istemciden_alinmaz_siparis_aninda_urun_fiyati_kaydedilir()
    {
        using var admin = factory.Admin();
        var product = await Seed.ProductAsync(admin, stock: 10, (await Seed.PurchasedPartAsync(admin, 1), 1));   // fiyat 100
        var customer = await Seed.CustomerAsync(admin);

        var response = await admin.PostAsJsonAsync("/orders", new
        {
            customerId = customer, items = new[] { new { productId = product, quantity = 2, unitPrice = 1 } }   // sahte fiyat
        });

        var body = await response.ReadAsync();
        Assert.Equal(100m, body.GetProperty("items")[0].GetProperty("unitPrice").GetDecimal());
        Assert.Equal(200m, body.GetProperty("total").GetDecimal());
    }

    [Fact]
    public async Task Gecersiz_siparis_istekleri_reddedilir()
    {
        using var admin = factory.Admin();
        var product = await Seed.ProductAsync(admin, stock: 10, (await Seed.PurchasedPartAsync(admin, 1), 1));
        var customer = await Seed.CustomerAsync(admin);

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/orders", new { customerId = customer, items = Array.Empty<object>() })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/orders", new { customerId = customer, items = new[] { new { productId = product, quantity = 0 } } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/orders", new { customerId = 999_999, items = new[] { new { productId = product, quantity = 1 } } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/orders", new { customerId = customer, items = new[] { new { productId = 999_999, quantity = 1 } } })).StatusCode);
    }

    // EN ÖNEMLİ TEST: 3 adetlik stoğa 10 sipariş AYNI ANDA onay isteği gönderir.
    // Korumasız stok düşme (eski projedeki hata) burada eksi stok ya da 3'ten fazla onay üretirdi.
    [Fact]
    public async Task Ayni_anda_gelen_onaylarda_stok_eksiye_dusmez_ve_tam_stok_kadar_siparis_onaylanir()
    {
        const int stock = 3, contenders = 10;
        using var admin = factory.Admin();
        var product = await Seed.ProductAsync(admin, stock, (await Seed.PurchasedPartAsync(admin, 1), 1));
        var customer = await Seed.CustomerAsync(admin);

        var orders = new List<int>();
        for (var i = 0; i < contenders; i++) orders.Add(await Seed.OrderAsync(admin, customer, product, quantity: 1));

        // Hepsi aynı anda başlasın diye önce bekleyen bir kapı kuruyoruz
        var gate = new TaskCompletionSource();
        var tasks = orders.Select(async id =>
        {
            using var client = factory.Admin();
            await gate.Task;
            return (await client.PostAsync($"/orders/{id}/confirm", null)).StatusCode;
        }).ToList();
        gate.SetResult();
        var results = await Task.WhenAll(tasks);

        Assert.Equal(stock, results.Count(r => r == HttpStatusCode.OK));
        Assert.Equal(contenders - stock, results.Count(r => r == HttpStatusCode.Conflict));
        Assert.Equal(0, await Seed.StockOfProductAsync(admin, product));   // eksiye düşmedi

        // Hareket kayıtlarının toplamı da tutarlı: +3 başlangıç, -1 x 3 onay = 0
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(0, await db.StockMovements.Where(m => m.ProductId == product).SumAsync(m => m.Change));
        Assert.Equal(stock, await db.Orders.CountAsync(o => orders.Contains(o.Id) && o.Status == ProductionTracker.Domain.Entities.OrderStatus.Confirmed));
    }

    [Fact]
    public async Task Veritabani_kodu_atlasa_bile_eksi_stogu_reddeder()
    {
        // Savunma katmanı: uygulama kodunu atlayıp doğrudan eksi stok yazmayı deniyoruz
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Products.Add(new ProductionTracker.Domain.Entities.Product { Name = "Eksi", Price = 1, Stock = -1 });

        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());

        Assert.Contains("CK_Products_Stock", ex.InnerException?.Message);
    }
}
