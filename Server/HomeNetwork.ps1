param(
    [ValidateSet('Prepare', 'Release', 'Inspect')]
    [string]$Mode = 'Prepare',
    [switch]$ElevatedPause
)

$ErrorActionPreference = 'Stop'
$port = 7777
$hintPath = Join-Path $PSScriptRoot 'NOA_HomeAddress.json'
$statePath = Join-Path $PSScriptRoot 'NOA_HomeMapping.json'
$exe = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot 'GameServer.exe'))
$sha = [Security.Cryptography.SHA256]::Create()
try { $id = [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($exe.ToLowerInvariant()))).Replace('-', '').Substring(0,16) }
finally { $sha.Dispose() }
$description = "NOA-Home-$id"

function Test-PublicIPv4([string]$Address) {
    $ip = $null
    if (-not [Net.IPAddress]::TryParse($Address, [ref]$ip) -or $ip.AddressFamily -ne 'InterNetwork') { return $false }
    $b = $ip.GetAddressBytes()
    return -not ($b[0] -eq 0 -or $b[0] -eq 10 -or $b[0] -eq 127 -or $b[0] -ge 224 -or
        ($b[0] -eq 100 -and $b[1] -ge 64 -and $b[1] -le 127) -or
        ($b[0] -eq 169 -and $b[1] -eq 254) -or ($b[0] -eq 172 -and $b[1] -ge 16 -and $b[1] -le 31) -or
        ($b[0] -eq 192 -and ($b[1] -eq 168 -or ($b[1] -eq 0 -and $b[2] -in @(0,2)))) -or
        ($b[0] -eq 198 -and ($b[1] -in @(18,19) -or ($b[1] -eq 51 -and $b[2] -eq 100))) -or
        ($b[0] -eq 203 -and $b[1] -eq 0 -and $b[2] -eq 113))
}

function Get-InternetRoute {
    # UDP Connect selects the default route without sending a packet.
    $socket = New-Object Net.Sockets.UdpClient
    try {
        $socket.Connect('1.1.1.1', 53)
        $local = $socket.Client.LocalEndPoint.Address.ToString()
    } finally { $socket.Dispose() }
    foreach ($adapter in [Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()) {
        if ($adapter.OperationalStatus -ne 'Up') { continue }
        $properties = $adapter.GetIPProperties()
        if (-not ($properties.UnicastAddresses | Where-Object { $_.Address.ToString() -eq $local })) { continue }
        $gateway = $properties.GatewayAddresses | Where-Object {
            $_.Address.AddressFamily -eq 'InterNetwork' -and -not $_.Address.Equals([Net.IPAddress]::Any)
        } | Select-Object -First 1
        if ($gateway) {
            return [PSCustomObject]@{ localAddress=$local; gatewayAddress=$gateway.Address.ToString(); adapterId=$adapter.Id }
        }
    }
    throw '인터넷 경로 또는 공유기 주소를 찾지 못했습니다. 집 네트워크에 연결하세요.'
}

function Get-UPnPCollection {
    $nat = New-Object -ComObject HNetCfg.NATUPnP
    $collection = $nat.StaticPortMappingCollection
    if ($null -eq $collection) {
        throw '공유기의 UPnP 포트포워딩 기능을 찾지 못했습니다. 공유기가 UPnP를 지원하고 활성화되어 있어야 합니다.'
    }
    return ,$collection
}

function Get-PortMapping($collection) {
    foreach ($entry in $collection) {
        if ($entry.ExternalPort -eq $port -and $entry.Protocol -eq 'TCP') { return $entry }
    }
    return $null
}

function Test-OwnedMapping($mapping, [string]$localAddress) {
    return $null -ne $mapping -and $mapping.Description -eq $description -and
        $mapping.InternalClient -eq $localAddress -and $mapping.InternalPort -eq $port -and
        $mapping.ExternalPort -eq $port -and $mapping.Protocol -eq 'TCP'
}

function Remove-Hint {
    if (Test-Path -LiteralPath $hintPath) { Remove-Item -LiteralPath $hintPath -Force }
}

if ($Mode -ne 'Inspect') {
    $principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        try {
            $arguments = "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -Mode $Mode -ElevatedPause"
            $child = Start-Process powershell.exe -Verb RunAs -ArgumentList $arguments -Wait -PassThru
            exit $child.ExitCode
        } catch {
            Write-Host '외부 연결용 방화벽 설정을 위해 관리자 승인이 필요합니다.'
            exit 1
        }
    }
}

