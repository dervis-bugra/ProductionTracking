# Yedeği geri yükleme

Yedek `scripts/backup.ps1` ile alınır (`backups/` klasörü `.gitignore`'dadır, repoya girmez).

**Kural:** Geri yüklemeyi mevcut veritabanının ÜZERİNE yapma. Önce yeni, boş bir veritabanına yükle,
içeriği kontrol et, sonra gerekiyorsa uygulamanın bağlantı dizesini ona çevir.

```powershell
# 1) Yeni boş veritabanı
& "C:\Program Files\PostgreSQL\18\bin\createdb.exe" -h localhost -U app -w productiontracker_restore

# 2) Yedeği yükle
& "C:\Program Files\PostgreSQL\18\bin\pg_restore.exe" -h localhost -U app -w -d productiontracker_restore .\backups\DOSYA_ADI.dump

# 3) Kontrol: kullanıcı ve sipariş sayısı beklenen kadar mı?
& "C:\Program Files\PostgreSQL\18\bin\psql.exe" -h localhost -U app -w -d productiontracker_restore -c 'SELECT count(*) FROM "Users"; SELECT count(*) FROM "Orders";'
```

Yedekte yalnızca veritabanı vardır. `user-secrets` içindeki gizli anahtarlar (JWT anahtarı, bağlantı dizesi)
yedeğe girmez; onları ayrıca ve güvenli bir yerde sakla. JWT anahtarı kaybolursa verilen tokenlar geçersiz olur,
ama veri kaybolmaz (kullanıcılar yeniden giriş yapar).

Yedekler müşteri adı/e-posta gibi kişisel veri içerir (KVKK): yedek dosyalarını şifreli diskte ve erişimi
sınırlı bir klasörde tut, gereksiz eski yedekleri sil.
