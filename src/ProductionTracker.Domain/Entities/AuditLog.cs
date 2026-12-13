namespace ProductionTracker.Domain.Entities;

// Güvenlik denetim kaydı: kim, ne zaman, ne yaptı. Şifre ya da token yazılmaz.
public class AuditLog
{
    public int Id { get; set; }

    // Bilinmeyen kullanıcı adıyla giriş denemesinde boş kalır
    public int? UserId { get; set; }
    public User? User { get; set; }

    public required string Action { get; set; }
    public bool Succeeded { get; set; }
    public string? IpAddress { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
