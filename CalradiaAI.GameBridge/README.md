# CalradiaAI GameBridge · Faz 2

Bannerlord **v1.4.8.119303** için tek oyunculu tanı modülü. Ana menüde mevcut modül yükleme satırı görünür. Yeni bir Campaign veya Sandbox oturumunda karakter oluşturma bitince, kayıt yüklemede ise yükleme tamamlanınca oyun günlüğüne bir kampanya özeti yazılır.

## Derleme

PowerShell'de:

```powershell
Set-Location -LiteralPath 'D:\repo\CalradiaAI-Starter'
$game = 'D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord'
$project = '.\CalradiaAI.GameBridge\CalradiaAI.GameBridge.csproj'
dotnet restore $project "-p:BannerlordGameDir=$game"
dotnet build $project -c Release --no-restore "-p:BannerlordGameDir=$game"
```

Başka bir kurulum yolunda `$game` değerini değiştir. Sürüm, resmî `Native/SubModule.xml` içindeki `v1.4.8` ve `package_info.txt` içindeki `Compile Changeset: 119303` ile doğrulandı. Proje .NET Standard 2.0 hedefler ve kurulu TaleWorlds DLL'lerine başvurur. Bu DLL'ler derleme çıktısına kopyalanmaz. [TaleWorlds modül kılavuzu](https://moddocs.bannerlord.com/asset-management/quickguide_create_a_mod/)

## Oyun içi doğrulama

1. Oyunu ve başlatıcıyı kapat. Önceki GameBridge modülü kuruluysa, yalnızca `Modules\CalradiaAI.GameBridge` klasörünü Dosya Gezgini ile `Modules` dışındaki bir yedek konuma taşı. Kurulum betiği mevcut klasörün üzerine yazmaz.
2. Yukarıdaki Release derlemesinden sonra, aynı PowerShell oturumunda kurulumu önizle ve ardından kur:

   ```powershell
   .\CalradiaAI.GameBridge\install-gamebridge.ps1 -GameDirectory $game -WhatIf
   .\CalradiaAI.GameBridge\install-gamebridge.ps1 -GameDirectory $game
   ```

   Betik yalnızca `Modules\CalradiaAI.GameBridge\SubModule.xml` ve `Modules\CalradiaAI.GameBridge\bin\Win64_Shipping_Client\CalradiaAI.GameBridge.dll` dosyalarını kurar.
3. Steam'den başlatıcıyı aç. Tek oyunculu **Mods** sekmesinde **CalradiaAI GameBridge v0.2.0** modülünü etkinleştir. **Native** ve oynayacağın modun resmî bağımlılıkları etkin kalmalı. **Play** ile ana menüye gel.
4. Bu açılışın günlüğünü seç ve kontrol et. Ana menüde bir `Modül yüklendi.` satırı ve sıfır kampanya özeti beklenir.

   ```powershell
   $logDirectory = Join-Path $env:ProgramData 'Mount and Blade II Bannerlord\logs'
   $log = Get-ChildItem -LiteralPath $logDirectory -Filter 'rgl_log_*.txt' -File |
       Where-Object Name -Match '^rgl_log_\d+\.txt$' |
       Sort-Object LastWriteTime -Descending | Select-Object -First 1
   $log | Select-Object Name, LastWriteTime
   Select-String -LiteralPath $log.FullName -Pattern '[CalradiaAI.GameBridge]' -SimpleMatch
   ```

5. Bir Campaign veya Sandbox kaydı yükle. Dünya haritası açılır açılmaz duraklat ve aynı `Select-String` komutunu tekrar çalıştır. Tam bir yeni `Kampanya özeti` satırı beklenir. Karakter adı, klan adı, altın ve ana grubun toplam üye sayısını ekrandaki değerlerle karşılaştır. Sayım, ana grubun üye listesinde yer alan kahramanları ve yaralıları da kapsar. Esirler ve diğer gruplar dahil değildir.
6. Biraz bekle, menüleri açıp kapat ve ana menüye dön. Satır sayısı artmamalı. Aynı kayıt yeniden yüklenince tam bir yeni satır beklenir.
7. Ana menüye dönüp yeni bir Campaign veya Sandbox başlat. Karakter oluşturma sırasında yeni satır beklenmez. Oluşturmayı bitir ve dünya haritasına geç. Son karakter ve klan adlarıyla tam bir yeni özet beklenir. Campaign ve Sandbox için hem yeni oyun hem kayıt yükleme adımlarını tekrarla.

Örnek tanı satırı:

```text
[CalradiaAI.GameBridge] Kampanya özeti | utc=2026-11-14T20:24:05.9838177+00:00 | karakter=Ayla | klan=Bozkır | altın=0 | birlik=42
```

Eksik alan `mevcut değil`, gerçek sıfır `0` olarak yazılır.

## Doğrulama sonucu

- Yerel DLL imzaları ve çağrı sırası incelendi. `MBSubModuleBase.OnGameStart(Game, IGameStarter)` yalnızca Campaign türü için `CampaignGameStarter.AddBehavior(CampaignBehaviorBase)` çağırıyor. `Campaign.GameLoadingType`, karakter oluşturmanın bitişi ile kayıt yüklemenin bitişi için doğru `CampaignEvents` olayını seçiyor. Dinleyiciler `IMbEvent.AddNonSerializedListener(object, Action)` ile oturuma bağlı. Bool değer ayrı davranış örneğine ait ve `SyncData` boş.
- Okunan değerler `Game.PlayerTroop` üzerinden `CharacterObject.HeroObject` ve `Hero.Name / Gold`, `Clan.PlayerClan.Name` ve `Campaign.MainParty.Party.MemberRoster.TotalManCount`. Günlük, mevcut `TaleWorlds.Library.Debug.Print` çağrısını kullanır.
- Release restore ve build başarılı, 0 uyarı ve 0 hata. Kurulu TaleWorlds DLL'leriyle oyun dışında çalıştırılan örnek oturumlar doğru olayı, oturum başına tek satırı, yeni oturumda yeniden yazmayı, eksik alanları ve sıfır değerini doğruladı. Mevcut masaüstü kontrollerinin beşi de geçti. Masaüstü derlemesinde NuGet denetimine erişilemediği için `NU1900` uyarısı görüldü.
- Faz 2 oyun içine kurulmadı. Gerçek kayıt yükleme ve karakter oluşturma sırası ile ekrandaki değerlerin birebir karşılaştırması yukarıdaki manuel teste bağlıdır.