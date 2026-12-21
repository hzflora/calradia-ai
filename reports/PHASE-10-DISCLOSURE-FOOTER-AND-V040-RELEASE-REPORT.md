# CalradiaAI v0.4.0.0 — Native Advisor Disclosure Footer Fix & Release Version Management

**Date:** `2026-12-21`  
**Release Version:** **`v0.4.0.0`** (Major milestone release)  
**Branch:** `develop/gemini-helium` (baseline `122aad1f44ac38787b601e2807ba2650172156a0`)  
**Target Game:** Mount & Blade II: Bannerlord `v1.4.8.119303` (`Compile Changeset 119303`)  
**Verification Level:** `15/15` Release builds (`0 warnings, 0 errors`), `327/327` offline automated tests passing (`0` Gemini API quota consumed); awaiting owner live in-game verification in Bannerlord `v1.4.8.119303` (`Phase 10` remains `[~]`).

---

## 1. Executive Summary

This release delivers two concrete deliverables and promotes CalradiaAI's accumulated Phase 10 feature milestone to **`v0.4.0.0`**:

1. **Native Advisor Data-Disclosure Footer Fix (Workstream A):** Eliminated the cramped, overlapping bottom disclosure text in Bannerlord's native right-side advisor drawer by separating `@SubtitleText` and `@PushToTalkHintText` onto dedicated rows, fixing `CalradiaAI.Privacy.Text` vertical alignment (`Center` → `Top`, readable `FontSize="15"`), and introducing a visually separated, compact expandable **`Veri ve Gizlilik Bilgisi`** footer card (`Detay` / `Gizle`) that dynamically coordinates `TimelineContainer` height with zero overlap or clipping.
2. **Permanent Product Versioning Policy & `v0.4.0.0` Synchronization (Workstreams B & C):** Established CalradiaAI's permanent 4-part versioning policy (`Small +0.0.0.1`, `Medium +0.0.1.0`, `Major +0.1.0.0`) in [`ROADMAP.md`](../ROADMAP.md) and [`AGENTS.md`](../AGENTS.md), and synchronized all active product version declarations (`ModIdentity`, `SubModule.xml`, `GameBridge`/`Web`/`WPF` `.csproj` metadata, `/api/health`, floating button tooltip, and `install-gamebridge.ps1`) to **`0.4.0.0` / `v0.4.0.0`** while leaving historical reports untouched.

---

## 2. Workstream A — Disclosure Footer Overlap Root Cause & Layout Fix

### 2.1. Verified Root Cause
Inspection of [`CalradiaAIAdvisorOverlay.xml`](../CalradiaAI.GameBridge/GUI/Prefabs/CalradiaAIAdvisorOverlay.xml) and [`CalradiaAIAdvisorBrushes.xml`](../CalradiaAI.GameBridge/GUI/Brushes/CalradiaAIAdvisorBrushes.xml) revealed two interacting Gauntlet layout defects inside the `560px`-wide drawer (`524px` usable content width):

1. **Fixed 18px `RichTextWidget` vertical overflow:** `@PrivacyDisclosureText` (`173` characters) wraps to `3–4` lines (~`64–74px`) inside `524px`, yet was constrained inside `<RichTextWidget HeightSizePolicy="Fixed" SuggestedHeight="18" />` with brush `TextVerticalAlignment="Center"`. In Bannerlord's GauntletUI, a `Fixed`-height `RichTextWidget` does not clip vertically; centered wrapped lines overflowed **upward** directly onto the hint row and **downward** past the drawer bottom border.
2. **Horizontal collision of two shortcut strings:** `@PushToTalkHintText` and `@SubtitleText` were placed side-by-side inside a single `16px`-tall horizontal `ListPanel` across `524px`, causing horizontal text collision directly above the overflowing disclosure text.

### 2.2. Before vs. After Layout Architecture

