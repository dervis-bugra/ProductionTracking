# Güvenlik (SECURITY)

Bu belge, projede **neyin yapıldığını, neyin yapılmadığını** ve kanıtın nerede olduğunu açıkça yazar.
Amaç "güvenli" demek değil, hangi tehdide karşı hangi önlemin kodda durduğunu göstermektir.

> Bu proje bir öğrenme/portföy projesidir; canlı bir ortamda çalıştırılmamıştır.
> Resmî bir sızma testi, ISO 27001 belgelendirmesi ya da KVKK hukuki değerlendirmesi **yapılmamıştır**.

## 1. Korunan varlıklar

| Varlık | Neden önemli |
|---|---|
| Kullanıcı hesapları ve şifre özetleri | Ele geçirilirse sisteme yetkisiz giriş |
| JWT imza anahtarı | Sızarsa herkes sahte yönetici token'ı üretebilir |
| Stok ve sipariş verisi | Bütünlük bozulursa yanlış üretim/sevkiyat |
| Müşteri adı ve e-postası, IP adresleri (denetim kaydı) | Kişisel veri (KVKK) |
| Denetim kaydı (`AuditLogs`) | Olay sonrası inceleme kanıtı |

## 2. Tehdit → önlem tablosu

Durum: **Uygulandı** (kodda var), **Test edildi** (otomatik testle kanıtlı), **Kısmi**, **Yok**.

| Tehdit | Önlem | Nerede | Durum |
|---|---|---|---|
| Şifre veritabanından sızarsa okunması | Düz şifre saklanmaz; `PasswordHasher` (PBKDF2, tuzlu, çok turlu) | `AdminSeeder.cs`, `AuthEndpoints.cs`, `UserEndpoints.cs` | Uygulandı |
| Şifre deneme (kaba kuvvet) | 5 hatalı denemede 15 dk hesap kilidi | `AuthEndpoints.cs` | Test edildi (geçici veritabanında elle) |
| Şifre deneme, çok kullanıcıya yayılan | IP başına dakikada 10 giriş denemesi (`429`) | `Program.cs` (`AddRateLimiter`) | Test edildi |
| Kullanıcı adı tespiti (user enumeration) | Her başarısızlıkta aynı `401`; olmayan kullanıcıda da boş özet hesaplanır (süre farkı yok) | `AuthEndpoints.cs` | Test edildi (cevap eşitliği) |
| Yetkisiz erişim | **Varsayılan reddet** (fallback politika: yetkisi belirtilmeyen her uç giriş ister; yalnızca `/health` ve `/login` açıkça anonim); yazma/yönetim uçları `AdminOnly` | `Program.cs`, `*Endpoints.cs` | Test edildi |
| Yetki yükseltme | Rol token içinde, imzalı; kayıt (register) ucu yok, kullanıcıyı yalnızca Admin açar | `TokenService.cs`, `UserEndpoints.cs` | Test edildi |
| Sahte/değiştirilmiş token | İmza, `Issuer`, `Audience`, süre doğrulaması | `Program.cs` (`AddJwtBearer`) | Uygulandı |
| Çalınan token | 30 dk ömür; **iptal listesi/refresh token yok** | `TokenService.cs` | Kısmi |
| SQL enjeksiyonu | Yalnızca EF Core (parametreli sorgu); elle SQL yok | tüm sorgular | Uygulandı |
| Fiyat/yetki alanını istekle ezme (mass assignment) | İstek için ayrı DTO'lar; fiyat sipariş anında sunucudan alınır | `OrderEndpoints.cs` | Test edildi |
| Stoğun eksiye düşmesi / fazla satış | Kodda kontrol (`>=`), veritabanında `CHECK (Stock >= 0)`, `xmin` ile eşzamanlılık koruması | `OrderFulfillment.cs`, `AppDbContext.cs` | Test edildi |
| Yarım kalan işlem | Sipariş onayı ve üretim tek `SaveChanges` (tek işlem) | `OrderEndpoints.cs`, `ProductionEndpoints.cs` | Test edildi |
| Hata mesajıyla bilgi sızması | Beklenmeyen hata genel mesajla `500`; iş kuralı hatası `409` | `Program.cs` (`UseExceptionHandler`) | Uygulandı |
| Tarayıcı tabanlı saldırılar | `nosniff`, `X-Frame-Options: DENY`, `CSP default-src 'none'`, `no-store` | `Program.cs` | Test edildi |
| Gizli bilginin repoya girmesi | Bağlantı dizesi, JWT anahtarı, admin şifresi `user-secrets` içinde; `backups/` ve `egitim/` `.gitignore`'da | `.gitignore` | Uygulandı |
| Açıklı bağımlılık | `dotnet list package --vulnerable` CI'da; Dependabot; CodeQL | `.github/` | Yapılandırıldı, **GitHub'da henüz çalıştırılmadı** |
| İz bırakmadan işlem | Girişler ve tüm yazma işlemleri `AuditLogs`'a yazılır (şifre/token yazılmaz) | `ApiHelpers.cs`, `AuthEndpoints.cs` | Test edildi |
| Şüpheli faaliyeti fark etme | `GET /audit-logs/suspicious`: son N saatte çok başarısız giriş yapan IP'ler | `AuditEndpoints.cs` | Uygulandı |
| Veri kaybı | `scripts/backup.ps1` (`pg_dump`), geri yükleme adımları `scripts/RESTORE.md` | `scripts/` | Yedek alındı ve geri yüklendi (elle) |

