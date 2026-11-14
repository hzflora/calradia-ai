# CalradiaAI / Codex çalışma kuralları

- Ana hedef: Windows 11 için ücretsiz ve yerel, Türkçe Bannerlord sesli danışmanı.
- Uygulama C#/.NET 8 WPF; model Ollama `qwen3.5:9b`, `think: false`.
- Dil: Kullanıcıya dönük arayüz ve mesajlar Türkçe. Kodda okunaklı İngilizce isimler tercih edilebilir.
- Gizlilik: Mikrofon WAV dosyaları ve oyun ekranı yerel işlenir; üçüncü taraf API, telemetri veya bulut servisi ekleme.
- Şifre, API anahtarı, oynanış ekranı, kayıt dosyası veya başka kişisel içerikleri repoya commit etme.
- Her kod değişikliğinden sonra `dotnet restore` + `dotnet build` çalıştır (Windows'ta) ve sonucu raporla.
- Ollama'nın yerelde hazır olmaması durumunda uygulama çökmemeli; kullanıcıya anlaşılır uyarı vermeli.
- Metin testi Whisper/Piper olmadan çalışmalı. Sesli giriş ve sesli yanıt bağımsız etkinleşebilmeli.
- Qwen'in yanıtları kısa olmalı; think=false, num_predict sınırı, timeout ve Cancel mekanizması kullanılmalı.
- Bannerlord API sınıflarını tahmin ederek yazma. Oyun sürümünü ve TaleWorlds DLL referanslarını kullanıcı bilgisayarında doğrula.
- Oyun kaydına otomatik müdahale, asker hareketi veya tuş enjekte etme yok: sürüm 0.x yalnızca tavsiye verir.
- Önce MVP'yi derle, ardından mikrofon/TTS/ekran yakalama ve son olarak Bannerlord C# modunu ele al.
- Var olan kaynak kodu koru ve küçük, test edilebilir commit'lerle ilerle.
