# Loads the current event runner rows into the live world database.
# The connection string is read from standard input so credentials are never written to disk or command lines.
$ErrorActionPreference = 'Stop'
$sql = 'D:\NexusForever\incoming\events.sql'
$tools = 'D:\NexusForever\tools'

if (-not (Test-Path -LiteralPath $sql)) { 'ABORT no events.sql'; exit 2 }
if (Get-Process WildStar64 -ErrorAction SilentlyContinue) { 'ABORT WildStar is running'; exit 2 }
if (Get-Process victory -ErrorAction SilentlyContinue) { 'ABORT victory is running'; exit 2 }
if (@(Get-NetTCPConnection -LocalPort 24000 -State Established -ErrorAction SilentlyContinue).Count -gt 0) {
    'ABORT a player is online'
    exit 2
}

$connectionString = [Console]::In.ReadLine()
$parts = @{}
foreach ($part in $connectionString -split ';') {
    if ($part -match '^\s*([^=]+)=(.*)$') { $parts[$matches[1].Trim().ToLowerInvariant()] = $matches[2] }
}
$user = $parts['user id']
if (-not $user) { $user = $parts['uid'] }
if (-not $user) { $user = $parts['user'] }
$password = $parts['password']
if (-not $password) { $password = $parts['pwd'] }
if (-not $user -or -not $password) { 'ABORT database credentials missing'; exit 2 }

$maria = "$tools\mariadb\bin\mariadb.exe"
$dump = "$tools\mariadb\bin\mariadb-dump.exe"
$env:MYSQL_PWD = $password
$query = @'
SELECT
  (SELECT COUNT(*) FROM public_event_stage WHERE eventId IN (49,245,262,263,264)),
  (SELECT COUNT(*) FROM public_event_objective_unit WHERE objectiveId IN (978,979,980,218,60,61,1020,1021,1022));
'@

'before (stages, units): ' + ((& $maria -h 127.0.0.1 -P 3307 -u $user -N -B -e $query nexus_forever_world) -join ' ')
$backup = "D:\NexusForever\backup\events-before-b18-$(Get-Date -Format yyyyMMdd-HHmmss).sql"
& $dump -h 127.0.0.1 -P 3307 -u $user nexus_forever_world public_event_stage public_event_objective_unit --result-file=$backup
if ($LASTEXITCODE -ne 0) { 'BACKUP FAILED'; exit 1 }
'backup ' + (Get-Item $backup).Length + ' bytes ' + $backup
Get-Content -LiteralPath $sql -Raw | & $maria -h 127.0.0.1 -P 3307 -u $user --default-character-set=utf8mb4 nexus_forever_world
if ($LASTEXITCODE -ne 0) { 'LOAD FAILED'; exit 1 }
'after  (stages, units): ' + ((& $maria -h 127.0.0.1 -P 3307 -u $user -N -B -e $query nexus_forever_world) -join ' ')
'EVENTS-APPLIED'
'RESTART REQUIRED: event runner data is loaded only at world-server startup'
$env:MYSQL_PWD = $null
