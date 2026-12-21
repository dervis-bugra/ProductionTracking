using ProductionTracker.Domain;
using ProductionTracker.Domain.Entities;

namespace ProductionTracker.Application.Production;

// Hurda kaydı (henüz veritabanı kaydı değil): Offcut için ham madde, Defect için parça dolu olur.
public record ScrapEntry(ScrapType Type, RawMaterial? RawMaterial, Part? Part, decimal Volume, int Quantity)
{
    public ScrapRecord ToRecord(ProductionRun run) => new()
    {
        ProductionRun = run,
        Type = Type,
        RawMaterial = RawMaterial,
        Part = Part,
        Volume = Volume,
        Quantity = Quantity
    };
}

public record ProductionResult(List<ScrapEntry> Scraps, List<StockChange> Changes);

// Üretim algoritması. Veritabanını bilmez; verilen nesneleri değiştirir, kaydetmek çağıranın işi.
//
// 1) Reçetedeki HER parça için gereken adet hesaplanır (ilk parçaya bakıp karar verilmez).
// 2) Satın alınan parçada eksik varsa hiçbir şey kesilmeden hata verilir; eksik adetler yazılır.
// 3) Kesilen parçada eksik varsa ham maddeden kesilir:
//    - Açık levhanın kalan hacmi tek sayı olarak tutulur (RemainingVolume).
//    - Parça sığmazsa kalan hacim "Offcut" hurdası olur, yeni levha açılır.
//    - IDefectPolicy hatalı derse parça "Defect" hurdası olur ve yenisi kesilir.
// 4) Tüm parçalar reçeteden düşülür, ürün stoğu artar.
// Döngü sınırı: hata oranı yüzde 100 gibi durumlarda sonsuza kadar kesmeyi önler.
public sealed class ProductionPlanner(IDefectPolicy defects, int maxCutsPerPart = 100_000)
{
    public ProductionResult Produce(Product product, int quantity, string reason)
    {
        if (quantity <= 0) throw new DomainRuleException("Üretim adedi sıfırdan büyük olmalı.");
        if (product.Parts.Count == 0) throw new DomainRuleException("Ürünün reçetesi boş.");

        var needs = product.Parts
            .Select(line => (
                Part: line.Part ?? throw new DomainRuleException("Reçete satırının parçası yüklenmemiş."),
                Needed: Multiply(line.Quantity, quantity)))
            .ToList();

        // Satın alınan parçada eksik varsa üretime hiç başlama; tüm eksikleri birlikte bildir
        var shortages = needs
            .Where(n => n.Part.IsPurchased && n.Part.Stock < n.Needed)
            .Select(n => $"{n.Part.Name}: {n.Needed - n.Part.Stock} adet eksik (satın alınan parça)")
            .ToList();
        if (shortages.Count > 0)
            throw new DomainRuleException("Üretilemez, " + string.Join("; ", shortages));

        var scraps = new List<ScrapEntry>();
        var changes = new List<StockChange>();

        // Kesilen parçalarda eksik kadar üret
        foreach (var (part, needed) in needs)
        {
            var missing = needed - part.Stock;
            if (missing > 0) CutParts(part, missing, reason, scraps, changes);
        }

        // Reçetedeki parçaları kullan
        foreach (var (part, needed) in needs)
        {
            part.Stock -= needed;
            changes.Add(new StockChange(null, part, null, -needed, $"{reason}: reçetede kullanıldı"));
        }

        product.Stock += quantity;
        changes.Add(new StockChange(product, null, null, quantity, reason));

        return new ProductionResult(scraps, changes);
    }

    private void CutParts(Part part, int missing, string reason, List<ScrapEntry> scraps, List<StockChange> changes)
    {
        var raw = part.RawMaterial
            ?? throw new DomainRuleException($"{part.Name}: ham madde bilgisi yüklenmemiş.");

        var volume = part.Volume;
        if (volume <= 0 || volume > raw.Volume)
            throw new DomainRuleException($"{part.Name}: parça {raw.Name} levhasından kesilemez (hacim uyumsuz).");

        int good = 0, defective = 0, cuts = 0, sheetsOpened = 0;

        while (good < missing)
        {
            if (++cuts > maxCutsPerPart)
                throw new DomainRuleException($"{part.Name}: kesim döngü sınırı aşıldı, hata oranı çok yüksek olabilir.");

            if (raw.RemainingVolume < volume)
            {
                // Yeni levha gerekiyor: önce stok var mı bak, yoksa kalan hacme dokunma
                if (raw.Stock <= 0)
                    throw new DomainRuleException($"Ham madde yetersiz: {raw.Name} ({part.Name} için).");

                // Eski levhadan kalan parça kullanılamıyor: kesim artığı (Offcut) hurdası
                if (raw.RemainingVolume > 0)
                    scraps.Add(new ScrapEntry(ScrapType.Offcut, raw, null, raw.RemainingVolume, 1));

                raw.Stock--;
                sheetsOpened++;
                raw.RemainingVolume = raw.Volume;
            }

            raw.RemainingVolume -= volume;

            if (defects.IsDefective(part)) defective++;
            else good++;
        }

        if (defective > 0)
            scraps.Add(new ScrapEntry(ScrapType.Defect, null, part, defective * volume, defective));

        part.Stock += good;

        if (sheetsOpened > 0)
            changes.Add(new StockChange(null, null, raw, -sheetsOpened, $"{reason}: levha açıldı"));
        changes.Add(new StockChange(null, part, null, good, $"{reason}: kesildi"));
    }

    // Taşma olursa sessizce yanlış sayı üretmek yerine anlaşılır hata ver
    private static int Multiply(int lineQuantity, int quantity)
    {
        try { return checked(lineQuantity * quantity); }
        catch (OverflowException) { throw new DomainRuleException("Üretim adedi çok büyük."); }
    }
}
