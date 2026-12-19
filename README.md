# CalradiaAI

**Your Kingdom. Your Command.**

Mount & Blade II: Bannerlord için geliştirilen; yerel oyun telemetrisi, yerel ses hattı (`whisper.cpp` + `Piper`), yerel web komuta paneli ve **Google Gemini Helium (`gemini-helium`)** tabanlı Türkçe yapay zekâ danışmanı. Özgün proje kaynak kodu **MIT Lisansı** altındadır.

[Proje Yol Haritası (ROADMAP.md)](ROADMAP.md) · [Resmî Proje Sitesi](https://hzflora.github.io/calradia-ai/) · [GitHub Deposu](https://github.com/hzflora/calradia-ai) · [MIT Lisansı](LICENSE) · [Üçüncü Taraf Bildirimleri](THIRD_PARTY_NOTICES.md) · [Web Dashboard (EN)](CalradiaAI.Web/README.en.md) · [GameBridge (EN)](CalradiaAI.GameBridge/README.en.md)

---

## Proje Özeti

CalradiaAI, Mount & Blade II: Bannerlord oynarken klavye ve fare odağını bozmadan Türkçe sorular sorabilmeyi, isteğe bağlı oyun ekranı veya yapısal kampanya verileri üzerinden yerel yapay zekâ desteği alabilmeyi hedefleyen Windows 11 odaklı bir yardımcı projesidir.

Temel prensipler:

- **Yerel oyun verisi ve yerel ses hattı:** Mikrofon kayıtları, `whisper.cpp` konuşma tanıma, `Piper` Türkçe seslendirme, Bannerlord `GameBridge`, `GameData`, `Intelligence` ve Web paneli (`127.0.0.1:5187`) yerel olarak çalışır; üçüncü taraf proxy veya telemetri kullanılmaz.
- **Türkçe sesli etkileşim ve canlı bağlam:** Sistem genelinde `F8` bas-konuş kancası, CPU üzerinde `whisper.cpp` konuşma tanıma ve Markdown temizlemeli `Piper` Türkçe seslendirme ile çalışır. `Canlı kampanya bağlamını kullan` seçeneği hem yazılı hem `F8` sesli sorularda geçerlidir.
- **Sunum danışman sağlayıcısı — Google Gemini Helium (`gemini-helium`):** Aktif danışman katmanı `IAdvisorProvider` arkasında doğrudan Google Gemini Developer API (`POST https://generativelanguage.googleapis.com/v1beta/models/gemini-helium:generateContent`, `x-goog-api-key` üzerinden `GEMINI_API_KEY`, `thinkingLevel: LOW`, `maxOutputTokens: 2048`) kullanır. Başlangıçta ağ isteği atılmaz ve otomatik yeniden deneme yapılmaz. Yerel Ollama geliştirme/eğitimi ileride `IAdvisorProvider` üzerinden yeniden eklenmek üzere ertelenmiştir; aktif çalışma zamanında Ollama bağımlılığı veya sessiz geri dönüş yoktur.
- **Ücretsiz Gemini API gizlilik bildirimi:** Soru metni, etkinse ilgili kampanya bağlamı ve açıkça seçildiyse ekran görüntüsü doğrudan Google Gemini API'ye iletilir. Ücretsiz katman istem ve yanıtları Google tarafından ürün geliştirme ve insan incelemesi için kullanılabilir; hassas veya gizli bilgi paylaşılmamalıdır.
- **Bannerlord canlı oyun bağlamı:** `CalradiaAI.GameBridge`, sürüm kontrollü snapshot sözleşmeleri (`CalradiaAI.Contracts` V1–V5), yerel `CalradiaAI.GameData` bilgi tabanı, deterministik `CalradiaAI.Intelligence` analiz motoru ve paylaşılan `CalradiaAI.Advisor` bağlam katmanı üzerinden gerçek kampanya verisini yerel web paneline ve AI danışmanına aktarır.
- **Salt okunur danışmanlık (`v0.x`):** Mevcut sürümler yalnızca tavsiye ve izleme sunar; oyun kaydına otomatik müdahale, asker hareketi veya tuş enjeksiyonu yapılmaz.

---

## Güncel Proje Durumu

Depodaki kod, otomatik testler ve doğrulama kayıtlarına göre güncel durum (ayrıntılı faz geçmişi ve doğrulama sınırları için bkz. **[ROADMAP.md](ROADMAP.md)**):

### Tamamlanan / Mevcut

- **WPF Masaüstü Asistanı (`CalradiaAI`):** Yazılı soru modu (Whisper/Piper olmadan çalışır), iptal/zaman aşımı yönetimi, süre ölçümleri ve F8 tanı günlüğü.
- **F8 Push-to-Talk & Whisper.cpp STT:** Oyun odağını değiştirmeyen düşük seviyeli klavye kancası (`WH_KEYBOARD_LL`), `NAudio` ile 16 kHz mono PCM kayıt, sessizlik/odak kaybı koruması, `whisper-cli.exe` + `ggml-small.bin` ile yerel Türkçe transkripsiyon.
- **Google Gemini Helium (`gemini-helium`) & İsteğe Bağlı Ekran Görüntüsü:** `IAdvisorProvider` arkasındaki `GeminiHeliumAdvisor` ile doğrudan Google Gemini Developer API (`x-goog-api-key` ← `GEMINI_API_KEY`, yönlendirme kapalı, sıfır yeniden deneme, başlangıçta sıfır ağ çağrısı, `thinkingLevel: LOW`, `maxOutputTokens: 2048`, dahili düşünce filtreleme, `MAX_TOKENS` kesilme uyarısı, oturum yalıtımı) ve isteğe bağlı ön plan Bannerlord pencere görüntüsü (`TWApplication` + `TaleWorlds.Native.dll` doğrulamalı `image/jpeg`).
- **Piper TTS:** `piper.exe` ve `tr_TR-dfki-medium` ile yerel Türkçe ses üretimi + `SpeechTextFormatter` Markdown temizliği (sesli girişten bağımsız açılıp kapatılabilir).
- **Bannerlord GameBridge (`CalradiaAI.GameBridge` · V5 Canlı Yayıncı):** Bannerlord `v1.4.8.119303` için salt okunur modül; ana oyun iş parçacığında oyuncu, klan, altın, düzenli birlik listesi (yaralılar dahil), ayrı esir listesi ve çalışma zamanı Kahraman kimliği + kültür (`Hero.Culture`) verilerini toplayıp 4 saniyede bir arka plan HTTP kuyruğuyla `http://127.0.0.1:5187/api/snapshots` uç noktasına **Şema V5** olarak yayımlar; çift kanallı loglama (`rgl_log_*.txt` + `%LOCALAPPDATA%\CalradiaAI\Logs\GameBridge\`) içerir. **17 Aralık 2026'da gerçek Bannerlord `v1.4.8.119303` kaydıyla kullanıcı tarafından manuel olarak doğrulanmıştır** (Geralt → `Vlandiya`, Bilgiç Arshul → `Kuzait`, Baharat Tüccarı Janab → `Aseray`, rol `Özel`, tür `Kahraman`).
- **Paylaşılan Snapshot Sözleşmeleri (`CalradiaAI.Contracts` · Şema V1–V5):** Harici NuGet bağımlılığı olmayan `netstandard2.0` DTO, katı doğrulama ve RFC 8259 serileştirici (V1 özet, V2 düzenli birlikler, V3 ayrı esirler, V4 çalışma zamanı Kahraman kimliği/adı, V5 çalışma zamanı Kahraman kültürü; geriye dönük uyumlu).
- **Yerel Statik Oyun Bilgi Tabanı (`CalradiaAI.GameData`):** Resmî tek oyunculu Bannerlord `v1.4.8.119303` XML dosyalarından yerel JSON çıkarımı (`%LOCALAPPDATA%\CalradiaAI\GameData\`), Türkçe yerelleştirme, indeksli `TroopRepository` ve döngü korumalı `UpgradeTreeService`.
- **Deterministik Ordu Analiz Motoru (`CalradiaAI.Intelligence` · Faz 6):** `CalradiaAI.GameData` üzerinde çalışan saf, deterministik `PartyCompositionAnalyzer` (rol, seviye, kültür, ekipman yeteneği dağılımı, çalışma zamanı Kahraman kültürü/kimliği desteği, çakışma tanıları ve isteğe bağlı profil kuralları; artık `CalradiaAI.Web` canlı analiz hattına bağlıdır).
- **ASP.NET Core 10 Dashboard, SignalR, Birlik Görüntüleyici, Canlı Analiz ve Danışman Bağlam API'si (`CalradiaAI.Web` · Faz 6–7):** `http://127.0.0.1:5187` üzerinde V1–V5 alımı, bellek içi `SnapshotStore`, 10 saniyelik güncellik takibi, tekil paylaşılan `ITroopRepository` (`SharedGameDataRepositoryProvider`), `/hubs/game` SignalR canlı yayınları (yerel JS istemcisi, CDN yok), `GET /api/snapshot/latest/roster-details`, `GET /api/snapshot/latest/army-analysis` (**17 Aralık 2026'da gerçek Bannerlord `v1.4.8.119303` kaydıyla kullanıcı tarafından doğrulandı**), `POST /api/advisor/context` (tekil snapshot atomikliği + hedefli `GameData`/`UpgradeTreeService` erişimi) ve **Birlik Üyeleri** kartından açılan 4 sekmeli etkileşimli modal (**Ordum**, **Yaralılar**, **Esirler**, **Analiz**).
- **Paylaşılan Bağlamlı AI Danışmanı Katmanı (`CalradiaAI.Advisor` + WPF Yazılı ve F8 Sesli Entegrasyon · Faz 7):** Veri-bağımsız `net8.0` kütüphanesi (`AdvisorContextEnvelope`, sınırlandırılmış `AdvisorPromptBuilder`, oturum geçmişi yalıtımı, tazelik/statik-canlı sınırları) ve WPF uygulamasında hem yazılı hem `F8` sesli sorularda `Canlı kampanya bağlamını kullan` seçeneği + sabit `127.0.0.1:5187` `AdvisorContextClient` (isteğe bağlı F8 metin inceleme paneli yakalanan bağlam seçimini korur; Web kapalıyken güvenli genel Gemini geri dönüşü uygulanır).
- **Çevrimdışı Otomatik Test Paketleri (252/252 Geçti · Gemini Kotası Harcamaz):** 7 C# test projesi (`CalradiaAI.Advisor.Tests` 13, `CalradiaAI.Contracts.Tests` 50, `CalradiaAI.GameBridge.Tests` 80, `CalradiaAI.Web.Tests` 15, `CalradiaAI.GameData.Tests` 19, `CalradiaAI.Intelligence.Tests` 27, `CalradiaAI.Tests` 12) ve Node.js arayüz testi (`roster-viewer.test.cjs` 36).
- **GitHub Pages Tanıtım Sitesi (`docs/`):** Harici CDN kullanmayan statik proje tanıtım sitesi (`https://hzflora.github.io/calradia-ai/`).

### Sıradaki ve Henüz Tamamlanmayan Çalışmalar

- **Faz 7 — Oyun Bağlamlı AI Advisor / Gemini Helium Sunum Geçişi *(Uygulandı · Kullanıcı Taraflı Canlı Doğrulama Bekliyor)*:** `IAdvisorProvider` / `GeminiHeliumAdvisor` (`gemini-helium`), aktif Ollama çalışma zamanının kaldırılması, `F8` `ContextCheck` bağlantısı, ücretsiz katman veri bildirimi ve `252/252` çevrimdışı otomatik test tamamlandı; gerçek `GEMINI_API_KEY` ile canlı API testi, WPF/Whisper/Piper ve canlı Bannerlord sunum provası kullanıcı tarafından doğrulanmayı bekliyor.
- **Faz 8 — Stratejik Kampanya Bağlamı Genişletmesi *(Sıradaki Planlanan Faz)*:** Erzak, moral, diplomasi, yerleşimler veya yükseltme hazırlığı gibi ek canlı veriler Bannerlord `v1.4.8.119303` API/IL fizibilite denetimi sonrası adım adım değerlendirilecektir.
- **Faz 9–12 — Geniş Sesli Deneyim, Gelişmiş Danışmanlık, Sertleştirme ve Paketleme:** Sunum için öne çekilen dar `F8` bağlam anahtarı dışındaki geniş Faz 9 sesli UX özellikleri, gelişmiş danışmanlık (Faz 10), güvenilirlik/güvenlik sertleştirmesi (Faz 11), paketleme/sürüm doğrulaması (Faz 12) ve ileride `IAdvisorProvider` üzerinden yerel Ollama sağlayıcısının yeniden eklenmesi planlanmaktadır.

---

## Özellikler

| Özellik | Açıklama | Durum |
| :--- | :--- | :--- |
| **F8 Push-to-Talk & Whisper.cpp STT** | Oyun odağını bozmadan sistem genelinde bas-konuş kaydı ve CPU üzerinde yerel Türkçe transkripsiyon (`ggml-small.bin`). | `Implemented` *(çevrimdışı testler geçiyor)* |
| **Google Gemini Helium (`gemini-helium`) & Ekran Görüntüsü** | `IAdvisorProvider` arkasında doğrudan Gemini Developer API (`GEMINI_API_KEY`, `thinkingLevel: LOW`, `maxOutputTokens: 2048`), düşünce filtreleme ve isteğe bağlı Bannerlord JPEG analizi. | `Implemented` *(çevrimdışı sözleşme testleri geçiyor; canlı API testi bekliyor)* |
| **Piper TTS** | Yerel Türkçe seslendirme (`tr_TR-dfki-medium`) ve bağımsız aç/kapa kontrolü. | `Implemented` *(sürüm uyumluluk notu mevcut)* |
| **Yerel Statik GameData & UpgradeTree** | Bannerlord `v1.4.8.119303` resmî XML çıkarımı, Türkçe yerelleştirme, `TroopRepository` ve `UpgradeTreeService`. | `Completed` *(19/19 test)* |
| **Deterministik Intelligence Motoru** | `CalradiaAI.Intelligence` (`PartyCompositionAnalyzer` — rol, seviye, kültür, ekipman yetenekleri, çalışma zamanı Kahraman desteği). | `Completed` *(27/27 test; Web'e bağlı)* |
| **Paylaşılan Snapshot Sözleşmeleri (V1–V5)** | `CalradiaAI.Contracts` (`netstandard2.0`): özet, düzenli birlikler, esirler, çalışma zamanı Kahraman adı ve kültürü. | `Completed` *(50/50 test)* |
| **Bannerlord GameBridge (V5 Canlı Yayıncı)** | `v1.4.8.119303` canlı 4 sn loopback HTTP yayını, çift kanallı loglama, düzenli/esir/Kahraman kültürü okuma. | `Completed & Manually Verified` *(2026-12-17)* |
| **Yerel Web Dashboard, SignalR & Birlik Görüntüleyici** | ASP.NET Core 10 paneli (`127.0.0.1:5187`), canlı SignalR, `Ordum`/`Yaralılar`/`Esirler` sekmeleri ve V5 Kahraman kültürü/`Özel` rol gösterimi. | `Completed & Manually Verified` *(2026-12-17)* |
| **Faz 6: Canlı Kampanya Zekâsı (`Analiz` Sekmesi)** | Tekil `ITroopRepository`, `LiveSnapshotRosterAdapter`, `GET /api/snapshot/latest/army-analysis` ve 4. sekme (`Analiz`). | `Completed & Manually Verified` *(2026-12-17)* |
| **Faz 7: Oyun Bağlamlı AI Advisor (Gemini Helium · Yazılı & F8)** | `CalradiaAI.Advisor`, `POST /api/advisor/context`, `IAdvisorProvider` / `GeminiHeliumAdvisor`, kültür düzeyinde `GameData`/`UpgradeTreeService`, Piper Markdown temizleyici, F8 `ContextCheck` + inceleme paneli ve ücretsiz katman gizlilik bildirimi. | `Implemented (Offline 252/252)` *(kullanıcı taraflı canlı Gemini API, WPF, Whisper, Piper & Bannerlord provası bekliyor)* |
| **Faz 8–10: Stratejik Genişletme & Geniş Sesli UX** | API fizibilite kontrollü ek canlı veriler (Faz 8) ve geniş Faz 9 sesli UX özellikleri (dar `F8` bağlam anahtarı sunum için öne çekildi). | `Planned (Next: Phase 8)` |

---

## Mimari

```mermaid
flowchart LR
  subgraph Desktop["Masaüstü Ses, Görüntü ve Gemini Helium Danışmanı"]
    WPF["WPF Desktop Assistant (CalradiaAI · net8.0-windows)"]
    Whisper["Whisper.cpp (STT · CPU · Yerel)"]
    Provider["IAdvisorProvider / GeminiHeliumAdvisor"]
    Gemini["Google Gemini Developer API (gemini-helium · HTTPS)"]
    Piper["Piper TTS (Yerel Ses)"]

    WPF -->|"WAV kaydı"| Whisper
    Whisper -->|"Türkçe metin"| WPF
    WPF -->|"Metin + Bağlam + isteğe bağlı JPEG"| Provider
    Provider -->|"POST :generateContent (x-goog-api-key)"| Gemini
    Gemini -->|"Türkçe yanıt"| Provider
    Provider -->|"Yanıt metni"| WPF
    WPF -->|"Temizlenmiş metin"| Piper
  end

  subgraph Telemetry["Canlı Oyun Verisi, Bilgi Tabanı ve Web Paneli (Mevcut · V5)"]
    GameBridge["Bannerlord GameBridge (netstandard2.0 · V5)"]
    Contracts["CalradiaAI.Contracts (netstandard2.0 · Şema V1–V5)"]
    GameData["CalradiaAI.GameData (net8.0 · Yerel gamedata.json)"]
    Intel["CalradiaAI.Intelligence (net8.0 · PartyCompositionAnalyzer)"]
    WebAPI["ASP.NET Core Dashboard (CalradiaAI.Web · net10.0 · 127.0.0.1:5187)"]
    SignalR["SignalR Hub (/hubs/game) ve Birlik Görüntüleyici"]

    GameBridge -->|"POST /api/snapshots (V5 · 4 sn)"| WebAPI
    Contracts -->|"DTO + doğrulama"| GameBridge
    Contracts -->|"DTO + katı parser"| WebAPI
    GameData -->|"Singleton ITroopRepository"| WebAPI
    GameData -->|"ITroopRepository"| Intel
    WebAPI -->|"Canlı durum, roster-details & army-analysis"| SignalR
    WebAPI -->|"LiveSnapshotRosterAdapter (Faz 6)"| Intel
    WebAPI -->|"POST /api/advisor/context (Faz 7 · Yazılı & F8)"| WPF
  end
```

> **Mimari notu:** Kesintisiz oklar depoda uygulanmış ve test edilmiş veri akışlarını gösterir (`GameBridge → Contracts V5 → Web Dashboard → Intelligence` 17 Aralık 2026'da gerçek Bannerlord kaydıyla doğrulanmıştır; **Faz 7** Gemini Helium geçişi ve `F8` `ContextCheck` bağlantısı `252/252` çevrimdışı otomatik testle doğrulanmış olup gerçek `GEMINI_API_KEY` ve canlı oyun provası beklemektedir). Ayrıntılar için [ROADMAP.md](ROADMAP.md).

---

## Depo Yapısı

```text
.
├── CalradiaAI/                   # .NET 8 WPF masaüstü asistanı (F8, NAudio, Whisper, Gemini Helium / IAdvisorProvider, Piper, ekran yakalama, yazılı & F8 bağlam)
├── CalradiaAI.Advisor/           # .NET 8 paylaşılan bağlam DTO'ları, JSON serileştirici ve sınırlandırılmış AdvisorPromptBuilder
├── CalradiaAI.Advisor.Tests/     # Paylaşılan danışman istem/payda/kültür/yükseltme/bütçe/güvenlik/oturum testleri (13 test)
├── CalradiaAI.Contracts/         # .NET Standard 2.0 paylaşılan snapshot V1–V5 DTO, doğrulama ve JSON serileştirici
├── CalradiaAI.Contracts.Tests/   # Kontrat V1–V5 doğrulama ve uyumluluk testleri (50 test)
├── CalradiaAI.GameBridge/        # .NET Standard 2.0 Bannerlord v1.4.8.119303 canlı V5 telemetri modülü
├── CalradiaAI.GameBridge.Tests/  # Logger, toplayıcı ve canlı loopback HTTP testleri (80 test)
├── CalradiaAI.GameData/          # .NET 8 Bannerlord XML çıkarıcı, TroopRepository ve UpgradeTreeService
├── CalradiaAI.GameData.Tests/    # GameData sentetik ve salt okunur canlı XML testleri (19 test)
├── CalradiaAI.Intelligence/      # .NET 8 saf deterministik ordu kompozisyon analiz kütüphanesi
├── CalradiaAI.Intelligence.Tests/# Ordu kompozisyon ve çalışma zamanı Kahraman testleri (27 test)
├── CalradiaAI.Tests/             # Masaüstü asistanı için otomatik testler (12 çevrimdışı + isteğe bağlı --speech-benchmark / --gemini-live / --local)
├── CalradiaAI.Web/               # .NET 10 ASP.NET Core + SignalR yerel web paneli, Analiz sekmesi ve /api/advisor/context
├── CalradiaAI.Web.Tests/         # Web/SignalR/sunum/analiz/bağlam testleri (15 C# + 36 Node.js DOM testi)
├── docs/                         # GitHub Pages için statik proje tanıtım sitesi
├── reports/                      # Aşama bazlı teknik uygulama ve doğrulama raporları
├── AGENTS.md                     # Proje geliştirme ve gizlilik kuralları
├── LICENSE                       # CalradiaAI özgün kaynak kodu için MIT Lisansı
├── ROADMAP.md                    # Başlangıçtan nihai sürüme tam proje yol haritası (tek kaynak)
├── THIRD_PARTY_NOTICES.md        # Üçüncü taraf kütüphane, model, veri kümesi ve API lisans bildirimi
└── README.md                     # Ana proje dokümantasyonu
```

---

## Teknoloji Yığını

| Teknoloji | Kullanıldığı Proje / Bileşen | Rolü |
| :--- | :--- | :--- |
| **C#** | Tüm projeler | Ana uygulama, kontrat, modül ve test dili |
| **.NET 8 (`net8.0-windows`)** | `CalradiaAI`, `CalradiaAI.Tests` | Windows 11 masaüstü çalışma zamanı |
| **.NET 10 (`net10.0`)** | `CalradiaAI.Web`, `CalradiaAI.Web.Tests` | Yerel ASP.NET Core web sunucusu ve web testleri |
| **.NET Standard 2.0 (`netstandard2.0`)** | `CalradiaAI.GameBridge`, `CalradiaAI.Contracts` | Bannerlord modül uyumluluğu ve paylaşılan veri sözleşmesi |
| **WPF (+ NAudio 2.2.1)** | `CalradiaAI` | Masaüstü arayüzü, mikrofon kaydı ve ses oynatma |
| **ASP.NET Core** | `CalradiaAI.Web` | Loopback API (`127.0.0.1:5187`) ve statik panel sunumu |
| **SignalR** | `CalradiaAI.Web` (`/hubs/game`) | Tarayıcıya anlık durum ve snapshot aktarımı (yerel JS istemcisi) |
| **Whisper.cpp** | `CalradiaAI` (`tools/whisper/`) | CPU üzerinde yerel Türkçe konuşma tanıma (`ggml-small.bin`) |
| **Google Gemini Helium (`gemini-helium`)** | `CalradiaAI` (`IAdvisorProvider`) | Doğrudan Gemini Developer API üzerinden Türkçe danışman yanıtları ve isteğe bağlı görsel analiz (`GEMINI_API_KEY`) |
| **Piper TTS** | `CalradiaAI` (`tools/piper/`) | Yerel Türkçe konuşma sentezi (`tr_TR-dfki-medium`) |
| **Bannerlord Modding API** | `CalradiaAI.GameBridge` | `TaleWorlds.*` DLL referansları ile salt okunur kampanya okuma |

---

## Gereksinimler

Her bileşen yalnızca ilgili alt proje için gereklidir:

- **Yerel Web Dashboard (`CalradiaAI.Web` ve `CalradiaAI.Web.Tests`):**
  - Windows 11 ve **.NET 10 SDK**
  - **Bannerlord, Gemini API anahtarı, Whisper veya Piper gerekmez.** Panel ve sentetik demo testleri tamamen bağımsız çalışır.
- **Masaüstü Asistanı (`CalradiaAI` ve `CalradiaAI.Tests`):**
  - Windows 11 ve **.NET 8 SDK / Desktop Runtime**
  - Canlı danışman soruları için Google AI Studio API anahtarı (`GEMINI_API_KEY` kullanıcı ortam değişkeni; çevrimdışı otomatik testler API anahtarı gerektirmez ve kota harcamaz)
  - İsteğe bağlı sesli giriş için **whisper.cpp** Windows x64 (`whisper-cli.exe` + DLL'ler → `CalradiaAI/tools/whisper/`) ve `ggml-small.bin`
  - İsteğe bağlı sesli yanıt için **Piper** Windows amd64 (`piper.exe` + DLL/data → `CalradiaAI/tools/piper/`) ve `tr_TR-dfki-medium.onnx` + `.onnx.json` *(ticari kullanım izni doğrulanmamıştır; `download-models.ps1` sabitlenmemiş `main` dalından **Piper 1.5+** gerektiren güncel modeli çeker, `2023.11.14-2` / `1.2.0` motoruyla uyumluluk test edilmemiştir — ayrıntılar için [THIRD_PARTY_NOTICES.md](https://github.com/hzflora/calradia-ai/blob/main/THIRD_PARTY_NOTICES.md))*
- **Bannerlord GameBridge (`CalradiaAI.GameBridge`):**
  - Kurulu **Mount & Blade II: Bannerlord (`v1.4.8.119303`)** ve oyunun `bin\Win64_Shipping_Client\TaleWorlds.*.dll` dosyaları (`BannerlordGameDir` MSBuild özelliğiyle belirtilir).

---

## Hızlı Başlangıç

### 1. Depoyu klonla

```powershell
git clone https://github.com/hzflora/calradia-ai.git
cd calradia-ai
```

### 2. Yerel Web Dashboard'u çalıştır ve sentetik demo verisi gönder (Bannerlord gerekmez)

**Depo kökünden** yerel sunucuyu başlat:

```powershell
dotnet run --project .\CalradiaAI.Web\CalradiaAI.Web.csproj
```

Tarayıcıda **`http://127.0.0.1:5187`** adresini aç. Ardından ikinci bir PowerShell penceresinde (**depo kökünden**) sentetik `demo` verileri gönder:

```powershell
.\CalradiaAI.Web\send-demo-snapshots.ps1 -Mode sequence
```

Geçersiz veri reddi, 10 sn güncellik geçişi ve oturum temizleme senaryoları için `invalid`, `stale` ve `disconnect` modları mevcuttur. Ayrıntılar için [CalradiaAI.Web/README.md](https://github.com/hzflora/calradia-ai/blob/main/CalradiaAI.Web/README.md) dosyasına bakın.

### 3. Masaüstü WPF Asistanını çalıştır (Gemini Helium)

Önce Google AI Studio API anahtarını Windows kullanıcı ortam değişkeni olarak tanımla (asla `settings.json` veya Git içine yazma) ve **yeni bir PowerShell penceresi aç**:

```powershell
[Environment]::SetEnvironmentVariable("GEMINI_API_KEY", "<GEMINI_API_ANAHTARINIZ>", "User")
```

Ardından **`CalradiaAI/` dizinine geçerek** (sesli kullanım için gerekiyorsa) modelleri indir ve uygulamayı başlat:

```powershell
Set-Location .\CalradiaAI
.\download-models.ps1
.\build-and-run.ps1
```

- Whisper ve Piper ikilileri kurulmamış olsa bile **yazılı soru** modu çalışır; başlangıç kontrolü Gemini API'ye ağ isteği atmaz ve kota harcamaz.
- `Canlı kampanya bağlamını kullan` açıkken hem yazılı sorular hem `F8` sesli sorular (doğrudan veya inceleme paneliyle) `http://127.0.0.1:5187/api/advisor/context` üzerinden canlı kampanya verisini çeker.
- Sesli giriş ve yanıt için `whisper-cli.exe` (+ DLL'ler) `CalradiaAI/tools/whisper/` içine, `piper.exe` (+ DLL/data) `CalradiaAI/tools/piper/` içine yerleştirilmelidir.
- Kişisel ayarlar için `CalradiaAI/settings.example.json` dosyasını `CalradiaAI/settings.json` olarak kopyalayabilirsin (`settings.json` Git'e eklenmez; varsayılanlar: `GeminiModel: "gemini-helium"`, `GeminiThinkingLevel: "LOW"`, `GeminiTimeoutSeconds: 120`, `GeminiMaxOutputTokens: 2048`; API anahtarı asla ayar dosyasına yazılmaz).
- Oyun ekran görüntüsü yalnızca **Ekran görüntüsünü soruya ekle** seçiliyken ve Bannerlord kenarlıksız pencere modunda öndeyken yakalanır.

### 4. Otomatik testleri çalıştır

**Depo kökünden (tüm varsayılan testler çevrimdışıdır ve Gemini kotası harcamaz):**

```powershell
# ASP.NET Core 10 Dashboard, şema doğrulama, analiz ve bağlam testleri (Bannerlord gerekmez)
dotnet run --project .\CalradiaAI.Web.Tests\CalradiaAI.Web.Tests.csproj

# Masaüstü asistanı çevrimdışı birim/sözleşme testleri (12 test, kota harcamaz)
dotnet run --project .\CalradiaAI.Tests\CalradiaAI.Tests.csproj

# İsteğe bağlı: yerel Whisper, Piper ve varsayılan ses aygıtı testi (kota harcamaz)
dotnet run --project .\CalradiaAI.Tests\CalradiaAI.Tests.csproj -- --local

# İsteğe bağlı: canlı Gemini Helium duman testi (UYARI: GEMINI_API_KEY gerektirir ve 1 API isteği harcar)
dotnet run --project .\CalradiaAI.Tests\CalradiaAI.Tests.csproj -- --gemini-live
```

### 5. Bannerlord GameBridge derlemesi (yalnızca Bannerlord kurulu makinede)

Oyun kurulum yolu bilgisayardan bilgisayara değişir; `<BANNERLORD_OYUN_DIZINI>` yerine kendi kurulum yolunu vererek **depo kökünden** derle:

```powershell
$game = '<BANNERLORD_OYUN_DIZINI>'
dotnet restore .\CalradiaAI.GameBridge\CalradiaAI.GameBridge.csproj "-p:BannerlordGameDir=$game"
dotnet build .\CalradiaAI.GameBridge\CalradiaAI.GameBridge.csproj -c Release --no-restore "-p:BannerlordGameDir=$game"
```

Kurulum betiği (`install-gamebridge.ps1`) ve oyun içi doğrulama adımları için [CalradiaAI.GameBridge/README.md](https://github.com/hzflora/calradia-ai/blob/main/CalradiaAI.GameBridge/README.md) dosyasına bakın.

---

## Güvenlik ve Gizlilik

- **Ağ ve API anahtarı sınırları:** Masaüstü asistanı yalnızca iki sabit hedefe bağlanır: yerel `http://127.0.0.1:5187/api/advisor/context` (`UseProxy = false`, `AllowAutoRedirect = false`) ve doğrudan Google Gemini Developer API `https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent` (`AllowAutoRedirect = false`, otomatik yeniden deneme yok). `GEMINI_API_KEY` yalnızca işlem ortam değişkeninden okunur ve yalnızca `x-goog-api-key` başlığında gönderilir; asla URL, ayar dosyası, log veya Git içine yazılmaz.
- **Ücretsiz Gemini API veri bildirimi:** Ücretsiz katman kullanıldığında soru metni, etkin kampanya bağlamı ve seçili ekran görüntüsü Google Gemini API'ye iletilir; Google ücretsiz katman istem ve yanıtlarını ürün geliştirme ve insan incelemesi için kullanabilir. Hassas veya gizli veri paylaşmayın.
- **Loopback web barındırma:** `CalradiaAI.Web` yalnızca `http://127.0.0.1:5187` adresini dinler; loopback dışı istemci, geçersiz `Host` veya harici `Origin` isteklerini `403` ile reddeder ve izin verici CORS açmaz.
- **Gövde sınırı ve bellek içi saklama:** `POST /api/snapshots` şema sürümüne göre sınırlandırılmış gövde kabul eder (`V1: 16 KiB`, `V2: 64 KiB`, `V3: 128 KiB`, `V4: 256 KiB`, `V5: 384 KiB`); yalnızca son doğrulanmış anlık görüntü bellek içinde tutulur (veritabanı yoktur) ve geçersiz istekler son geçerli verinin üzerine yazılmaz.
- **Harici CDN yok:** Web dashboard'un SignalR JavaScript istemcisi (`CalradiaAI.Web/wwwroot/lib/signalr/signalr.min.js`) ve `docs/` tanıtım sitesi harici CDN bağımlılığı olmadan çalışır.
- **Geçici dosyalar ve pencere doğrulaması:** Mikrofon/TTS için oluşturulan geçici WAV dosyaları Windows Temp dizininde normal akışta silinir; ekran yakalama yalnızca bellek içinde işlenir ve `TWApplication` sınıfı + `TaleWorlds.Native.dll` doğrulaması olmadan yapılmaz.
- **Salt okunur `v0.x` kapsamı:** Oyun kayıt dosyaları değiştirilmez, oyuna tuş veya komut enjekte edilmez. Yerel çalışma mimarisi veri paylaşımını önlemeyi amaçlar; aynı makinedeki yerel süreçlere karşı tam işletim sistemi yalıtımı sağlamaz.

---

## Yol Haritası

Projenin başlangıçtan nihai sürüme kadar tüm tamamlanan fazları, doğrulama kayıtları, bağımlılık grafiği ve sıradaki geliştirme aşamaları **[ROADMAP.md](ROADMAP.md)** dosyasında takip edilir.

- **Tamamlanan temel (Faz 0–6 · V5 & Canlı Analiz doğrulandı):** WPF masaüstü + ses/görüntü asistanı, yerel `GameData` çıkarıcısı ve `TroopRepository`/`UpgradeTreeService`, deterministik `CalradiaAI.Intelligence` motoru, `Contracts V1–V5`, canlı `GameBridge` V5 yayıncısı, etkileşimli `Ordum`/`Yaralılar`/`Esirler`/`Analiz` Web paneli.
- **Aktif faz (Faz 7 · Gemini Helium Sunum Geçişi uygulandı, kullanıcı taraflı canlı doğrulama bekliyor):** `IAdvisorProvider` / `GeminiHeliumAdvisor` (`gemini-helium`), `CalradiaAI.Advisor`, `POST /api/advisor/context`, kültür düzeyinde statik `GameData`/`UpgradeTreeService` erişimi, Piper Markdown temizleyici, yazılı + `F8` `ContextCheck` entegrasyonu, isteğe bağlı F8 metin inceleme ve ücretsiz katman veri bildirimi (`252/252` çevrimdışı otomatik test geçti; yerel Ollama ileride yeniden eklenmek üzere ertelenmiştir).
- **Sonraki fazlar (Faz 8–12):** Bannerlord API fizibilite kontrollü stratejik bağlam genişletmesi (Faz 8), geniş Faz 9 sesli UX özellikleri, gelişmiş danışmanlık (Faz 10), dayanıklılık/güvenlik sertleştirmesi (Faz 11) ve paketleme/sürüm doğrulaması (Faz 12).

---

## Lisans

CalradiaAI'ın özgün kaynak kodu [MIT License](https://github.com/hzflora/calradia-ai/blob/main/LICENSE) (`Copyright (c) 2026 hzflora`) altında yayımlanır. Üçüncü taraf yazılımlar, modeller, veri kümeleri ve oyun API'leri kendi lisansları ve kullanım koşulları kapsamında kalır.

- **Üçüncü taraf bileşenler, harici API ve çalışma zamanları:** Depoda barındırılan `@microsoft/signalr` `8.0.7` (`MIT`), NuGet paketleri (`NAudio` `2.2.1` ve `.NET` paketleri), aktif danışman servisi (**Google Gemini Developer API**, `gemini-helium`), indirilen yerel ses modelleri (`ggml-small.bin` — `MIT`, `ggml-large-v3-turbo-q5_0.bin` — `MIT`) ve harici yerel araçlar (`whisper.cpp`, `SDL2` `Zlib`, `Piper` + `piper-phonemize` `MIT` + `eSpeak NG` `GPL-3.0-or-later`) kendi lisans ve hizmet koşulları altında kalır *(tarihsel `Ollama` / `Qwen3.5-9B` artık `main` çalışma zamanı bağımlılığı değildir; yalnızca `ollama-pre-gemini` dalında arşivlenmiştir)*. Windows `.NET` dağıtımında belirli ikililer (`coreclr.dll`, `Microsoft.DiaSymReader.Native.*.dll`, `PresentationNative_cor3.dll`, `vcruntime140_cor3.dll`, `wpfgfx_cor3.dll`) `.NET Library License`, `D3DCompiler_47_cor3.dll` ise `Windows SDK License`, diğer tüm ikili ve dosyalar `MIT` kapsamındadır (CalradiaAI framework-dependent derlenir, runtime dosyalarını depoda paketlemez ve self-contained dağıtım henüz yapılmamıştır). Tam envanter ve bildirimler için [THIRD_PARTY_NOTICES.md](https://github.com/hzflora/calradia-ai/blob/main/THIRD_PARTY_NOTICES.md).
- **Piper `tr_TR-dfki-medium` ses modeli ve sürüm uyumluluğu:** Güncel upstream model (`main`, commit `ab3b3128`) `rdh` (`CC0`) temel modelinden `marytts/dfki-ot-data` (`CC BY-NC-SA 4.0`) veri kümesiyle yeniden eğitilmiştir ve **Piper 1.5+** gerektirir (mevcut geliştirme makinesindeki yerel kopya ise eski `1.2.0` ağırlığıdır; `download-models.ps1` sabitlenmemiş `main` dalını kullanır ve `piper.exe` `1.2.0` / `2023.11.14-2` ile yeni modelin uyumluluğu test edilmemiştir). Ticari kullanım izni doğrulanmamıştır; model ağırlıklarının ilgili veri ve temel model lisanslarından nasıl etkilendiği kesinleştirilmediğinden ticari kullanım veya yeniden dağıtım öncesinde hukuki inceleme ve gerektiğinde hak sahibinden yazılı izin gereklidir. Kişisel/akademik geliştirmede de modelin lisans koşulları ve atıf yükümlülükleri dikkate alınmalıdır.
- **TaleWorlds / `CalradiaAI.GameBridge` sınırı:** `CalradiaAI.GameBridge` içindeki özgün C# kaynak kodu MIT kapsamındadır; ancak MIT lisansı TaleWorlds'un oyun dosyaları, Mod Tools, `TaleWorlds.*.dll` assembly'leri veya marka hakları üzerinde izin vermez. Bu kodun Bannerlord modu olarak derlenmesi, kullanılması ve dağıtılması ayrıca [TaleWorlds Mod Terms (MTLA)](https://www.taleworlds.com/en/static/mtla) (Madde 2.2 ve 3.1: yalnızca oyunun parçası olarak ve ticari olmayan kullanım) ve oyun EULA'sına tabidir; `GameBridge` ticari olarak dağıtılabilecek bir mod olarak sunulmaz (`Legal Review Required`).

---

## Dokümantasyon ve Bağlantılar

- **[ROADMAP.md](ROADMAP.md)** — Başlangıçtan nihai sürüme tam proje yol haritası, durum matrisi ve doğrulama kayıtları
- [Resmî Proje Sitesi](https://hzflora.github.io/calradia-ai/)
- [GitHub Repository](https://github.com/hzflora/calradia-ai)
- [LICENSE](LICENSE) — CalradiaAI özgün kaynak kodu için MIT Lisansı
- [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) — Üçüncü taraf kütüphane, model, veri kümesi ve oyun API'si lisans bildirimi
- [CalradiaAI.Advisor/README.md](CalradiaAI.Advisor/README.md) · [CalradiaAI/README.md](CalradiaAI/README.md) — Paylaşılan bağlamlı danışman kütüphanesi ve WPF masaüstü teknik dokümantasyonu
- [CalradiaAI.Web/README.en.md](CalradiaAI.Web/README.en.md) · [CalradiaAI.Web/README.md](CalradiaAI.Web/README.md) — Yerel Web Dashboard, V1–V5 API uç noktaları, birlik görüntüleyici ve `/api/advisor/context`
- [CalradiaAI.GameBridge/README.en.md](CalradiaAI.GameBridge/README.en.md) · [CalradiaAI.GameBridge/README.md](CalradiaAI.GameBridge/README.md) — Bannerlord V5 modülü, derleme ve manuel kurulum
- [CalradiaAI.GameData/README.md](CalradiaAI.GameData/README.md) · [CalradiaAI.Intelligence/README.md](CalradiaAI.Intelligence/README.md) — Statik oyun veri tabanı ve deterministik ordu analiz motoru
- [reports/PHASE-7-GEMINI-HELIUM-CUTOVER-REPORT.md](reports/PHASE-7-GEMINI-HELIUM-CUTOVER-REPORT.md) — Faz 7 Google Gemini Helium (`gemini-helium`) geçişi, `IAdvisorProvider`, F8 bağlam bağlantısı ve `252/252` çevrimdışı test raporu
- [reports/PHASE-7-CONTEXT-AWARE-LOCAL-ADVISOR-REPORT.md](reports/PHASE-7-CONTEXT-AWARE-LOCAL-ADVISOR-REPORT.md) — Tarihsel Faz 7 yerel Ollama danışmanı, ses/TTS/kültür iyileştirmeleri ve A–F raporu
- [reports/PHASE-6-LIVE-CAMPAIGN-INTELLIGENCE-REPORT.md](reports/PHASE-6-LIVE-CAMPAIGN-INTELLIGENCE-REPORT.md) — Faz 6 canlı ordu analizi, `Analiz` sekmesi ve doğrulama raporu
- [reports/V5-RUNTIME-HERO-CULTURE-IMPLEMENTATION-REPORT.md](reports/V5-RUNTIME-HERO-CULTURE-IMPLEMENTATION-REPORT.md) — V5 çalışma zamanı Kahraman kültürü uygulama ve test raporu

Üçüncü taraf bileşen kaynakları: [Google Gemini Helium](https://docs.cloud.google.com/gemini/platform/models/gemini/helium) · [Gemini GenerateContent API](https://ai.google.dev/api/generate-content) · [whisper.cpp](https://github.com/ggml-org/whisper.cpp) · [Piper](https://github.com/rhasspy/piper) · [Piper Türkçe dfki](https://huggingface.co/rhasspy/piper-voices/tree/main/tr/tr_TR/dfki/medium)
