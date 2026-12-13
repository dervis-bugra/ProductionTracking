namespace ProductionTracker.Domain.Entities;

public enum UserRole { Admin, Worker }

public class User
{
    public int Id { get; set; }
    public required string Username { get; set; }

    // Düz şifre asla saklanmaz, yalnızca hash'i
    public required string PasswordHash { get; set; }

    public UserRole Role { get; set; }

    // Hesap kilitleme (kaba kuvvet saldırısına karşı)
    public int FailedLoginCount { get; set; }
    public DateTime? LockedUntil { get; set; }
}
