# Bu script model dosyalarını indirir; Windows exe paketlerini kendin release sayfalarından seçmelisin.
# İsteğe bağlı aday Whisper modeli (ggml-large-v3-turbo-q5_0.bin, sabit commit + SHA256 doğrulamalı):
#   .\download-models.ps1 -IncludeLargeV3Turbo
param(
    [switch]$IncludeLargeV3Turbo
)

$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot
New-Item -ItemType Directory -Force -Path "models" | Out-Null

function Download-IfMissing($Url, $File) {
    if (Test-Path $File) { Write-Host "Zaten mevcut: $File"; return }
    Write-Host "Indiriliyor: $File"
    Invoke-WebRequest -Uri $Url -OutFile $File
}

function Download-PinnedVerified($Url, $File, [long]$ExpectedSize, [string]$ExpectedSha256) {
    if (Test-Path $File) {
        $existingSize = (Get-Item -LiteralPath $File).Length
        $existingHash = (Get-FileHash -LiteralPath $File -Algorithm SHA256).Hash
        if ($existingSize -eq $ExpectedSize -and $existingHash -ieq $ExpectedSha256) {
            Write-Host "Zaten mevcut ve dogrulandi: $File ($existingSize bayt, SHA256=$existingHash)"
            return
        }
        throw "Mevcut dosya beklenen boyut veya SHA256 ile eslesmedi: $File (boyut=$existingSize, beklenen=$ExpectedSize, SHA256=$existingHash)"
    }

    $tmp = "$File.tmp"
    if (Test-Path $tmp) { Remove-Item -LiteralPath $tmp -Force }
    Write-Host "Sabit surumden indiriliyor: $File"
    try {
        Invoke-WebRequest -Uri $Url -OutFile $tmp
        $actualSize = (Get-Item -LiteralPath $tmp).Length
        $actualHash = (Get-FileHash -LiteralPath $tmp -Algorithm SHA256).Hash
        if ($actualSize -ne $ExpectedSize) {
            throw "Indirilen dosya boyutu uyusmadi: $actualSize != $ExpectedSize"
        }
        if ($actualHash -ine $ExpectedSha256) {
            throw "Indirilen dosya SHA256 uyusmadi: $actualHash != $ExpectedSha256"
        }
        Move-Item -LiteralPath $tmp -Destination $File
        Write-Host "Dogrulandi ve kaydedildi: $File ($actualSize bayt, SHA256=$actualHash)"
    }
    catch {
        if (Test-Path $tmp) { Remove-Item -LiteralPath $tmp -Force }
        throw
    }
}

Download-IfMissing 'https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-small.bin' 'models/ggml-small.bin'
Download-IfMissing 'https://huggingface.co/rhasspy/piper-voices/resolve/main/tr/tr_TR/dfki/medium/tr_TR-dfki-medium.onnx' 'models/tr_TR-dfki-medium.onnx'
Download-IfMissing 'https://huggingface.co/rhasspy/piper-voices/resolve/main/tr/tr_TR/dfki/medium/tr_TR-dfki-medium.onnx.json' 'models/tr_TR-dfki-medium.onnx.json'

if ($IncludeLargeV3Turbo) {
    Download-PinnedVerified `
        -Url 'https://huggingface.co/ggerganov/whisper.cpp/resolve/0b364b566045a405be7225ee1e415a073e04da77/ggml-large-v3-turbo-q5_0.bin' `
        -File 'models/ggml-large-v3-turbo-q5_0.bin' `
        -ExpectedSize 574041195 `
        -ExpectedSha256 '394221709cd5ad1f40c46e6031ca61bce88931e6e088c188294c6d5a55ffa7e2'
}

Write-Host 'Modeller hazir. whisper.cpp ve Piper Windows calistirilabilir dosyalarini da READMEye gore yerlestir.'