| Aspect | Before (`v0.3.0.0` drawer) | After (`v0.4.0.0`) |
|---|---|---|
| `@SubtitleText` | Crowded side-by-side with `@PushToTalkHintText` in footer (`16px`) | Clean full-width single row directly below drawer title (`18px`) |
| `@PushToTalkHintText` | Shared horizontal row with `@SubtitleText` | Dedicated single-line row below composer (`18px`, `MarginBottom="6"`) |
| Privacy disclosure container | Bare `Fixed 18px` `RichTextWidget` (`TextVerticalAlignment="Center"`) | Visually separated `CoverChildren` card (`PrivacyDisclosureContainer`) with hairline gold divider + subtle slate background |
| Collapsed state (default) | Overlapped and illegible | Compact `32px` row: `[i]` icon + `Veri ve Gizlilik Bilgisi` + short summary `Ücretsiz Gemini API · Google'a gönderilir` + `Detay` toggle button |
| Expanded state | N/A | Full verbatim Turkish `@PrivacyDisclosureText` (`FontSize="15"`, `TextVerticalAlignment="Top"`, `CanBreakWords="true"`, `HeightSizePolicy="CoverChildren"`) inside an `86px` clipped `ScrollablePanel` (`PrivacyDisclosureBody`) + `Gizle` button |
| Responsive height coordination | Fixed chrome assumption (`256px`) | `AdvisorDrawerAnimator.ComputeResponsiveDimensions(vw, vh, isPrivacyDisclosureExpanded)` accounts for exact collapsed (`310px`) and expanded (`400px`) chrome and resizes `TimelineContainer` immediately when toggled |

### 2.3. Full Disclosure Preservation
The complete Turkish disclosure string (`CompanionAdvisorClient.DefaultPrivacyNoticeTr`) is preserved verbatim without shortening or altering its legal/privacy meaning (campaign context transmission, Google Gemini API direct submission, free-tier product improvement/human review notice, and sensitive-data caution).

---

## 3. Workstreams B & C — Versioning Policy & `v0.4.0.0` Release Identity

### 3.1. Permanent Product Versioning Policy
Documented permanently in [`ROADMAP.md`](../ROADMAP.md) and [`AGENTS.md`](../AGENTS.md):
- **Small update (`+0.0.0.1`):** Isolated bug fix, small layout/UI polish, minor reliability fix (e.g., `v0.4.0.0 → v0.4.0.1`).
- **Medium update (`+0.0.1.0`):** Meaningful new capability, substantial UI feature, new query type, or gameplay integration improvement (e.g., `v0.4.0.0 → v0.4.1.0`).
- **Major update (`+0.1.0.0`):** Substantial product milestone, major architectural change, or accumulated major feature set (e.g., `v0.3.0.0 → v0.4.0.0`).

### 3.2. Synchronized Version Declarations (`0.4.0.0` / `v0.4.0.0`)

