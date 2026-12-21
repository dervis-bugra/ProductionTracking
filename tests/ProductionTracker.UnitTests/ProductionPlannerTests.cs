using ProductionTracker.Application.Production;
using ProductionTracker.Domain;
using ProductionTracker.Domain.Entities;
using static ProductionTracker.UnitTests.TestData;

namespace ProductionTracker.UnitTests;

public class ProductionPlannerTests
{
    private static ProductionPlanner NoDefects() => new(new SequenceDefectPolicy(then: false));

    [Fact]
    public void Stok_yeterliyse_kesim_yapilmaz_ve_urun_stogu_artar()
    {
        var raw = Sheet(stock: 5);
        var part = CutPart(raw, height: 3, stock: 10);
        var product = ProductOf((part, 2));

        var result = NoDefects().Produce(product, 3, "Üretim");   // gereken 2 x 3 = 6

        Assert.Empty(result.Scraps);
        Assert.Equal(5, raw.Stock);          // levhaya dokunulmadı
        Assert.Equal(4, part.Stock);         // 10 - 6
        Assert.Equal(3, product.Stock);
    }

    [Fact]
    public void Eksik_parca_levhadan_kesilir_artik_Offcut_olur_ve_yeni_levha_acilir()
    {
        // Levha hacmi 1000, parça 300: bir levhadan 3 parça (900) çıkar, 100 artar
        var raw = Sheet(stock: 2);
        var part = CutPart(raw, height: 3);
        var product = ProductOf((part, 1));

        var result = NoDefects().Produce(product, 5, "Üretim");

        Assert.Equal(0, raw.Stock);                       // iki levha açıldı
        Assert.Equal(400, raw.RemainingVolume);           // ikinci levhadan 2 parça: 1000 - 600
        var offcut = Assert.Single(result.Scraps);
        Assert.Equal(ScrapType.Offcut, offcut.Type);
        Assert.Equal(100, offcut.Volume);                 // birinci levhadan kalan
        Assert.Equal(0, part.Stock);                      // kesilen 5 parçanın hepsi kullanıldı
        Assert.Equal(5, product.Stock);
    }

    [Fact]
    public void Ayni_levhadan_iki_parca_kalan_hacmi_paylasir()
    {
        var raw = Sheet(stock: 1);
        var a = CutPart(raw, height: 3, name: "A", id: 1);   // 300
        var b = CutPart(raw, height: 2, name: "B", id: 2);   // 200
        var product = ProductOf((a, 1), (b, 1));

        var result = NoDefects().Produce(product, 1, "Üretim");

        Assert.Equal(0, raw.Stock);                // tek levha yetti
        Assert.Equal(500, raw.RemainingVolume);    // 1000 - 300 - 200
        Assert.Empty(result.Scraps);
    }

    [Fact]
    public void Levha_yetmezse_hata_verir()
    {
        var raw = Sheet(stock: 1, name: "Çelik");
        var part = CutPart(raw, height: 3);
        var product = ProductOf((part, 1));

        var ex = Assert.Throws<DomainRuleException>(() => NoDefects().Produce(product, 4, "Üretim"));   // 4 parça = 1200 > 1000

        Assert.Contains("Ham madde yetersiz", ex.Message);
        Assert.Contains("Çelik", ex.Message);
    }

    [Fact]
    public void Satin_alinan_parca_eksikse_eksik_adedi_soyler_ve_hicbir_sey_kesilmez()
    {
        var raw = Sheet(stock: 3);
        var cut = CutPart(raw, height: 3, id: 1);
        var screw = PurchasedPart(stock: 3, name: "Vida");
        var product = ProductOf((cut, 1), (screw, 4));

        var ex = Assert.Throws<DomainRuleException>(() => NoDefects().Produce(product, 2, "Üretim"));   // vida 8 gerek, 3 var

        Assert.Contains("Vida: 5 adet eksik", ex.Message);
        Assert.Equal(3, raw.Stock);          // kesim hiç başlamadı
        Assert.Equal(0, raw.RemainingVolume);
    }

