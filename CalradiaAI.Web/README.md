# CalradiaAI.Web · Yerel Komuta Paneli (Web-1 MVP)

Bannerlord kampanya anlık görüntülerini doğrulayan, bellek içinde tutan ve yerel tarayıcıda SignalR üzerinden canlı gösteren salt okunur yerel web paneli.

## Teknoloji Yığını

- **Backend:** ASP.NET Core 10 (`net10.0`) + SignalR (`/hubs/game`)
- **Kontrat:** `CalradiaAI.Contracts` (`netstandard2.0`, harici NuGet bağımlılığı yok)
- **Frontend:** Yalın HTML, CSS ve JavaScript (`wwwroot/`)
- **SignalR İstemcisi:** Yerel olarak barındırılan `@microsoft/signalr` 8.0.7 (`wwwroot/lib/signalr/signalr.min.js`, CDN yok)
- **Depolama:** Yalnızca bellek içi son geçerli anlık görüntü (veritabanı yok)

## Başlatma

Depo kökünden:

```powershell
dotnet run --project .\CalradiaAI.Web\CalradiaAI.Web.csproj
```

Sunucu yalnızca yerel loopback adresine bağlanır:

- **Panel URL:** `http://127.0.0.1:5187`

## API Uç Noktaları ve SignalR

| Uç Nokta | Yöntem | Açıklama |
| :--- | :--- | :--- |
| `/api/health` | `GET` | Yerel sunucu sağlık durumu, desteklenen şema sürümü ve bağlantı özeti. |
| `/api/snapshot/latest` | `GET` | Son doğrulanmış anlık görüntü ve bağlantı/güncellik durumu. |
| `/api/snapshots` | `POST` | Sürümlenmiş JSON anlık görüntüsü kabul eder (en fazla 16 KiB). Geçersiz veriler reddedilir ve son geçerli görüntünün üzerine yazılmaz. |
| `/hubs/game` | SignalR | İlk durum eşitleme (`StateSynced`), yeni görüntü (`SnapshotUpdated`), bağlantı durumu (`ConnectionStateChanged`) ve güncellik (`StaleStateChanged`) yayınları. |

### Örnek Anlık Görüntü (Şema v1)

```json
{
  "schemaVersion": 1,
  "sessionId": "demo-20261214-150000",
  "capturedAtUtc": "2026-12-14T12:00:00Z",
  "source": "demo",
  "gameState": "campaign",
  "playerName": "Ayla",
  "clanName": "Bozkır",
  "culture": "Khuzaits",
  "gold": 4850,
  "troopCount": 34
}
```

- İsteğe bağlı veya mevcut olmayan alanlar `null` bırakılır (sahte değer üretilmez).
- Gerçek `0` değeri `0` olarak korunur.
- `source` yalnızca `demo` veya `gameBridge` olabilir.
- Son geçerli verinin üzerinden **10 saniye** geçerse durum otomatik olarak **Veri güncel değil.** olur.

## Sentetik Veri ile Test

Bannerlord kurulu değilken `CalradiaAI.Web` çalışırken yeni bir PowerShell penceresinde demo yayıncı betiği kullanılabilir:

```powershell
# Ardışık demo güncellemeleri (değişen altın ve birlik sayısı, gerçek 0 ve null alan testleri)
.\CalradiaAI.Web\send-demo-snapshots.ps1 -Mode sequence

# Geçersiz veri reddi ve son geçerli verinin korunduğunun testi
.\CalradiaAI.Web\send-demo-snapshots.ps1 -Mode invalid

# 10 saniye sonra otomatik "Veri güncel değil." geçişi testi
.\CalradiaAI.Web\send-demo-snapshots.ps1 -Mode stale

# Geriye tarihli anlık görüntü ile anında "Veri güncel değil." testi
.\CalradiaAI.Web\send-demo-snapshots.ps1 -Mode stale -Backdated

# Aktif oturumu temizleyip "Bağlantı kesildi." durumuna geçme
.\CalradiaAI.Web\send-demo-snapshots.ps1 -Mode disconnect
```

Otomatik doğrulama kontrolleri:

```powershell
dotnet run --project .\CalradiaAI.Web.Tests\CalradiaAI.Web.Tests.csproj
```

## Bilinen Sınırlamalar (Web-1)

- Canlı Bannerlord bağlantısı (`CalradiaAI.GameBridge` HTTP yayıncısı) bu aşamada eklenmemiştir; tüm test verileri açıkça `demo` olarak işaretlenir.
- Ollama / AI danışman sohbeti, sesli giriş/çıkış ve geçmiş veritabanı kaydı bu aşamanın kapsamı dışındadır.
- Yalnızca tek bir son anlık görüntü bellek içinde tutulur; sunucu yeniden başlatıldığında durum sıfırlanır.
- Yalnızca `127.0.0.1:5187` üzerinde yerel erişim desteklenir (LAN veya genel ağ erişimi kapalıdır).
