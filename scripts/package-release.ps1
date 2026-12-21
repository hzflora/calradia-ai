<#
.SYNOPSIS
    Builds and packages the portable Windows x64 release ZIP for CalradiaAI v0.5.1.0.
    Produces dist\CalradiaAI-v0.5.1.0-win-x64.zip with zero console window,
    self-contained .NET runtime, and ready-to-extract Bannerlord Modules structure.
#>
[CmdletBinding()]
param(
    [string]$Version = '0.5.1.1',
    [string]$OutputDir = '',
    [switch]$SkipBuild
)

$ErrorActionPreference = 'Stop'

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $repoRoot 'dist'
}

$versionTag = "v$Version"
$stagingRoot = Join-Path $OutputDir "staging-$versionTag"
$moduleRoot = Join-Path $stagingRoot 'Modules\CalradiaAI.GameBridge'
$companionDir = Join-Path $moduleRoot 'Companion'
$dllDir = Join-Path $moduleRoot 'bin\Win64_Shipping_Client'
$prefabsDir = Join-Path $moduleRoot 'GUI\Prefabs'
$brushesDir = Join-Path $moduleRoot 'GUI\Brushes'
$zipPath = Join-Path $OutputDir "CalradiaAI-$versionTag-win-x64.zip"

if (Test-Path -LiteralPath $stagingRoot) {
    Remove-Item -LiteralPath $stagingRoot -Recurse -Force
}
if (Test-Path -LiteralPath $zipPath) {
    Remove-Item -LiteralPath $zipPath -Force
}

New-Item -ItemType Directory -Path $dllDir -Force | Out-Null
New-Item -ItemType Directory -Path $prefabsDir -Force | Out-Null
New-Item -ItemType Directory -Path $brushesDir -Force | Out-Null
New-Item -ItemType Directory -Path $companionDir -Force | Out-Null

if (-not $SkipBuild) {
    Write-Host "[1/4] Building CalradiaAI.GameBridge (Release)..."
    & dotnet build (Join-Path $repoRoot 'CalradiaAI.GameBridge\CalradiaAI.GameBridge.csproj') -c Release
    if ($LASTEXITCODE -ne 0) { throw "CalradiaAI.GameBridge Release build failed." }

    Write-Host "[2/4] Publishing self-contained win-x64 CalradiaAI.Companion.exe (WinExe, no console)..."
    & dotnet publish (Join-Path $repoRoot 'CalradiaAI.Web\CalradiaAI.Web.csproj') `
        -c Release `
        -r win-x64 `
        -p:CalradiaCompanionPublish=true `
        -o $companionDir
    if ($LASTEXITCODE -ne 0) { throw "CalradiaAI.Web companion publish failed." }
}

Write-Host "[3/4] Staging Bannerlord module files and verifying boundaries..."

# Copy explicit GameBridge assemblies (never wildcard, never TaleWorlds*.dll)
$gbRelease = Join-Path $repoRoot 'CalradiaAI.GameBridge\bin\Release\netstandard2.0'
$gbFiles = @(
    (Join-Path $gbRelease 'CalradiaAI.GameBridge.dll'),
    (Join-Path $gbRelease 'CalradiaAI.Contracts.dll')
)
foreach ($f in $gbFiles) {
    if (-not (Test-Path -LiteralPath $f -PathType Leaf)) { throw "Missing build artifact: $f" }
    Copy-Item -LiteralPath $f -Destination $dllDir
}

# Verify zero TaleWorlds DLLs
$leakedTaleWorlds = Get-ChildItem -LiteralPath $stagingRoot -Recurse -Filter 'TaleWorlds*.dll'
if ($leakedTaleWorlds) {
    throw "Packaging aborted: TaleWorlds DLL found in staging: $($leakedTaleWorlds.FullName -join ', ')"
}

