$ErrorActionPreference = 'Stop'
$executable = Join-Path $PSScriptRoot 'GameServer.exe'
if (-not (Test-Path -LiteralPath $executable)) {
    throw 'GameServer.exe is missing. Run Server/BuildServer.ps1 first.'
}
$listener = @()
try {
    $listener = @([Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners() |
        Where-Object Port -eq 7777)
} catch {
    Write-Host 'Cannot query the port. The server will check exclusive binding when it starts.'
}
if ($listener) {
    throw 'TCP 7777 is already in use. An existing server may be running; it was not stopped.'
}
Write-Host 'NOA dedicated server - TCP 7777'
Write-Host 'Client on this PC: 127.0.0.1'
Write-Host 'Other PCs on the same network: use the server PC IPv4 address below.'
try {
    Get-NetIPAddress -AddressFamily IPv4 -ErrorAction Stop |
        Where-Object { $_.IPAddress -ne '127.0.0.1' -and $_.IPAddress -notlike '169.254.*' } |
        Select-Object InterfaceAlias, IPAddress | Format-Table -AutoSize
} catch {
    ipconfig.exe
}
Write-Host 'Keep this terminal open while playing. Ctrl+C stops the server.'
Write-Host 'Share the Lobby join code printed by GameServer with your teammates.'
& $executable
if ($LASTEXITCODE -ne 0) { throw "Server exited with code $LASTEXITCODE." }
