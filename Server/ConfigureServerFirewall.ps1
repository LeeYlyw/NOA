param(
    [string[]]$RemoteAddress = @('LocalSubnet'),
    [string]$RuleName = 'NOA-DedicatedServer-TCP-7777',
    [switch]$AllowInternet
)

$ErrorActionPreference = 'Stop'
foreach ($address in $RemoteAddress) {
    if ($address -eq 'LocalSubnet' -or ($address -eq 'Any' -and $AllowInternet)) { continue }
    $parsedAddress = $null
    if (-not [Net.IPAddress]::TryParse($address, [ref]$parsedAddress) -or
        $parsedAddress.AddressFamily -ne [Net.Sockets.AddressFamily]::InterNetwork -or
        $parsedAddress.Equals([Net.IPAddress]::Any)) {
        throw 'Use LocalSubnet or an explicit teammate IPv4 address.'
    }
}
$server = Join-Path $PSScriptRoot 'GameServer.exe'
if (-not (Test-Path -LiteralPath $server -PathType Leaf)) {
    throw 'GameServer.exe is missing. Build or copy the server executable first.'
}

$principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Run this script in an administrator PowerShell.'
}

$server = (Resolve-Path -LiteralPath $server).Path
$existing = Get-NetFirewallRule -Name $ruleName -ErrorAction SilentlyContinue
if ($existing) {
    Set-NetFirewallRule -Name $ruleName -Enabled True -Direction Inbound -Action Allow `
        -Profile Any -Program $server -Protocol TCP -LocalPort 7777 -RemoteAddress $RemoteAddress
} else {
    New-NetFirewallRule -Name $ruleName -DisplayName 'NOA dedicated server (TCP 7777)' `
        -Direction Inbound -Action Allow -Enabled True -Profile Any -Program $server `
        -Protocol TCP -LocalPort 7777 -RemoteAddress $RemoteAddress | Out-Null
}

Get-NetFirewallRule -Name $ruleName | Format-List Name,Enabled,Direction,Action,Profile
Get-NetFirewallRule -Name $ruleName | Get-NetFirewallPortFilter | Format-List Protocol,LocalPort
Get-NetFirewallRule -Name $ruleName | Get-NetFirewallAddressFilter | Format-List RemoteAddress
