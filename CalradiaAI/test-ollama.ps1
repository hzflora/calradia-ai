$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$settingsPath = if (Test-Path -LiteralPath '.\settings.json') { '.\settings.json' } else { '.\settings.example.json' }
$settings = Get-Content -Raw -Encoding UTF8 $settingsPath | ConvertFrom-Json
$model = $settings.OllamaModel
$base = $settings.OllamaUrl.TrimEnd('/')
if ($base -ne 'http://127.0.0.1:11434') { throw 'Yalnızca yerel Ollama adresi kullanılabilir: http://127.0.0.1:11434' }
Write-Host "Ollama kontrolu: $base / $model"
$models = Invoke-RestMethod -Uri "$base/api/tags" -Method Get -TimeoutSec 12
if (-not ($models.models | Where-Object { $_.name -eq $model })) {
    throw "Model bulunamadi: $model. Komut: ollama pull $model"
}
$body = @{
    model = $model
    messages = @(
        @{ role = 'system'; content = 'Yalnızca kısa bir Türkçe yanıt ver.' },
        @{ role = 'user'; content = 'İki artı iki kaç eder? Yalnızca sayıyı yaz.' }
    )
    think = $false
    stream = $false
    keep_alive = '0'
    options = @{ temperature = $settings.OllamaTemperature; num_predict = $settings.OllamaMaxOutputTokens }
} | ConvertTo-Json -Depth 10
$utf8 = [System.Text.Encoding]::UTF8.GetBytes($body)
$timeout = [Math]::Min(300, [Math]::Max(15, [int]$settings.OllamaTimeoutSeconds))
$response = Invoke-RestMethod -Uri "$base/api/chat" -Method Post -ContentType 'application/json; charset=utf-8' -Body $utf8 -TimeoutSec $timeout
if ([string]::IsNullOrWhiteSpace($response.message.content)) { throw 'Model boş yanıt döndürdü.' }
Write-Host '--- Model cevabi ---'
Write-Host $response.message.content
Write-Host '--- Sonuc ---'
Write-Host "done_reason: $($response.done_reason)"
