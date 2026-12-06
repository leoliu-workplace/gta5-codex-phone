param(
    [Parameter(Mandatory)][ValidatePattern('^([0-9A-Fa-f]{2}:){5}[0-9A-Fa-f]{2}$')][string]$PhoneBluetoothAddress,
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$WifiSsid,
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$WifiInterface,
    [ValidateRange(0, 233)][int]$WifiChannel = 0
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$state = Join-Path $root 'local-state'
$null = Get-NetAdapter -Name $WifiInterface -ErrorAction Stop
$password = Read-Host 'Enter the Wi-Fi passphrase in this local window' -AsSecureString
if ($password.Length -lt 8 -or $password.Length -gt 63) { throw 'Enter the WPA2-Personal Wi-Fi passphrase.' }
New-Item -ItemType Directory -Path $state -Force | Out-Null
@{
    phoneAddress = $PhoneBluetoothAddress.ToUpperInvariant()
    ssid = $WifiSsid
    interface = $WifiInterface
    channel = $WifiChannel
    protectedPassword = ($password | ConvertFrom-SecureString)
} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $state 'wifi-network.json') -Encoding UTF8
Write-Host 'Pairing settings saved for the current Windows user.'
