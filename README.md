# ProductionTracker (ÜretimTakip)

Mobilya/levha üretimi için **üretim ve stok takip API'si**: ham madde (levha), parça, ürün ve reçete yönetimi,
sipariş akışı, levhadan kesim ve hurda hesabı, rol bazlı yetki ve denetim kaydı.

Eski bir `ASP.NET MVC` staj projesinin, geçmişteki hatalar tek tek ele alınarak **sıfırdan yeniden yazılmış** hâlidir.

## Teknolojiler

`.NET 10` · `ASP.NET Core` Minimal API · `Entity Framework Core 10` · `PostgreSQL 18` · `JWT` · `xUnit` · `GitHub Actions`

## Mimari

```mermaid
flowchart LR
    Api["Api<br/>(uçlar, JWT, yetki, istek sınırı)"] --> App["Application<br/>(sipariş onayı, üretim algoritması)"]
    Api --> Infra["Infrastructure<br/>(AppDbContext, migration)"]
    App --> Domain["Domain<br/>(entity'ler, iş kuralı hatası)"]
    Infra --> Domain
```

- **Domain:** saf sınıflar, hiçbir pakete bağlı değil. `Order` durumu `private set` ile korunur (`Confirm()`, `Ship()`).
- **Application:** veritabanını bilmeyen iş mantığı, bu yüzden birim testlenebilir (`ProductionPlanner`, `OrderFulfillment`).
- **Infrastructure:** `EF Core` eşlemesi, `CHECK` kısıtları, `xmin` eşzamanlılık koruması, migration.
- **Api:** HTTP uçları; veriyi okur, Application'ı çağırır, sonucu tek işlemde kaydeder.

Bağımlılıklar içe doğru akar: iş modeli veritabanını ve web'i bilmez.

## Sipariş durumları

```mermaid
stateDiagram-v2
    [*] --> Draft: POST /orders
    Draft --> Confirmed: POST /orders/{id}/confirm (stok düşer)
    Confirmed --> Shipped: POST /orders/{id}/ship
    Shipped --> [*]
```

Geri dönüş yoktur: gönderilmiş sipariş taslağa çevrilemez (kod seviyesinde engellenir ve test edilir).

## Üretim ve hurda algoritması

1. Reçetedeki **her** parça için gereken adet = reçete adedi × üretim adedi.
2. **Satın alınan** parçada eksik varsa üretim başlamaz; hata eksik adedi söyler.
3. **Kesilen** parçada eksik varsa levhadan kesilir. Açık levhanın kalan hacmi tek sayı (`RemainingVolume`) olarak tutulur.
   Parça sığmazsa kalan hacim **Offcut** (kesim artığı) hurdası olur, yeni levha açılır.
4. `IDefectPolicy` hatalı derse parça **Defect** hurdası olur ve yenisi kesilir (oran ayarlanabilir: `Production:DefectRate`).
5. Her şey **tek işlemde** kaydedilir; **döngü sınırı** sonsuz kesimi engeller.

## Çalıştırma

Gereken: `.NET 10 SDK`, `PostgreSQL`.

```powershell
dotnet user-secrets set "ConnectionStrings:Default" "Host=localhost;Port=5432;Database=productiontracker_db;Username=app;Password=PAROLA" --project src/ProductionTracker.Api
dotnet user-secrets set "Jwt:Key" "EN-AZ-32-KARAKTERLIK-RASTGELE-BIR-ANAHTAR" --project src/ProductionTracker.Api
dotnet user-secrets set "Seed:AdminPassword" "GUCLU-BIR-SIFRE" --project src/ProductionTracker.Api
dotnet ef database update --project src/ProductionTracker.Infrastructure --startup-project src/ProductionTracker.Api
dotnet run --project src/ProductionTracker.Api
```

İlk açılışta `admin` kullanıcısı `Seed:AdminPassword` ile oluşturulur. Giriş:

```powershell
$r = Invoke-RestMethod http://localhost:5252/login -Method Post -ContentType 'application/json' -Body (@{username='admin';password='GUCLU-BIR-SIFRE'} | ConvertTo-Json)
Invoke-RestMethod http://localhost:5252/me -Headers @{Authorization="Bearer $($r.token)"}
```

