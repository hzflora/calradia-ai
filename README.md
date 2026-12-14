# Calradia AI Companion – v0.2 (yerel / ücretsiz)

Mount & Blade II: Bannerlord ile birlikte çalışan **Windows 11 C# / WPF** bas-konuş asistanı.

## Şimdiden yapılanlar

- Sistem genelinde **F8 basılı tut → konuş → F8 bırak**; oyun odağı değişmez.
- Türkçe mikrofon konuşmasını **whisper.cpp** ile CPU'da metne çevirir.
- **Ollama + qwen3.5:9b** üzerinden Türkçe yanıt oluşturur.
- İsteğe bağlı olarak yalnızca Bannerlord ön plandayken oyun penceresinin görüntüsünü Ollama'ya gönderir.
- Yanıtı **Piper Türkçe sesi** ile kulaklıktan okur.
- Yazılı soru ve seslendirmeyi kapatma seçenekleri vardır.
- Sesli giriş ve sesli yanıt ayrı ayrı açılıp kapatılabilir; işlem iptal edilebilir.
- Yerel dışında sunucu, API anahtarı, ücretli kota bulunmaz.

**Henüz yapılmayan:** Bannerlord'un dahili birlik/kale verilerini okuyan mod, şeffaf oyun içi HUD, görsel analiz doğruluk testleri, mikrofon seçim arayüzü.

## Doğrulama durumu (14 Kasım 2026)

Windows'ta otomatik kontroller PCM sessizliğini, Whisper metin temizliğini, görüntülü HTTP isteğini, yanıt gövdesi okunurken iptali ve zaman aşımını, ardından yeni istek gönderilebilmesini ve iptalde yardımcı sürecin kapanmasını doğruladı. Yerel `qwen3.5:9b` sentetik JPEG'deki pembe rengi tanıdı. Piper'ın ürettiği Türkçe örneği Whisper yazıya çevirdi ve Windows varsayılan aygıtında oynatma tamamlandı.

Bu yerel denemede Ollama görüntü isteği 6,67 sn, Piper 0,49 sn, Whisper 2,83 sn ve oynatma 3,07 sn sürdü. Kayıt gecikmesi, canlı konuşma ve gerçek Bannerlord penceresi için aşağıdaki manuel testler gerekiyor.

## 1. Kurulum gereksinimleri