| File / Component | Previous | Updated (`v0.4.0.0`) | Derivation / Notes |
|---|---|---|---|
| [`CalradiaAI.GameBridge/ModIdentity.cs`](../CalradiaAI.GameBridge/ModIdentity.cs) | `0.3.0.0` / `v0.3.0.0` | `0.4.0.0` / `v0.4.0.0` | Single source of truth; `VersionTag` & `LoadedNotificationTr` (`CalradiaAI v0.4.0.0 — Sefer Danışmanı yüklendi.`) derived from `Version`. |
| [`CalradiaAI.GameBridge/SubModule.xml`](../CalradiaAI.GameBridge/SubModule.xml) | `v0.3.0.0` | `v0.4.0.0` | Technical `<Id value="CalradiaAI.GameBridge" />` & `<DependedModule Id="Native" DependentVersion="v1.4.8" />` preserved. |
| [`CalradiaAI.GameBridge/CalradiaAI.GameBridge.csproj`](../CalradiaAI.GameBridge/CalradiaAI.GameBridge.csproj) | `0.3.0.0` | `0.4.0.0` | `Version`, `AssemblyVersion`, `FileVersion`, `InformationalVersion` verified `FileVer=0.4.0.0`. |
| [`CalradiaAI.GameBridge/AdvisorOverlayStateMachine.cs`](../CalradiaAI.GameBridge/AdvisorOverlayStateMachine.cs) | Derived (`v0.3.0.0`) | Derived (`v0.4.0.0`) | F10 header automatically renders `CALRADIA AI — SEFER DANIŞMANI (v0.4.0.0)`. |
| [`CalradiaAI.GameBridge/AdvisorSettingsViewModel.cs`](../CalradiaAI.GameBridge/AdvisorSettingsViewModel.cs) | Derived (`v0.3.0.0`) | Derived (`v0.4.0.0`) | Settings header automatically renders `CALRADIA AI — AYARLAR (v0.4.0.0)`. |
| [`CalradiaAI.GameBridge/FloatingAdvisorButtonViewModel.cs`](../CalradiaAI.GameBridge/FloatingAdvisorButtonViewModel.cs) | *(no version)* | Derived (`v0.4.0.0`) | Native hover tooltip shows `Sefer Danışmanını Aç (F10) · v0.4.0.0`. |
| [`CalradiaAI.GameBridge/install-gamebridge.ps1`](../CalradiaAI.GameBridge/install-gamebridge.ps1) | `v0.3.0.0` | `v0.4.0.0` | Fresh-install description synchronized. |
| [`CalradiaAI.Web/CalradiaAI.Web.csproj`](../CalradiaAI.Web/CalradiaAI.Web.csproj) & [`Program.cs`](../CalradiaAI.Web/Program.cs) | `0.1.0` | `0.4.0.0` | `FileVer=0.4.0.0`; `/api/health` reads assembly version dynamically (`0.4.0.0`). |
| [`CalradiaAI/CalradiaAI.csproj`](../CalradiaAI/CalradiaAI.csproj) | *(default `1.0.0`)* | `0.4.0.0` | WPF fallback executable synchronized (`FileVer=0.4.0.0`). |

> Historical reports under `reports/` and `McmSettingsBridge.McmSettingsId` (technical MCM persistence key) were intentionally left unchanged.

---

## 4. Build & Automated Test Verification (0 Gemini API Quota Consumed)

- **Release Builds (`dotnet restore` + `dotnet build -c Release`):** **15/15 projects succeeded (`0 warnings, 0 errors`)**.
- **Assembly File Version Verification (`FileVersionInfo`):**
  - `CalradiaAI.GameBridge.dll` → `0.4.0.0` (`271,872 B`, zero TaleWorlds DLL leakage)
  - `CalradiaAI.Web.dll` → `0.4.0.0` (`411,648 B`)
  - `CalradiaAI.dll` (WPF) → `0.4.0.0` (`75,264 B`)
- **Offline Automated Test Suites (`327/327` PASS, 0 remote Gemini API calls):**

| Test Suite | Result | Verification Highlights |
|---|---:|---|
| `CalradiaAI.Contracts.Tests` | **57/57 PASS** | V1–V7 contract validation & backward compatibility |
| `CalradiaAI.Advisor.Tests` | **25/25 PASS** | Dual-model routing, `KingdomWarDecision`, context efficiency |
| `CalradiaAI.GameData.Tests` | **25/25 PASS** | Live `v1.4.8.119303` catalog & Turkish Unicode recovery |
| `CalradiaAI.Intelligence.Tests` | **27/27 PASS** | Deterministic army composition analytics |
| `CalradiaAI.Tests` (WPF) | **13/13 PASS** | Speech/Whisper/Piper/Advisor client regression |
| `CalradiaAI.Web.Tests` | **18/18 PASS** | `/api/health` reports `version = 0.4.0.0`, V7 kingdom E2E |
| `CalradiaAI.GameBridge.Tests` | **126/126 PASS** | +2 new suites: expandable privacy footer layout/state/XML/brush checks & cross-project `v0.4.0.0` version synchronization |
| `roster-viewer.test.cjs` | **36/36 PASS** | Web dashboard frontend regression |