# Copy SubModule.xml and Gauntlet GUI assets
Copy-Item -LiteralPath (Join-Path $repoRoot 'CalradiaAI.GameBridge\SubModule.xml') -Destination $moduleRoot
foreach ($prefab in @(
    'CalradiaAIAdvisorOverlay.xml',
    'CalradiaAIFloatingButton.xml',
    'CalradiaAIVoiceHud.xml',
    'CalradiaAISettingsOverlay.xml'
)) {
    Copy-Item -LiteralPath (Join-Path $repoRoot "CalradiaAI.GameBridge\GUI\Prefabs\$prefab") -Destination $prefabsDir
}
Copy-Item -LiteralPath (Join-Path $repoRoot 'CalradiaAI.GameBridge\GUI\Brushes\CalradiaAIAdvisorBrushes.xml') -Destination $brushesDir

# Verify companion exe exists and strip any dev/local secrets or pdb/appsettings.Development.json if present
$companionExe = Join-Path $companionDir 'CalradiaAI.Companion.exe'
if (-not (Test-Path -LiteralPath $companionExe -PathType Leaf)) {
    throw "Missing published companion executable: $companionExe"
}
foreach ($devOnly in @('appsettings.Development.json', 'CalradiaAI.Companion.pdb')) {
    $devPath = Join-Path $companionDir $devOnly
    if (Test-Path -LiteralPath $devPath) {
        Remove-Item -LiteralPath $devPath -Force
    }
}

# Copy legal notices into module root AND archive root
foreach ($doc in @('LICENSE', 'THIRD_PARTY_NOTICES.md')) {
    $src = Join-Path $repoRoot $doc
    Copy-Item -LiteralPath $src -Destination $stagingRoot
    Copy-Item -LiteralPath $src -Destination $moduleRoot
}

# Write concise Turkish + English zero-terminal first-run guide
$guideText = @"
====================================================================
CalradiaAI $versionTag — Mount & Blade II: Bannerlord (v1.4.8.119303)
Kurulum ve İlk Kullanım Rehberi / Installation & First-Run Guide
====================================================================

[TÜRKÇE — KURULUM (TERMİNAL / .NET KURULUMU GEREKMEZ)]

1. Bu ZIP arşivinin içindeki "Modules" klasörünü doğrudan Bannerlord
   oyun kök dizinine çıkarın.
   Örnek konum:
   C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord\
   (veya Steam kütüphanenizdeki oyun klasörü)

   Doğru kurulum sonrası şu klasör oluşmalıdır:
   <Bannerlord>\Modules\CalradiaAI.GameBridge\SubModule.xml
   <Bannerlord>\Modules\CalradiaAI.GameBridge\Companion\CalradiaAI.Companion.exe

2. Bannerlord başlatıcısını (Launcher) açın, "Mods" sekmesinde
   "CalradiaAI — Sefer Danışmanı ($versionTag)" modunu etkinleştirin ve
   oyunu başlatın.
   - CalradiaAI arka plan servisi (CalradiaAI.Companion.exe) oyunla
     birlikte otomatik ve sessizce (konsol penceresi olmadan) başlar,
     oyun kapandığında otomatik kapanır.

3. İlk Kullanım — Gemini API Anahtarı:
   - Oyun içinde F10 tuşuna basın (veya sağ üstteki CalradiaAI düğmesine
     tıklayın).
   - Paneldeki "Ayar" düğmesine tıklayın.
   - Google AI Studio'dan aldığınız Gemini API anahtarını maskeli alana
     yapıştırın ve "Anahtarı Kaydet" düğmesine basın.
   - İsteğe bağlı olarak "Test Et" düğmesiyle bağlantıyı doğrulayın.
   - Anahtarınız yalnızca Windows Kimlik Bilgisi Yöneticisi'nde
     (CalradiaAI/GeminiApiKey) saklanır; düz metin dosyaya yazılmaz.