    [Fact]
    public void Karar_yalnizca_ilk_parcaya_gore_verilmez_her_satir_kontrol_edilir()
    {
        var raw = Sheet(stock: 5);
        var fine = CutPart(raw, height: 3, stock: 100, id: 1);   // ilk satır bol stoklu
        var screw = PurchasedPart(stock: 0);                      // ikinci satır eksik
        var product = ProductOf((fine, 1), (screw, 1));

        Assert.Throws<DomainRuleException>(() => NoDefects().Produce(product, 1, "Üretim"));
    }

    [Fact]
    public void Hatali_parca_Defect_hurdasi_olur_ve_yenisi_kesilir()
    {
        var raw = Sheet(stock: 1);
        var part = CutPart(raw, height: 3);               // 300
        var product = ProductOf((part, 1));
        var planner = new ProductionPlanner(new SequenceDefectPolicy(false, true, false, false));   // ilk kesim hatalı

        var result = planner.Produce(product, 2, "Üretim");

        var defect = Assert.Single(result.Scraps, s => s.Type == ScrapType.Defect);
        Assert.Equal(1, defect.Quantity);
        Assert.Equal(300, defect.Volume);
        Assert.Same(part, defect.Part);
        Assert.Equal(100, raw.RemainingVolume);           // 3 kesim: 1000 - 900
        Assert.Equal(2, product.Stock);
    }

    [Fact]
    public void Hep_hatali_ise_dongu_siniri_sonsuz_donguyu_engeller()
    {
        var raw = Sheet(stock: 100_000);
        var part = CutPart(raw, height: 1);               // 100 hacim, levha bol
        var product = ProductOf((part, 1));
        var planner = new ProductionPlanner(new SequenceDefectPolicy(then: true), maxCutsPerPart: 50);

        var ex = Assert.Throws<DomainRuleException>(() => planner.Produce(product, 1, "Üretim"));

        Assert.Contains("döngü sınırı", ex.Message);
    }

    [Fact]
    public void Parca_levhadan_buyukse_hata_verir()
    {
        var raw = Sheet(stock: 5);
        var part = CutPart(raw, height: 20);              // hacim 2000 > 1000
        var product = ProductOf((part, 1));

        Assert.Throws<DomainRuleException>(() => NoDefects().Produce(product, 1, "Üretim"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public void Adet_sifir_ya_da_eksi_olamaz(int quantity)
    {
        var product = ProductOf((PurchasedPart(10), 1));
        Assert.Throws<DomainRuleException>(() => NoDefects().Produce(product, quantity, "Üretim"));
    }

    [Fact]
    public void Receteyi_bos_urun_uretilemez()
    {
        var product = new Product { Id = 1, Name = "Boş" };
        Assert.Throws<DomainRuleException>(() => NoDefects().Produce(product, 1, "Üretim"));
    }

    [Fact]
    public void Cok_buyuk_adet_tasma_yerine_anlasilir_hata_verir()
    {
        var product = ProductOf((PurchasedPart(10), 2));
        var ex = Assert.Throws<DomainRuleException>(() => NoDefects().Produce(product, int.MaxValue, "Üretim"));
        Assert.Contains("çok büyük", ex.Message);
    }

    [Fact]
    public void Stok_hareketleri_parca_icin_net_sifir_urun_icin_artis_verir()
    {
        var raw = Sheet(stock: 2);
        var part = CutPart(raw, height: 3);
        var product = ProductOf((part, 1));

        var result = NoDefects().Produce(product, 5, "Üretim");

        Assert.Equal(0, result.Changes.Where(c => c.Part == part).Sum(c => c.Change));   // +5 kesildi, -5 kullanıldı
        Assert.Equal(5, result.Changes.Single(c => c.Product == product).Change);
        Assert.Equal(-2, result.Changes.Single(c => c.RawMaterial == raw).Change);       // 2 levha açıldı
    }
}