---

## 5. Manual Gameplay Verification Checklist (Owner)

1. Deploy `v0.4.0.0` using the PowerShell script below and restart `CalradiaAI.Web`.
2. Open the Bannerlord Launcher and verify **CalradiaAI — Sefer Danışmanı** displays version **`v0.4.0.0`**.
3. Launch into a campaign and verify the lower-left notification displays **`CalradiaAI v0.4.0.0 — Sefer Danışmanı yüklendi.`** once.
4. Hover over the upper-right floating button (`AI | Danışman`) and verify the tooltip displays **`Sefer Danışmanını Aç (F10) · v0.4.0.0`**.
5. Open the advisor drawer and confirm:
   - Header displays **`CALRADIA AI — SEFER DANIŞMANI (v0.4.0.0)`** and `@SubtitleText` sits cleanly on its own unobstructed row below it.
   - Bottom composer, `@PushToTalkHintText`, and **`Veri ve Gizlilik Bilgisi`** footer card are cleanly separated with **zero text overlap or clipping**.
6. Click **`Detay`** on the disclosure card and verify:
   - Button switches to **`Gizle`**.
   - Complete Turkish privacy disclosure wraps cleanly across multiple lines with readable padding and zero overlap against the composer or last message.
   - Scroll the chat timeline while expanded and verify messages remain accessible; click **`Gizle`** and verify the timeline expands back smoothly.
7. Confirm opening/closing animations, `F10`, `F8` push-to-talk, `ESC` priority, and kingdom war-decision queries continue working normally.

---

## 6. Known Limitations

- Visual rendering at non-standard UI scales (e.g. `0.75×` / `1.25×`) and live Bannerlord launcher display require owner verification in Bannerlord `v1.4.8.119303` before `Phase 10` is marked `[x]`.

---

## Installation & Deployment (PowerShell)

### 1. Processes to Close & Restart Requirements
1. **Close Mount & Blade II: Bannerlord** and the Bannerlord Launcher (`Bannerlord`, `Bannerlord.Native`, `TaleWorlds.MountAndBlade.Launcher`) completely before running the deployment script.
2. **Restart `CalradiaAI.Web`:** `CalradiaAI.Web.dll` was updated to `v0.4.0.0` (and `/api/health` now reports `0.4.0.0`). Stop any running `CalradiaAI.Web` process and start the newly built Release binary—no separate file copy is required for Web.
3. **Never overwritten:** `%LOCALAPPDATA%\CalradiaAI\ui-config.json`, `GEMINI_API_KEY`, `CalradiaAI\settings.json`, Whisper/Piper models, GameData cache, and Bannerlord saves remain untouched.

### 2. Exact `v0.4.0.0` Deployment Manifest (Verified Release Outputs)
> Note: `CalradiaAI.GameBridge\install-gamebridge.ps1` is a fresh-install guard that aborts if `Modules\CalradiaAI.GameBridge` already exists. Use the update-safe script below to back up existing files with a timestamp, deploy the exact 8 GameBridge files without wildcards, and verify every file by SHA-256 hash.

