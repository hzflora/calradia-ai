param(
    [ValidateSet('sequence', 'invalid', 'stale', 'disconnect')]
    [string]$Mode = 'sequence',

    [string]$BaseUrl = 'http://127.0.0.1:5187',

    [int]$DelaySeconds = 2,

    [switch]$Backdated
)

$ErrorActionPreference = 'Stop'

$normalizedBase = $BaseUrl.TrimEnd('/')
if ($normalizedBase -notmatch '^http://(127\.0\.0\.1|localhost):\d+$') {
    throw "Yalnızca yerel loopback adresi desteklenir (ör. http://127.0.0.1:5187). Verilen: $BaseUrl"
}

function Send-RawSnapshot {
    param(
        [string]$JsonBody,
        [string]$Label
    )

    $bytes = [System.Text.Encoding]::UTF8.GetBytes($JsonBody)
    try {
        $response = Invoke-RestMethod -Uri "$normalizedBase/api/snapshots" -Method Post -ContentType 'application/json; charset=utf-8' -Body $bytes -TimeoutSec 5
        Write-Host "[KABUL] $Label -> durum=$($response.connectionStatus) | kaynak=$($response.snapshot.source) | altın=$($response.snapshot.gold) | birlik=$($response.snapshot.troopCount)" -ForegroundColor Green
        return $response
    }
    catch {
        $statusCode = $null
        if ($_.Exception.Response -and $_.Exception.Response.StatusCode) {
            $statusCode = [int]$_.Exception.Response.StatusCode
        }
        Write-Host "[RED]   $Label -> HTTP $statusCode" -ForegroundColor Yellow
        return $null
    }
}

function New-DemoSnapshotJson {
    param(
        [string]$SessionId,
        [string]$GameState = 'campaign',
        [object]$PlayerName = 'Ayla',
        [object]$ClanName = 'Bozkır',
        [object]$Culture = $null,
        [object]$Gold = 0,
        [object]$TroopCount = 0,
        [int]$OffsetSeconds = 0
    )

    $timestamp = [DateTimeOffset]::UtcNow.AddSeconds($OffsetSeconds).ToString('O')
    $payload = [ordered]@{
        schemaVersion = 1
        sessionId     = $SessionId
        capturedAtUtc = $timestamp
        source        = 'demo'
        gameState     = $GameState
        playerName    = $PlayerName
        clanName      = $ClanName
        culture       = $Culture
        gold          = $Gold
        troopCount    = $TroopCount
    }
    return ($payload | ConvertTo-Json -Depth 4 -Compress)
}

Write-Host "CalradiaAI Sentetik Demo Yayıncısı (yalnızca demo verisi) -> $normalizedBase | Mod: $Mode" -ForegroundColor Cyan

