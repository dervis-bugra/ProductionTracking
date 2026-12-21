using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using ProductionTracker.Domain.Entities;

namespace ProductionTracker.Api.Auth;

// Giriş başarılı olunca kullanıcıya verilecek JWT (imzalı giriş belirteci) burada üretilir.
public class TokenService(IConfiguration config)
{
    // Token'ı kim üretti / kimin için (doğrulamada aynı değer beklenir)
    public const string Issuer = "ProductionTracker";

    public string Create(User user)
    {
        // İmza anahtarı user-secrets'ta; token bu anahtarla imzalanır
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(config["Jwt:Key"]!));

        var descriptor = new SecurityTokenDescriptor
        {
            // Claim = token içindeki bilgi: kimlik numarası, ad, rol.
            // Şifre ya da şifre özeti ASLA token'a konmaz.
            Subject = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
                new Claim(ClaimTypes.Name, user.Username),
                new Claim(ClaimTypes.Role, user.Role.ToString())
            ]),
            Issuer = Issuer,
            Audience = Issuer,

            // Token 30 dakika geçerli; çalınsa bile kullanım süresi sınırlı
            Expires = DateTime.UtcNow.AddMinutes(30),

            // İmza: içerik değiştirilirse imza bozulur ve token reddedilir
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256)
        };

        return new JsonWebTokenHandler().CreateToken(descriptor);
    }
}
