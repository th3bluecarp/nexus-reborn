# Restart the NexusForever services after loading startup-only world data.
$ErrorActionPreference = 'Stop'
if (Get-Process WildStar64 -ErrorAction SilentlyContinue) { 'ABORT WildStar is running'; exit 2 }
if (Get-Process victory -ErrorAction SilentlyContinue) { 'ABORT victory is running'; exit 2 }
if (@(Get-NetTCPConnection -LocalPort 24000 -State Established -ErrorAction SilentlyContinue).Count -gt 0) {
    'ABORT a player is online'
    exit 2
}

$deployingFlag = 'D:\NexusForever\bot\deploying.flag'
New-Item -ItemType File -Force $deployingFlag | Out-Null
try {
$sourceRoot = if (Test-Path 'D:\NexusForever\active-source.txt') {
    (Get-Content 'D:\NexusForever\active-source.txt' -Raw).Trim()
} else {
    'D:\NexusForever\NexusForever\Source'
}
$worldBin = "$sourceRoot\NexusForever.WorldServer\bin\Release\net10.0"
$worldPids = @(Get-CimInstance Win32_Process -Filter "Name='dotnet.exe'" |
    Where-Object { $_.CommandLine -match 'NexusForever\.WorldServer\.dll' } |
    ForEach-Object { $_.ProcessId })
if ($worldPids.Count -gt 0 -and (Test-Path $worldBin)) {
    New-Item -ItemType File -Force "$worldBin\shutdown.request" | Out-Null
    $gone = $false
    for ($i = 1; $i -le 40; $i++) {
        Start-Sleep 3
        if (-not (Get-Process -Id $worldPids -ErrorAction SilentlyContinue)) { $gone = $true; break }
    }
    if ($gone) { "world server stopped gracefully after $($i * 3) s" }
    else {
        Remove-Item "$worldBin\shutdown.request" -Force -ErrorAction SilentlyContinue
        'ABORT world server did not stop gracefully'
        exit 1
    }
}

& D:\NexusForever\Stop-Server.ps1 | Select-Object -Last 1
Start-Service NexusForeverDB
Start-Service NexusForeverMQ
$mq = $false
for ($i = 0; $i -lt 120; $i++) {
    if (Get-NetTCPConnection -State Listen -LocalPort 5672 -ErrorAction SilentlyContinue) { $mq = $true; break }
    Start-Sleep 5
}
"rabbitmq listening $mq after $($i * 5)s"
if (-not $mq) { exit 1 }
& D:\NexusForever\Start-Server.ps1 -Headless | Select-Object -Last 3
for ($i = 0; $i -lt 36; $i++) {
    if (Get-NetTCPConnection -State Listen -LocalPort 24000 -ErrorAction SilentlyContinue) { break }
    Start-Sleep 5
}
$listening = [bool](Get-NetTCPConnection -State Listen -LocalPort 24000 -ErrorAction SilentlyContinue)
"world listening: $listening"
foreach ($log in Get-ChildItem D:\NexusForever\logs\*.log | Where-Object { $_.Name -notmatch 'prev|premerge|mapgen' }) {
    "$($log.Name): $(@(Get-Content $log.FullName | Select-String '\[ERROR\]|\[FATAL\]|Unhandled exception').Count) errors"
}
"processes: " + @(Get-CimInstance Win32_Process -Filter "Name='dotnet.exe'" |
    Where-Object { $_.CommandLine -match 'NexusForever\.[A-Za-z.]+\.dll' -and $_.CommandLine -notmatch 'MSBuild|VBCSCompiler' }).Count
if (-not $listening) { exit 1 }
} finally {
    Remove-Item -Force $deployingFlag -ErrorAction SilentlyContinue
}
