# CalradiaAI

**Your Kingdom. Your Command.**

Mount & Blade II: Bannerlord (`v1.4.8.119303`) için geliştirilen; **oyun içi doğal Gauntlet arayüzüne**, otomatik başlayan yerel **Companion** servisine, deterministik sefer/savaş zekâsına ve çift modelli Google AI danışmanına (**Gemma 4 26B A4B** + **Gemini 3.5 Flash-Lite**) sahip Türkçe yapay zekâ sefer danışmanı. Özgün proje kaynak kodu **MIT Lisansı** altındadır.

**Güncel Sürüm:** `v0.5.1.1` · **Desteklenen Bannerlord Sürümü:** `v1.4.8.119303` (`Compile Changeset: 119303`) · **Hedef Platform:** Windows 11 x64

[Proje Yol Haritası (ROADMAP.md)](ROADMAP.md) · [Resmî Proje Sitesi](https://hzflora.github.io/calradia-ai/) · [GitHub Deposu](https://github.com/hzflora/calradia-ai) · [MIT Lisansı](LICENSE) · [Üçüncü Taraf Bildirimleri](THIRD_PARTY_NOTICES.md) · [Dağıtım Raporu](reports/RELEASE-V051-WINDOWS-DISTRIBUTION-REPORT.md)

---

## Proje Özeti

CalradiaAI, Mount & Blade II: Bannerlord oynarken ayrı bir terminal veya harici masaüstü penceresi açmadan doğrudan oyun içinden Türkçe sorular sorabilmenizi ve gerçek kampanya/savaş verilerinize dayalı stratejik tavsiyeler alabilmenizi sağlayan yerel-öncelikli bir yardımcı moddur.

Temel mimari ve ilkeler:

- **Oyun içi doğal Gauntlet arayüzü + otomatik yerel Companion:** `CalradiaAI.GameBridge`, sağ üstte yüzen bir düğme ve `F10` ile açılıp kapanan animasyonlu bir yan panel sunar. Modül yüklendiğinde kendi içindeki bağımsız `CalradiaAI.Companion.exe` arka plan servisini (`http://127.0.0.1:5187`) konsol penceresi açmadan otomatik başlatır ve oyun kapandığında yalnızca kendi başlattığı süreci kapatır.
- **Sıfır terminal ile kurulum (Son kullanıcılar için):** Taşınabilir Windows x64 ZIP paketi (`CalradiaAI-v0.5.1.1-win-x64.zip`) .NET çalışma zamanını kendi içinde barındırır. PowerShell, terminal, Docker, WSL2 veya manuel .NET kurulumu gerekmez.
- **Güvenli API anahtarı yönetimi (Windows Kimlik Bilgisi Yöneticisi):** İlk kullanımda Gemini API anahtarı doğrudan oyun içindeki **F10 → Ayar** ekranındaki maskeli alandan girilir ve yalnızca **Windows Kimlik Bilgisi Yöneticisi** (`CalradiaAI/GeminiApiKey`) içinde saklanır. Anahtar hiçbir zaman düz metin yapılandırma dosyasına, loga, URL'ye veya API yanıtına yazılmaz. Paketlenmiş son kullanıcı sürümü yalnızca Windows Kimlik Bilgisi Yöneticisi'ni kullanır; geliştirici ortam değişkenine sessiz geri dönüş yapmaz.
- **Çift modelli deterministik yönlendirme:** `AdvisorModelRouter`, soruyu sıfır LLM çağrısıyla sınıflandırır: karmaşık stratejik sorular (savaş, krallık diplomasisi, yükseltme/esir stratejisi) için **Gemma 4 26B A4B (`gemma-4-26b-a4b-it`)**, hızlı/basit/statik sorular için **Gemini 3.5 Flash-Lite (`gemini-3.5-flash-lite`)** kullanılır. `gemini-helium` pasif miras durumundadır; yerel Ollama desteği ileride `IAdvisorProvider` arkasında yeniden eklenmek üzere `ollama-pre-gemini` dalında arşivlenmiştir.
- **Ücretsiz Gemini API gizlilik bildirimi:** Oyun telemetrisi, `GameData`, `Intelligence`, yerel panel (`127.0.0.1:5187`) ve isteğe bağlı ses hattı yerel çalışır. Yalnızca sorduğunuz soru ve etkinse ilgili kampanya bağlamı doğrudan Google Gemini Developer API'ye (`generativelanguage.googleapis.com`) gönderilir. Ücretsiz katman istem ve yanıtları Google tarafından ürün geliştirme ve insan incelemesi için kullanılabilir; hassas veya gizli bilgi paylaşılmamalıdır.
- **Salt okunur danışmanlık (`v0.x`):** Mevcut sürümler yalnızca gözlemler ve tavsiye verir; oyun kaydına otomatik müdahale, asker hareketi veya tuş enjeksiyonu yapılmaz.

---

## Son Kullanıcı Kurulumu (Terminal Gerekmez)

Taşınabilir Windows x64 ZIP paketini (`CalradiaAI-v0.5.1.1-win-x64.zip`, ~43.9 MB) kullanmak için:

1. **ZIP arşivini çıkarın:** Arşivdeki `Modules` klasörünü doğrudan Mount & Blade II: Bannerlord oyun kök dizinine çıkarın (ör. `C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord\`).
   Doğru kurulumda şu dosyalar yerinde olmalıdır:
   - `<Bannerlord>\Modules\CalradiaAI.GameBridge\SubModule.xml`
   - `<Bannerlord>\Modules\CalradiaAI.GameBridge\bin\Win64_Shipping_Client\CalradiaAI.GameBridge.dll`
   - `<Bannerlord>\Modules\CalradiaAI.GameBridge\Companion\CalradiaAI.Companion.exe`
2. **Modu etkinleştirin:** Bannerlord başlatıcısını (Launcher) açın → **Mods** sekmesinde **CalradiaAI — Sefer Danışmanı (`v0.5.1.1`)** modunu işaretleyin → oyunu başlatın.
   - `CalradiaAI.Companion.exe` arka planda sessizce (konsol penceresi olmadan) otomatik başlar ve `http://127.0.0.1:5187` üzerinde yerel olarak çalışır.
3. **Gemini API anahtarını ekleyin (İlk kullanım):**
   - Oyun içinde **`F10`** tuşuna basın (veya sağ üstteki CalradiaAI düğmesine tıklayın).
   - Paneldeki **`Ayar`** düğmesine tıklayın.
   - Google AI Studio'dan aldığınız Gemini API anahtarını maskeli alana yapıştırın ve **`Anahtarı Kaydet`** düğmesine basın.
   - İsteğe bağlı olarak **`Test Et`** düğmesiyle bağlantıyı anında doğrulayabilirsiniz (yeniden başlatma gerekmez).
   - Anahtarı istediğiniz zaman **`Sil`** düğmesiyle Windows Kimlik Bilgisi Yöneticisi'nden kaldırabilirsiniz.

> **Önemli:** Son kullanıcı kurulumunda PowerShell, terminal, Docker, WSL2 veya `.NET` kurulumu gerekmez.

---

## Mevcut Yetenekler (`v0.5.1.1`)

| Özellik | Açıklama | Durum |
| :--- | :--- | :--- |
| **Oyun İçi Doğal Gauntlet Arayüzü** | Sağ üst yüzen düğme, `F10` ile animasyonlu yan panel, konuşma geçmişi, maskeli API anahtarı ayar ekranı (`F10 → Ayar`) ve `F8` mikrofon durum çubuğu. | `Implemented` |
| **Otomatik Arka Plan Companion** | Bağımsız `CalradiaAI.Companion.exe` (`win-x64`, `WinExe`); otomatik başlatma, `127.0.0.1:5187` port çakışma algılama ve oyun kapanışında güvenli kapatma. | `Implemented & Smoke-Tested` |
| **Güvenli API Anahtarı Saklama** | Windows Kimlik Bilgisi Yöneticisi (`CalradiaAI/GeminiApiKey`), düz metin dosyası yok, anlık yeniden yükleme ve kaynak durumu bildirimi (`Windows Credential Manager` / `Not configured`). | `Implemented & Verified` |
| **Birlik Yükseltme Zekâsı (V8)** | `PartyUpgradeIntelligenceService`: mevcut birliklerin XP, at/savaş atı, yetenek ve altın gereksinimlerine göre yükseltme hazırlığını deterministik analiz eder. | `Implemented` |
| **Esir Katılım Zekâsı (V8)** | `PrisonerRecruitmentIntelligenceService`: partiye hemen katılabilecek ve henüz hazır olmayan esirleri ayırır, kısıtlı kahramanları dürüstçe raporlar. | `Implemented` |
| **Canlı Savaş Zekâsı (V8)** | `BattleIntelligenceService`: aktif muharebede dost/düşman sahadaki güçleri, kampanya toplamlarını, formasyonları, takviyeleri ve kayıpları ayrı tutarak taktik bağlam sunar. | `Implemented` |
| **Krallık, Yerleşim & Ordu Analizi (V5–V7)** | Düzenli birlikler, yaralılar, esirler, çalışma zamanı Kahraman kimliği/kültürü (`Hero.Culture`), yerleşim/saldırı fizibilitesi ve krallık güç/diplomasi özeti. | `Implemented` |
| **Çift Modelli AI Yönlendirme** | `AdvisorModelRouter`: stratejik sorularda **Gemma 4 26B A4B** (`MINIMAL` varsayılan düşünme, savaş/krallık/kuşatma/görselde `HIGH`), basit/hızlı sorularda **Gemini 3.5 Flash-Lite**. | `Implemented` |
| **Yerel Web Dashboard (`127.0.0.1:5187`)** | ASP.NET Core 10 + SignalR canlı tarayıcı paneli; **Ordum**, **Yaralılar**, **Esirler** ve **Analiz** sekmeleri (harici CDN yok). | `Completed & Verified` |
| **F8 Sesli Soru & Piper Sesli Yanıt *(İsteğe Bağlı)*** | Yerel `whisper.cpp` Türkçe konuşma tanıma, fonetik/anlamsal Türkçe kurtarma + F10 onay çubuğu ve `Piper` Türkçe seslendirme. | `Optional Add-on` |

---

## Bilinen Sınırlamalar

- **İsteğe bağlı ses bileşenleri ZIP paketine dahil değildir:** Taşınabilir ZIP (~43.9 MB) yalnızca metin danışmanı ve oyun içi arayüzü içerir. `whisper.cpp` (`ggml-small.bin`, ~488 MB) ve `Piper` (`eSpeak NG` `GPL-3.0-or-later`, `tr_TR-dfki-medium` `CC-BY-NC-SA-4.0`) model boyutu ve üçüncü taraf lisans sınırları nedeniyle pakete dahil edilmemiştir; dileyen kullanıcılar bu bileşenleri ayrıca indirip **F10 → Ayar** ekranından yollarını tanımlayabilir.
- **Konuşma tanıma sınırları:** Yerel CPU Whisper modeli, nadir Bannerlord özel isimlerinde (örneğin bazı yerleşim veya klan adlarında) bozuk transkripsiyon üretebilir; belirsiz sesli komutlarda F10 onay çubuğu kullanıcı onayı ister.
- **Canlı oynanış ve harici API sınırları:** Aktif muharebe sırasındaki bazı birlik/takviye sayımlarında oyun içi ince farklar görülebilir; ayrıca Google AI Studio ücretsiz katmanında yoğunluk kaynaklı geçici HTTP 503 / 429 yanıtları yaşanabilir.
- **Salt okunur `v0.x` sınırı:** CalradiaAI oyun kaydını değiştirmez, komut/tuş enjekte etmez ve yalnızca Bannerlord `v1.4.8.119303` ile doğrulanmıştır.

---

## Mimari

```mermaid
flowchart LR
  subgraph Bannerlord["Mount & Blade II: Bannerlord (v1.4.8.119303)"]
    GameBridge["CalradiaAI.GameBridge (netstandard2.0 · V8)"]
    Gauntlet["Doğal Gauntlet UI (F10 Panel · Ayar · F8 HUD)"]
    Lifecycle["CompanionProcessManager (Otomatik Başlat/Kapat)"]
    GameBridge --- Gauntlet
    GameBridge --- Lifecycle
  end

  subgraph Companion["Yerel Arka Plan Companion (127.0.0.1:5187 · WinExe)"]
    WebAPI["CalradiaAI.Companion.exe (ASP.NET Core 10 · Self-Contained)"]
    CredMgr["Windows Kimlik Bilgisi Yöneticisi (CalradiaAI/GeminiApiKey)"]
    GameData["CalradiaAI.GameData + CalradiaAI.Intelligence"]
    Router["CalradiaAI.Advisor (Gemma 4 26B + Flash-Lite)"]
    Speech["CalradiaAI.Speech (İsteğe Bağlı Whisper / Piper)"]
    WebAPI --- CredMgr
    WebAPI --- GameData
    WebAPI --- Router
    WebAPI -. "isteğe bağlı" .-> Speech
  end

  Gemini["Google Gemini Developer API (HTTPS · x-goog-api-key)"]

  Lifecycle -->|"Gizli başlatma & /api/health"| WebAPI
  GameBridge -->|"POST /api/snapshots (V8)"| WebAPI
  Gauntlet -->|"POST /api/advisor/ask & /api/advisor/api-key"| WebAPI
  Router -->|"Doğrudan HTTPS (proxy/retry yok)"| Gemini
```

---

## Depo Yapısı

```text
.
├── CalradiaAI.GameBridge/        # .NET Standard 2.0 Bannerlord v1.4.8.119303 modülü, V8 toplayıcılar, Gauntlet UI ve CompanionProcessManager
├── CalradiaAI.GameBridge.Tests/  # Logger, V1–V8 toplayıcılar, CompanionProcessManager ve Gauntlet bağlama testleri
├── CalradiaAI.Contracts/         # .NET Standard 2.0 sıfır bağımlılıklı V1–V8 snapshot DTO, doğrulama ve serileştirici
├── CalradiaAI.Contracts.Tests/   # V1–V8 sözleşme ve uyumluluk testleri
├── CalradiaAI.Advisor/           # .NET 8 WindowsCredentialApiKeyStore, AdvisorPromptBuilder ve çift modelli AdvisorModelRouter
├── CalradiaAI.Advisor.Tests/     # Yönlendirme, bağlam bütçesi, gizlilik ve Windows Credential Manager testleri
├── CalradiaAI.Web/               # .NET 10 ASP.NET Core + SignalR Companion arka ucu ve yerel tarayıcı paneli
├── CalradiaAI.Web.Tests/         # Loopback/Origin güvenlik, API anahtarı uç noktaları, V1–V8 ve analiz testleri
├── CalradiaAI.GameData/          # .NET 8 Bannerlord XML çıkarıcı, TroopRepository ve UpgradeTreeService
├── CalradiaAI.GameData.Tests/    # GameData sentetik ve salt okunur XML testleri
├── CalradiaAI.Intelligence/      # .NET 8 deterministik ordu, yükseltme, esir ve savaş analiz motorları
├── CalradiaAI.Intelligence.Tests/# Deterministik analiz testleri
├── CalradiaAI.Speech/            # .NET 8 isteğe bağlı Whisper/Piper süreç yönetimi ve Türkçe ses kurtarma
├── CalradiaAI/                   # .NET 8 WPF masaüstü asistanı (yedek/geliştirici arayüzü)
├── CalradiaAI.Tests/             # Masaüstü ve konuşma tanıları çevrimdışı testleri
├── scripts/package-release.ps1   # Taşınabilir Windows x64 ZIP paketleyici (dist/CalradiaAI-v0.5.1.1-win-x64.zip)
├── docs/                         # GitHub Pages statik proje tanıtım sitesi
├── reports/                      # Aşama ve sürüm teknik doğrulama raporları
├── AGENTS.md                     # Geliştirme, gizlilik ve sürümleme kuralları
├── ROADMAP.md                    # Başlangıçtan nihai sürüme proje yol haritası
├── LICENSE                       # Özgün kaynak kodu için MIT Lisansı
└── THIRD_PARTY_NOTICES.md        # Üçüncü taraf kütüphane, model, veri kümesi ve API bildirimleri
```

---

## Geliştirici ve Derleme Talimatları (Maintainers)

Aşağıdaki adımlar yalnızca kaynak koddan derleme, test veya yeni sürüm paketi üretmek isteyen geliştiriciler içindir; son kullanıcılar için gerekmez.

### Geliştirici Gereksinimleri
- Windows 11 x64, **.NET 8 SDK** ve **.NET 10 SDK**.
- `CalradiaAI.GameBridge` derlemesi için kurulu **Mount & Blade II: Bannerlord `v1.4.8.119303`** (`BannerlordGameDir` MSBuild özelliğiyle belirtilebilir).
- Geliştirici ortamında (`dotnet run --project CalradiaAI.Web` gibi paketlenmemiş çalıştırmalarda) `Windows Credential Manager` boşsa işlem ortam değişkeni `GEMINI_API_KEY` geliştirici yedeği olarak okunur. **Paketlenmiş `CalradiaAI.Companion.exe` (`CALRADIA_PACKAGED_COMPANION`) bu geri dönüşü kapatır ve yalnızca Windows Kimlik Bilgisi Yöneticisi'ni kullanır.**

### 1. Çevrimdışı Derleme ve Testler (Gemini Kotası Harcamaz)

```powershell
# Çekirdek test projelerini Release yapılandırmasında derle ve çalıştır
dotnet build .\CalradiaAI.Contracts.Tests\CalradiaAI.Contracts.Tests.csproj -c Release
dotnet build .\CalradiaAI.Advisor.Tests\CalradiaAI.Advisor.Tests.csproj -c Release
dotnet build .\CalradiaAI.GameBridge.Tests\CalradiaAI.GameBridge.Tests.csproj -c Release
dotnet build .\CalradiaAI.Web.Tests\CalradiaAI.Web.Tests.csproj -c Release

dotnet run --project .\CalradiaAI.Contracts.Tests\CalradiaAI.Contracts.Tests.csproj -c Release --no-build
dotnet run --project .\CalradiaAI.Advisor.Tests\CalradiaAI.Advisor.Tests.csproj -c Release --no-build
dotnet run --project .\CalradiaAI.GameBridge.Tests\CalradiaAI.GameBridge.Tests.csproj -c Release --no-build
dotnet run --project .\CalradiaAI.Web.Tests\CalradiaAI.Web.Tests.csproj -c Release --no-build
```

### 2. Taşınabilir Windows x64 Sürüm ZIP'i Oluşturma

```powershell
# GameBridge (Release) derler, self-contained win-x64 CalradiaAI.Companion.exe (WinExe) yayımlar
# ve dist\CalradiaAI-v0.5.1.1-win-x64.zip + MANIFEST.json (SHA-256) paketini üretir.
.\scripts\package-release.ps1
```

### 3. Yerel Web Dashboard'u Geliştirici Modunda Çalıştırma (Bannerlord Gerekmez)

```powershell
dotnet run --project .\CalradiaAI.Web\CalradiaAI.Web.csproj
# Ardından ikinci pencerede sentetik demo verisi göndermek için:
.\CalradiaAI.Web\send-demo-snapshots.ps1 -Mode sequence
```

---

## Güvenlik ve Gizlilik

- **Yalnızca yerel loopback (`127.0.0.1:5187`):** `CalradiaAI.Companion.exe` / `CalradiaAI.Web` yalnızca `127.0.0.1:5187` adresini dinler; loopback dışı istemci, geçersiz `Host` veya harici `Origin` başlıklarını `HTTP 403` ile reddeder.
- **API anahtarı güvenliği:** API anahtarı yalnızca Windows Kimlik Bilgisi Yöneticisi'nde (`CalradiaAI/GeminiApiKey`) saklanır (geliştirici modunda isteğe bağlı `GEMINI_API_KEY` ortam değişkeni yedeğiyle). Anahtar hiçbir zaman `settings.json`, `SubModule.xml`, log dosyası, URL sorgusu, `/api/health`, `/api/advisor/status` veya hata mesajı içinde döndürülmez; yalnızca yapılandırılma durumu (`apiKeyConfigured`) ve kaynak etiketi (`apiKeySourceLabel`) gösterilir.
- **Doğrudan Google API bağlantısı:** Yalnızca `https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent` uç noktasına `x-goog-api-key` başlığıyla bağlanır (`AllowAutoRedirect = false`, üçüncü taraf proxy veya telemetri yok, başlangıçta sıfır API çağrısı).
- **Harici CDN yok:** Web paneli SignalR istemcisi (`CalradiaAI.Web/wwwroot/lib/signalr/signalr.min.js`) ve `docs/` tanıtım sitesi tamamen yerel varlıklarla çalışır.

---

## Lisans ve Üçüncü Taraf Bildirimleri

CalradiaAI'ın özgün kaynak kodu [MIT License](LICENSE) (`Copyright (c) 2026 hzflora`) altında yayımlanır. Üçüncü taraf yazılımlar, modeller, veri kümeleri ve oyun API'leri kendi lisansları ve kullanım koşulları kapsamında kalır.

- **Üçüncü taraf kütüphaneler ve çalışma zamanı:** Depoda barındırılan `@microsoft/signalr` `8.0.7` (`MIT`), NuGet paketleri (`NAudio` `2.2.1` ve `.NET` bileşenleri), Google Gemini Developer API ve taşınabilir pakette yer alan self-contained `.NET` Windows çalışma zamanı bileşenleri kendi lisans koşullarına tabidir. Tam envanter için [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) dosyasına bakın.
- **İsteğe bağlı ses bileşenleri (`Whisper` / `Piper`):** `whisper.cpp` / `ggml-small.bin` (`MIT`) ve `Piper` (`MIT`, ancak birlikte gelen `eSpeak NG` `GPL-3.0-or-later` ve `tr_TR-dfki-medium` modeli `marytts/dfki-ot-data` `CC BY-NC-SA 4.0` tabanlıdır) üçüncü taraf lisans ve boyut sınırları nedeniyle taşınabilir sürüm paketine dahil edilmez (`Legal Review Required` ayrıntıları için [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)).
- **TaleWorlds / `CalradiaAI.GameBridge` sınırı:** `CalradiaAI.GameBridge` özgün C# kaynak kodu MIT kapsamındadır; ancak MIT lisansı TaleWorlds'un oyun dosyaları, Mod Tools, `TaleWorlds.*.dll` assembly'leri veya marka hakları üzerinde izin vermez. Mod olarak kullanım ve dağıtım ayrıca [TaleWorlds Mod Terms (MTLA)](https://www.taleworlds.com/en/static/mtla) (Madde 2.2 ve 3.1: ticari olmayan kullanım) ve oyun EULA'sına tabidir (`Legal Review Required`).

---

## Dokümantasyon ve Raporlar

- **[ROADMAP.md](ROADMAP.md)** — Başlangıçtan nihai sürüme tam proje yol haritası ve doğrulama kayıtları
- **[reports/RELEASE-V051-WINDOWS-DISTRIBUTION-REPORT.md](reports/RELEASE-V051-WINDOWS-DISTRIBUTION-REPORT.md)** — `v0.5.1.x` taşınabilir Windows x64 dağıtım ve kurulum raporu
- **[LICENSE](LICENSE)** · **[THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)**
- [CalradiaAI.GameBridge/README.md](CalradiaAI.GameBridge/README.md) · [CalradiaAI.Web/README.md](CalradiaAI.Web/README.md) · [CalradiaAI.Advisor/README.md](CalradiaAI.Advisor/README.md) · [CalradiaAI.GameData/README.md](CalradiaAI.GameData/README.md) · [CalradiaAI.Intelligence/README.md](CalradiaAI.Intelligence/README.md)