## 3. OWASP Top 10 (2021) eşlemesi

| Madde | Durum | Not |
|---|---|---|
| A01 Erişim kontrolü bozukluğu | Büyük ölçüde | Rol politikaları var; nesne bazlı yetki (kullanıcı yalnızca kendi siparişi) **yok** |
| A02 Kriptografik hatalar | Kısmi | Şifre özeti, imzalı token var; **HTTPS yerelde yok**, canlıda HSTS/yönlendirme kodda ama denenmedi |
| A03 Enjeksiyon | Karşılandı | EF Core parametreli sorgu |
| A04 Güvensiz tasarım | Kısmi | Tehdit modeli bu belge; kapsamlı bir tasarım incelemesi yok |
| A05 Güvenlik yapılandırma hatası | Kısmi | Başlıklar var; **PostgreSQL `pg_hba.conf` hâlâ `trust`** (aşağıda) |
| A06 Açıklı/eski bileşenler | Karşılandı | Tarama temiz (aşağıda), Dependabot yapılandırıldı |
| A07 Kimlik doğrulama hataları | Büyük ölçüde | Kilit, istek sınırı, özet; **MFA ve parola ihlal listesi kontrolü yok** |
| A08 Yazılım/veri bütünlüğü | Kısmi | CI var; Actions sürümleri SHA'ya sabitlenmedi, imzalı derleme yok |
| A09 Günlükleme/izleme hataları | Kısmi | `AuditLogs` ve şüpheli IP raporu var; **uyarı/alarm ve merkezî log (SIEM) yok** |
| A10 SSRF | Uygulanmaz | Uygulama kullanıcı girdisiyle dış adrese istek atmıyor |

## 4. ISO/IEC 27001:2022 Ek A ile örnek eşleme

Yalnızca "bu kontrol alanına projede ne karşılık geliyor" göstergesidir; **uyumluluk iddiası değildir**.

