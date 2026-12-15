# CalradiaAI

**Your Kingdom. Your Command.**

Mount & Blade II: Bannerlord için geliştirilen, tamamen yerel çalışan Türkçe sesli yapay zekâ danışmanı, Bannerlord modül köprüsü ve yerel web komuta paneli. Özgün proje kaynak kodu **MIT Lisansı** altındadır.

[Resmî Proje Sitesi](https://hzflora.github.io/calradia-ai/) · [GitHub Deposu](https://github.com/hzflora/calradia-ai) · [MIT Lisansı](https://github.com/hzflora/calradia-ai/blob/main/LICENSE) · [Üçüncü Taraf Bildirimleri](https://github.com/hzflora/calradia-ai/blob/main/THIRD_PARTY_NOTICES.md) · [Web Dashboard README](https://github.com/hzflora/calradia-ai/blob/main/CalradiaAI.Web/README.md) · [GameBridge README](https://github.com/hzflora/calradia-ai/blob/main/CalradiaAI.GameBridge/README.md)

---

## Proje Özeti

CalradiaAI, Mount & Blade II: Bannerlord oynarken klavye ve fare odağını bozmadan Türkçe sorular sorabilmeyi, isteğe bağlı oyun ekranı veya yapısal kampanya verileri üzerinden yerel yapay zekâ desteği alabilmeyi hedefleyen Windows 11 odaklı bir yardımcı projesidir.

Temel prensipler:

- **Yerel çalışma:** Mikrofon kayıtları, oyun görüntüleri, yapay zekâ çıkarımı ve yerel panel yalnızca kullanıcı bilgisayarında (`127.0.0.1`) işlenir; bulut servisi veya telemetri kullanılmaz.
- **Türkçe sesli etkileşim:** Sistem genelinde `F8` bas-konuş kancası, CPU üzerinde `whisper.cpp` konuşma tanıma ve `Piper` Türkçe seslendirme ile çalışır.
- **Yerel LLM kullanımı:** `Ollama` üzerinden `qwen3.5:9b` modeli (`think: false`, `stream: false`, kısa yanıt ve iptal/zaman aşımı koruması) kullanılır; harici ücretli AI API anahtarı gerektirmez.
- **Bannerlord oyun bağlamı hedefi:** `CalradiaAI.GameBridge` ve sürüm kontrollü snapshot sözleşmeleri (`CalradiaAI.Contracts`) üzerinden oyun verisini yerel panele ve ileride AI danışmanına bağlamak hedeflenir.
- **Salt okunur danışmanlık (`v0.x`):** Mevcut sürümler yalnızca tavsiye ve izleme sunar; oyun kaydına otomatik müdahale, asker hareketi veya tuş enjeksiyonu yapılmaz.

---

## Güncel Proje Durumu

Depodaki kod ve testlere göre mevcut durum:

### Tamamlanan / Mevcut

- **WPF Masaüstü Asistanı (`CalradiaAI`):** Yazılı soru modu (Whisper/Piper olmadan çalışır), iptal/zaman aşımı yönetimi, süre ölçümleri ve F8 tanı günlüğü.
- **F8 Push-to-Talk:** Oyun odağını değiştirmeyen düşük seviyeli Windows klavye kancası (`WH_KEYBOARD_LL`), `NAudio` ile 16 kHz mono PCM kayıt, sessizlik ve odak kaybı filtresi.
- **Whisper.cpp STT:** `whisper-cli.exe` ve `ggml-small.bin` ile yerel Türkçe transkripsiyon ve parantez/köşeli ayraçlı ses işareti temizliği.
- **Ollama + `qwen3.5:9b`:** Yalnızca `http://127.0.0.1:11434` üzerinden metin ve isteğe bağlı ön plan Bannerlord pencere görüntüsü (`TWApplication` + `TaleWorlds.Native.dll` doğrulamalı) ile yanıt üretimi.
- **Piper TTS:** `piper.exe` ve `tr_TR-dfki-medium` ile yerel Türkçe ses üretimi ve varsayılan ses aygıtında oynatma (sesli girişten bağımsız açılıp kapatılabilir).
- **Bannerlord GameBridge (`v0.2.0` başlangıç modülü):** Bannerlord `v1.4.8.119303` için tek oyunculu tanı modülü; modül yükleme satırını ve kampanya açılışında/yüklemesinde tek seferlik özeti (karakter, klan, altın, ana birlik sayısı) `rgl_log_*.txt` günlüğüne yazar. *Gerçek oyun içi canlı doğrulama henüz tamamlanmamıştır.*
- **Shared Snapshot Contracts (`CalradiaAI.Contracts`):** Harici NuGet bağımlılığı olmayan `netstandard2.0` şema `v1` DTO ve doğrulama kuralları (`null` ile gerçek `0` ayrımı korunur).
- **ASP.NET Core 10 Dashboard MVP (`CalradiaAI.Web`):** `http://127.0.0.1:5187` üzerinde çalışan yerel panel, `/api/health`, `/api/snapshot/latest`, `/api/snapshots` (16 KiB gövde sınırı), bellek içi saklama ve 10 saniyelik güncellik takibi.
- **SignalR Canlı Güncelleme Altyapısı:** `/hubs/game` hub'ı, yerel olarak barındırılan `@microsoft/signalr` istemcisi (CDN yok) ve otomatik yeniden bağlanma.
- **Sentetik Demo Snapshot Publisher:** Bannerlord olmadan paneli test etmek için `CalradiaAI.Web/send-demo-snapshots.ps1` (`sequence`, `invalid`, `stale`, `disconnect` modları; tüm veriler açıkça `demo` işaretlidir).
- **Otomatik Test Projeleri:** Masaüstü için `CalradiaAI.Tests` (5 çevrimdışı test + `--local` / `--foreground` kipleri) ve Web/SignalR için `CalradiaAI.Web.Tests` (7 uçtan uca test).
- **GitHub Pages Tanıtım Sitesi (`docs/`):** Harici CDN kullanmayan statik proje tanıtım sitesi (`https://hzflora.github.io/calradia-ai/`).

### Henüz Tamamlanmayan (Önemli Ayrımlar)

- **GameBridge HTTP publisher entegrasyonu henüz tamamlanmamıştır.** Mevcut `CalradiaAI.GameBridge` modülü yalnızca oyun günlüğüne (`rgl_log_*.txt`) tek seferlik tanı özeti yazar; yerel web dashboard'una sürekli HTTP veri aktarımı henüz uygulanmamıştır.
- **Web Dashboard şu an sentetik `demo` verileriyle doğrulanmaktadır.** Canlı Bannerlord verisinin dashboard'a akışı bir sonraki aşamadır.
- **AI Advisor'ın dashboard veya canlı oyun verisiyle bağlamlandırılması henüz tamamlanmamıştır.** Dashboard üzerinde Ollama sohbeti veya GameBridge verisinin Ollama istemine eklenmesi henüz yoktur.

---

## Özellikler

| Özellik | Açıklama | Durum |
| :--- | :--- | :--- |
| **F8 Push-to-Talk** | Oyun odağını bozmadan sistem genelinde bas-konuş kaydı ve odak kaybı koruması. | `Completed` |
| **Whisper.cpp STT** | CPU üzerinde yerel Türkçe konuşma tanıma (`ggml-small.bin`). | `Completed` |
| **Ollama + Qwen3.5:9B** | Yerel `127.0.0.1:11434` üzerinden kısa Türkçe metin ve isteğe bağlı oyun penceresi görsel analizi. | `Completed` |
| **Piper TTS** | Yerel Türkçe seslendirme (`tr_TR-dfki-medium`) ve bağımsız aç/kapa kontrolü. | `Completed` |
| **Paylaşılan Snapshot Sözleşmeleri** | `CalradiaAI.Contracts` (`netstandard2.0`) şema v1 DTO ve katı doğrulama kuralları. | `Completed` |
| **GitHub Pages Tanıtım Sitesi** | `docs/` altında barındırılan, CDN'siz statik proje web sitesi. | `Completed` |
| **Bannerlord GameBridge** | `v1.4.8.119303` için kampanya başlangıcında/yüklemesinde `rgl_log` tanı özeti (oyun içi canlı doğrulama bekliyor). | `Initial implementation` |
| **Yerel Web Dashboard + SignalR** | ASP.NET Core 10 paneli (`127.0.0.1:5187`), canlı SignalR güncellemeleri ve sentetik `demo` yayıncısı. | `Demo / MVP` |
| **GameBridge → Dashboard HTTP Yayını** | Bannerlord içinden doğrulanmış kampanya snapshot'larının yerel backend'e canlı gönderimi. | `Planned` |
| **Oyun Bağlamlı AI Advisor & Web Sohbeti** | Doğrulanmış canlı kampanya verisinin Ollama yanıtlarına eklenmesi ve dashboard üzerinden soru sorulabilmesi. | `Planned` |

---

## Mimari

```mermaid
flowchart LR
  subgraph Desktop["Masaüstü Ses ve Görüntü Hattı (Mevcut)"]
    WPF["WPF Desktop Assistant (CalradiaAI · net8.0-windows)"]
    Whisper["Whisper.cpp (STT · CPU)"]
    Ollama["Ollama / qwen3.5:9b (127.0.0.1:11434)"]
    Piper["Piper TTS (Yerel Ses)"]

    WPF -->|"WAV kaydı"| Whisper
    Whisper -->|"Türkçe metin"| WPF
    WPF -->|"Metin + isteğe bağlı JPEG"| Ollama
    Ollama -->|"Kısa Türkçe yanıt"| WPF
    WPF -->|"Yanıt metni"| Piper
  end

  subgraph Telemetry["Oyun Verisi ve Yerel Web Paneli Hattı (Web-1 MVP)"]
    GameBridge["Bannerlord GameBridge (netstandard2.0 · rgl_log)"]
    DemoScript["Sentetik Demo Publisher (send-demo-snapshots.ps1)"]
    Contracts["CalradiaAI.Contracts (netstandard2.0 · Şema v1)"]
    WebAPI["ASP.NET Core Dashboard (CalradiaAI.Web · net10.0 · 127.0.0.1:5187)"]
    SignalR["SignalR Hub (/hubs/game) ve Tarayıcı Paneli"]

    DemoScript -->|"POST /api/snapshots (demo)"| WebAPI
    GameBridge -.->|"Planlanan HTTP publisher"| WebAPI
    Contracts -->|"DTO + doğrulama"| WebAPI
    WebAPI -->|"Canlı durum yayını"| SignalR
  end
```

> **Mimari notu:** Kesintisiz oklar depoda uygulanmış ve test edilmiş yerel veri akışlarını gösterir. `Bannerlord GameBridge` ile `ASP.NET Core Dashboard` arasındaki kesikli ok henüz tamamlanmamış olan canlı HTTP publisher entegrasyonunu temsil eder; aynı şekilde dashboard ile yerel `Ollama` modeli arasında henüz bir bağlantı kurulmamıştır.

---

## Depo Yapısı

```text
.
├── CalradiaAI/               # .NET 8 WPF masaüstü asistanı (F8, NAudio, Whisper, Ollama, Piper, ekran yakalama)
├── CalradiaAI.Contracts/     # .NET Standard 2.0 paylaşılan snapshot DTO ve doğrulama kuralları
├── CalradiaAI.GameBridge/    # .NET Standard 2.0 Bannerlord v1.4.8.119303 tek oyunculu tanı modülü
├── CalradiaAI.Tests/         # Masaüstü asistanı için hafif otomatik test çalıştırıcısı
├── CalradiaAI.Web/           # .NET 10 ASP.NET Core + SignalR yerel web komuta paneli ve demo yayıncı betiği
├── CalradiaAI.Web.Tests/     # Web API, doğrulama, güncellik ve SignalR için uçtan uca test çalıştırıcısı
├── docs/                     # GitHub Pages için statik proje tanıtım sitesi
├── AGENTS.md                 # Proje geliştirme ve gizlilik kuralları
├── LICENSE                   # CalradiaAI özgün kaynak kodu için MIT Lisansı
├── THIRD_PARTY_NOTICES.md    # Üçüncü taraf kütüphane, model, veri kümesi ve API lisans bildirimi
└── README.md                 # Ana proje dokümantasyonu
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
| **Ollama & Qwen3.5:9B** | `CalradiaAI` (`127.0.0.1:11434`) | Yerel Türkçe danışman yanıtları ve isteğe bağlı görsel analiz |
| **Piper TTS** | `CalradiaAI` (`tools/piper/`) | Yerel Türkçe konuşma sentezi (`tr_TR-dfki-medium`) |
| **Bannerlord Modding API** | `CalradiaAI.GameBridge` | `TaleWorlds.*` DLL referansları ile salt okunur kampanya okuma |

---

## Gereksinimler

Her bileşen yalnızca ilgili alt proje için gereklidir:

- **Yerel Web Dashboard (`CalradiaAI.Web` ve `CalradiaAI.Web.Tests`):**
  - Windows 11 ve **.NET 10 SDK**
  - **Bannerlord, Ollama, Whisper veya Piper gerekmez.** Panel ve sentetik demo testleri tamamen bağımsız çalışır.
- **Masaüstü Asistanı (`CalradiaAI` ve `CalradiaAI.Tests`):**
  - Windows 11 ve **.NET 8 SDK / Desktop Runtime**
  - Metin testi için yerel **Ollama** (`http://127.0.0.1:11434`) ve `ollama pull qwen3.5:9b`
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

### 3. Masaüstü WPF Asistanını çalıştır

Önce Ollama'nın arka planda çalıştığından ve modelin indirildiğinden emin ol:

```powershell
ollama pull qwen3.5:9b
```

Ardından **`CalradiaAI/` dizinine geçerek** modelleri indir (sesli kullanım için) ve uygulamayı başlat:

```powershell
Set-Location .\CalradiaAI
.\download-models.ps1
.\test-ollama.ps1
.\build-and-run.ps1
```

- Whisper ve Piper ikilileri kurulmamış olsa bile **yazılı soru** modu çalışır.
- Sesli giriş ve yanıt için `whisper-cli.exe` (+ DLL'ler) `CalradiaAI/tools/whisper/` içine, `piper.exe` (+ DLL/data) `CalradiaAI/tools/piper/` içine yerleştirilmelidir.
- Kişisel ayarlar için `CalradiaAI/settings.example.json` dosyasını `CalradiaAI/settings.json` olarak kopyalayabilirsin (`settings.json` Git'e eklenmez; varsayılanlar: `OllamaKeepAlive: "0"`, `OllamaTimeoutSeconds: 90`, `OllamaMaxOutputTokens: 220`).
- Oyun ekran görüntüsü yalnızca **Ekran görüntüsünü soruya ekle** seçiliyken ve Bannerlord kenarlıksız pencere modunda öndeyken yakalanır.

### 4. Otomatik testleri çalıştır

**Depo kökünden:**

```powershell
# ASP.NET Core 10 Dashboard, şema doğrulama ve SignalR testleri (Bannerlord gerekmez)
dotnet run --project .\CalradiaAI.Web.Tests\CalradiaAI.Web.Tests.csproj

# Masaüstü asistanı çevrimdışı birim/sözleşme testleri
dotnet run --project .\CalradiaAI.Tests\CalradiaAI.Tests.csproj

# İsteğe bağlı: yerel Ollama, Whisper, Piper ve varsayılan ses aygıtı ile canlı test
dotnet run --project .\CalradiaAI.Tests\CalradiaAI.Tests.csproj -- --local

# İsteğe bağlı: 7 saniye içinde Bannerlord'u öne alarak canlı pencere yakalama testi
dotnet run --project .\CalradiaAI.Tests\CalradiaAI.Tests.csproj -- --foreground --local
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

- **Yerel servis sınırları:** Masaüstü asistanı yalnızca `http://127.0.0.1:11434` adresine (`UseProxy = false`, `AllowAutoRedirect = false`) bağlanır; uzak adresler kod tarafından reddedilir.
- **Loopback web barındırma:** `CalradiaAI.Web` yalnızca `http://127.0.0.1:5187` adresini dinler; loopback dışı istemci, geçersiz `Host` veya harici `Origin` isteklerini `403` ile reddeder ve izin verici CORS açmaz.
- **Gövde sınırı ve bellek içi saklama:** `POST /api/snapshots` en fazla **16 KiB** gövde kabul eder; yalnızca son doğrulanmış anlık görüntü bellek içinde tutulur (veritabanı yoktur) ve geçersiz istekler son geçerli verinin üzerine yazılmaz.
- **Harici CDN yok:** Web dashboard'un SignalR JavaScript istemcisi (`CalradiaAI.Web/wwwroot/lib/signalr/signalr.min.js`) ve `docs/` tanıtım sitesi harici CDN bağımlılığı olmadan çalışır.
- **Geçici dosyalar ve pencere doğrulaması:** Mikrofon/TTS için oluşturulan geçici WAV dosyaları Windows Temp dizininde normal akışta silinir; ekran yakalama yalnızca bellek içinde işlenir ve `TWApplication` sınıfı + `TaleWorlds.Native.dll` doğrulaması olmadan yapılmaz.
- **Salt okunur `v0.x` kapsamı:** Oyun kayıt dosyaları değiştirilmez, oyuna tuş veya komut enjekte edilmez. Yerel çalışma mimarisi veri paylaşımını önlemeyi amaçlar; aynı makinedeki yerel süreçlere karşı tam işletim sistemi yalıtımı sağlamaz.

---

## Yol Haritası

1. `CalradiaAI.GameBridge` başlangıç modülünün gerçek Bannerlord `v1.4.8.119303` kurulumunda canlı doğrulanması.
2. `GameBridge` içine oyun döngüsünü kilitlemeyen yerel HTTP snapshot yayıncısının eklenmesi.
3. Canlı Bannerlord kampanya verilerinin yerel web dashboard'da gerçek zamanlı gösterilmesi.
4. Yerel AI Advisor'ın (`Ollama` / `qwen3.5:9b`) doğrulanmış güncel kampanya verileriyle bağlamlandırılması.
5. Dashboard üzerinden doğrudan yerel AI asistanına soru sorulabilmesi.
6. Yerleşimler, diplomasi, erzak ve moral gibi daha zengin kampanya verilerinin adım adım eklenmesi.

---

## Lisans

CalradiaAI'ın özgün kaynak kodu [MIT License](https://github.com/hzflora/calradia-ai/blob/main/LICENSE) (`Copyright (c) 2026 hzflora`) altında yayımlanır. Üçüncü taraf yazılımlar, modeller, veri kümeleri ve oyun API'leri kendi lisansları ve kullanım koşulları kapsamında kalır.

- **Üçüncü taraf bileşenler ve çalışma zamanları:** Depoda barındırılan `@microsoft/signalr` `8.0.7` (`MIT`), NuGet paketleri (`NAudio` `2.2.1` ve `.NET` paketleri), indirilen AI modelleri (`Qwen3.5-9B` — `Apache-2.0`; `ggml-small.bin` — `MIT`) ve harici araçlar (`whisper.cpp`, `SDL2` `Zlib`, `Ollama`, `Piper` + `piper-phonemize` `MIT` + `eSpeak NG` `GPL-3.0-or-later`) kendi lisansları altında kalır. Windows `.NET` dağıtımında belirli ikililer (`coreclr.dll`, `Microsoft.DiaSymReader.Native.*.dll`, `PresentationNative_cor3.dll`, `vcruntime140_cor3.dll`, `wpfgfx_cor3.dll`) `.NET Library License`, `D3DCompiler_47_cor3.dll` ise `Windows SDK License`, diğer tüm ikili ve dosyalar `MIT` kapsamındadır (CalradiaAI framework-dependent derlenir, runtime dosyalarını depoda paketlemez ve self-contained dağıtım henüz yapılmamıştır). Tam envanter ve bildirimler için [THIRD_PARTY_NOTICES.md](https://github.com/hzflora/calradia-ai/blob/main/THIRD_PARTY_NOTICES.md).
- **Piper `tr_TR-dfki-medium` ses modeli ve sürüm uyumluluğu:** Güncel upstream model (`main`, commit `ab3b3128`) `rdh` (`CC0`) temel modelinden `marytts/dfki-ot-data` (`CC BY-NC-SA 4.0`) veri kümesiyle yeniden eğitilmiştir ve **Piper 1.5+** gerektirir (mevcut geliştirme makinesindeki yerel kopya ise eski `1.2.0` ağırlığıdır; `download-models.ps1` sabitlenmemiş `main` dalını kullanır ve `piper.exe` `1.2.0` / `2023.11.14-2` ile yeni modelin uyumluluğu test edilmemiştir). Ticari kullanım izni doğrulanmamıştır; model ağırlıklarının ilgili veri ve temel model lisanslarından nasıl etkilendiği kesinleştirilmediğinden ticari kullanım veya yeniden dağıtım öncesinde hukuki inceleme ve gerektiğinde hak sahibinden yazılı izin gereklidir. Kişisel/akademik geliştirmede de modelin lisans koşulları ve atıf yükümlülükleri dikkate alınmalıdır.
- **TaleWorlds / `CalradiaAI.GameBridge` sınırı:** `CalradiaAI.GameBridge` içindeki özgün C# kaynak kodu MIT kapsamındadır; ancak MIT lisansı TaleWorlds'un oyun dosyaları, Mod Tools, `TaleWorlds.*.dll` assembly'leri veya marka hakları üzerinde izin vermez. Bu kodun Bannerlord modu olarak derlenmesi, kullanılması ve dağıtılması ayrıca [TaleWorlds Mod Terms (MTLA)](https://www.taleworlds.com/en/static/mtla) (Madde 2.2 ve 3.1: yalnızca oyunun parçası olarak ve ticari olmayan kullanım) ve oyun EULA'sına tabidir; `GameBridge` ticari olarak dağıtılabilecek bir mod olarak sunulmaz (`Legal Review Required`).

---

## Dokümantasyon ve Bağlantılar

- [Resmî Proje Sitesi](https://hzflora.github.io/calradia-ai/)
- [GitHub Repository](https://github.com/hzflora/calradia-ai)
- [LICENSE](https://github.com/hzflora/calradia-ai/blob/main/LICENSE) — CalradiaAI özgün kaynak kodu için MIT Lisansı
- [THIRD_PARTY_NOTICES.md](https://github.com/hzflora/calradia-ai/blob/main/THIRD_PARTY_NOTICES.md) — Üçüncü taraf kütüphane, model, veri kümesi ve oyun API'si lisans bildirimi
- [CalradiaAI.Web/README.md](https://github.com/hzflora/calradia-ai/blob/main/CalradiaAI.Web/README.md) — Yerel Web Dashboard, API uç noktaları ve sentetik demo testleri
- [CalradiaAI.GameBridge/README.md](https://github.com/hzflora/calradia-ai/blob/main/CalradiaAI.GameBridge/README.md) — Bannerlord modülü derleme, kurulum ve oyun içi doğrulama

Üçüncü taraf bileşen kaynakları: [Ollama Chat API](https://docs.ollama.com/api/chat) · [Qwen3.5 9B](https://ollama.com/library/qwen3.5:9b) · [whisper.cpp](https://github.com/ggml-org/whisper.cpp) · [Piper](https://github.com/rhasspy/piper) · [Piper Türkçe dfki](https://huggingface.co/rhasspy/piper-voices/tree/main/tr/tr_TR/dfki/medium)
