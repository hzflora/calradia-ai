# Bu script model dosyalarını indirir; Windows exe paketlerini kendin release sayfalarından seçmelisin.
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot
New-Item -ItemType Directory -Force -Path "models" | Out-Null

function Download-IfMissing($Url, $File) {
    if (Test-Path $File) { Write-Host "Zaten mevcut: $File"; return }
    Write-Host "Indiriliyor: $File"
    Invoke-WebRequest -Uri $Url -OutFile $File
}

Download-IfMissing 'https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-small.bin' 'models/ggml-small.bin'
Download-IfMissing 'https://huggingface.co/rhasspy/piper-voices/resolve/main/tr/tr_TR/dfki/medium/tr_TR-dfki-medium.onnx' 'models/tr_TR-dfki-medium.onnx'
Download-IfMissing 'https://huggingface.co/rhasspy/piper-voices/resolve/main/tr/tr_TR/dfki/medium/tr_TR-dfki-medium.onnx.json' 'models/tr_TR-dfki-medium.onnx.json'
Write-Host 'Modeller indirildi. whisper.cpp ve Piper Windows calistirilabilir dosyalarini da READMEye gore yerlestir.'