| Kontrol | Projedeki karşılığı |
|---|---|
| 5.15 Erişim kontrolü / 8.2 Ayrıcalıklı erişim | `Admin`/`Worker` rolleri, `AdminOnly` politikası |
| 8.5 Güvenli kimlik doğrulama | Tuzlu özet, hesap kilidi, istek sınırı, token süresi |
| 8.15 Günlükleme / 8.16 İzleme | `AuditLogs`, `/audit-logs/suspicious` |
| 8.8 Teknik açıkların yönetimi | `dotnet list package --vulnerable` (CI), Dependabot, CodeQL |
| 8.24 Kriptografi kullanımı | PBKDF2 özet, HMAC-SHA256 imzalı JWT |
| 8.25 / 8.28 Güvenli geliştirme / kodlama | Girdi doğrulama, parametreli sorgu, `private set` ile durum makinesi |
| 8.29 Güvenlik testi | Yetki, kilit, istek sınırı, eşzamanlılık testleri (CI'da) |
| 8.13 Bilgi yedekleme | `scripts/backup.ps1` ve geri yükleme belgesi |
| 8.32 Değişiklik yönetimi | Git geçmişi, CI ile otomatik test |

## 5. KVKK (6698) notu

Hukuki değerlendirme değildir; teknik veri envanteri ve ilkelere bakış:

| Kişisel veri | Nerede | Not |
|---|---|---|
| Müşteri adı, e-posta | `Customers` | İsteğe bağlı e-posta; yalnızca gerekli alanlar toplanır (veri minimizasyonu) |
| Kullanıcı adı, şifre özeti | `Users` | Şifre düz saklanmaz |
| IP adresi | `AuditLogs` | Güvenlik amaçlı; **saklama süresi ve silme politikası tanımlı değil** |

Yapılmayanlar: aydınlatma metni, açık rıza/silme/erişim talebi akışı, saklama süresi politikası, yedeklerin şifrelenmesi.

## 6. Bilinen eksikler (dürüst liste)

1. **PostgreSQL `pg_hba.conf` yerel bağlantılar için `trust`.** Geliştirme kolaylığı için ertelendi; bu makinedeki herkes parolasız bağlanabilir. Canlıdan önce `scram-sha-256` yapılacak.
2. **HTTPS yerelde kapalı.** Canlı ortam için HSTS ve yönlendirme kodda var ama bir sertifikayla denenmedi.
3. **Token iptali yok.** Çalınan token süresi dolana kadar (30 dk) geçerlidir; çıkış (logout) ve refresh token yok.
4. **İstek sınırı bellekte ve tek örnek için.** Birden çok sunucuda ortak sayaç yok; ters vekil (proxy) arkasında IP ayarı gerekir.
5. **MFA yok**, parola politikası yalnızca uzunluk (12 karakter).
6. **Merkezî log/alarm yok.** Denetim kaydı veritabanında; değiştirilmeye karşı korumalı (WORM) değil.
7. **Nesne bazlı yetki yok:** giriş yapan herkes tüm siparişleri görebilir.
8. **OWASP ZAP/dinamik tarama çalıştırılmadı.** Yalnızca statik (CodeQL, yapılandırıldı) ve bağımlılık taraması var.
9. **CI, CodeQL ve Dependabot GitHub'da henüz çalışmadı** (depo henüz bir uzak sunucuya gönderilmedi); yapılandırmalar yerelde doğrulanmadı.
10. **Gizli bilgi yönetimi geliştirme düzeyinde** (`user-secrets`). Canlıda bir gizli bilgi kasası (örn. ortam değişkeni/anahtar kasası) gerekir.
11. **Veritabanı kullanıcısı (`app`) geniş yetkili** (veritabanı oluşturabiliyor); canlıda en az yetkiyle ayrı hesap gerekir.

## 7. Son doğrulamalar

| Kontrol | Sonuç | Tarih |
|---|---|---|
| `dotnet list package --vulnerable --include-transitive` (6 proje) | Açıklı paket yok | 2026-12-21 |
| Birim testleri | 30 geçti | 2026-12-21 |
| Entegrasyon testleri (gerçek PostgreSQL) | 29 geçti | 2026-12-21 |
| `xmin` koruması kapatılınca eşzamanlılık testi | 3 stoğa 5 sipariş onaylandı, test kırıldı (korumanın gerekliliğini kanıtlar) | 2026-12-21 |
| Yedek al → geçici veritabanına geri yükle | Kayıt sayıları aynı | 2026-12-21 |
| Varsayılan reddet: korumasız bir uç + fallback kapalı | `200 OK` döndü, test kırıldı; fallback açıkken `401` | 2026-12-21 |

Geliştirme sırasında bulunan ve düzeltilen bir örnek: `Microsoft.Bcl.Cryptography 10.0.2` (dolaylı bağımlılık) için yüksek önemli bir açık uyarısı çıktı; doğrudan `10.0.16` referansı eklenerek giderildi.

## 8. Güvenlik açığı bildirimi

Bir açık bulursan lütfen herkese açık issue açmadan önce depo sahibine GitHub'ın özel güvenlik bildirimi
(Security → Report a vulnerability) üzerinden ulaş.