4. İsteğe Bağlı Ses Bileşenleri (Whisper / Piper):
   - Metin danışmanı bu paketle eksiksiz çalışır.
   - Yerel sesli soru (Whisper) ve sesli yanıt (Piper / eSpeak NG)
     üçüncü taraf lisans ve büyük model boyutu (~488 MB) nedeniyle bu
     taşınabilir ZIP paketine dahil edilmemiştir. İsteğe bağlı olarak
     F10 -> Ayar ekranından yolları tanımlanarak etkinleştirilebilir.

5. Veri ve Gizlilik Bildirimi:
   - Oyun telemetrisi ve yerel panel (http://127.0.0.1:5187) yalnızca
     bilgisayarınızda çalışır.
   - Yalnızca sorduğunuz soru ve etkinse ilgili kampanya bağlamı
     doğrudan Google Gemini Developer API'ye gönderilir.

--------------------------------------------------------------------

[ENGLISH — ZERO-TERMINAL INSTALLATION]

1. Extract the "Modules" folder from this ZIP directly into your
   Mount & Blade II: Bannerlord installation root directory.
2. Enable "CalradiaAI — Sefer Danışmanı ($versionTag)" in the Bannerlord
   Launcher Mods tab and launch the game.
   - No .NET runtime install and no PowerShell/terminal commands needed.
   - CalradiaAI.Companion.exe starts automatically in the background
     (no console window) and shuts down when Bannerlord exits.
3. Press F10 in-game -> click "Ayar" (Settings) -> paste your Google
   Gemini API key into the masked field -> click "Anahtarı Kaydet".
   - The key is stored securely in Windows Credential Manager
     (CalradiaAI/GeminiApiKey), never in plaintext files.
4. Optional Voice Components:
   - Whisper STT and Piper TTS are intentionally excluded from this
     portable archive due to third-party licensing (GPL-3.0-or-later /
     CC-BY-NC-SA-4.0) and model size (~488 MB). Text advisor works
     completely out of the box.
"@
[System.IO.File]::WriteAllText((Join-Path $stagingRoot 'KURULUM_VE_ILK_KULLANIM.txt'), $guideText, [System.Text.UTF8Encoding]::new($false))
[System.IO.File]::WriteAllText((Join-Path $moduleRoot 'KURULUM_VE_ILK_KULLANIM.txt'), $guideText, [System.Text.UTF8Encoding]::new($false))

# Generate MANIFEST.json with SHA-256 of every staged file inside Modules\CalradiaAI.GameBridge
$manifestEntries = Get-ChildItem -LiteralPath $moduleRoot -Recurse -File | Sort-Object FullName | ForEach-Object {
    $rel = $_.FullName.Substring($moduleRoot.Length + 1).Replace('\', '/')
    $hash = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash
    [ordered]@{
        path = $rel
        sizeBytes = $_.Length
        sha256 = $hash
    }
}
$manifestObj = [ordered]@{
    product = 'CalradiaAI'
    version = $Version
    targetBannerlordVersion = 'v1.4.8.119303'
    runtimeIdentifier = 'win-x64'
    selfContainedCompanion = $true
    speechAssetsBundled = $false
    speechAssetsPolicy = 'Optional third-party components (Whisper/Piper/eSpeak NG) excluded due to size and third-party license boundaries.'
    builtUtc = [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ')
    files = $manifestEntries
}
$manifestJson = $manifestObj | ConvertTo-Json -Depth 5
[System.IO.File]::WriteAllText((Join-Path $moduleRoot 'MANIFEST.json'), $manifestJson, [System.Text.UTF8Encoding]::new($false))

Write-Host "[4/4] Creating portable ZIP archive: $zipPath"
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($stagingRoot, $zipPath, [System.IO.Compression.CompressionLevel]::Optimal, $false)

$zipItem = Get-Item -LiteralPath $zipPath
$zipHash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash
Write-Host ""
Write-Host "Release package ready:"
Write-Host "  Path:   $($zipItem.FullName)"
Write-Host "  Size:   $([Math]::Round($zipItem.Length / 1MB, 2)) MB ($($zipItem.Length) bytes)"
Write-Host "  SHA256: $zipHash"
