# Third-Party Notices and License Audit

**Denetim tarihi:** 2026-12-14  
**Kapsam:** Bu belge, CalradiaAI deposunda doğrudan barındırılan, paket yöneticisiyle çözümlenen, indirme betikleriyle edinilen veya çalışma/derleme zamanında harici olarak referans verilen tüm üçüncü taraf kütüphane, yazılım, AI modeli, ses veri kümesi ve oyun API bileşenlerinin lisans ve atıf bilgilerini belgeler.

> **Önemli not:** Bu dosya teknik bir lisans envanteri ve atıf bildirimidir; hukuki görüş (legal advice) yerine geçmez. Ticari kullanım veya üçüncü taraf model/ikili yeniden dağıtımı öncesinde bağımsız hukuki inceleme yapılması gerekir.

---

## 1. CalradiaAI MIT Lisansının Kapsamı

Depo kökündeki [LICENSE](LICENSE) dosyası (`MIT License`, `Copyright (c) 2026 hzflora`) **yalnızca** CalradiaAI projesi için özgün olarak yazılmış kaynak kodunu, PowerShell yardımcı betiklerini, dokümantasyonu ve proje için özgün olarak üretilmiş statik görsel/ikon varlıklarını (`docs/assets/icons/*.svg`, `docs/assets/images/og-preview.png`) kapsar.

Aşağıdaki bileşenler **CalradiaAI MIT lisansı kapsamında değildir** ve kendi upstream lisanslarına veya kullanım koşullarına tabidir:

- Depoda barındırılan üçüncü taraf kütüphaneler (`CalradiaAI.Web/wwwroot/lib/signalr/signalr.min.js`)
- NuGet ve .NET ekosistem paketleri
- İndirilen veya yerelde çalıştırılan AI dil/konuşma/ses modelleri ve eğitim veri kümeleri
- Kullanıcı tarafından indirilen harici yürütülebilir dosyalar ve native DLL'ler (`whisper.cpp`, `Piper`, `espeak-ng`, `ONNX Runtime`, `SDL2`, `Ollama`)
- TaleWorlds Entertainment'a ait Mount & Blade II: Bannerlord oyun dosyaları, API assembly'leri (`TaleWorlds.*.dll`) ve ticari markalar

---

## 2. Sınıflandırma Tanımları

- **Compatible:** Kullanım ve bildirim koşulları belirlenmiş, MIT lisanslı kaynak kodla birlikte kullanılabilen (gerekli telif/lisans bildirimleri korunarak) açık kaynak bileşen.
- **Separate License:** Kendi ayrı lisansına (ör. Apache-2.0, zlib, GPL-3.0-or-later) ve bildirim koşullarına sahip bileşen; CalradiaAI'ın MIT lisansıyla karıştırılmamalıdır.
- **Restricted:** Ticari olmayan kullanım, araştırma kısıtı veya yeniden dağıtım kısıtlamaları içeren bileşen.
- **Unresolved:** Lisans katmanları veya model ağırlıklarının yeniden dağıtım/ticari kullanım koşulları kesin olarak doğrulanamadığı için **Legal Review Required** işaretli bileşen.
- **Proprietary External Dependency:** Harici ticari/kapalı kaynak yazılım veya oyun API'si; depoya dahil edilemez ve yeniden dağıtılamaz.

---

## 3. Tam Üçüncü Taraf Bileşen Envanteri