## Uçlar

Hepsi (`/health` ve `/login` dışında) giriş ister. **Yazma** işlemleri ham madde, parça, ürün ve kullanıcı için yalnızca `Admin`; sipariş, müşteri ve üretim için giriş yapan herkes.

| Uç | Açıklama | Yetki |
|---|---|---|
| `GET /health` | Veritabanı erişilebilir mi | herkes |
| `POST /login` | Token verir (IP başına dakikada 10) | herkes |
| `GET /me` | Token sahibi kim | girişli |
| `POST /users` | Kullanıcı oluşturur | Admin |
| `/raw-materials`, `/parts`, `/products` | Listele, oku (girişli); ekle, güncelle, sil (Admin) | karışık |
| `GET/POST /customers` | Müşteri | girişli |
| `GET /orders`, `GET /orders/{id}`, `POST /orders` | Sipariş | girişli |
| `POST /orders/{id}/confirm`, `.../ship` | Onayla (stok düşer), gönder | girişli |
| `GET/POST /production` | Üretim geçmişi, üretim başlat | girişli |
| `GET /reports/scrap`, `/reports/low-stock` | Hurda özeti, düşük stok | girişli |
| `GET /audit-logs`, `/audit-logs/suspicious` | Denetim kaydı, şüpheli IP'ler | Admin |

## Testler

```powershell
dotnet test
```

- **30 birim testi:** üretim algoritması (levha, hurda, hatalı parça, döngü sınırı), sipariş durum makinesi, stok kuralı.
- **29 entegrasyon testi:** gerçek PostgreSQL üzerinde (her çalıştırmada geçici veritabanı); yetki, sipariş akışı, üretim, istek sınırı, güvenlik başlıkları ve **eşzamanlılık** (3 adet stoğa aynı anda 10 onay isteği: tam 3'ü onaylanır, stok eksiye düşmez).

Entegrasyon testleri `TEST_DB_CONNECTION` ortam değişkenini kullanır (yoksa yerel PostgreSQL, kullanıcı `app`).

## Eski → Yeni

| Eski projedeki hata | Yeni projede |
|---|---|
| Şifre düz metin saklanıyordu | `PasswordHasher` (tuzlu PBKDF2); düz şifre hiçbir yerde yok |
| `[Authorize]` yoktu | Varsayılan reddet: yetkisi belirtilmeyen her uç giriş ister; yönetim uçları `AdminOnly`; testle kanıtlı |
| Silme `GET` ile yapılıyordu | Silme `DELETE`; bağlı kayıt varsa `409` |
| Stok kontrolünde `>` yazılmıştı (tam stokta sipariş reddediliyordu) | `>=` mantığı; "stok == istenen" ayrı bir testle kilitli |
| Stok yetmeyince boş sipariş kaydı kalıyordu | Onay tek işlem; yetmezse sipariş `Draft` kalır, hiçbir şey değişmez (test) |
| Miktarlar `int`'e çevriliyordu | Ölçü ve para `decimal` |
| Üretim kararı yalnızca ilk parçaya bakıyordu | Reçetedeki her parça kontrol edilir (test) |
| Döngü içinde `new Random()` | Tek, dışarıdan verilen `Random`; `IDefectPolicy` ile test edilebilir |
| Korumasız stok düşme (aynı anda iki sipariş) | `xmin` eşzamanlılık belirteci + yeniden deneme; eşzamanlılık testi (korumayı kapatınca test kırılır) |

## Güvenlik

Ayrıntılı tehdit modeli, OWASP Top 10 ve ISO 27001 eşlemesi, **bilinen eksikler** için bkz. [SECURITY.md](SECURITY.md).

## Durum ve sınırlar

- Henüz bir sunucuya yüklenmedi (canlı demo yok), depo uzak bir sunucuya gönderilmedi; bu yüzden GitHub Actions, CodeQL ve Dependabot yapılandırmaları yazıldı ama **GitHub'da henüz çalışmadı**.
- Yedekleme betiği: `scripts/backup.ps1`, geri yükleme: `scripts/RESTORE.md`.
- Sipariş iptali, raporlarda tarih aralığı, arayüz (UI) ve kullanıcı yönetiminde şifre değiştirme/çıkış henüz yok.
