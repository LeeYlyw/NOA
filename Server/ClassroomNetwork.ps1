param(
    [ValidateSet('Prepare', 'CheckInvite', 'Status')]
    [string]$Mode = 'Prepare',
    [string]$InviteCode,
    [switch]$ElevatedPause
)

$ErrorActionPreference = 'Stop'
$serverPort = 7777
$protocolVersion = 10

function Show-NetworkStatus {
    $addresses = @(foreach ($adapter in [Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()) {
        if ($adapter.OperationalStatus -ne 'Up' -or $adapter.NetworkInterfaceType -eq 'Loopback') { continue }
        foreach ($unicast in $adapter.GetIPProperties().UnicastAddresses) {
            if ($unicast.Address.AddressFamily -ne [Net.Sockets.AddressFamily]::InterNetwork -or
                $unicast.Address.ToString() -like '169.254.*') { continue }
            [PSCustomObject]@{ Interface = $adapter.Name; IPv4 = $unicast.Address.ToString(); Mask = $unicast.IPv4Mask.ToString() }
        }
    })
    if ($addresses.Count) {
        Write-Host '현재 연결된 IPv4 주소 (필요하면 게임의 초대 주소 설정에서 같은 네트워크의 주소를 선택하세요).'
        $addresses | Format-Table -AutoSize | Out-Host
    } else {
        Write-Host '활성 IPv4 주소가 없습니다. 두 노트북을 같은 Wi-Fi, 핫스팟 또는 LAN에 연결하세요.'
    }

    try {
        $listeners = @([Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners() |
            Where-Object Port -eq $serverPort)
    } catch {
        Write-Host "TCP $serverPort 포트 상태를 조회할 수 없습니다. 방 만들기에서 확인하세요."
        return
    }
    if ($listeners.Count) {
        Write-Host "이 노트북에서 TCP $serverPort 포트를 사용 중입니다."
        try {
            foreach ($listener in Get-NetTCPConnection -LocalPort $serverPort -State Listen -ErrorAction Stop) {
                $owner = Get-Process -Id $listener.OwningProcess -ErrorAction SilentlyContinue
                Write-Host "  PID $($listener.OwningProcess) - $($owner.ProcessName)"
            }
        } catch {
            Write-Host '포트 점유 프로그램은 작업 관리자에서 확인하세요.'
        }
        Write-Host '이 배포 폴더의 기존 NOA 서버라면 방을 만들기 전에 서버 종료 BAT를 실행하세요.'
    } else {
        Write-Host "TCP $serverPort 포트가 비어 있습니다."
    }
}

function Test-RoomInvite([string]$invite) {
    $prefix = "NOA$protocolVersion-"
    if (-not $invite -or -not $invite.StartsWith($prefix, [StringComparison]::Ordinal)) {
        throw "Invalid invite or game version. Use a newly copied $prefix invite from the host."
    }
    $encoded = $invite.Substring($prefix.Length)
    if ($encoded -notmatch '^[A-Za-z0-9_-]{10,94}$') { throw 'Invalid invite format.' }
    $encoded = $encoded.Replace('-', '+').Replace('_', '/')
    $encoded = $encoded.PadRight($encoded.Length + ((4 - $encoded.Length % 4) % 4), '=')
    $bytes = [Convert]::FromBase64String($encoded)
    if ($bytes.Length -lt 7 -or $bytes.Length -gt 70) { throw 'Invalid invite payload.' }
    $address = [Net.IPAddress]::new([byte[]]$bytes[0..3])
    $port = ([int]$bytes[4] -shl 8) + [int]$bytes[5]
    $roomCode = [Text.Encoding]::ASCII.GetString($bytes, 6, $bytes.Length - 6)
    if ($port -eq 0 -or $bytes[0] -ge 224 -or $address.Equals([Net.IPAddress]::Any) -or
        $roomCode -cnotmatch '^[A-Za-z0-9]+$') { throw 'Invalid invite address or payload.' }

    Write-Host "Checking NOA server at ${address}:$port ..."
    $client = New-Object Net.Sockets.TcpClient
    try {
        $attempt = $client.BeginConnect($address, $port, $null, $null)
        try {
            if (-not $attempt.AsyncWaitHandle.WaitOne(2500)) { throw 'TCP connection timed out.' }
            $client.EndConnect($attempt)
        } finally {
            $attempt.AsyncWaitHandle.Close()
        }
        $client.ReceiveTimeout = 2500
        $reader = [IO.StreamReader]::new($client.GetStream())
        try { $hello = $reader.ReadLine() } finally { $reader.Dispose() }
        if ($hello -ne "S_HELLO_REQUIRED|$protocolVersion") {
            throw 'The port responds, but the NOA server or protocol version does not match.'
        }
        Write-Host 'PASS: the correct NOA server is reachable. Join using this invite in the game.' -ForegroundColor Green
    } finally {
        $client.Dispose()
    }
}

if ($Mode -eq 'Prepare') {
    $principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        try {
            $arguments = "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -Mode Prepare -ElevatedPause"
            # This is an interactive UAC prompt for the host to approve.
            $child = Start-Process powershell.exe -Verb RunAs -ArgumentList $arguments -Wait -PassThru
            exit $child.ExitCode
        } catch {
            Write-Host 'Administrator approval is required to configure the firewall.'
            exit 1
        }
    }
}

$exitCode = 0
try {
    if ($Mode -eq 'Prepare') {
        $serverPath = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot 'GameServer.exe')).Path
        $homeHint = Join-Path $PSScriptRoot 'NOA_HomeAddress.json'
        if (Test-Path -LiteralPath $homeHint) { Remove-Item -LiteralPath $homeHint -Force }
        $sha = [Security.Cryptography.SHA256]::Create()
        try { $id = [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($serverPath.ToLowerInvariant()))).Replace('-', '').Substring(0, 16) }
        finally { $sha.Dispose() }
        Get-NetFirewallRule -Name "NOA-Home-$id" -ErrorAction SilentlyContinue | Remove-NetFirewallRule
        # Use a separate, path-specific LAN rule so existing home rules are preserved.
        & (Join-Path $PSScriptRoot 'ConfigureServerFirewall.ps1') -RuleName "NOA-Classroom-$id" -RemoteAddress LocalSubnet
        Write-Host 'PASS: 이 서버의 로컬 네트워크 TCP 7777 방화벽 설정 완료.' -ForegroundColor Green
        Show-NetworkStatus
        Write-Host '게임을 실행해 방을 만들고 새 초대 코드를 전달하세요.'
    } elseif ($Mode -eq 'Status') {
        Show-NetworkStatus
    } else {
        if (-not $InviteCode) { $InviteCode = Read-Host '호스트가 보낸 초대 코드를 붙여 넣으세요' }
        Test-RoomInvite $InviteCode.Trim()
    }
} catch {
    Write-Host "FAIL: $($_.Exception.Message)" -ForegroundColor Red
    if ($Mode -eq 'CheckInvite') {
        Write-Host '호스트가 방을 만든 상태인지, 동일한 네트워크에 연결했는지, 방화벽 설정을 실행했는지 확인하세요.'
        Write-Host '학교 Wi-Fi가 단말 간 통신을 차단한다면 허용된 핫스팟이나 LAN에 두 노트북을 연결하고 새 초대 코드를 받으세요.'
    }
    $exitCode = 1
} finally {
    if ($ElevatedPause) { Read-Host 'Press Enter to close' | Out-Null }
}
exit $exitCode
