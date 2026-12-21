# CalradiaAI v0.5.1.0 — Final Windows Distribution & Zero-Terminal First-Run Setup Report

**Release Version:** `v0.5.1.0` (Medium release: `v0.5.0.0 → v0.5.1.0`)  
**Branch:** `develop/gemini-helium`  
**Target Environment:** Windows 11 x64 · Mount & Blade II: Bannerlord `v1.4.8.119303` (`Compile Changeset 119303`)  
**Distribution Package:** `dist/CalradiaAI-v0.5.1.0-win-x64.zip` (**43.87 MB**, SHA-256: `9D7D7A477DE8C2CBE59242238886E56FF9A38DC4E1DB0AA0C11CB30388447F1C`)

---

## 1. Architecture & Packaging Decisions

### 1.1 No Docker
Docker / Docker Compose was intentionally excluded. CalradiaAI is a local Windows Bannerlord companion that requires native Windows Credential Manager access, local loopback HTTP/SignalR on `127.0.0.1:5187`, and direct child-process lifecycle management by `CalradiaAI.GameBridge`.

### 1.2 Self-Contained Background Companion (`CalradiaAI.Companion.exe`)
- `CalradiaAI.Web/CalradiaAI.Web.csproj` now supports `-p:CalradiaCompanionPublish=true`, publishing a self-contained single-file `win-x64` Windows GUI subsystem executable (`OutputType=WinExe`, `AssemblyName=CalradiaAI.Companion`, `SelfContained=true`, `PublishSingleFile=true`, `IncludeNativeLibrariesForSelfExtract=true`).
- No `.NET` runtime installation and no terminal/console window are required on the target Windows 11 PC.
- `WebDashboardApp.Create` automatically resolves `ContentRootPath` to `AppContext.BaseDirectory` whenever `wwwroot/` sits alongside `CalradiaAI.Companion.exe`, ensuring the local dashboard (`http://127.0.0.1:5187`) works regardless of working directory.

