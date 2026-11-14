# Codex - ilk görev (kopyala/yapıştır)

Bu klasördeki CalradiaAI projesinin Windows 11'de çalışan ilk MVP'sini tamamla.

1. Önce tüm `.cs`, `.xaml`, `.csproj`, `.ps1` ve `settings.json` dosyalarını incele. `AGENTS.md` kurallarını uygula. Mevcut kodun ne yaptığına dair kısa bir rapor oluştur.
2. Yalnızca local `http://127.0.0.1:11434` Ollama API kullan. Varsayılan model `qwen3.5:9b` olsun; `think: false`, `stream: false`, kısa yanıt (num_predict sınırı), isteğe göre 90 sn timeout ve anlamlı hata mesajları uygula. Modelin kurulu olmasını `/api/tags` ile doğrula.
3. Önce *yazılı soru* modu ile çalışan MVP üret. Whisper/Piper yüklü değilse bile yazılı soru sorulabilsin. Mevcut `test-ollama.ps1` betiğini çalıştırıp sonucu raporla.
4. Sonra `F8 basılı tut -> mikrofon kaydı -> Whisper Türkçe STT -> Ollama -> Piper Türkçe TTS` zincirini tamamla. F8 kısayolu oyun içinde çakışma yaratırsa kullanıcıya bilgilendirme yap; mikrofon kayıt bitişinde bellek/handle temizliği yap.
5. Oyun ekran görüntüsü yalnızca kullanıcı seçtiğinde soruya eklensin. Oyun ön planda değilse yanlışlıkla kişisel masaüstü görüntüsünü göndermemek için uyarı ekle veya yakalama devre dışı kalsın. Bu sistem tamamen yerel kalmalı.
6. UI thread'in kilitlenmesini önle; yükleme ve timeout durumlarını göster; çağrılara iptal ekle. Çökme durumunda yeniden başlatma gerektirmeyen davranış hedefle.
7. Windows terminalinde `dotnet restore` ve `dotnet build` gerçekleştir. Test edemediğin donanım/oyun entegrasyonlarını açıkça belirt; testleri çalıştırmadan başarılı olduğunu söyleme.
8. **Şimdilik** TaleWorlds API kodu yazma. İkinci aşamada Bannerlord kurulum yolu ve gerçek oyun sürümü doğrulandıktan sonra ayrı C# mod projesi kuracağız.

Bilgisayar: Ryzen 7 7800X3D / RTX 4070 SUPER 12 GB / 32 GB RAM. Tek soru sırasında modelin VRAM kullanması kabul; Bannerlord FPS'ini korumak için `keep_alive: 0` başlangıçta kalsın. Veri paylaşımı ve API ücreti olmasın.