| # | Artifact | Source (`D:\repo\CalradiaAI-Starter\...`) | Destination (`D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord\Modules\CalradiaAI.GameBridge\...`) | Verified Size & SHA-256 |
|---|---|---|---|---|
| 1 | `CalradiaAI.GameBridge.dll` (`FileVer 0.4.0.0`) | `CalradiaAI.GameBridge\bin\Release\netstandard2.0\CalradiaAI.GameBridge.dll` | `bin\Win64_Shipping_Client\CalradiaAI.GameBridge.dll` | `271,872 B` · `B87255CD2F773AAFF6131DB0BA15E1F7FCBE65C3D3CCD4A404E427311598BA46` |
| 2 | `CalradiaAI.Contracts.dll` | `CalradiaAI.GameBridge\bin\Release\netstandard2.0\CalradiaAI.Contracts.dll` | `bin\Win64_Shipping_Client\CalradiaAI.Contracts.dll` | `71,168 B` · `954D19D35ADC105D90BAE224AFBDD234AE3D3E5CF32BC9B5C39DBE0EFE28CA80` |
| 3 | `SubModule.xml` (`v0.4.0.0`) | `CalradiaAI.GameBridge\SubModule.xml` | `SubModule.xml` | `899 B` · `ED891F447AF2560541B32B3E6CC9CEA84AA67DBECA2F19A3CDDC5F076EBBB624` |
| 4 | `CalradiaAIAdvisorBrushes.xml` | `CalradiaAI.GameBridge\GUI\Brushes\CalradiaAIAdvisorBrushes.xml` | `GUI\Brushes\CalradiaAIAdvisorBrushes.xml` | `7,024 B` · `431373E2C4641CB672CC80DFCE4DFAB1AF7C3FBD32839350DDBF9380395FFA22` |
| 5 | `CalradiaAIAdvisorOverlay.xml` | `CalradiaAI.GameBridge\GUI\Prefabs\CalradiaAIAdvisorOverlay.xml` | `GUI\Prefabs\CalradiaAIAdvisorOverlay.xml` | `29,233 B` · `7E0776599CC23EBC431D7F89FDFF8E7B477D3FD595F066F85F67D89BC1797DDE` |
| 6 | `CalradiaAIFloatingButton.xml` | `CalradiaAI.GameBridge\GUI\Prefabs\CalradiaAIFloatingButton.xml` | `GUI\Prefabs\CalradiaAIFloatingButton.xml` | `3,030 B` · `91792700C148B6DAD27EBF72A4E63CB33CCB6FDAA4993042EA651F2A277F7A78` |
| 7 | `CalradiaAIVoiceHud.xml` | `CalradiaAI.GameBridge\GUI\Prefabs\CalradiaAIVoiceHud.xml` | `GUI\Prefabs\CalradiaAIVoiceHud.xml` | `3,673 B` · `84F21DEC1EBBA178A57133F8BB3292B6890D4428E05AF7F4A2D6D2119985CC2B` |
| 8 | `CalradiaAISettingsOverlay.xml` | `CalradiaAI.GameBridge\GUI\Prefabs\CalradiaAISettingsOverlay.xml` | `GUI\Prefabs\CalradiaAISettingsOverlay.xml` | `17,577 B` · `E68C24E13BF76D923DE51C74CB4F890D4EBA5A7F1689BD99C0824B5EE89336AD` |

- **Web Companion Release Binary (restart required, runs in-place):**
  - `D:\repo\CalradiaAI-Starter\CalradiaAI.Web\bin\Release\net10.0\CalradiaAI.Web.dll` (`411,648 B`, `FileVer 0.4.0.0`, SHA-256 `04C4AE96230E75D09570A874D8148579FF6957D9D2A98AA4EC990196ECCD99DD`)

### 3. Ready-to-Run `v0.4.0.0` Deployment Script (PowerShell 5.1+)