$created = $false
$exitCode = 0
$collection = $null
$route = $null
try {
    if ($Mode -eq 'Inspect') {
        $route = Get-InternetRoute
        $route | Format-List | Out-Host
        Write-Host "Direct public IPv4: $(Test-PublicIPv4 $route.localAddress)"
    } elseif ($Mode -eq 'Release') {
        Remove-Hint
        Get-NetFirewallRule -Name $description -ErrorAction SilentlyContinue | Remove-NetFirewallRule
        if (Test-Path -LiteralPath $statePath) {
            $state = Get-Content -LiteralPath $statePath -Raw | ConvertFrom-Json
            if ($state.ownsMapping) {
                $route = Get-InternetRoute
                if ($route.gatewayAddress -ne $state.gatewayAddress -or $route.adapterId -ne $state.adapterId) {
                    throw '포트포워딩을 생성한 네트워크에 다시 연결한 후 해제 BAT를 실행하세요. 외부 주소와 방화벽 허용은 해제했습니다.'
                }
                $collection = Get-UPnPCollection
                $mapping = Get-PortMapping $collection
                if (Test-OwnedMapping $mapping $state.localAddress) { $collection.Remove($port, 'TCP') }
            }
            Remove-Item -LiteralPath $statePath -Force
        }
        Write-Host 'PASS: 이 배포본에서 만든 외부 연결 설정을 해제했습니다.' -ForegroundColor Green
    } else {
        if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) { throw 'GameServer.exe 파일이 없습니다.' }
        Remove-Hint
        $route = Get-InternetRoute
        if (Test-Path -LiteralPath $statePath) {
            $previous = Get-Content -LiteralPath $statePath -Raw | ConvertFrom-Json
            if ($previous.ownsMapping -and ($previous.gatewayAddress -ne $route.gatewayAddress -or
                $previous.adapterId -ne $route.adapterId -or $previous.localAddress -ne $route.localAddress)) {
                throw '이전 포트포워딩 설정이 남아 있습니다. 기존 네트워크에서 해제한 후 다시 실행하세요.'
            }
        }
        $ownsMapping = $false
        if (Test-PublicIPv4 $route.localAddress) {
            $publicAddress = $route.localAddress
            Write-Host '공인 IPv4가 이 PC에 직접 할당되어 공유기 포트포워딩이 필요하지 않습니다.'
        } else {
            Write-Host "공유기 UPnP를 통해 TCP $port -> $($route.localAddress):$port 설정 중..."
            $collection = Get-UPnPCollection
            $mapping = Get-PortMapping $collection
            if ($null -eq $mapping) {
                $mapping = $collection.Add($port, 'TCP', $port, $route.localAddress, $true, $description)
                $created = $true
                if ($null -eq $mapping) { $mapping = Get-PortMapping $collection }
                if (-not (Test-OwnedMapping $mapping $route.localAddress)) { throw '새 포트포워딩을 확인하지 못했습니다.' }
            } elseif ($mapping.InternalClient -ne $route.localAddress -or $mapping.InternalPort -ne $port -or -not $mapping.Enabled) {
                throw '공유기의 TCP 7777 포트가 다른 대상에 예약되어 있습니다. 기존 설정을 변경하지 않았습니다.'
            }
            $ownsMapping = Test-OwnedMapping $mapping $route.localAddress
            # Record ownership even when the WAN address or firewall check subsequently fails.
            if ($ownsMapping) {
                [PSCustomObject]@{ ownsMapping=$true; localAddress=$route.localAddress;
                    gatewayAddress=$route.gatewayAddress; adapterId=$route.adapterId } |
                    ConvertTo-Json | Set-Content -LiteralPath $statePath -Encoding UTF8
            }
            $publicAddress = [string]$mapping.ExternalIPAddress
            if (-not (Test-PublicIPv4 $publicAddress)) {
                throw '공유기 외부 주소가 공인 IPv4가 아닙니다. 이중 NAT 또는 통신사 공유 IP인 경우 상위 공유기/통신사 설정이 필요합니다.'
            }
        }
        # Persist ownership before opening the firewall, so a partial setup can be cleaned up.
        $state = [PSCustomObject]@{ ownsMapping=$ownsMapping; localAddress=$route.localAddress;
            gatewayAddress=$route.gatewayAddress; adapterId=$route.adapterId }
        $state | ConvertTo-Json | Set-Content -LiteralPath $statePath -Encoding UTF8
        & (Join-Path $PSScriptRoot 'ConfigureServerFirewall.ps1') -RuleName $description -RemoteAddress Any -AllowInternet
        $hint = [PSCustomObject]@{ publicAddress=$publicAddress; localAddress=$route.localAddress;
            gatewayAddress=$route.gatewayAddress; adapterId=$route.adapterId;
            expiresUtc=[DateTimeOffset]::UtcNow.AddHours(6).ToUnixTimeSeconds() }
        $hint | ConvertTo-Json | Set-Content -LiteralPath $hintPath -Encoding UTF8
        Write-Host "PASS: 외부 연결 주소 ${publicAddress}:$port 설정 완료." -ForegroundColor Green
        Write-Host '게임을 실행하고 방을 만들면 이 주소가 초대 코드에 자동 적용됩니다. 팀원은 05번 BAT로 접속을 검사하세요.'
        Write-Host '게임 종료 후 07번 BAT로 자동 생성된 포트포워딩과 외부 방화벽을 해제하세요.'
    }
} catch {
    if ($Mode -eq 'Prepare') {
        try { Get-NetFirewallRule -Name $description -ErrorAction SilentlyContinue | Remove-NetFirewallRule -ErrorAction Stop }
        catch { Write-Host '외부 방화벽 설정을 정리하지 못했습니다. 07번 BAT를 실행하세요.' }
    }
    if ($created -and $collection -and $route) {
        try {
            if (Test-OwnedMapping (Get-PortMapping $collection) $route.localAddress) { $collection.Remove($port, 'TCP') }
        } catch { Write-Host '자동 포트포워딩 정리에 실패했습니다. 07번 BAT로 해제를 다시 시도하세요.' }
    }
    Write-Host "FAIL: $($_.Exception.Message)" -ForegroundColor Red
    $exitCode = 1
} finally {
    if ($ElevatedPause) { Read-Host 'Enter 키로 종료' | Out-Null }
}
exit $exitCode