switch ($Mode) {
    'sequence' {
        $sessionId = "demo-" + [DateTimeOffset]::UtcNow.ToString('yyyyMMdd-HHmmss')
        $steps = @(
            @{ Label = '1/5 Başlangıç (gerçek sıfır altın ve birlik, kültür yok)'; Player = 'Ayla'; Clan = 'Bozkır'; Culture = $null; Gold = 0; Troops = 0 },
            @{ Label = '2/5 İlk asker toplama (kültür eklendi)';                   Player = 'Ayla'; Clan = 'Bozkır'; Culture = 'Khuzaits'; Gold = 1250; Troops = 18 },
            @{ Label = '3/5 Turnuva kazancı';                                      Player = 'Ayla'; Clan = 'Bozkır'; Culture = 'Khuzaits'; Gold = 4850; Troops = 34 },
            @{ Label = '4/5 Kuşatma hazırlığı';                                    Player = 'Ayla'; Clan = 'Bozkır'; Culture = 'Khuzaits'; Gold = 12400; Troops = 76 },
            @{ Label = '5/5 Savaş sonrası (eksik klan = null testi)';              Player = 'Ayla'; Clan = $null;    Culture = 'Khuzaits'; Gold = 9180; Troops = 52 }
        )

        foreach ($step in $steps) {
            $json = New-DemoSnapshotJson `
                -SessionId $sessionId `
                -PlayerName $step.Player `
                -ClanName $step.Clan `
                -Culture $step.Culture `
                -Gold $step.Gold `
                -TroopCount $step.Troops
            Send-RawSnapshot -JsonBody $json -Label $step.Label | Out-Null
            Start-Sleep -Seconds $DelaySeconds
        }
    }

    'invalid' {
        $sessionId = "demo-invalid-test"
        $baseline = New-DemoSnapshotJson -SessionId $sessionId -PlayerName 'Ayla' -ClanName 'Bozkır' -Gold 2500 -TroopCount 40
        Send-RawSnapshot -JsonBody $baseline -Label 'Geçerli temel demo snapshot' | Out-Null

        $badCases = @(
            @{ Label = 'Desteklenmeyen schemaVersion=99'; Body = '{"schemaVersion":99,"sessionId":"demo-1","capturedAtUtc":"' + [DateTimeOffset]::UtcNow.ToString('O') + '","source":"demo","gameState":"campaign","gold":10,"troopCount":5}' },
            @{ Label = 'Negatif altın (-50)';             Body = (New-DemoSnapshotJson -SessionId $sessionId -Gold -50 -TroopCount 10) },
            @{ Label = 'Negatif birlik (-3)';             Body = (New-DemoSnapshotJson -SessionId $sessionId -Gold 100 -TroopCount -3) },
            @{ Label = 'Bilinmeyen source=live';          Body = '{"schemaVersion":1,"sessionId":"demo-1","capturedAtUtc":"' + [DateTimeOffset]::UtcNow.ToString('O') + '","source":"live","gameState":"campaign","gold":10,"troopCount":5}' },
            @{ Label = 'Bilinmeyen alan (unexpected)';    Body = '{"schemaVersion":1,"sessionId":"demo-1","capturedAtUtc":"' + [DateTimeOffset]::UtcNow.ToString('O') + '","source":"demo","gameState":"campaign","unexpected":true}' },
            @{ Label = 'Bozuk JSON';                      Body = '{"schemaVersion":1, bozuk' },
            @{ Label = '16 KiB sınırını aşan gövde';      Body = '{"schemaVersion":1,"sessionId":"demo-big","capturedAtUtc":"' + [DateTimeOffset]::UtcNow.ToString('O') + '","source":"demo","gameState":"campaign","playerName":"' + ('A' * 17000) + '"}' }
        )

        foreach ($case in $badCases) {
            Send-RawSnapshot -JsonBody $case.Body -Label $case.Label | Out-Null
        }

        $latest = Invoke-RestMethod -Uri "$normalizedBase/api/snapshot/latest" -Method Get -TimeoutSec 5
        Write-Host "Son geçerli durum korundu: durum=$($latest.connectionStatus) | altın=$($latest.snapshot.gold) | birlik=$($latest.snapshot.troopCount)" -ForegroundColor Cyan
    }

    'stale' {
        $sessionId = "demo-stale-test"
        if ($Backdated) {
            $staleJson = New-DemoSnapshotJson -SessionId $sessionId -PlayerName 'Ayla' -ClanName 'Bozkır' -Gold 3100 -TroopCount 28 -OffsetSeconds -15
            Send-RawSnapshot -JsonBody $staleJson -Label '15 sn geriye tarihli demo snapshot' | Out-Null
        }
        else {
            $freshJson = New-DemoSnapshotJson -SessionId $sessionId -PlayerName 'Ayla' -ClanName 'Bozkır' -Gold 3100 -TroopCount 28
            Send-RawSnapshot -JsonBody $freshJson -Label 'Güncel demo snapshot (11 sn bekleniyor)' | Out-Null
            Write-Host '10 saniyelik güncellik eşiğinin aşılması bekleniyor (11 sn)...' -ForegroundColor Cyan
            Start-Sleep -Seconds 11
        }

        $latest = Invoke-RestMethod -Uri "$normalizedBase/api/snapshot/latest" -Method Get -TimeoutSec 5
        Write-Host "Son durum: connectionStatus=$($latest.connectionStatus) | statusLabel=$($latest.statusLabel) | isStale=$($latest.isStale)" -ForegroundColor Cyan
    }

    'disconnect' {
        $json = New-DemoSnapshotJson -SessionId 'demo-ended' -GameState 'disconnected' -PlayerName $null -ClanName $null -Culture $null -Gold $null -TroopCount $null
        Send-RawSnapshot -JsonBody $json -Label 'Oturum sonlandırma (disconnected)' | Out-Null
    }
}