```powershell
$ErrorActionPreference = 'Stop'

$ReleaseVersion = 'v0.4.0.0'
$RepoRoot       = 'D:\repo\CalradiaAI-Starter'
$GameRoot       = 'D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord'
$ModulesRoot    = Join-Path $GameRoot 'Modules'
$TargetMod      = Join-Path $ModulesRoot 'CalradiaAI.GameBridge'

# 1. Require Bannerlord and launcher to be closed
$runningGame = Get-Process -ErrorAction SilentlyContinue | Where-Object {
    $_.ProcessName -match 'Bannerlord|TaleWorlds'
}
if ($runningGame) {
    $names = ($runningGame | Select-Object -ExpandProperty ProcessName -Unique) -join ', '
    throw "Bannerlord süreçleri hâlâ çalışıyor ($names). $ReleaseVersion kurulumundan önce oyunu ve başlatıcıyı tamamen kapat."
}

# 2. Validate paths and detect duplicate/ambiguous CalradiaAI module folders
if (-not (Test-Path -LiteralPath $RepoRoot -PathType Container))    { throw "Repo dizini bulunamadı: $RepoRoot" }
if (-not (Test-Path -LiteralPath $ModulesRoot -PathType Container)) { throw "Bannerlord Modules dizini bulunamadı: $ModulesRoot" }

$matchingMods = @(Get-ChildItem -LiteralPath $ModulesRoot -Directory | Where-Object { $_.Name -match 'Calradia' })
if ($matchingMods.Count -gt 1) {
    $found = ($matchingMods | Select-Object -ExpandProperty Name) -join ', '
    throw "Modules altında birden fazla CalradiaAI klasörü bulundu ($found). Belirsizlik nedeniyle işlem durduruldu."
}
if ($matchingMods.Count -eq 1 -and $matchingMods[0].Name -ne 'CalradiaAI.GameBridge') {
    throw "Beklenmeyen CalradiaAI modül klasörü adı: $($matchingMods[0].Name). İşlem durduruldu."
}

# 3. Exact narrow file-by-file manifest (no wildcards)
$fileMap = @(
    @{ Src = 'CalradiaAI.GameBridge\bin\Release\netstandard2.0\CalradiaAI.GameBridge.dll'; Dst = 'bin\Win64_Shipping_Client\CalradiaAI.GameBridge.dll' }
    @{ Src = 'CalradiaAI.GameBridge\bin\Release\netstandard2.0\CalradiaAI.Contracts.dll';  Dst = 'bin\Win64_Shipping_Client\CalradiaAI.Contracts.dll' }
    @{ Src = 'CalradiaAI.GameBridge\SubModule.xml';                                        Dst = 'SubModule.xml' }
    @{ Src = 'CalradiaAI.GameBridge\GUI\Brushes\CalradiaAIAdvisorBrushes.xml';             Dst = 'GUI\Brushes\CalradiaAIAdvisorBrushes.xml' }
    @{ Src = 'CalradiaAI.GameBridge\GUI\Prefabs\CalradiaAIAdvisorOverlay.xml';             Dst = 'GUI\Prefabs\CalradiaAIAdvisorOverlay.xml' }
    @{ Src = 'CalradiaAI.GameBridge\GUI\Prefabs\CalradiaAIFloatingButton.xml';             Dst = 'GUI\Prefabs\CalradiaAIFloatingButton.xml' }
    @{ Src = 'CalradiaAI.GameBridge\GUI\Prefabs\CalradiaAIVoiceHud.xml';                   Dst = 'GUI\Prefabs\CalradiaAIVoiceHud.xml' }
    @{ Src = 'CalradiaAI.GameBridge\GUI\Prefabs\CalradiaAISettingsOverlay.xml';            Dst = 'GUI\Prefabs\CalradiaAISettingsOverlay.xml' }
)

foreach ($entry in $fileMap) {
    $srcPath = Join-Path $RepoRoot $entry.Src
    if (-not (Test-Path -LiteralPath $srcPath -PathType Leaf)) {
        throw "Gerekli Release dosyası eksik: $srcPath"
    }
}

# Verify source GameBridge assembly reports FileVersion 0.4.0.0 before touching Bannerlord
$gameBridgeSrc = Join-Path $RepoRoot 'CalradiaAI.GameBridge\bin\Release\netstandard2.0\CalradiaAI.GameBridge.dll'
$srcFileVer = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($gameBridgeSrc).FileVersion
if ($srcFileVer -ne '0.4.0.0') {
    throw "Beklenen CalradiaAI.GameBridge.dll sürümü 0.4.0.0, ancak bulunan: $srcFileVer"
}

# 4. Timestamped backup of existing destination files (never deletes module or user config)
$timestamp  = Get-Date -Format 'yyyyMMdd-HHmmss'
$backupRoot = Join-Path $env:LOCALAPPDATA "CalradiaAI\Backups\Bannerlord\CalradiaAI.GameBridge_$timestamp"
$backedUp   = 0

foreach ($entry in $fileMap) {
    $dstPath = Join-Path $TargetMod $entry.Dst
    if (Test-Path -LiteralPath $dstPath -PathType Leaf) {
        $bakPath = Join-Path $backupRoot $entry.Dst
        $bakDir  = Split-Path -Parent $bakPath
        if (-not (Test-Path -LiteralPath $bakDir -PathType Container)) {
            New-Item -ItemType Directory -Path $bakDir -Force | Out-Null
        }
        Copy-Item -LiteralPath $dstPath -Destination $bakPath -Force
        $backedUp++
    }
}
if ($backedUp -gt 0) {
    Write-Host "Yedek alındı ($backedUp dosya): $backupRoot" -ForegroundColor Cyan
} else {
    Write-Host "Önceki kurulum dosyası bulunmadı; temiz modül yapısı oluşturuluyor." -ForegroundColor Yellow
}

# 5. Copy exact files and verify every single SHA-256 hash
foreach ($entry in $fileMap) {
    $srcPath = Join-Path $RepoRoot $entry.Src
    $dstPath = Join-Path $TargetMod $entry.Dst
    $dstDir  = Split-Path -Parent $dstPath
    if (-not (Test-Path -LiteralPath $dstDir -PathType Container)) {
        New-Item -ItemType Directory -Path $dstDir -Force | Out-Null
    }

    Copy-Item -LiteralPath $srcPath -Destination $dstPath -Force

    $srcHash = (Get-FileHash -LiteralPath $srcPath -Algorithm SHA256).Hash
    $dstHash = (Get-FileHash -LiteralPath $dstPath -Algorithm SHA256).Hash
    if ($srcHash -ne $dstHash) {
        throw "SHA-256 doğrulaması başarısız: $($entry.Dst) (Kaynak=$srcHash, Hedef=$dstHash)"
    }
    Write-Host ("OK  {0}  SHA256={1}" -f $entry.Dst, $dstHash) -ForegroundColor Green
}

$installedVer = [System.Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $TargetMod 'bin\Win64_Shipping_Client\CalradiaAI.GameBridge.dll')).FileVersion
Write-Host "`nCalradiaAI $ReleaseVersion (FileVersion=$installedVer) kurulumu ve SHA-256 doğrulaması başarıyla tamamlandı." -ForegroundColor Green
if ($backedUp -gt 0) {
    Write-Host "Yedek konumu: $backupRoot" -ForegroundColor Cyan
}
```

### 4. Restart & Verify `CalradiaAI.Web` (`v0.4.0.0`)

```powershell
$webProcs = Get-Process -Name 'CalradiaAI.Web' -ErrorAction SilentlyContinue
if ($webProcs) {
    $webProcs | Stop-Process -Force
    Start-Sleep -Seconds 1
}

dotnet run --project D:\repo\CalradiaAI-Starter\CalradiaAI.Web\CalradiaAI.Web.csproj -c Release --no-build
```

Verify Web companion version (`version = 0.4.0.0`, `latestSchemaVersion = 7`, `maxV7PayloadBytes = 786432`) in a second PowerShell window:

```powershell
Invoke-RestMethod -Uri 'http://127.0.0.1:5187/api/health' | Select-Object status, version, latestSchemaVersion, maxV7PayloadBytes, connectionStatus
```
