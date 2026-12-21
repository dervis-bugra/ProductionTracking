using ProductionTracker.Domain.Entities;

namespace ProductionTracker.Application.Production;

// "Kesilen bu parça hatalı çıktı mı?" kararını veren kural.
// Arayüz olduğu için testlerde sahte (deterministik) kural verilir, canlıda rastgele kural.
public interface IDefectPolicy
{
    bool IsDefective(Part part);
}

// Belirli bir oranda (0 ile 1 arası) rastgele hata üretir.
// Random DIŞARIDAN verilir ve tek örnek paylaşılır: her çağrıda yeni Random üretmek
// aynı değerlerin tekrar etmesine yol açar (eski projedeki hata).
public sealed class RandomDefectPolicy : IDefectPolicy
{
    private readonly double _rate;
    private readonly Random _random;

    public RandomDefectPolicy(double rate, Random random)
    {
        if (rate is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(rate), "Hata oranı 0 ile 1 arasında olmalı.");
        _rate = rate;
        _random = random;
    }

    public bool IsDefective(Part part) => _rate > 0 && _random.NextDouble() < _rate;
}
