# Run after BuildServer.ps1. The three corridor records are role-gated bonuses.
$ErrorActionPreference = 'Stop'
$testPort = if ($env:NOA_TEST_PORT) { [int]$env:NOA_TEST_PORT } else { 7777 }
$env:NOA_SERVER_PORT = [string]$testPort
$env:NOA_BIND_LOOPBACK = '1'
$env:NOA_JOIN_CODE = 'NOATEST2'
$testServer = if ($env:NOA_TEST_SERVER) { $env:NOA_TEST_SERVER } else { Join-Path $PSScriptRoot 'GameServer.exe' }
if (Get-NetTCPConnection -LocalPort $testPort -State Listen -ErrorAction SilentlyContinue) { throw 'Port 7777 is occupied.' }
function Send-Packet($peer, $line) {
    $bytes = [Text.Encoding]::ASCII.GetBytes($line + "`n")
    $peer.Client.GetStream().Write($bytes, 0, $bytes.Length)
}
function Wait-Packet($peer, $pattern) {
    $deadline = [DateTime]::UtcNow.AddSeconds(8)
    $seen = @()
    while ([DateTime]::UtcNow -lt $deadline) {
        while ($peer.Buffer.Contains("`n")) {
            $end = $peer.Buffer.IndexOf("`n")
            $line = $peer.Buffer.Substring(0, $end).Trim()
            $peer.Buffer = $peer.Buffer.Substring($end + 1)
            if ($line -eq 'S_HELLO_REQUIRED|15') { Send-Packet $peer 'C_HELLO|15|NOATEST2' }
            if ($line -match $pattern) { return $line }
            $seen += $line
        }
        $stream = $peer.Client.GetStream()
        if (!$stream.DataAvailable) { Start-Sleep -Milliseconds 10; continue }
        $bytes = [byte[]]::new(8192)
        $length = $stream.Read($bytes, 0, $bytes.Length)
        if ($length -eq 0) { throw 'Unexpected disconnect' }
        $peer.Buffer += [Text.Encoding]::ASCII.GetString($bytes, 0, $length)
    }
    throw "Timed out waiting for $pattern; seen: $($seen | Select-Object -First 5)"
}
$server = Start-Process $testServer -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $PSScriptRoot 'optional-clue-check.log') -RedirectStandardError (Join-Path $PSScriptRoot 'optional-clue-check-error.log')
$peers = @()
try {
    Start-Sleep -Milliseconds 700
    for ($id = 1; $id -le 2; $id++) {
        $client = [Net.Sockets.TcpClient]::new(); $client.Connect('127.0.0.1', $testPort)
        $peer = [pscustomobject]@{ Client = $client; Buffer = '' }; $peers += $peer
        $null = Wait-Packet $peer '^LOBBY\|'
        Send-Packet $peer "C_ROLE|$($id - 1)"
        Send-Packet $peer 'C_READY|1'
    }
    Start-Sleep -Milliseconds 200
    Send-Packet $peers[0] 'C_START'
    foreach ($peer in $peers) { $start = Wait-Packet $peer '^START\|' }
    $seed = $start.Split('|')[1]
    $edges = [int[]]::new(25)
    for ($z = 0; $z -lt 5; $z++) { for ($x = 0; $x -lt 5; $x++) {
        $i = $z * 5 + $x
        if ($x -lt 4) { $edges[$i] = $edges[$i] -bor 1; $edges[$i+1] = $edges[$i+1] -bor 2 }
        if ($z -lt 4) { $edges[$i] = $edges[$i] -bor 4; $edges[$i+5] = $edges[$i+5] -bor 8 }
    } }
    $edges[5] = $edges[5] -band (-bnot 4); $edges[10] = $edges[10] -band (-bnot 8)
    $mask = -join ($edges | ForEach-Object { $_.ToString('X') })
    for ($id = 1; $id -le 2; $id++) {
        $peer = $peers[$id-1]
        Send-Packet $peer "C_NAV_BEGIN|$id|$seed|5|5|0|0|2|4|4|1|0|0|4|0|0|4"
        Send-Packet $peer "C_NAV_PAD|$id|1|1|0|1"
        Send-Packet $peer "C_NAV_PAD|$id|2|3|0|1"
        for ($item = 1; $item -le 3; $item++) { Send-Packet $peer "C_NAV_ITEM|$id|$item|Clue|1|0.85|1" }
        for ($item = 5; $item -le 7; $item++) { Send-Packet $peer "C_NAV_ITEM|$id|$item|Clue|1|0.85|1" }
        Send-Packet $peer "C_NAV_CHUNK|$id|0|$mask"
        Send-Packet $peer "C_NAV_PROP|$id|ExitDoor|1|0|1|0|1"
        Send-Packet $peer "C_NAV_END|$id"
    }
    foreach ($peer in $peers) { $null = Wait-Packet $peer '^S_NAV_READY$' }
    Send-Packet $peers[0] 'MOVE|1|1|0|1|0|0|0|0|1|0'
    Send-Packet $peers[1] 'MOVE|2|1|0|1|0|0|0|0|1|0'
    $null = Wait-Packet $peers[1] '^MOVE\|1\|'
    Send-Packet $peers[1] 'C_ITEM_PICKUP|2|5|Clue'
    $null = Wait-Packet $peers[1] '^S_ITEM_PICKUP_DENIED\|5(?:\|.*)?$'
    Send-Packet $peers[0] 'C_ITEM_PICKUP|1|5|Clue'
    $null = Wait-Packet $peers[0] '^S_ITEM_PICKUP\|5\|1\|Clue\|0$'
    Send-Packet $peers[0] 'C_ITEM_PICKUP|1|6|Clue'
    $null = Wait-Packet $peers[0] '^S_ITEM_PICKUP\|6\|1\|Clue\|0$'
    Send-Packet $peers[1] 'C_ITEM_PICKUP|2|7|Clue'
    $null = Wait-Packet $peers[1] '^S_ITEM_PICKUP_DENIED\|7(?:\|.*)?$'
    Send-Packet $peers[0] 'C_ITEM_PICKUP|1|7|Clue'
    $null = Wait-Packet $peers[0] '^S_ITEM_PICKUP\|7\|1\|Clue\|0$'
    Write-Output 'PASS: other role denied; detector collected all three optional clues; required clue count remained zero.'
} finally {
    foreach ($peer in $peers) { $peer.Client.Close() }
    if (!$server.HasExited) { Stop-Process -Id $server.Id }
}
