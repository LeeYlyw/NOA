# Run after BuildServer.ps1. Validates two complete matches on one server process.
param([switch]$WithExitDoor)
$ErrorActionPreference = 'Stop'
$testPort = if ($env:NOA_TEST_PORT) { [int]$env:NOA_TEST_PORT } else { 7777 }
$env:NOA_SERVER_PORT = [string]$testPort
$env:NOA_BIND_LOOPBACK = '1'
$env:NOA_JOIN_CODE = 'NOATEST2'
$testServer = if ($env:NOA_TEST_SERVER) { $env:NOA_TEST_SERVER } else { Join-Path $PSScriptRoot 'GameServer.exe' }
if (Get-NetTCPConnection -LocalPort $testPort -State Listen -ErrorAction SilentlyContinue) { throw 'Port 7777 is occupied; existing server preserved.' }
function Send-Packet($peer, $line) {
    $bytes = [Text.Encoding]::ASCII.GetBytes($line + "`n")
    $peer.Client.GetStream().Write($bytes, 0, $bytes.Length)
}
function Wait-Packet($peer, $pattern) {
    $deadline = [DateTime]::UtcNow.AddSeconds(8)
    while ([DateTime]::UtcNow -lt $deadline) {
        while ($peer.Buffer.Contains("`n")) {
            $end = $peer.Buffer.IndexOf("`n")
            $line = $peer.Buffer.Substring(0, $end).Trim()
            $peer.Buffer = $peer.Buffer.Substring($end + 1)
            if ($line -eq 'S_HELLO_REQUIRED|14') { Send-Packet $peer 'C_HELLO|14|NOATEST2' }
            if ($line -match $pattern) { return $line }
        }
        $stream = $peer.Client.GetStream()
        $stream.ReadTimeout = 1000
        if (!$stream.DataAvailable) { Start-Sleep -Milliseconds 10; continue }
        $bytes = [byte[]]::new(8192)
        $length = $stream.Read($bytes, 0, $bytes.Length)
        if ($length -eq 0) { throw 'Unexpected disconnect' }
        $peer.Buffer += [Text.Encoding]::ASCII.GetString($bytes, 0, $length)
    }
    throw "Timed out waiting for $pattern"
}
$server = Start-Process $testServer -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $PSScriptRoot 'match-check.log') -RedirectStandardError (Join-Path $PSScriptRoot 'match-check-error.log')
$peers = @()
try {
    Start-Sleep -Milliseconds 700
    $edges = [int[]]::new(25)
    for ($z=0; $z -lt 5; $z++) { for ($x=0; $x -lt 5; $x++) {
        $i=$z*5+$x
        if ($x -lt 4) { $edges[$i]=$edges[$i] -bor 1; $edges[$i+1]=$edges[$i+1] -bor 2 }
        if ($z -lt 4) { $edges[$i]=$edges[$i] -bor 4; $edges[$i+5]=$edges[$i+5] -bor 8 }
    } }
    $edges[5]=$edges[5] -band (-bnot 4); $edges[10]=$edges[10] -band (-bnot 8)
    $mask= -join ($edges | ForEach-Object { $_.ToString('X') })
    foreach ($count in @(2,4)) {
        $peers=@()
        for ($id=1; $id -le $count; $id++) {
            $client=[Net.Sockets.TcpClient]::new(); $client.Connect('127.0.0.1', $testPort)
            $peer=[pscustomobject]@{Client=$client;Buffer=''}; $peers+=$peer
            $null=Wait-Packet $peer '^LOBBY\|'
            Send-Packet $peer "C_ROLE|$($id-1)"
            Send-Packet $peer 'C_READY|1'
        }
        Start-Sleep -Milliseconds 200
        Send-Packet $peers[0] 'C_START'
        foreach($peer in $peers){$start=Wait-Packet $peer '^START\|'}
        $seed=$start.Split('|')[1]
        for($id=1;$id -le $count;$id++) {
            $peer=$peers[$id-1]
            Send-Packet $peer "C_NAV_BEGIN|$id|$seed|5|5|0|0|2|4|4|1|0|0|4|0|0|4"
            Send-Packet $peer "C_NAV_PAD|$id|1|1|0|1"
            Send-Packet $peer "C_NAV_PAD|$id|2|3|0|1"
            Send-Packet $peer "C_NAV_PROP|$id|ExitDoor|1|0|1|3|1"
            for($item=1;$item -le 3;$item++){Send-Packet $peer "C_NAV_ITEM|$id|$item|Clue|1|0.85|1"}
            Send-Packet $peer "C_NAV_CHUNK|$id|0|$mask"
            Send-Packet $peer "C_NAV_END|$id"
        }
        foreach($peer in $peers){$null=Wait-Packet $peer '^S_NAV_READY$'}
        for($id=1;$id -le $count;$id++){Send-Packet $peers[$id-1] "MOVE|$id|1|0|1|0|0|0|0|1|0"}
        for($item=1;$item -le 3;$item++){
            Send-Packet $peers[0] "C_ITEM_PICKUP|1|$item|Clue"
            $null=Wait-Packet $peers[0] "^S_ITEM_PICKUP\|$item\|"
        }
        $code = "$(($seed % 10 + 7) % 10)$((([math]::Floor($seed / 10) + 14) % 10))$((([math]::Floor($seed / 100) + 21) % 10))"
        if ($WithExitDoor) {
            $wrong = if ($code -eq '000') { '001' } else { '000' }
            $wrongPeer = $peers[1]
            $wrongPlayer = 2
            Send-Packet $wrongPeer "C_PROP_USE|$wrongPlayer|ExitDoor|1|1|$wrong"
            $null=Wait-Packet $wrongPeer '^S_PROP_DENIED\|CODE$'
            Send-Packet $wrongPeer "C_PROP_USE|$wrongPlayer|ExitDoor|1|1|$code"
            $null=Wait-Packet $wrongPeer '^S_PROP_DENIED\|CODE_WAIT$'
        }
        Send-Packet $peers[0] "C_PROP_USE|1|ExitDoor|1|1|$code"
        foreach($peer in $peers){$null=Wait-Packet $peer '^S_PROP_STATE\|ExitDoor\|1\|1\|1$'}
        Start-Sleep -Milliseconds 700
        for($id=1;$id -lt $count;$id++){Send-Packet $peers[$id-1] "MOVE|$id|1.4|0|1|0|0|0|0|1|0"}
        Start-Sleep -Milliseconds 200
        foreach($peer in $peers){
            $stream=$peer.Client.GetStream()
            while($stream.DataAvailable){
                $bytes=[byte[]]::new(8192)
                $length=$stream.Read($bytes,0,$bytes.Length)
                $peer.Buffer += [Text.Encoding]::ASCII.GetString($bytes,0,$length)
            }
            if($peer.Buffer -match 'S_GAME_CLEAR') { throw 'Match cleared before the last player entered' }
        }
        Send-Packet $peers[$count-1] "MOVE|$count|1.4|0|1|0|0|0|0|1|0"
        foreach($peer in $peers){$null=Wait-Packet $peer '^S_GAME_CLEAR$'}
        for($id=1;$id -le $count;$id++){Send-Packet $peers[$id-1] "C_RESTART|$id"}
        foreach($peer in $peers){$null=Wait-Packet $peer '^S_RESTART$'; $peer.Client.Close()}
        Start-Sleep -Milliseconds 200
        if($server.HasExited){throw 'Server exited after restart'}
        Write-Output "PASS: $count players, navigation, clues, team enters open exit, restart vote"
    }
    Write-Output 'PASS: second complete match on the same server; items reset'
} finally {
    foreach($peer in $peers){$peer.Client.Close()}
    if(!$server.HasExited){Stop-Process -Id $server.Id}
}
