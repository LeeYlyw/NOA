# Protocol smoke for the four role slots and newly added server-side skills.
param([string]$ServerExe = (Join-Path $PSScriptRoot 'GameServer.exe'))
$ErrorActionPreference = 'Stop'
$testPort = if ($env:NOA_TEST_PORT) { [int]$env:NOA_TEST_PORT } else { 7777 }
$env:NOA_SERVER_PORT = [string]$testPort
$env:NOA_BIND_LOOPBACK = '1'
$env:NOA_JOIN_CODE = 'NOATEST2'
$testServer = if ($env:NOA_TEST_SERVER) { $env:NOA_TEST_SERVER } else { Join-Path $PSScriptRoot 'GameServer.exe' }
if (Get-NetTCPConnection -LocalPort $testPort -State Listen -ErrorAction SilentlyContinue) {
    throw 'Port 7777 is in use; existing server preserved.'
}
function Send-Packet($peer, [string]$line) {
    $bytes = [Text.Encoding]::ASCII.GetBytes($line + "`n")
    $peer.Client.GetStream().Write($bytes, 0, $bytes.Length)
}
function Wait-Packet($peer, [string]$pattern) {
    $deadline = [DateTime]::UtcNow.AddSeconds(10)
    while ([DateTime]::UtcNow -lt $deadline) {
        while ($peer.Buffer.Contains("`n")) {
            $end = $peer.Buffer.IndexOf("`n")
            $line = $peer.Buffer.Substring(0, $end).Trim()
            $peer.Buffer = $peer.Buffer.Substring($end + 1)
            if ($line -eq 'S_HELLO_REQUIRED|14') { Send-Packet $peer 'C_HELLO|14|NOATEST2' }
            if ($line -match $pattern) { return $line }
        }
        $stream = $peer.Client.GetStream()
        if (!$stream.DataAvailable) { Start-Sleep -Milliseconds 10; continue }
        $bytes = [byte[]]::new(8192)
        $length = $stream.Read($bytes, 0, $bytes.Length)
        if ($length -eq 0) { throw 'Unexpected disconnect' }
        $peer.Buffer += [Text.Encoding]::ASCII.GetString($bytes, 0, $length)
    }
    throw "Timed out waiting for $pattern"
}
$server = Start-Process -FilePath $(if($env:NOA_TEST_SERVER){$testServer}else{$ServerExe}) -WindowStyle Hidden -PassThru `
    -RedirectStandardOutput (Join-Path $env:TEMP 'noa-abilities-server.log') `
    -RedirectStandardError (Join-Path $env:TEMP 'noa-abilities-error.log')
