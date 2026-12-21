[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)]
    [string]$GameDirectory
)

$ErrorActionPreference = 'Stop'
$gameRoot = (Resolve-Path -LiteralPath $GameDirectory).Path
$modules = Join-Path $gameRoot 'Modules'
$nativeManifest = Join-Path $modules 'Native\SubModule.xml'
$packageInfo = Join-Path $gameRoot 'package_info.txt'
$clientDll = Join-Path $gameRoot 'bin\Win64_Shipping_Client\TaleWorlds.MountAndBlade.dll'

if (-not (Test-Path -LiteralPath $nativeManifest -PathType Leaf) -or
    -not (Test-Path -LiteralPath $packageInfo -PathType Leaf) -or
    -not (Test-Path -LiteralPath $clientDll -PathType Leaf)) {
    throw 'GameDirectory geçerli bir Bannerlord oyun kökü olmalı.'
}

$native = [xml](Get-Content -LiteralPath $nativeManifest -Raw)
if ($native.Module.Id.value -ne 'Native' -or $native.Module.Version.value -ne 'v1.4.8' -or
    (Get-Content -LiteralPath $packageInfo -Raw) -notmatch '(?m)^Compile Changeset:\s*119303\s*$') {
    throw 'Bu CalradiaAI kurulumu Bannerlord v1.4.8.119303 gerektirir.'
}

$modulesDirectory = Get-Item -LiteralPath $modules
if ($modulesDirectory.Attributes -band [System.IO.FileAttributes]::ReparsePoint) {
    throw 'Yönlendirilmiş Modules dizinine kurulum yapılmadı.'
}

$manifest = Join-Path $PSScriptRoot 'SubModule.xml'
$guiRoot = Join-Path $PSScriptRoot 'GUI'
$overlayPrefab = Join-Path $guiRoot 'Prefabs\CalradiaAIAdvisorOverlay.xml'
$floatingButtonPrefab = Join-Path $guiRoot 'Prefabs\CalradiaAIFloatingButton.xml'
$voiceHudPrefab = Join-Path $guiRoot 'Prefabs\CalradiaAIVoiceHud.xml'
$settingsPrefab = Join-Path $guiRoot 'Prefabs\CalradiaAISettingsOverlay.xml'
$overlayBrushes = Join-Path $guiRoot 'Brushes\CalradiaAIAdvisorBrushes.xml'
$releaseDir = Join-Path $PSScriptRoot 'bin\Release\netstandard2.0'
$assembly = Join-Path $releaseDir 'CalradiaAI.GameBridge.dll'
$contractsAssembly = Join-Path $releaseDir 'CalradiaAI.Contracts.dll'
$destination = Join-Path $modulesDirectory.FullName 'CalradiaAI.GameBridge'

if (-not (Test-Path -LiteralPath $manifest -PathType Leaf) -or
    -not (Test-Path -LiteralPath $assembly -PathType Leaf)) {
    throw 'Önce CalradiaAI.GameBridge projesini Release yapılandırmasında derle.'
}

if (-not (Test-Path -LiteralPath $contractsAssembly -PathType Leaf)) {
    throw "Eksik bağımlılık: $contractsAssembly. Önce CalradiaAI.GameBridge projesini Release yapılandırmasında derle."
}

foreach ($guiAsset in @($overlayPrefab, $floatingButtonPrefab, $voiceHudPrefab, $settingsPrefab, $overlayBrushes)) {
    if (-not (Test-Path -LiteralPath $guiAsset -PathType Leaf)) {
        throw "Eksik Gauntlet GUI varlığı: $guiAsset"
    }
}

if (Test-Path -LiteralPath $destination) {
    throw "Hedef zaten var: $destination. Kurulum mevcut dosyaların üzerine yazmaz."
}

if ($PSCmdlet.ShouldProcess($destination, 'CalradiaAI v0.5.1.0 (GameBridge DLL, Contracts DLL, SubModule.xml ve Gauntlet GUI dosyaları) kur')) {
    $dllDirectory = Join-Path $destination 'bin\Win64_Shipping_Client'
    $destPrefabs = Join-Path $destination 'GUI\Prefabs'
    $destBrushes = Join-Path $destination 'GUI\Brushes'
    New-Item -ItemType Directory -Path $dllDirectory | Out-Null
    New-Item -ItemType Directory -Path $destPrefabs -Force | Out-Null
    New-Item -ItemType Directory -Path $destBrushes -Force | Out-Null
    Copy-Item -LiteralPath $assembly -Destination $dllDirectory
    Copy-Item -LiteralPath $contractsAssembly -Destination $dllDirectory
    Copy-Item -LiteralPath $manifest -Destination $destination
    Copy-Item -LiteralPath $overlayPrefab -Destination $destPrefabs
    Copy-Item -LiteralPath $floatingButtonPrefab -Destination $destPrefabs
    Copy-Item -LiteralPath $voiceHudPrefab -Destination $destPrefabs
    Copy-Item -LiteralPath $settingsPrefab -Destination $destPrefabs
    Copy-Item -LiteralPath $overlayBrushes -Destination $destBrushes
}