### 1.3 Automatic Companion Lifecycle (`CompanionProcessManager`)
- Implemented in `CalradiaAI.GameBridge/CompanionProcessManager.cs` (TaleWorlds-free, fully unit-tested).
- Resolves `..\..\Companion\CalradiaAI.Companion.exe` relative to `CalradiaAI.GameBridge.dll`.
- On `OnSubModuleLoad()`, starts an asynchronous single-flight check (never blocks Bannerlord's main thread):
  - If a compatible `CalradiaAI.Web` instance is already listening on `127.0.0.1:5187`, reuses it (`StartedByGameBridge = false`) and **never** terminates it on exit.
  - If port `5187` is occupied by a non-CalradiaAI service, reports a clear Turkish diagnostic in F10 without spawning a duplicate.
  - If `CalradiaAI.Companion.exe` is missing, reports a clear Turkish diagnostic in F10.
  - Otherwise launches `CalradiaAI.Companion.exe` hidden (`CreateNoWindow = true`, `UseShellExecute = false`), polls `/api/health` asynchronously, and terminates **only** the managed child process when Bannerlord unloads/exits.

### 1.4 Secure Gemini API Key Onboarding (Windows Credential Manager + Native Masked UI)
- Implemented `WindowsCredentialApiKeyStore` (`CalradiaAI.Advisor/Providers/WindowsCredentialApiKeyStore.cs`) using Win32 `advapi32.dll` (`CredReadW`, `CredWriteW`, `CredDeleteW`, `CredFree`) with generic target `CalradiaAI/GeminiApiKey` (`CRED_TYPE_GENERIC`, `CRED_PERSIST_LOCAL_MACHINE`), zeroing unmanaged memory immediately after write/read.
- Dynamically reads Credential Manager first and falls back to `GEMINI_API_KEY` environment variable for developer workflows, taking effect immediately without restarting the companion.
- Added loopback-only, Origin-guarded endpoints on `CalradiaAI.Web`:
  - `POST /api/advisor/api-key` (save/replace)
  - `DELETE /api/advisor/api-key` (remove)
  - `POST /api/advisor/api-key/test` (explicit user-triggered connection test only — zero startup Gemini calls)
  - `GET /api/health` and `GET /api/advisor/status` expose only `apiKeyConfigured` (`bool`) and `apiKeySource` (`CredentialManager` / `EnvironmentVariable` / `None`), **never** the key text.
- **Native Masked Input:** Verified via reflection against Bannerlord `v1.4.8.119303` `TaleWorlds.GauntletUI.dll` that `EditableTextWidget.IsObfuscationEnabled` (`System.Boolean`, writable) is natively supported. Added a masked **GEMINI API ANAHTARI** section (`IsObfuscationEnabled="true"`) directly inside `CalradiaAISettingsOverlay.xml` + `AdvisorSettingsViewModel.cs` with **Anahtarı Kaydet**, **Test Et**, and **Sil** controls — eliminating any need for a separate WPF/WinForms setup utility.

### 1.5 Optional Speech Assets Policy (Whisper / Piper)
- Audited against `THIRD_PARTY_NOTICES.md`: Whisper (`ggml-small.bin`, ~488 MB) and Piper (`eSpeak NG` `GPL-3.0-or-later`, `tr_TR-dfki-medium` `CC-BY-NC-SA-4.0`) are intentionally **not** bundled in the portable ZIP due to size and third-party licensing boundaries.
- The text advisor works completely out of the box. Voice components are documented in `KURULUM_VE_ILK_KULLANIM.txt` and `MANIFEST.json` as optional add-ons configurable in F10 → **Ayar**.

---

## 2. Verification Results

- **Release Build (`dotnet build -c Release`):** 0 errors across `CalradiaAI.GameBridge`, `CalradiaAI.Contracts`, `CalradiaAI.Advisor`, `CalradiaAI.Web`, `CalradiaAI` (WPF), and all 4 test projects.
- **Offline Automated Tests (0 Gemini API quota spent):**
  - `CalradiaAI.Contracts.Tests`: Passed
  - `CalradiaAI.Advisor.Tests`: Passed (including real isolated Win32 `WindowsCredentialApiKeyStore` round-trip + env fallback)
  - `CalradiaAI.GameBridge.Tests`: Passed (including `CompanionProcessManager` reuse/port-conflict/missing-exe/single-flight/owned-shutdown and `CalradiaAISettingsOverlay.xml` `IsObfuscationEnabled="true"` checks)
  - `CalradiaAI.Web.Tests`: Passed (including `/api/advisor/api-key` POST/DELETE/test, zero-leak checks, and HTTP 403 cross-origin rejection)
- **Published Self-Contained Live Smoke Test (`CalradiaAI.Companion.exe`):**
  - Launched hidden from `%TEMP%` (`MainWindowHandle=0`, no console window).
  - `GET http://127.0.0.1:5187/api/health` → `200 OK`, `version=0.5.1.0`, `apiKeyConfigured=True`, `apiKeySource=EnvironmentVariable` (zero secret leakage).
  - `GET http://127.0.0.1:5187/` → served static `wwwroot` dashboard HTML cleanly from `%TEMP%`.
  - `GET http://127.0.0.1:5187/api/advisor/status` → `200 OK`, `isReady=True`.
  - Cleanly terminated with zero orphan processes.
- **Portable ZIP Archive Verified:**
  - Path: `dist/CalradiaAI-v0.5.1.0-win-x64.zip`
  - Size: `43.87 MB` (`46,004,352` bytes)
  - SHA-256: `9D7D7A477DE8C2CBE59242238886E56FF9A38DC4E1DB0AA0C11CB30388447F1C`
  - Zero `TaleWorlds*.dll`, zero `settings.json`, zero API keys, zero dev-only configs.
  - Includes `Modules/CalradiaAI.GameBridge/` (`SubModule.xml`, `bin/Win64_Shipping_Client/`, `GUI/`, `Companion/`, `MANIFEST.json`, `LICENSE`, `THIRD_PARTY_NOTICES.md`, `KURULUM_VE_ILK_KULLANIM.txt`).

---

## 3. End-User Installation (Zero Terminal Required)

1. Extract the `Modules` folder from `CalradiaAI-v0.5.1.0-win-x64.zip` directly into the Bannerlord installation root (e.g., `C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord\`).
2. Open the Bannerlord Launcher → **Mods** → enable **CalradiaAI — Sefer Danışmanı (v0.5.1.0)** → launch the game.
3. In-game, press **F10** (or click the upper-right CalradiaAI button) → click **Ayar** → paste your Google Gemini API key into the masked input box → click **Anahtarı Kaydet** (and optionally **Test Et**).

---

## Installation & Deployment (PowerShell)

For maintainers deploying `v0.5.1.0` directly from this repository into the local Bannerlord `v1.4.8.119303` installation (with timestamped backup, duplicate-module check, explicit file list, and SHA-256 verification):

```powershell
$ErrorActionPreference = 'Stop'

# 1. Ensure Bannerlord and CalradiaAI companion processes are closed before deployment
$running = Get-Process -Name 'Bannerlord','Bannerlord.Native','TaleWorlds.MountAndBlade.Launcher','CalradiaAI.Web','CalradiaAI.Companion' -ErrorAction SilentlyContinue
if ($running) {
    throw "Önce çalışan Bannerlord / CalradiaAI süreçlerini kapat: $($running.ProcessName -join ', ')"
}

$repoRoot = 'D:\repo\CalradiaAI-Starter'
$gameRoot = 'D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord'
$modulesDir = Join-Path $gameRoot 'Modules'
$destModule = Join-Path $modulesDir 'CalradiaAI.GameBridge'

# 2. Verify Bannerlord v1.4.8.119303 target installation and check for duplicate CalradiaAI module folders
if (-not (Test-Path -LiteralPath (Join-Path $modulesDir 'Native\SubModule.xml') -PathType Leaf)) {
    throw "Geçerli Bannerlord oyun dizini bulunamadı: $gameRoot"
}
$calradiaFolders = Get-ChildItem -LiteralPath $modulesDir -Directory -Filter '*CalradiaAI*'
if ($calradiaFolders.Count -gt 1) {
    throw "Birden fazla CalradiaAI modül klasörü tespit edildi: $($calradiaFolders.FullName -join ', ')"
}

# 3. Build Release + publish self-contained companion & portable ZIP (v0.5.1.0)
Push-Location $repoRoot
try {
    & .\scripts\package-release.ps1 -Version '0.5.1.0'
    if ($LASTEXITCODE -ne 0) { throw 'package-release.ps1 başarısız oldu.' }
}
finally {
    Pop-Location
}

$stagedModule = Join-Path $repoRoot 'dist\staging-v0.5.1.0\Modules\CalradiaAI.GameBridge'
if (-not (Test-Path -LiteralPath (Join-Path $stagedModule 'Companion\CalradiaAI.Companion.exe') -PathType Leaf)) {
    throw "Hazırlanan Companion yürütülebilir dosyası bulunamadı: $stagedModule"
}

# 4. Timestamped backup of existing module (never touches user settings, API keys, or save files)
if (Test-Path -LiteralPath $destModule) {
    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    $backupDir = Join-Path $env:LOCALAPPDATA "CalradiaAI\Backups\Bannerlord\CalradiaAI.GameBridge_$stamp"
    New-Item -ItemType Directory -Path (Split-Path $backupDir -Parent) -Force | Out-Null
    Move-Item -LiteralPath $destModule -Destination $backupDir
    Write-Host "Mevcut modül yedeklendi: $backupDir"
}

# 5. Copy explicit staged files from MANIFEST.json (no wildcards) and verify every file via SHA-256
$manifest = Get-Content -LiteralPath (Join-Path $stagedModule 'MANIFEST.json') -Raw | ConvertFrom-Json
foreach ($entry in $manifest.files) {
    $relWin = $entry.path.Replace('/', '\')
    $srcFile = Join-Path $stagedModule $relWin
    $dstFile = Join-Path $destModule $relWin
    New-Item -ItemType Directory -Path (Split-Path $dstFile -Parent) -Force | Out-Null
    Copy-Item -LiteralPath $srcFile -Destination $dstFile
    $actualHash = (Get-FileHash -LiteralPath $dstFile -Algorithm SHA256).Hash
    if ($actualHash -ne $entry.sha256) {
        throw "SHA-256 doğrulama hatası: $relWin (beklenen=$($entry.sha256), gerçek=$actualHash)"
    }
}
Copy-Item -LiteralPath (Join-Path $stagedModule 'MANIFEST.json') -Destination (Join-Path $destModule 'MANIFEST.json')

Write-Host "CalradiaAI v0.5.1.0 başarıyla kuruldu ve tüm $($manifest.files.Count) dosya SHA-256 ile doğrulandı."
```