| Bileşen | Versiyon / Tag | Resmî Kaynak | Lisans (SPDX / Ad) | Kullanım | Dağıtım Biçimi | Yükümlülük | Durum |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| **@microsoft/signalr** (`signalr.min.js`) | `8.0.7` | [dotnet/aspnetcore](https://github.com/dotnet/aspnetcore) / [npm](https://www.npmjs.com/package/@microsoft/signalr/v/8.0.7) | `MIT` | `CalradiaAI.Web` (`wwwroot/lib/signalr/signalr.min.js`) | **Repository'de bundled** | Telif hakkı ve MIT lisans metni korunmalı (minified dosyada başlık olmadığı için aşağıda tam metin eklenmiştir) | **Compatible** |
| **NAudio** (+ `Asio`, `Core`, `Midi`, `Wasapi`, `WinForms`, `WinMM`) | `2.2.1` | [naudio/NAudio](https://github.com/naudio/NAudio) / [NuGet](https://www.nuget.org/packages/NAudio/2.2.1) | `MIT` | `CalradiaAI`, `CalradiaAI.Tests` | NuGet (`PackageReference`) | Yeniden dağıtımda telif hakkı ve MIT metni korunmalı | **Compatible** |
| **Microsoft.Win32.Registry** | `4.7.0` | [dotnet/runtime](https://github.com/dotnet/runtime) / [NuGet](https://www.nuget.org/packages/Microsoft.Win32.Registry/4.7.0) | `MIT` | `CalradiaAI` (NAudio transitif) | NuGet transitif | Telif hakkı ve MIT metni korunmalı | **Compatible** |
| **System.Security.AccessControl** | `4.7.0` | [dotnet/runtime](https://github.com/dotnet/runtime) / [NuGet](https://www.nuget.org/packages/System.Security.AccessControl/4.7.0) | `MIT` | `CalradiaAI` (NAudio transitif) | NuGet transitif | Telif hakkı ve MIT metni korunmalı | **Compatible** |
| **System.Security.Principal.Windows** | `4.7.0` | [dotnet/runtime](https://github.com/dotnet/runtime) / [NuGet](https://www.nuget.org/packages/System.Security.Principal.Windows/4.7.0) | `MIT` | `CalradiaAI` (NAudio transitif) | NuGet transitif | Telif hakkı ve MIT metni korunmalı | **Compatible** |
| **Microsoft.NETCore.Platforms** | `3.1.0` & `1.1.0` | [dotnet/runtime](https://github.com/dotnet/runtime) / [NuGet](https://www.nuget.org/packages/Microsoft.NETCore.Platforms/3.1.0) | `MIT` | `CalradiaAI` (`3.1.0`), `CalradiaAI.Contracts` (`1.1.0`) | NuGet transitif | Telif hakkı ve MIT metni korunmalı | **Compatible** |
| **NETStandard.Library** | `2.0.3` | [dotnet/standard](https://github.com/dotnet/standard) / [NuGet](https://www.nuget.org/packages/NETStandard.Library/2.0.3) | `MIT` | `CalradiaAI.Contracts` | SDK örtük NuGet paketi | Telif hakkı ve MIT metni korunmalı | **Compatible** |
| **.NET 8 & .NET 10 Shared Frameworks** (`Microsoft.NETCore.App`, `Microsoft.WindowsDesktop.App`, `Microsoft.AspNetCore.App`) | `.NET 8.0` / `.NET 10.0` | [dotnet/runtime](https://github.com/dotnet/runtime) / [dotnet/aspnetcore](https://github.com/dotnet/aspnetcore) | `MIT` | Tüm `.NET 8` ve `.NET 10` projeleri | Sistem bağımlılığı | Sistem çalışma zamanı olarak kurulur | **Compatible** |
| **whisper.cpp** (`whisper-cli.exe`, `whisper.dll`, `ggml*.dll`) | Kullanıcı kurulumu (Windows x64 CPU release) | [ggml-org/whisper.cpp](https://github.com/ggml-org/whisper.cpp) | `MIT` | `CalradiaAI` (`tools/whisper/`, gitignored) | Kullanıcı tarafından indirilen harici CLI | Ayrı bileşen; yeniden dağıtılırsa MIT bildirimi korunmalı | **Compatible** |
| **SDL2** (`SDL2.dll`) | `2.28.5` (yerel whisper zip içinde gözlendi) | [libsdl-org/SDL](https://github.com/libsdl-org/SDL) | `Zlib` | `CalradiaAI/tools/whisper/` (whisper.cpp zip transitif DLL; gitignored) | Harici binary paket bağımlılığı | Kaynak yanlış tanıtılmamalı; yeniden dağıtımda zlib bildirimi korunmalı | **Separate License** |
| **OpenAI Whisper Small (`ggml-small.bin`)** | Whisper Small GGML dönüşümü | [openai/whisper](https://github.com/openai/whisper) / [HF ggerganov/whisper.cpp](https://huggingface.co/ggerganov/whisper.cpp) | `MIT` | `CalradiaAI` (`models/ggml-small.bin`, gitignored) | `download-models.ps1` ile kullanıcı tarafından indirilir | Motor lisansından ayrıdır; OpenAI ve dönüştürücü MIT telif bildirimleri korunmalı | **Compatible** *(ayrı bileşen)* |
| **Ollama** | Kullanıcı kurulumu (Windows) | [ollama/ollama](https://github.com/ollama/ollama) | `MIT` | `CalradiaAI` (`http://127.0.0.1:11434` HTTP API) | Sistem bağımlılığı (yalnızca yerel API çağrısı) | Kullanıcı tarafından ayrıca kurulur | **Compatible** |
| **Qwen3.5-9B (`qwen3.5:9b`)** | Ollama tag `qwen3.5:9b` *(digest sabitlenmemiş)* | [Qwen/Qwen3.5-9B](https://huggingface.co/Qwen/Qwen3.5-9B) / [Ollama Library](https://ollama.com/library/qwen3.5:9b) | `Apache-2.0` | `CalradiaAI` (`OllamaModel`) | Kullanıcı tarafından `ollama pull` ile indirilir | Apache-2.0 lisans metni, telif bildirimi (`Copyright 2026 Alibaba Cloud`) ve değişiklik bildirimi; Ollama'nın MIT lisansından ayrıdır | **Separate License** |
| **Piper TTS Motoru** (`piper.exe`) | `2023.11.14-2` (Windows amd64 release) | [rhasspy/piper](https://github.com/rhasspy/piper) | `MIT` | `CalradiaAI` (`tools/piper/`, gitignored) | Kullanıcı tarafından indirilen harici CLI | Ayrı süreç olarak çağrılır; binary paket dağıtılırsa alttaki `espeak-ng` GPLv3 koşullarına dikkat edilmeli | **Compatible** *(yalnızca motor kodu)* |
| **piper-phonemize** (`piper_phonemize.dll`) | Piper `2023.11.14-2` paketi içi | [rhasspy/piper-phonemize](https://github.com/rhasspy/piper-phonemize) | `MIT` *(eSpeak NG ile bağlantılı)* | `CalradiaAI/tools/piper/` (gitignored) | Harici binary paket bağımlılığı | `espeak-ng` ile bağlantılı olduğundan binary yeniden dağıtımında GPL-3.0-or-later etkisi değerlendirilmeli | **Separate License** *(GPL bağlantılı)* |
| **eSpeak NG** (`espeak-ng.dll`, `espeak-ng-data/`) | Piper `2023.11.14-2` paketi içi | [espeak-ng/espeak-ng](https://github.com/espeak-ng/espeak-ng) | `GPL-3.0-or-later` | `CalradiaAI/tools/piper/` (gitignored) | Harici binary paket bağımlılığı | **Güçlü Copyleft:** Depoda dağıtılmaz; `piper.exe` + `espeak-ng.dll` birlikte yeniden dağıtılırsa GPL-3.0-or-later kaynak/lisans yükümlülükleri doğar | **Separate License** *(Copyleft — dağıtım kısıtlı)* |
| **ONNX Runtime** (`onnxruntime.dll`, `onnxruntime_providers_shared.dll`) | `1.14.20230224.5` (Piper paketi içi) | [microsoft/onnxruntime](https://github.com/microsoft/onnxruntime) | `MIT` | `CalradiaAI/tools/piper/` (gitignored) | Harici binary paket bağımlılığı | Yeniden dağıtımda MIT telif ve lisans bildirimi korunmalı | **Compatible** |
| **libtashkeel** (`libtashkeel_model.ort`) | Piper `2023.11.14-2` paketi içi | [mush42/libtashkeel](https://github.com/mush42/libtashkeel) | `MIT` | `CalradiaAI/tools/piper/` (gitignored; Türkçe model doğrudan kullanmaz) | Harici binary paket bağımlılığı | Yeniden dağıtımda MIT bildirimi korunmalı | **Compatible** |
| **Piper Türkçe Ses Modeli (`tr_TR-dfki-medium.onnx` + `.onnx.json`)** | `piper_version: 1.2.0` (`medium`, 22050 Hz) | [HF rhasspy/piper-voices](https://huggingface.co/rhasspy/piper-voices/tree/main/tr/tr_TR/dfki/medium) | **Çok Katmanlı:** Repo metadata `MIT`; eğitim veri kümesi `CC BY-NC-SA 4.0`; temel checkpoint `Blizzard Challenge 2013` | `CalradiaAI` (`models/`, gitignored) | `download-models.ps1` ile kullanıcı tarafından indirilir | **Ticari olmayan kullanım / ShareAlike / Atıf (DFKI GmbH) / Araştırma kısıtı şüphesi — Legal Review Required** | **Restricted / Unresolved** |
| **DFKI OT Data (`marytts/dfki-ot-data`)** | `tr_TR-dfki-medium` eğitim veri kümesi | [marytts/dfki-ot-data](https://github.com/marytts/dfki-ot-data) | `CC-BY-NC-SA-4.0` | `tr_TR-dfki-medium` ses modelinin eğitim verisi | Depoda yok (upstream veri kümesi) | Atıf (`DFKI GmbH`), **NonCommercial (ticari kullanım yasak)**, **ShareAlike** | **Restricted** |
| **Lessac English Checkpoint (`en_US-lessac-medium`) / Blizzard Challenge 2013** | `tr_TR-dfki-medium` fine-tuning tabanı | [HF en_US/lessac/medium](https://huggingface.co/rhasspy/piper-voices/tree/main/en/en_US/lessac/medium) / [Blizzard 2013](https://www.cstr.ed.ac.uk/projects/blizzard/2013/lessac_blizzard2013/license.html) | Blizzard Challenge 2013 Research License | `tr_TR-dfki-medium` fine-tuning başlangıç ağırlığı | Depoda yok (upstream temel model) | **Araştırma amaçlı / ticari olmayan kullanım kısıtı — Legal Review Required** | **Restricted / Unresolved** |
| **TaleWorlds / Mount & Blade II: Bannerlord Assemblies** (6 DLL) | Bannerlord `v1.4.8.119303` | [TaleWorlds Entertainment](https://www.taleworlds.com/) | Proprietary (TaleWorlds EULA & Modding Tools EULA) | `CalradiaAI.GameBridge` (`Private="false"` derleme referansı) | **Yalnızca yerel API referansı** (depoda kesinlikle yok) | Oyun DLL'leri yeniden dağıtılamaz; Bannerlord modları EULA gereği **ticari olmayan kullanım** ile sınırlıdır | **Proprietary External Dependency** |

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

### B. NAudio `2.2.1` Telif ve Lisans Bildirimi

`CalradiaAI` ve `CalradiaAI.Tests`, `NAudio` `2.2.1` (ve transitif alt paketleri `NAudio.Asio`, `NAudio.Core`, `NAudio.Midi`, `NAudio.Wasapi`, `NAudio.WinForms`, `NAudio.WinMM` `2.2.1`) NuGet paketlerine referans verir. Upstream lisans (`github.com/naudio/NAudio`):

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

### C. Piper TTS ve `tr_TR-dfki-medium` Çok Katmanlı Lisans Uyarısı

`CalradiaAI/download-models.ps1` betiği kullanıcı isteğiyle `tr_TR-dfki-medium.onnx` ve `tr_TR-dfki-medium.onnx.json` dosyalarını indirir. Bu bileşen **tek bir MIT lisansı altında değerlendirilemez**; dört ayrı katman vardır:

1. **Piper motor kodu (`rhasspy/piper`):** `MIT` lisanslıdır.
2. **Piper Windows binary paketindeki `espeak-ng.dll`:** `GPL-3.0-or-later` lisanslıdır. CalradiaAI bu DLL'yi depoda tutmaz ve kendi sürecine bağlamaz (yalnızca kullanıcı kurulumundaki `piper.exe`'yi ayrı CLI süreci olarak çalıştırır). Ancak ileride `piper.exe` + `espeak-ng.dll` tek bir kurulum paketinde birlikte dağıtılırsa GPL-3.0-or-later yükümlülükleri geçerli olur.
3. **`tr_TR-dfki-medium` eğitim veri kümesi (`marytts/dfki-ot-data`):** HuggingFace depo üst verisi `MIT` görünse de `MODEL_CARD` dosyasında veri kümesi açıkça **CC BY-NC-SA 4.0** (DFKI GmbH — Ticari Olmayan, Aynı Lisansla Paylaş, Atıf) olarak belirtilmiştir.
4. **Fine-tuning temel ağırlığı (`en_US-lessac-medium`):** `tr_TR/dfki/medium/MODEL_CARD`, modelin `en_US/lessac/medium` checkpoint'inden fine-tune edildiğini belirtir; `lessac` model kartı ise araştırma amaçlı **Blizzard Challenge 2013** lisansına dayanmaktadır.

**Sonuç (Legal Review Required / Unresolved):** `CC BY-NC-SA 4.0` ve `Blizzard Challenge 2013` koşullarının eğitilmiş `.onnx` model ağırlıklarına ve bu ağırlıkların yeniden dağıtımına hukuken nasıl uygulanacağı kesinleştirilmeden `tr_TR-dfki-medium` **ticari projelerde kullanılmamalı ve depoda yeniden dağıtılmamalıdır**.

### D. Ollama vs `Qwen3.5-9B` (`qwen3.5:9b`) ve `whisper.cpp` vs `ggml-small.bin`

- **Ollama (`MIT`) ≠ `Qwen3.5-9B` (`Apache-2.0`):** `Ollama` yerel çalıştırıcısı `MIT` lisanslıdır, ancak `qwen3.5:9b` model ağırlıkları Alibaba Cloud (Qwen Team) tarafından **`Apache-2.0`** lisansı altında yayımlanmıştır (`Copyright 2026 Alibaba Cloud`). Resmî Apache-2.0 metni: [https://www.apache.org/licenses/LICENSE-2.0](https://www.apache.org/licenses/LICENSE-2.0).
- **`whisper.cpp` (`MIT`) ≠ `ggml-small.bin` (`MIT`, OpenAI Whisper türevi):** Her ikisi de `MIT` lisanslı olmakla birlikte ayrı telif sahiplerine (ggml authors / Georgi Gerganov ve OpenAI, LLC) ait ayrı bileşenlerdir.
- CalradiaAI her iki modeli de Git deposunda barındırmaz; kullanıcılar bunları doğrudan upstream kaynaklardan indirir.

### E. TaleWorlds / Mount & Blade II: Bannerlord Lisans Sınırı

`CalradiaAI.GameBridge/CalradiaAI.GameBridge.csproj` yalnızca kullanıcının yasal olarak kurduğu Bannerlord dizininden (`BannerlordGameDir`) şu 6 assembly'ye `Private="false"` ile referans verir:

- `TaleWorlds.MountAndBlade.dll`
- `TaleWorlds.Library.dll`
- `TaleWorlds.Core.dll`
- `TaleWorlds.CampaignSystem.dll`
- `TaleWorlds.Localization.dll`
- `TaleWorlds.ObjectSystem.dll`

Bu DLL'ler **depoda bulunmaz**, derleme çıktısına kopyalanmaz ve TaleWorlds EULA gereği **yeniden dağıtılamaz**. `CalradiaAI.GameBridge` içindeki özgün C# kaynak kodu CalradiaAI'ın MIT lisansı altında yayımlansa dahi, bu kodun TaleWorlds oyun dosyalarıyla derlenmesi, Bannerlord içinde çalıştırılması veya Bannerlord modu olarak dağıtılması bağımsız olarak **TaleWorlds EULA ve Bannerlord Modding Tools EULA** (ticari olmayan kullanım kısıtı dahil) koşullarına tabidir.

### F. Özgün Proje Varlıkları ve Ticari Markalar

- **Özgün varlıklar (CalradiaAI MIT kapsamında):** `docs/assets/icons/favicon.svg`, `docs/assets/icons/logo-mark.svg`, `docs/assets/images/og-preview.png` ve HTML sayfalarındaki satır içi SVG'ler proje için özgün olarak üretilmiştir. Harici yazı tipi (Google Fonts vb.) veya üçüncü taraf ikon/görsel/ses dosyası kullanılmamıştır.
- **Ticari markalar (MIT kapsamında DEĞİL):** *Mount & Blade II: Bannerlord*, *Calradia* ve *TaleWorlds*, TaleWorlds Entertainment'ın tescilli markaları ve fikrî mülkiyetidir. CalradiaAI bağımsız, resmî olmayan bir açık kaynak topluluk projesidir; MIT lisansı üçüncü taraf ticari markaları üzerinde hiçbir hak tanımaz.