$peers = @()
try {
    Start-Sleep -Milliseconds 700
    for ($id = 1; $id -le 4; $id++) {
        $client = [Net.Sockets.TcpClient]::new()
        $client.Connect('127.0.0.1', $testPort)
        $peer = [pscustomobject]@{ Client = $client; Buffer = '' }
        $peers += $peer
        $null = Wait-Packet $peer '^LOBBY\|'
        Send-Packet $peer "C_ROLE|$($id - 1)"
        Send-Packet $peer 'C_READY|1'
    }
    Start-Sleep -Milliseconds 200
    Send-Packet $peers[0] 'C_START'
    $tokens = @()
    foreach ($peer in $peers) {
        $tokens += (Wait-Packet $peer '^S_SESSION\|').Split('|')[1]
        $seed = (Wait-Packet $peer '^START\|').Split('|')[1]
    }
    $edges = [int[]]::new(25)
    for ($z = 0; $z -lt 5; $z++) { for ($x = 0; $x -lt 5; $x++) {
        $index = $z * 5 + $x
        if ($x -lt 4) { $edges[$index] = $edges[$index] -bor 1; $edges[$index + 1] = $edges[$index + 1] -bor 2 }
        if ($z -lt 4) { $edges[$index] = $edges[$index] -bor 4; $edges[$index + 5] = $edges[$index + 5] -bor 8 }
    } }
    $mask = -join ($edges | ForEach-Object { $_.ToString('X') })
    $spawns = '0|0|4|8|0|4|4|0|8|4|0|0|8|0|8|0|0|8'
    for ($id = 1; $id -le 4; $id++) {
        $peer = $peers[$id - 1]
        Send-Packet $peer "C_NAV_BEGIN|$id|$seed|5|5|0|0|2|4|4|1|$spawns"
        for ($item = 1; $item -le 3; $item++) { Send-Packet $peer "C_NAV_ITEM|$id|$item|Clue|1|0.85|1" }
        Send-Packet $peer "C_NAV_CHUNK|$id|0|$mask"
        Send-Packet $peer "C_NAV_PROP|$id|ExitDoor|1|0|1|0|1"
        Send-Packet $peer "C_NAV_END|$id"
    }
    foreach ($peer in $peers) { $null = Wait-Packet $peer '^S_NAV_READY$' }

    # Explorer response must be a well-formed denial before the two-minute unlock.
    Send-Packet $peers[1] 'MOVE|2|4|0|4|0|0|0|0|1|0|75.0'
    $move = Wait-Packet $peers[0] '^MOVE\|2\|'
    if ($move.Split('|').Count -ne 12 -or !$move.EndsWith('|75.0')) {
        throw "Stamina extension was not relayed intact: $move"
    }
    Send-Packet $peers[1] 'C_FUSE_VISION|2'
    $vision = Wait-Packet $peers[1] '^S_FUSE_VISION\|'
    if ($vision.Split('|').Count -ne 7 -or $vision -notmatch '^S_FUSE_VISION\|0\|0\|') {
        throw "Explorer early-use response is invalid: $vision"
    }

    Send-Packet $peers[3] 'MOVE|4|0|0|3|0|0|0|0|1|0|100.0'
    Send-Packet $peers[3] 'C_RUNNER_TAUNT|4'
    $taunt = Wait-Packet $peers[3] '^S_RUNNER_TAUNT\|'
    if ($taunt.Split('|').Count -ne 4 -or $taunt -notmatch '^S_RUNNER_TAUNT\|1\|') {
        throw "Runner taunt was not accepted near a monster: $taunt"
    }
    Send-Packet $peers[3] 'C_RUNNER_TAUNT|4'
    $cooldown = Wait-Packet $peers[3] '^S_RUNNER_TAUNT\|'
    if ($cooldown -notmatch '^S_RUNNER_TAUNT\|0\|') {
        throw "Runner cooldown did not reject a repeat: $cooldown"
    }

    $peers[3].Client.Close()
    $null = Wait-Packet $peers[0] '^S_CONNECTION\|4\|0$'
    $client = [Net.Sockets.TcpClient]::new()
    $client.Connect('127.0.0.1', $testPort)
    $peers[3] = [pscustomobject]@{ Client = $client; Buffer = '' }
    $null = Wait-Packet $peers[3] '^S_RESUME_REQUIRED\|14$'
    Send-Packet $peers[3] "C_RESUME|$($tokens[3])|14"
    $null = Wait-Packet $peers[3] '^S_RESUME_ACCEPTED'
    $null = Wait-Packet $peers[3] '^START\|'
    Send-Packet $peers[3] 'C_RESUME_READY'
    $null = Wait-Packet $peers[3] '^S_SNAPSHOT_BEGIN$'
    $restoredTaunt = Wait-Packet $peers[3] '^S_RUNNER_TAUNT\|2\|'
    if ([double]($restoredTaunt.Split('|')[2]) -le 0) {
        throw "Runner cooldown was not restored: $restoredTaunt"
    }
    $null = Wait-Packet $peers[3] '^S_SNAPSHOT_END$'
    Send-Packet $peers[3] 'C_RESUME_ACK'
    $null = Wait-Packet $peers[3] '^S_RESUME_COMPLETE$'

    Send-Packet $peers[0] 'MOVE|1|0|0|7|0|0|0|0|1|0|100.0'
    $null = Wait-Packet $peers[0] '^S_PLAYER_DAMAGE\|1\|'
    Send-Packet $peers[2] 'MOVE|3|0|0|7|0|0|0|0|1|0|100.0'
    Send-Packet $peers[2] 'C_PLAYER_HEAL|3'
    $heal = Wait-Packet $peers[2] '^S_PLAYER_HEAL_RESULT\|3\|'
    if ($heal -ne 'S_PLAYER_HEAL_RESULT|3|1') {
        throw "Healer cast did not heal the damaged teammate: $heal"
    }
    Send-Packet $peers[2] 'C_PLAYER_HEAL|3'
    $repeat = Wait-Packet $peers[2] '^S_PLAYER_HEAL_RESULT\|3\|'
    if ($repeat -ne 'S_PLAYER_HEAL_RESULT|3|0') {
        throw "Healer cooldown did not reject a repeat: $repeat"
    }
    Write-Output 'PASS: stamina relay, explorer early-use response, runner taunt/cooldown/reconnect, healer cast/cooldown'
} finally {
    foreach ($peer in $peers) { if ($peer -and $peer.Client) { $peer.Client.Close() } }
    if (!$server.HasExited) { Stop-Process -Id $server.Id }
}
