# Third-Party Notices and License Audit

**Denetim tarihi:** 2026-12-19 *(ilk envanter: 2026-12-15; Gemini Helium geçişi sonrası güncellendi)*  
**Kapsam:** Bu belge, CalradiaAI deposunda doğrudan barındırılan, paket yöneticisiyle çözümlenen, indirme betikleriyle edinilen veya çalışma/derleme zamanında harici olarak referans verilen tüm üçüncü taraf kütüphane, yazılım, AI modeli, ses veri kümesi ve oyun API bileşenlerinin lisans ve atıf bilgilerini belgeler.

> **Önemli not:** Bu dosya teknik bir lisans envanteri ve atıf bildirimidir; hukuki görüş (legal advice) yerine geçmez. Belirsiz veya çok katmanlı lisans ilişkileri kesin hukuki hüküm olarak sunulmaz ve `Legal Review Required` olarak işaretlenir.

---

## 1. CalradiaAI MIT Lisansının Kapsamı

Depo kökündeki [LICENSE](LICENSE) dosyası (`MIT License`, `Copyright (c) 2026 hzflora`) **yalnızca** CalradiaAI geliştiricisinin lisanslama hakkına sahip olduğu özgün proje dosyalarını (C# kaynak kodları, PowerShell yardımcı betikleri, dokümantasyon ve proje için özgün olarak üretilen `docs/assets/icons/*.svg`, `docs/assets/images/og-preview.png` varlıkları) kapsar.

Aşağıdaki bileşenler **CalradiaAI MIT lisansı kapsamında değildir** ve kendi upstream lisanslarına veya kullanım koşullarına tabidir:

- Depoda barındırılan üçüncü taraf kütüphaneler (`CalradiaAI.Web/wwwroot/lib/signalr/signalr.min.js`)
- NuGet paketleri ve Windows üzerindeki `.NET` runtime/ürün dağıtım ikilileri
- İndirilen veya yerelde çalıştırılan AI dil/konuşma/ses modelleri ve eğitim veri kümeleri
- Kullanıcı tarafından indirilen harici yürütülebilir dosyalar ve native DLL'ler (`whisper.cpp`, `SDL2`, `Piper`, `piper-phonemize`, `eSpeak NG`, `ONNX Runtime`) ve harici API servisi (**Google Gemini Developer API**) *(not: `Ollama` artık `main` dalında aktif çalışma zamanı bağımlılığı değildir; yalnızca `ollama-pre-gemini` arşiv dalında yer alır)*
- TaleWorlds Entertainment'a ait Mount & Blade II: Bannerlord oyun dosyaları, Mod Tools, API assembly'leri (`TaleWorlds.*.dll`) ve ticari markalar

> **`CalradiaAI.GameBridge` kapsam açıklaması:** `CalradiaAI.GameBridge/` altındaki özgün C# kaynak kodu geliştiriciye aittir ve kök `LICENSE` (MIT) kapsamındadır; ancak bu MIT izni **yalnızca özgün C# kaynak metnine** ilişkindir. Bu kodun TaleWorlds oyun dosyalarıyla derlenmesi, Bannerlord modu olarak kullanılması veya dağıtılması ayrı haklardır ve TaleWorlds'un kendi sözleşmelerine tabidir (ayrıntılar için Bölüm 4.E).

---

## 2. Sınıflandırma Tanımları

- **Compatible:** Kullanım ve bildirim koşulları belirlenmiş, gerekli telif/lisans bildirimleri korunarak MIT lisanslı özgün kodla birlikte kullanılabilen açık kaynak bileşen.
- **Separate License:** Kendi ayrı lisansına (ör. `Apache-2.0`, `Zlib`, `GPL-3.0-or-later`, `.NET Library License`, `Windows SDK License`) ve bildirim/dağıtım koşullarına sahip bileşen; CalradiaAI'ın MIT lisansıyla karıştırılmamalıdır.
- **Restricted:** Ticari olmayan kullanım, araştırma kısıtı veya yeniden dağıtım kısıtlamaları içeren bileşen/koşul.
- **Unresolved:** Lisans katmanlarının, uyumluluğun veya harici sözleşmelerin hukuki etkisi kesin olarak doğrulanamadığı için **Legal Review Required** işaretli konu/bileşen.
- **Proprietary External Dependency:** Harici ticari/kapalı kaynak yazılım veya oyun API'si; depoya dahil edilemez ve yeniden dağıtılamaz.

---

## 3. Tam Üçüncü Taraf Bileşen Envanteri

| Bileşen | Versiyon / Tag / Commit | Resmî Kaynak | Lisans (SPDX / Ad) | Kullanım | Dağıtım Biçimi | Yükümlülük | Durum |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| **@microsoft/signalr** (`signalr.min.js`) | `8.0.7` | [dotnet/aspnetcore](https://github.com/dotnet/aspnetcore) / [npm](https://www.npmjs.com/package/@microsoft/signalr/v/8.0.7) | `MIT` | `CalradiaAI.Web` (`wwwroot/lib/signalr/signalr.min.js`) | **Repository'de bundled** | Telif hakkı ve MIT lisans metni korunmalı (minified dosyada başlık olmadığı için Bölüm 4.A'da tam metin eklenmiştir) | **Compatible** |
| **NAudio** (+ `Asio`, `Core`, `Midi`, `Wasapi`, `WinForms`, `WinMM`) | `2.2.1` | [naudio/NAudio](https://github.com/naudio/NAudio) / [NuGet](https://www.nuget.org/packages/NAudio/2.2.1) | `MIT` | `CalradiaAI`, `CalradiaAI.Tests` | NuGet (`PackageReference`) | Yeniden dağıtımda telif hakkı ve MIT metni korunmalı | **Compatible** |
| **Microsoft.Win32.Registry** | `4.7.0` | [dotnet/runtime](https://github.com/dotnet/runtime) / [NuGet](https://www.nuget.org/packages/Microsoft.Win32.Registry/4.7.0) | `MIT` | `CalradiaAI` (NAudio transitif) | NuGet transitif | Telif hakkı ve MIT metni korunmalı | **Compatible** |
| **System.Security.AccessControl** | `4.7.0` | [dotnet/runtime](https://github.com/dotnet/runtime) / [NuGet](https://www.nuget.org/packages/System.Security.AccessControl/4.7.0) | `MIT` | `CalradiaAI` (NAudio transitif) | NuGet transitif | Telif hakkı ve MIT metni korunmalı | **Compatible** |
| **System.Security.Principal.Windows** | `4.7.0` | [dotnet/runtime](https://github.com/dotnet/runtime) / [NuGet](https://www.nuget.org/packages/System.Security.Principal.Windows/4.7.0) | `MIT` | `CalradiaAI` (NAudio transitif) | NuGet transitif | Telif hakkı ve MIT metni korunmalı | **Compatible** |
| **Microsoft.NETCore.Platforms** | `3.1.0` | [dotnet/runtime](https://github.com/dotnet/runtime) / [NuGet](https://www.nuget.org/packages/Microsoft.NETCore.Platforms/3.1.0) | `MIT` | `CalradiaAI` (NAudio transitif) | NuGet transitif | Telif hakkı ve MIT metni korunmalı | **Compatible** |
| **Microsoft.NETCore.Platforms** | `1.1.0` | [dotnet/runtime](https://github.com/dotnet/runtime) / [NuGet](https://www.nuget.org/packages/Microsoft.NETCore.Platforms/1.1.0) | `MIT` *(eski NuGet `<licenseUrl>` Microsoft `.NET Library` yönlendirmesi içerir)* | `CalradiaAI.Contracts` (`NETStandard.Library` transitif) | NuGet transitif | Paket metadata'sı ve MIT/Microsoft lisans metni korunmalı | **Compatible** *(Separate metadata note)* |
| **NETStandard.Library** | `2.0.3` | [dotnet/standard](https://github.com/dotnet/standard) / [NuGet](https://www.nuget.org/packages/NETStandard.Library/2.0.3) | `MIT` *(eski NuGet `<licenseUrl>` `dotnet/standard/LICENSE.TXT` / `.NET Library`)* | `CalradiaAI.Contracts` | SDK örtük NuGet paketi | Telif hakkı ve lisans metni korunmalı | **Compatible** *(Separate metadata note)* |
| **.NET 8 & .NET 10 Windows Dağıtımı — Belirli Runtime/WPF İkilileri** (`coreclr.dll`, `Microsoft.DiaSymReader.Native.*.dll`, `PresentationNative_cor3.dll`, `vcruntime140_cor3.dll`, `wpfgfx_cor3.dll`) | `.NET 8.0` / `.NET 10.0` (Windows) | [license-information-windows.md](https://github.com/dotnet/core/blob/main/license-information-windows.md) | [.NET Library License](https://dotnet.microsoft.com/dotnet_library_license.htm) | Framework-dependent çalışma zamanı (`CalradiaAI`, `CalradiaAI.Web`) | **Sistem bağımlılığı** (repository'de paketlenmez; self-contained dağıtım henüz yapılmamıştır) | Self-contained / single-file dağıtım yapılırsa `.NET Library License` koşulları uygulanır | **Separate License** |
| **.NET Windows WPF Direct3D Derleyici** (`D3DCompiler_47_cor3.dll`) | `.NET 8.0` (Windows WPF) | [license-information-windows.md](https://github.com/dotnet/core/blob/main/license-information-windows.md) | [Windows SDK License](https://learn.microsoft.com/legal/windows-sdk/license) | Framework-dependent WPF çalışma zamanı (`CalradiaAI`) | **Sistem bağımlılığı** (repository'de paketlenmez) | Self-contained WPF dağıtımı yapılırsa Windows SDK License koşulları uygulanır | **Separate License** |
| **.NET 8 & .NET 10 Windows Dağıtımı — Diğer Tüm İkililer ve Dosyalar** | `.NET 8.0` / `.NET 10.0` | [license-information-windows.md](https://github.com/dotnet/core/blob/main/license-information-windows.md) / [LICENSE.TXT](https://github.com/dotnet/core/blob/main/LICENSE.TXT) | `MIT` | Tüm `.NET 8` ve `.NET 10` projeleri | **Sistem bağımlılığı** (repository'de paketlenmez) | Yeniden dağıtımda MIT telif/lisans bildirimi korunmalı | **Compatible** |
| **whisper.cpp** (`whisper-cli.exe`, `whisper.dll`, `ggml*.dll`) | Kullanıcı kurulumu (Windows x64 CPU release) | [ggml-org/whisper.cpp](https://github.com/ggml-org/whisper.cpp) | `MIT` | `CalradiaAI` (`tools/whisper/`, gitignored) | Kullanıcı tarafından indirilen harici CLI | Ayrı bileşen; yeniden dağıtılırsa MIT bildirimi korunmalı | **Compatible** |
| **SDL2** (`SDL2.dll`) | `2.28.5` (yerel whisper zip içinde gözlendi) | [libsdl-org/SDL](https://github.com/libsdl-org/SDL) | `Zlib` | `CalradiaAI/tools/whisper/` (whisper.cpp zip transitif DLL; gitignored) | Harici binary paket bağımlılığı | Kaynak yanlış tanıtılmamalı; yeniden dağıtımda zlib bildirimi korunmalı | **Separate License** |
| **OpenAI Whisper Small (`ggml-small.bin`)** | Whisper Small GGML dönüşümü | [openai/whisper](https://github.com/openai/whisper) / [HF ggerganov/whisper.cpp](https://huggingface.co/ggerganov/whisper.cpp) | `MIT` | `CalradiaAI` (`models/ggml-small.bin`, gitignored) | `download-models.ps1` ile kullanıcı tarafından indirilir (`main`, sabitlenmemiş) | Motor lisansından ayrıdır; OpenAI ve dönüştürücü MIT telif bildirimleri korunmalı | **Compatible** *(ayrı bileşen)* |
| **Google Gemini Developer API (`gemini-helium`)** | `v1beta` (`gemini-helium`) | [Gemini API Docs](https://ai.google.dev/api/generate-content) / [Terms](https://ai.google.dev/gemini-api/terms) | Proprietary External API Service (Google Gemini API Terms) | `CalradiaAI` (`GeminiHeliumAdvisor : IAdvisorProvider`, `GEMINI_API_KEY`) | Doğrudan HTTPS REST çağrısı (`generativelanguage.googleapis.com`; depoda kod/anahtar yok) | Kullanıcı kendi API anahtarını `GEMINI_API_KEY` üzerinden sağlar; ücretsiz katman istem/yanıtları ürün geliştirme ve insan incelemesi için kullanılabilir (arayüzde ve dokümanlarda açıkça belirtilir) | **Proprietary External Dependency** |
| **Ollama** *(Tarihsel / Ertelenmiş — `main` üzerinde aktif DEĞİL)* | Tarihsel (`ollama-pre-gemini` dalı) | [ollama/ollama](https://github.com/ollama/ollama) | `MIT` | `main` çalışma zamanında kaldırıldı (`IAdvisorProvider` arkasında gelecekte yeniden eklenmek üzere ertelenmiş) | Aktif bağımlılık yok | Yalnızca `ollama-pre-gemini` dalı veya gelecekteki yerel sağlayıcı yeniden etkinleştirilirse geçerlidir | **Historical / Deferred** |
| **Qwen3.5-9B (`qwen3.5:9b`)** *(Tarihsel / Ertelenmiş — `main` üzerinde aktif DEĞİL)* | Tarihsel (`ollama-pre-gemini` dalı) | [Qwen/Qwen3.5-9B](https://huggingface.co/Qwen/Qwen3.5-9B) / [Ollama Library](https://ollama.com/library/qwen3.5:9b) | `Apache-2.0` | `main` çalışma zamanında kaldırıldı | Aktif bağımlılık yok | Yalnızca `ollama-pre-gemini` dalı veya gelecekteki yerel sağlayıcı kullanılırsa Apache-2.0 bildirimleri geçerlidir (`Copyright 2026 Alibaba Cloud`) | **Historical / Deferred** |
| **Piper TTS Motoru** (`piper.exe`) | `1.2.0` (`rhasspy/piper` release `2023.11.14-2`) | [rhasspy/piper](https://github.com/rhasspy/piper) | `MIT` | `CalradiaAI` (`tools/piper/`, gitignored) | Kullanıcı tarafından indirilen harici CLI (depoda yok) | Ayrı CLI süreci olarak çağrılır; güncel `ab3b3128` (`Piper 1.5+`) modeliyle uyumluluğu test edilmemiştir | **Compatible** *(yalnızca motor kodu)* |
| **piper-phonemize** (`piper_phonemize.dll`) | Piper `2023.11.14-2` paketi içi | [rhasspy/piper-phonemize](https://github.com/rhasspy/piper-phonemize) | `MIT` | `CalradiaAI/tools/piper/` (gitignored; depoda dağıtılmaz) | Harici binary paket bağımlılığı | Kendi kaynak kodu MIT'dir; çalışma zamanında `espeak-ng.dll` ile birlikte kullanıldığından birlikte yeniden dağıtım **Legal Review Required** | **Separate License / Legal Review Required** *(birlikte dağıtımda)* |
| **eSpeak NG** (`espeak-ng.dll`, `espeak-ng-data/`) | Piper `2023.11.14-2` paketi içi | [espeak-ng/espeak-ng](https://github.com/espeak-ng/espeak-ng) / [COPYING](https://github.com/espeak-ng/espeak-ng/blob/master/COPYING) | `GPL-3.0-or-later` *(upstream README: GNU GPL version 3 or later)* | `CalradiaAI/tools/piper/` (gitignored; depoda dağıtılmaz) | Harici binary paket bağımlılığı | **Güçlü Copyleft:** Depoda dağıtılmaz; `piper.exe` + native bağımlılıklarla birlikte yeniden dağıtılırsa GPL-3.0-or-later kaynak/lisans yükümlülükleri doğar | **Separate License / Legal Review Required** *(birlikte dağıtımda)* |
| **ONNX Runtime** (`onnxruntime.dll`, `onnxruntime_providers_shared.dll`) | `1.14.20230224.5` (Piper paketi içi) | [microsoft/onnxruntime](https://github.com/microsoft/onnxruntime) | `MIT` | `CalradiaAI/tools/piper/` (gitignored) | Harici binary paket bağımlılığı | Yeniden dağıtımda MIT telif ve lisans bildirimi korunmalı | **Compatible** |
| **libtashkeel** (`libtashkeel_model.ort`) | Piper `2023.11.14-2` paketi içi | [mush42/libtashkeel](https://github.com/mush42/libtashkeel) | `MIT` | `CalradiaAI/tools/piper/` (gitignored; Türkçe model doğrudan kullanmaz) | Harici binary paket bağımlılığı | Yeniden dağıtımda MIT bildirimi korunmalı | **Compatible** |
| **Piper Türkçe Ses Modeli — Güncel Upstream (`tr_TR-dfki-medium`)** | Commit [`ab3b3128`](https://huggingface.co/rhasspy/piper-voices/commit/ab3b3128e347f21f587920e653f7f5c456e1cd2f) (`main`, 2026-12-11; **Piper 1.5+** gerektirir) | [HF tr_TR/dfki/medium](https://huggingface.co/rhasspy/piper-voices/tree/main/tr/tr_TR/dfki/medium) | **Çok Katmanlı:** Repo metadata `MIT`; eğitim veri kümesi `CC-BY-NC-SA-4.0`; yeni taban model `rdh` (`nl_BE`) `CC0` | `download-models.ps1` (`main` sabitlenmemiş) | Kullanıcı tarafından indirilir (depoda yok) | Ticari kullanım izni doğrulanmamıştır (Bölüm 4.C); `piper.exe` `1.2.0` ile uyumluluk test edilmemiştir | **Restricted / Unresolved (Legal Review Required)** |
| **Piper Türkçe Ses Modeli — Yerel Geliştirme Kopyası (`tr_TR-dfki-medium`)** | Eski sürüm (`piper_version: 1.2.0`; commit `a71e68ee` öncesi, `ab3b3128` öncesi) | [HF a71e68ee](https://huggingface.co/rhasspy/piper-voices/tree/a71e68ee0ba811eb9dccd018bcc7c824aaf3ac3e/tr/tr_TR/dfki/medium) | **Çok Katmanlı (eski ağırlık):** Repo metadata `MIT`; veri kümesi `CC-BY-NC-SA-4.0`; eski taban `en_US-lessac-medium` / `Blizzard Challenge 2013` | Yerel geliştirme ortamı (`CalradiaAI/models/`, gitignored) | Yalnızca yerel makinede mevcut (depoda yok) | Güncel `main` ağırlıklarından farklıdır (SHA-256 Bölüm 4.C'de); ticari kullanım izni doğrulanmamıştır | **Restricted / Unresolved (Legal Review Required)** |
| **DFKI OT Data (`marytts/dfki-ot-data`)** | `tr_TR-dfki-medium` eğitim veri kümesi | [marytts/dfki-ot-data](https://github.com/marytts/dfki-ot-data) | `CC-BY-NC-SA-4.0` | `tr_TR-dfki-medium` (hem eski hem yeni ağırlık) eğitim verisi | Depoda yok (upstream veri kümesi) | Atıf (`DFKI GmbH`), NonCommercial, ShareAlike | **Restricted** |
| **rdh Temel Modeli (`nl_BE`, medium)** | Güncel `ab3b3128` fine-tuning tabanı | [HF tr_TR/dfki/medium MODEL_CARD](https://huggingface.co/rhasspy/piper-voices/tree/main/tr/tr_TR/dfki/medium) | `CC0-1.0` *(MODEL_CARD beyanı)* | Güncel `ab3b3128` `tr_TR-dfki-medium` fine-tuning başlangıç ağırlığı | Depoda yok (upstream temel model) | CC0 kamu malı; ancak üstüne eklenen DFKI veri kümesi `CC-BY-NC-SA-4.0` koşullarına tabidir | **Compatible** *(yalnızca taban model; DFKI verisi ayrıdır)* |
| **TaleWorlds / Mount & Blade II: Bannerlord Assemblies** (6 DLL) & Mod Terms | Bannerlord `v1.4.8.119303` | [TaleWorlds MTLA](https://www.taleworlds.com/en/static/mtla) | Proprietary (TaleWorlds MTLA Madde 2.2 & 3.1 + Game EULA) | `CalradiaAI.GameBridge` (`Private="false"` derleme referansı) | **Yalnızca yerel API referansı** (depoda kesinlikle yok) | Oyun DLL'leri yeniden dağıtılamaz; Mod Tools ve Bannerlord modları ticari olmayan kullanım ve yalnızca oyunun parçası olarak dağıtım ile sınırlıdır | **Proprietary External Dependency / Legal Review Required** |

> **Not (`parakeet` araçları):** Yerel `CalradiaAI/tools/whisper/` klasöründe `ggml-org/whisper.cpp` Windows sürüm arşivinden gelen `parakeet.dll` ve `parakeet-*.exe` dosyaları gözlemlenmiştir; ancak CalradiaAI bu dosyaları çağırmaz ve NVIDIA Parakeet model ağırlıklarını indirmez (olası gelecek kullanım için: NVIDIA Parakeet ağırlıkları genellikle `CC-BY-4.0` lisanslıdır).

---

## 4. Ayrıntılı İnceleme Notları

### A. Depoda Barındırılan Tek Üçüncü Taraf Dosya: `@microsoft/signalr` `8.0.7`

- **Dosya:** `CalradiaAI.Web/wwwroot/lib/signalr/signalr.min.js`
- **Doğrulanan sürüm:** Minified dosya içeriğinde `const p="8.0.7";` ve `VERSION:()=>p` doğrudan doğrulanmıştır.
- **Önemli not:** Minified dağıtım dosyası kaynak üstbilgisindeki telif/lisans yorumunu içermemektedir. MIT lisansı gereği aşağıdaki resmî telif ve lisans metni bu belgede korunmaktadır (`dotnet/aspnetcore` `LICENSE.txt`):

```text
The MIT License (MIT)

Copyright (c) .NET Foundation and Contributors
All rights reserved.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

### B. .NET Kaynak Kodu, NuGet Paketleri ve Windows .NET İkili Lisans Ayrımı

Resmî [dotnet/core/blob/main/license-information.md](https://github.com/dotnet/core/blob/main/license-information.md) ve [dotnet/core/blob/main/license-information-windows.md](https://github.com/dotnet/core/blob/main/license-information-windows.md) belgelerine göre Windows üzerindeki `.NET` bileşenleri **tek bir lisans altında değildir**; üç ayrı lisans katmanı bulunur:

1. **`.NET Library License` kapsamındaki belirli Windows ikilileri** ([dotnet_library_license.htm](https://dotnet.microsoft.com/dotnet_library_license.htm)):
   - `coreclr.dll` (ve single-file yayınlanan ikililerin içine gömülen `.NET` runtime bileşenleri — Windows Error Reporting çökme raporlama telemetrisi nedeniyle)
   - `Microsoft.DiaSymReader.Native.{x86|amd64|arm|arm64}.dll` (.NET runtime ve SDK tarafından kullanılır)
   - `PresentationNative_cor3.dll` (WPF tarafından kullanılır)
   - `vcruntime140_cor3.dll` (WPF tarafından kullanılır; Visual Studio `vcruntime140.dll`'in Microsoft tarafından `.NET Library License` altında yeniden lisanslanmış sürümü)
   - `wpfgfx_cor3.dll` (WPF tarafından kullanılır)
2. **`Windows SDK License` kapsamındaki ikili** ([learn.microsoft.com/legal/windows-sdk/license](https://learn.microsoft.com/legal/windows-sdk/license)):
   - `D3DCompiler_47_cor3.dll` (WPF tarafından kullanılır)
3. **`MIT License` kapsamındaki diğer tüm ikililer, dosyalar ve kaynak kodu** ([dotnet/core/LICENSE.TXT](https://github.com/dotnet/core/blob/main/LICENSE.TXT)):
   - Yukarıdaki belirli ikililer dışındaki tüm Windows `.NET` dağıtım dosyaları, `.NET` kaynak kodları ve kullanılan NuGet paketleri (`NAudio` `2.2.1` + 6 alt paketi, `Microsoft.Win32.Registry` `4.7.0`, `System.Security.AccessControl` `4.7.0`, `System.Security.Principal.Windows` `4.7.0`, `Microsoft.NETCore.Platforms` `3.1.0` & `1.1.0`, `NETStandard.Library` `2.0.3`; eski `1.1.0`/`2.0.3` paketlerinde legacy `<licenseUrl>` bulunur).
4. **CalradiaAI dağıtım durumu:**
   - CalradiaAI projeleri mevcut durumda **framework-dependent** yapıdadır ve **repository içinde hiçbir `.NET` runtime/SDK dosyası paketlemez**.
   - **Self-contained dağıtım henüz yapılmamıştır.** İleride Windows için self-contained veya single-file paketleme yapılırsa yukarıdaki `.NET Library License` ve `Windows SDK License` dağıtım koşulları ayrıca değerlendirilmelidir.

**NAudio `2.2.1` Telif ve Lisans Bildirimi (`github.com/naudio/NAudio`):**

```text
MIT License

Copyright 2020 Mark Heath

Permission is hereby granted, free of charge, to any person obtaining a copy of
this software and associated documentation files (the "Software"), to deal in
the Software without restriction, including without limitation the rights to
use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies
of the Software, and to permit persons to whom the Software is furnished to do
so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

### C. Piper TTS, eSpeak NG (`GPL-3.0-or-later`) ve `tr_TR-dfki-medium` Sürüm/Lisans İncelemesi

#### 1. Piper İkilisi ve Native Bağımlılıklar (`Separate License / Legal Review Required`)
- **`piper.exe` (`rhasspy/piper`):** Motor kaynak kodu **`MIT`** lisanslıdır. Yerel makinedeki `CalradiaAI/tools/piper/piper.exe` sürümü **`1.2.0`** (`rhasspy/piper` release `2023.11.14-2`, SHA-256: `96f3da3811151580073e40bb4dd20eb0fb8115f5f5f76e2fb54282b3edfa5c1f`) olarak doğrulanmıştır.
- **`piper-phonemize` (`piper_phonemize.dll`):** Kendi deposunda **`MIT`** lisanslı ayrı bir bileşendir.
- **`eSpeak NG` (`espeak-ng.dll` ve `espeak-ng-data/`):** Resmî upstream [espeak-ng/espeak-ng](https://github.com/espeak-ng/espeak-ng) README belgesi eSpeak NG'yi **GNU General Public License version 3 or later** (`GPL-3.0-or-later`) olarak tanımlar (`COPYING` dosyası GPLv3 tam metnini içerir; kullanılan ikili için aksini gösteren ayrı bir lisans belgesi doğrulanmadığı sürece SPDX tanımlayıcısı **`GPL-3.0-or-later`** olarak kaydedilir).
- **Ayrı kurulum vs birlikte dağıtım farkı:**
  - CalradiaAI `piper.exe`, `piper_phonemize.dll` ve `espeak-ng.dll` dosyalarını **repository içinde dağıtmaz** (`CalradiaAI/tools/` `.gitignore` kapsamındadır); yalnızca kullanıcının ayrıca indirip kurduğu `piper.exe`'yi harici bir CLI süreci olarak çalıştırır.
  - Buna karşılık `piper.exe` ile `piper_phonemize.dll` ve `espeak-ng.dll` dosyalarının tek bir kurulum paketinde birlikte yeniden dağıtılması **`GPL-3.0-or-later`** copyleft yükümlülüklerini gündeme getirebilir. Bu nedenle birlikte yeniden dağıtım **`Separate License / Legal Review Required`** olarak sınıflandırılmıştır.

#### 2. `tr_TR-dfki-medium`: Güncel Upstream (`ab3b3128`) vs Yerel Kopya Karşılaştırması
Eski ve yeni model ağırlıkları **birbirinden farklıdır** ve karıştırılmamalıdır:

| Özellik | Güncel Upstream (`main`) | Yerel Makinedeki Kopya (`CalradiaAI/models/`, gitignored) |
| :--- | :--- | :--- |
| **Upstream Commit** | [`ab3b3128e347f21f587920e653f7f5c456e1cd2f`](https://huggingface.co/rhasspy/piper-voices/commit/ab3b3128e347f21f587920e653f7f5c456e1cd2f) (`2026-12-11`; kart notu `5e5cbfd8`) | `ab3b3128` öncesi sürüm (LFS SHA-256, [`a71e68ee`](https://huggingface.co/rhasspy/piper-voices/tree/a71e68ee0ba811eb9dccd018bcc7c824aaf3ac3e/tr/tr_TR/dfki/medium) ile birebir eşleşir) |
| **`.onnx` SHA-256** | `2a1eeca0c95bbd0b941544c78f2e70403c12498f6f19a6b61c3f95aa2fed8e25` (`63.221.984` bayt) | `2844717f524ab965d3fe86e60562cbb601d3e456836efcc2196cc3a14112a8fb` (`63.201.294` bayt) |
| **`.onnx.json` Ayarları** | `noise_scale: 0.5`, `noise_w: 0.333` (`piper_version: 1.2.0` yok) | `piper_version: "1.2.0"`, `noise_scale: 0.667`, `noise_w: 0.8` (SHA-256: `13ebd781...`) |
| **Fine-Tuning Tabanı** | **`rdh` temel modeli** (`nl_BE`, medium, **`CC0`**) | Eski `en_US-lessac-medium` tabanı (`Blizzard Challenge 2013` araştırma koşulları) |
| **Eğitim Veri Kümesi** | `marytts/dfki-ot-data` (**`CC BY-NC-SA 4.0`**) | `marytts/dfki-ot-data` (**`CC BY-NC-SA 4.0`**) |
| **Motor Gereksinimi** | **Requires Piper 1.5 or higher** | `Piper 1.2.0` (yerel `2023.11.14-2` ile doğrulandı) |

- **Sabitlenmemiş `download-models.ps1` uyarısı:** `CalradiaAI/download-models.ps1`, sabit commit yerine doğrudan **`main`** dalından (`https://huggingface.co/rhasspy/piper-voices/resolve/main/tr/tr_TR/dfki/medium/...`) indirme yapar. Dolayısıyla bugün betiği yeni çalıştıran kullanıcılar `ab3b3128` (`rdh` `CC0` tabanlı, **Piper 1.5+** gerektiren) yeni ağırlıkları indirir.
- **Motor / Model uyumluluk durumu (test edilmedi):** Belgelenen `rhasspy/piper` `2023.11.14-2` (`piper.exe` **`1.2.0`**) ile güncel upstream `ab3b3128` (**Piper 1.5+**) modelinin uyumluluğu **fiilen test edilmemiştir** ve uyumlu olduğu iddia edilmez.
- **Model ağırlıklarının hukuki durumu (`Restricted / Unresolved — Legal Review Required`):**
  - Güncel `ab3b3128` ağırlıklarında fine-tuning tabanı `CC0` (`rdh`) olsa dahi eğitim veri kümesi (`marytts/dfki-ot-data`) **`CC BY-NC-SA 4.0`** lisanslı kalmaya devam etmektedir (eski yerel kopyada buna ek olarak eski `lessac`/Blizzard tabanı vardır).
  - **Ticari kullanım izni doğrulanmamıştır. Model ağırlıklarının ilgili veri ve temel model lisanslarından nasıl etkilendiği kesinleştirilmediğinden ticari kullanım veya yeniden dağıtım öncesinde hukuki inceleme ve gerektiğinde hak sahibinden yazılı izin gereklidir.**
  - **Kişisel / akademik geliştirme kullanımı:** `download-models.ps1` ile modeli yerel ortamına indiren kullanıcılar, kişisel veya akademik kullanımda dahi ilgili model/veri kümesi lisans koşullarını inceleyip kabul etmek ve gerekli atıf yükümlülüklerine (DFKI GmbH) uymak zorundadır.

### D. Google Gemini Developer API, `whisper.cpp` vs `ggml-small.bin` ve Tarihsel Ollama / `Qwen3.5-9B` Notu

- **Google Gemini Developer API (`gemini-helium`):** `main` dalındaki aktif danışman sağlayıcısı (`GeminiHeliumAdvisor`) yalnızca doğrudan `https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent` uç noktasına bağlanır. API anahtarı depoda bulunmaz (`GEMINI_API_KEY` ortam değişkeni). Hizmet ve model çıktıları Google Gemini API Kullanım Koşullarına tabidir; ücretsiz katmanda istem ve yanıtlar ürün geliştirme ve insan incelemesi amacıyla kullanılabilir.
- **Tarihsel / Ertelenmiş — Ollama (`MIT`) ≠ `Qwen3.5-9B` (`Apache-2.0`):** Aktif `main` çalışma zamanından kaldırılmıştır (tarihsel kod `ollama-pre-gemini` dalında korunur; ileride `IAdvisorProvider` arkasında yeniden eklenebilir). Yeniden etkinleştirilirse `Ollama` (`MIT`) ile `qwen3.5:9b` (`Apache-2.0`, `Copyright 2026 Alibaba Cloud`) ayrı lisanslara sahiptir ([https://www.apache.org/licenses/LICENSE-2.0](https://www.apache.org/licenses/LICENSE-2.0)).
- **`whisper.cpp` (`MIT`) ≠ `ggml-small.bin` (`MIT`, OpenAI Whisper türevi):** Her ikisi de `MIT` lisanslı olmakla birlikte ayrı telif sahiplerine (ggml authors / Georgi Gerganov ve OpenAI, LLC) ait ayrı bileşenlerdir. Yerel `tools/whisper/` arşivinde gözlemlenen `SDL2.dll` (`2.28.5`) ayrıca **`Zlib`** lisanslıdır.
- CalradiaAI bu modelleri ve ikilileri Git deposunda barındırmaz; kullanıcılar bunları doğrudan upstream kaynaklardan indirir.

### E. TaleWorlds / Mount & Blade II: Bannerlord Lisans Sınırı (`MTLA`)

`CalradiaAI.GameBridge/CalradiaAI.GameBridge.csproj`, kullanıcının yasal olarak kurduğu Bannerlord (`v1.4.8.119303`) dizininden (`BannerlordGameDir`) şu 6 assembly'ye `Private="false"` ile referans verir:

- `TaleWorlds.MountAndBlade.dll`
- `TaleWorlds.Library.dll`
- `TaleWorlds.Core.dll`
- `TaleWorlds.CampaignSystem.dll`
- `TaleWorlds.Localization.dll`
- `TaleWorlds.ObjectSystem.dll`

Resmî [TaleWorlds Mod Terms / Mod Tools License Agreement (MTLA)](https://www.taleworlds.com/en/static/mtla) özellikle şu hükümleri içerir:

- **Madde 2.2 (Ticari Olmayan Kullanım Sınırı):** Mod Tools kullanımı yalnızca ticari olmayan kullanım ile sınırlıdır; Mod Tools'un doğrudan veya dolaylı herhangi bir ticari kazanç, fayda, avantaj veya ticari amaçla kullanılması, kopyalanması, alt lisanslanması veya dağıtılması yasaktır.
- **Madde 3.1 (Modların Kullanım ve Dağıtım Hakkı):** Mod Tools ile geliştirilen modlar yalnızca **oyunun bir parçası olarak** (tek başına/stand-alone değil) ve **yalnızca ticari olmayan temelde** kullanılabilir ve dağıtılabilir.

**Kapsam ve `Legal Review Required` sınırı:**

1. Bu 6 TaleWorlds DLL dosyası **depoda bulunmaz**, derleme çıktısına kopyalanmaz ve yeniden dağıtılamaz.
2. `CalradiaAI.GameBridge/` içindeki özgün C# kaynak kodu CalradiaAI'ın kök [LICENSE](LICENSE) (MIT) dosyası kapsamında tutulmuştur; ancak bu MIT lisansı **yalnızca geliştiricinin yazdığı özgün C# kaynak metnine** ilişkindir. TaleWorlds'un oyun dosyaları, Mod Tools, API assembly'leri veya ticari markaları üzerinde hiçbir hak veya izin vermez.
3. Özgün C# kaynak koduna sahip olmak ile bu kodu Bannerlord modu olarak derlemek, çalıştırmak veya dağıtmak **aynı hak değildir**. `CalradiaAI.GameBridge` ticari olarak kullanılabilecek veya ticari olarak dağıtılabilecek bir mod olarak sunulmaz.
4. **`Legal Review Required`:** Yalnızca standart .NET SDK ve kurulu `TaleWorlds.*.dll` referanslarıyla (resmî Modding Kit araçları kullanılmadan) derlenen bir C# modülüne MTLA'nın ve Bannerlord Oyun EULA'sının hangi ölçüde uygulandığı ile MIT lisanslı mod kaynak kodunun MTLA Madde 2.2/3.1 ile etkileşimi kesin hukuki yorum gerektirir.

### F. Özgün Proje Varlıkları ve Ticari Markalar

- **Özgün varlıklar (CalradiaAI MIT kapsamında):** `docs/assets/icons/favicon.svg`, `docs/assets/icons/logo-mark.svg`, `docs/assets/images/og-preview.png` ve HTML sayfalarındaki satır içi SVG'ler proje için özgün olarak üretilmiştir. Harici yazı tipi veya üçüncü taraf ikon/görsel/ses dosyası kullanılmamıştır.
- **Ticari markalar (MIT kapsamında DEĞİL):** *Mount & Blade II: Bannerlord*, *Calradia* ve *TaleWorlds*, TaleWorlds Entertainment'ın tescilli markaları ve fikrî mülkiyetidir. CalradiaAI bağımsız, resmî olmayan bir topluluk projesidir; MIT lisansı üçüncü taraf ticari markaları üzerinde hiçbir hak tanımaz.
