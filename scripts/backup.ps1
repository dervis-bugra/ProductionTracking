<#
  Veritabani yedegi (pg_dump, "custom" bicim: sikistirilmis, secici geri yuklemeye uygun).

  Kullanim:
    .\scripts\backup.ps1                                  # varsayilan veritabani ve klasor
    .\scripts\backup.ps1 -Database productiontracker_db -OutputDir D:\yedekler

  Not: Parola betikte TUTULMAZ. Gerekirse PGPASSWORD ortam degiskeni ya da %APPDATA%\postgresql\pgpass.conf kullanin.
  Geri yukleme icin: scripts\RESTORE.md
#>
param(
    [string]$Database = "productiontracker_db",
    [string]$User = "app",
    [string]$DbHost = "localhost",
    [int]$Port = 5432,
    [string]$OutputDir = (Join-Path $PSScriptRoot "..\backups"),
    [string]$PgBin = "C:\Program Files\PostgreSQL\18\bin"
)

$ErrorActionPreference = "Stop"

New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
$stamp = Get-Date -Format "yyyyMMdd-HHmmss"
$file = Join-Path $OutputDir "$Database-$stamp.dump"

& "$PgBin\pg_dump.exe" -h $DbHost -p $Port -U $User -w -Fc -f $file $Database
if ($LASTEXITCODE -ne 0) { throw "pg_dump basarisiz oldu (cikis kodu $LASTEXITCODE)" }

# Yedegin okunabildigini dogrula: icindeki tablo listesini cikar
$tables = & "$PgBin\pg_restore.exe" --list $file | Select-String "TABLE DATA"
if (-not $tables) { throw "Yedek bos ya da okunamadi: $file" }

$size = [math]::Round((Get-Item $file).Length / 1KB, 1)
Write-Host "Yedek alindi: $file ($size KB, $($tables.Count) tablo verisi)"
