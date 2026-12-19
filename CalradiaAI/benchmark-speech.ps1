# Yerel çevrimdışı Whisper konuşma tanıma kıyaslama aracı (orijinal WAV dosyasını değiştirmez).
# Örnek kullanım:
#   .\benchmark-speech.ps1 -WavPath "$env:LOCALAPPDATA\CalradiaAI\SpeechSamples\sample.wav" -Reference "Vlandiya Öncüsü hangi birliklere yükseltilebilir?"
param(
    [Parameter(Mandatory = $true)]
    [string]$WavPath,
    [string]$Reference = "",
    [string]$VadModel = "",
    [switch]$IncludeGpu
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
$testsDll = Join-Path $repoRoot 'CalradiaAI.Tests\bin\Release\net8.0-windows\CalradiaAI.Tests.dll'

if (-not (Test-Path -LiteralPath $testsDll)) {
    Write-Host "CalradiaAI.Tests Release derleniyor..."
    dotnet build (Join-Path $repoRoot 'CalradiaAI.Tests\CalradiaAI.Tests.csproj') -c Release
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

$cliArgs = @($testsDll, '--speech-benchmark', '--wav', $WavPath)
if (-not [string]::IsNullOrWhiteSpace($Reference)) {
    $cliArgs += @('--reference', $Reference)
}
if (-not [string]::IsNullOrWhiteSpace($VadModel)) {
    $cliArgs += @('--vad-model', $VadModel)
}
if ($IncludeGpu) {
    $cliArgs += '--include-gpu'
}

[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
dotnet @cliArgs
exit $LASTEXITCODE
