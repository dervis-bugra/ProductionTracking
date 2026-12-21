namespace ProductionTracker.Domain;

// İş kuralı çiğnendiğinde atılır (örn. "stok yetersiz", "bu durumdan şuna geçilemez").
// Api bunu yakalayıp 409 (çakışma) cevabına çevirir; mesaj kullanıcıya gösterilebilecek kadar anlaşılırdır.
public class DomainRuleException(string message) : Exception(message);
