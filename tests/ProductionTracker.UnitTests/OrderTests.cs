using ProductionTracker.Application.Orders;
using ProductionTracker.Application.Production;
using ProductionTracker.Domain;
using ProductionTracker.Domain.Entities;
using static ProductionTracker.UnitTests.TestData;

namespace ProductionTracker.UnitTests;

public class OrderStateTests
{
    [Fact]
    public void Yeni_siparis_taslaktir()
    {
        Assert.Equal(OrderStatus.Draft, new Order().Status);
    }

    [Fact]
    public void Taslak_onaylanir_sonra_gonderilir()
    {
        var order = new Order();
        order.Confirm();
        order.Ship();
        Assert.Equal(OrderStatus.Shipped, order.Status);
    }

    [Fact]
    public void Taslak_dogrudan_gonderilemez()
    {
        Assert.Throws<DomainRuleException>(() => new Order().Ship());
    }

    [Fact]
    public void Onayli_siparis_ikinci_kez_onaylanamaz()
    {
        var order = new Order();
        order.Confirm();
        Assert.Throws<DomainRuleException>(() => order.Confirm());
    }

    [Fact]
    public void Gonderilmis_siparis_geri_alinamaz()
    {
        var order = new Order();
        order.Confirm();
        order.Ship();
        Assert.Throws<DomainRuleException>(() => order.Confirm());
        Assert.Throws<DomainRuleException>(() => order.Ship());
    }
}

public class OrderFulfillmentTests
{
    private static Dictionary<int, Product> Catalog(params Product[] products) => products.ToDictionary(p => p.Id);

    [Fact]
    public void Stok_tam_yetiyorsa_siparis_onaylanir_esitlik_kabul_edilir()
    {
        // Eski projedeki hata: ">" yazıldığı için stok == istenen durumunda sipariş reddediliyordu
        var product = new Product { Id = 1, Name = "Dolap", Price = 100, Stock = 5 };
        var order = OrderOf((product, 5));

        var changes = OrderFulfillment.Confirm(order, Catalog(product));

        Assert.Equal(0, product.Stock);
        Assert.Equal(OrderStatus.Confirmed, order.Status);
        Assert.Equal(-5, Assert.Single(changes).Change);
    }

    [Fact]
    public void Stok_yetmezse_hata_verir_stok_ve_durum_degismez()
    {
        var product = new Product { Id = 1, Name = "Dolap", Price = 100, Stock = 4 };
        var order = OrderOf((product, 5));

        var ex = Assert.Throws<DomainRuleException>(() => OrderFulfillment.Confirm(order, Catalog(product)));

        Assert.Contains("Dolap: 1 adet eksik", ex.Message);
        Assert.Equal(4, product.Stock);
        Assert.Equal(OrderStatus.Draft, order.Status);   // yarım kalmış onaylı sipariş yok
    }

    [Fact]
    public void Ya_hepsi_ya_hic_biri_yeterli_digeri_yetmezse_hicbir_stok_dusulmez()
    {
        var enough = new Product { Id = 1, Name = "A", Stock = 10 };
        var lacking = new Product { Id = 2, Name = "B", Stock = 0 };
        var order = OrderOf((enough, 3), (lacking, 1));

        Assert.Throws<DomainRuleException>(() => OrderFulfillment.Confirm(order, Catalog(enough, lacking)));

        Assert.Equal(10, enough.Stock);   // A'nın stoğu düşmedi
    }

    [Fact]
    public void Ayni_urun_iki_satirdaysa_toplam_kontrol_edilir()
    {
        var product = new Product { Id = 1, Name = "Dolap", Stock = 5 };
        var order = OrderOf((product, 3), (product, 3));   // toplam 6 > 5

        Assert.Throws<DomainRuleException>(() => OrderFulfillment.Confirm(order, Catalog(product)));
        Assert.Equal(5, product.Stock);
    }

    [Fact]
    public void Bos_siparis_onaylanamaz()
    {
        Assert.Throws<DomainRuleException>(() => OrderFulfillment.Confirm(new Order { Id = 1 }, Catalog()));
    }

    [Fact]
    public void Onayli_siparis_tekrar_onaylanirsa_stok_ikinci_kez_dusulmez()
    {
        var product = new Product { Id = 1, Name = "Dolap", Stock = 10 };
        var order = OrderOf((product, 3));
        OrderFulfillment.Confirm(order, Catalog(product));

        Assert.Throws<DomainRuleException>(() => OrderFulfillment.Confirm(order, Catalog(product)));
        Assert.Equal(7, product.Stock);
    }
}

public class RandomDefectPolicyTests
{
    private static readonly Part AnyPart = new() { Name = "P" };

    [Fact]
    public void Oran_sifirsa_hic_hata_uretmez()
    {
        var policy = new RandomDefectPolicy(0, new Random(1));
        Assert.DoesNotContain(true, Enumerable.Range(0, 1000).Select(_ => policy.IsDefective(AnyPart)));
    }

    [Fact]
    public void Oran_birse_hep_hata_uretir()
    {
        var policy = new RandomDefectPolicy(1, new Random(1));
        Assert.DoesNotContain(false, Enumerable.Range(0, 1000).Select(_ => policy.IsDefective(AnyPart)));
    }

    [Theory]
    [InlineData(-0.1)]
    [InlineData(1.5)]
    public void Gecersiz_oran_reddedilir(double rate)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new RandomDefectPolicy(rate, new Random(1)));
    }

    [Fact]
    public void Ayni_Random_ornegi_ile_degerler_tekrar_etmez_oran_yaklasik_tutar()
    {
        var policy = new RandomDefectPolicy(0.5, new Random(42));   // tek örnek paylaşılıyor
        var results = Enumerable.Range(0, 10_000).Select(_ => policy.IsDefective(AnyPart)).ToList();

        var ratio = results.Count(r => r) / 10_000.0;
        Assert.InRange(ratio, 0.45, 0.55);
        Assert.Contains(true, results);
        Assert.Contains(false, results);
    }
}