- Windows 11, Visual Studio 2022/2026 veya .NET 8 SDK ([indirme](https://dotnet.microsoft.com/download/dotnet/8.0))
- [Ollama for Windows](https://ollama.com/download/windows)
- [whisper.cpp Windows x64 release](https://github.com/ggml-org/whisper.cpp/releases) (CPU paketi iş görür)
- [Piper Windows amd64 release](https://github.com/rhasspy/piper/releases/tag/2023.11.14-2) (exe ve yanında gelen DLL'ler)

PowerShell'de:

```powershell
ollama pull qwen3.5:9b
ollama list
```

Ollama arka planda açık kalmalı (yerel URL: http://127.0.0.1:11434).

## 2. Model dosyalarını indir

`CalradiaAI/` klasörünü aç; PowerShell'de:

```powershell
.\download-models.ps1
```

PowerShell betik çalıştırmayı engellerse **yalnızca bu oturumda**:

```powershell
Set-ExecutionPolicy -Scope Process Bypass
.\download-models.ps1
```

Bu betik resmi HuggingFace kaynaklarından `ggml-small.bin` (~488MB), `tr_TR-dfki-medium.onnx` (~63MB), `.onnx.json` indirir. Ses modelinin veri kümesi lisansı CC BY-NC-SA 4.0; yayın/ticari dağıtım öncesi kontrol et.

## 3. Windows program dosyalarını yerleştir

İndirilen **whisper.cpp** Windows CPU zip paketini aç. İçindeki `whisper-cli.exe` ve **yanındaki tüm DLL dosyalarını** bu klasöre kopyala:

`CalradiaAI/tools/whisper/`

Piper'ın Windows x64 zip paketindeki `piper.exe` ile onun ihtiyaç duyduğu DLL ve data dosyalarını klasör yapısını koruyarak buraya koy:

`CalradiaAI/tools/piper/`

`piper.exe` belirtilen klasörün kökünde olmalı. Zip'in içindeki asıl exe bir alt klasördeyse `settings.json` içindeki `PiperExe` yolunu ona göre güncelle.

Son klasör yapısı:

```text
CalradiaAI/
  CalradiaAI.csproj
  settings.example.json
  settings.json            (isteğe bağlı, kişisel ayarlar)
  models/
    ggml-small.bin
    tr_TR-dfki-medium.onnx
    tr_TR-dfki-medium.onnx.json
  tools/
    whisper/whisper-cli.exe  (+ gereken DLL'ler)
    piper/piper.exe          (+ gereken DLL/data dosyaları)
```

## 4. Başlat ve test et

`CalradiaAI/` dizininde:

```powershell
.\build-and-run.ps1
```

Ya da Visual Studio'da `CalradiaAI.csproj` açıp F5.

- Önce `pwsh -NoProfile -ExecutionPolicy Bypass -File .\test-ollama.ps1` ile modelin yerel API üzerinden yanıt verdiğini doğrula.
- **Kurulumu kontrol et** düğmesine tıkla. Whisper/Piper eksikse de yazılı soru çalışır.
- Varsayılan olarak kapalı olan **ekran görüntüsü** ve **sesli yanıt** kutularını kapalı bırak, **Yazılı sor** ile Ollama yanıtını test et.
- Sonra **sesli yanıt** seçeneğini açıp Piper'ı dene.
- **F8 sesli giriş** ve **Sesli yanıt ver** açıkken F8'e basılı tut, Türkçe bir soru söyle ve bırak. **Whisper transkripsiyonu** alanında metni ve üstte kayıt, Whisper, Ollama, Piper ve oynatma sürelerini kontrol et. Hızlı basıp bırakmayı, sessiz kaydı ve F8 basılıyken Alt+Tab yapmayı dene. Odak değişince kayıt atılmalı. İşlem bitmeden yeniden basmak kayıt başlatmamalı.
- Bir soru işlenirken **İptal et** düğmesine bas. İptal bildiriminin ardından yeni bir soru gönder. Uygulamayı kayıt ya da oynatma sırasında kapat ve o işleme ait geçici dosyanın kalmadığını kontrol et.
- **Ekran görüntüsünü soruya ekle** seçiliyken Bannerlord'u kenarlıksız pencere modunda öne al. F8'e basıldığında o anki oyun penceresi yakalanır. Ekranda görünen bir ayrıntıyı sor, F8'i bırak ve ardından pencere değiştir. Daha önce alınan JPEG bu soruya eklenir. Uygulama HWND, PID, boyut ve bayt sayısını gösterir. Bir başka pencere öndeyken dene. Yakalama hatası gösterilir ve soru gönderilmez. Yalnız metinle sormak için görüntü seçimini kapat.
- **F8 tanı günlüğü** son sekiz tuş olayında Windows'un bildirdiği HWND, PID, süreç adı, pencere sınıfı ve başlığı gösterir. Günlük ve JPEG uygulama belleğindedir. Pencere başlığı tanı amaçlıdır. Oyun kimliği, gözlemlenen `TWApplication` pencere sınıfı ve yürütülebilir dosyayla aynı dizinden yüklenen `TaleWorlds.Native.dll` ile doğrulanır. İstemci bu makinede `TaleWorlds.MountAndBlade.Launcher.exe` içinde çalışıyor.

**Not:** Asistanın penceresinde yazılı soru sorarken ekran görüntüsü açık ise görüntü isteği reddedilir; yazılı testte kutuyu kapat. Oyun ekranının görüntüsü ancak oyun ön plandayken çekilir. Bazı özel tam ekran/hızlandırılmış grafik modlarında siyah görüntü alınabilir.

Otomatik kontrolleri depo kökünden çalıştır:

```powershell
dotnet run --project .\CalradiaAI.Tests
# Yerel Ollama, Whisper, Piper ve varsayılan oynatma aygıtı ile ek deneme
dotnet run --project .\CalradiaAI.Tests -- --local
# Yedi saniye içinde Bannerlord'u öne al. Kare bellekte yerel Ollama'ya iletilir.
dotnet run --project .\CalradiaAI.Tests -- --foreground --local
```

## 5. Olası sorunlar

- `Ollama hata 404`: `ollama list` ile `qwen3.5:9b` indirildiğini kontrol et.
- Mikrofon açılmıyor: Windows > Gizlilik ve güvenlik > Mikrofon > Masaüstü uygulamaları erişimi; `settings.json` `MicDeviceNumber` değerini değiştir (0, 1, 2...). Bazı aygıtlar 16 kHz mono kaydı desteklemeyebilir; sonraki sürümde resampling ekleyebiliriz.
- Ses dosyası üretilemiyor: Piper `.onnx.json` model ile aynı dizinde ve adla olmalı. Piper'ın tüm DLL'leri yerinde olmalı.
- Ekran yakalama siyah: kenarlıksız pencere moduna geç; bazı uygulamalarda Windows izin ve grafik kısıtları olabilir.
- Oyun FPS'i düşüyor: `settings.json` içinde `OllamaKeepAlive: "0"` modeli her sorudan sonra GPU'dan boşaltır, ancak anlık analiz sırasında GPU yine kullanılır. Ekran analizini kapatmak da yardımcı olur.
- Bazı oyunlarda F8 işlevi var: Oyun içi F8 kısayolunu kaldır. Kanca tuşu **engellemez**, oyun da F8'i alır.

## 6. Tasarım notları

- **C# .NET 8 / WPF**, NAudio 2.2.1
- Ses kaydı: Windows WaveInEvent, 16 kHz / mono / PCM
- Transkripsiyon: `whisper-cli -l tr -otxt -ng` (CPU)
- Yanıt: Ollama `/api/chat`, `stream:false`, `think:false`, Qwen3.5 görüntü dizisi
- TTS: Piper CLI `--model ... --output_file ...`
- Görüntü: yalnızca ön plandaki Bannerlord penceresinden en çok 1280px JPEG
- Geçici WAV dosyaları Windows Temp klasörüne yazılır ve normal akışta silinir.
- Eğitim verisi gerekmez. Oyun verisi entegrasyonu **v0.2** hedefidir.

## Kaynaklar

- Ollama görsel sohbet API: https://docs.ollama.com/api/chat
- Qwen3.5 9B: https://ollama.com/library/qwen3.5:9b
- Whisper: https://github.com/ggml-org/whisper.cpp
- Piper: https://github.com/rhasspy/piper
- Piper Türkçe dfki: https://huggingface.co/rhasspy/piper-voices/tree/main/tr/tr_TR/dfki/medium

Bu sürüm Windows'ta derlendi ve metin yolu yerel Ollama ile doğrulandı. Ses ve oyun içi görüntü için yukarıdaki doğrulama sınırları geçerlidir.

## Codex ile devam

Whisper ve Piper modelleri ile Windows yürütülebilirleri bu makinedeki `CalradiaAI/models` ve `CalradiaAI/tools` klasörlerine kuruldu; bu büyük yerel dosyalar `.gitignore` kapsamındadır.

Kişisel ayar istediğinde `settings.example.json` dosyasını `settings.json` olarak kopyala. Varsayılan model zaman aşımı 90 saniye, yanıt sınırı 220 token ve `keep_alive` değeri `0`. `settings.json` Git'e eklenmez.
