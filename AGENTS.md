# CalradiaAI çalışma kuralları

- Ana hedef: Windows 11 için yerel oyun telemetrisi ve yerel ses hattına sahip, Türkçe Mount & Blade II: Bannerlord danışmanı.
- Uygulama C#/.NET 8 WPF; aktif sunum danışman sağlayıcısı `IAdvisorProvider` arkasında **Google Gemini Helium (`gemini-helium`)** (`POST https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent`, `x-goog-api-key`, `thinkingLevel: LOW`, `maxOutputTokens: 2048`). Yerel Ollama geliştirme/eğitimi ileride `IAdvisorProvider` üzerinden yeniden eklenmek üzere ertelenmiştir; aktif çalışma zamanında Ollama'ya sessiz geri dönüş yapılmaz.
- Dil: Kullanıcıya dönük arayüz ve mesajlar Türkçe. Kodda okunaklı İngilizce isimler tercih edilebilir.
- Gizlilik ve API anahtarı sınırı: Mikrofon WAV dosyaları, Bannerlord GameBridge, GameData, Intelligence, Web paneli (`127.0.0.1:5187`), Whisper STT ve Piper TTS yerel işlenir. Yalnızca doğrudan Google Gemini Developer API (`generativelanguage.googleapis.com`, yönlendirme kapalı, otomatik yeniden deneme yok) kullanılır; üçüncü taraf proxy veya telemetri eklenmez. Ücretsiz Gemini API veri kullanım bildirimi arayüzde ve dokümantasyonda açıkça gösterilir.
- `GEMINI_API_KEY` yalnızca işlem ortam değişkeninden okunur; asla `settings.json`, `settings.example.json`, URL sorgu dizisi, log, hata mesajı, kaynak kod veya test fixture içine yazılmaz ve repoya commit edilmez. Şifre, API anahtarı, oynanış ekranı, kayıt dosyası veya kişisel içerikleri repoya commit etme.
- Her kod değişikliğinden sonra `dotnet restore` + `dotnet build` çalıştır (Windows'ta) ve sonucu raporla.
- `GEMINI_API_KEY` eksik olduğunda veya Gemini API hata/kota sınırı döndürdüğünde uygulama çökmemeli; başlangıçta ağ isteği atmamalı ve kullanıcıya anlaşılır Türkçe uyarı vermeli.
- Metin testi Whisper/Piper olmadan çalışmalı. Sesli giriş ve sesli yanıt bağımsız etkinleşebilmeli.
- Gemini istekleri timeout, kullanıcı iptali (`CancellationToken`), `MAX_TOKENS` kesilme tespiti ve dahili düşünce (`thought: true`) filtrelemesi uygulamalıdır.
- Bannerlord API sınıflarını tahmin ederek yazma. Oyun sürümünü ve TaleWorlds DLL referanslarını kullanıcı bilgisayarında doğrula.
- Oyun kaydına otomatik müdahale, asker hareketi veya tuş enjekte etme yok: sürüm 0.x yalnızca tavsiye verir.
- Var olan kaynak kodu koru ve küçük, test edilebilir, mantıksal gruplu commit'lerle ilerle; asla `git push` çalıştırma.
