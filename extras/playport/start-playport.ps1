$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$state = Join-Path $root 'local-state'
$settingsFile = Join-Path $state 'wifi-network.json'
$identity = Join-Path $root 'identity'
$required = @('jdk-path.txt', 'wifi-network.json')
foreach ($name in $required) {
    if (!(Test-Path -LiteralPath (Join-Path $state $name) -PathType Leaf)) {
        throw "Run Prepare-PlayPort and Pair-PlayPort first: missing $name"
    }
}
foreach ($name in @('identity.pk8', 'certificate.p7b')) {
    if (!(Test-Path -LiteralPath (Join-Path $identity "offline-mfi\$name") -PathType Leaf)) {
        throw 'Provide your permitted CarPlay accessory identity before starting the receiver.'
    }
}
$javaHome = (Get-Content -LiteralPath (Join-Path $state 'jdk-path.txt') -Raw).Trim()
$java = Join-Path $javaHome 'bin\java.exe'
$settings = Get-Content -LiteralPath $settingsFile -Raw | ConvertFrom-Json
$bindIp = (Get-NetIPAddress -AddressFamily IPv4 -InterfaceAlias $settings.interface |
    Where-Object { $_.IPAddress -notlike '169.254.*' -and $_.AddressState -eq 'Preferred' } |
    Select-Object -First 1).IPAddress
if (!$bindIp) { throw 'Connect Windows and the iPhone to the configured Wi-Fi network.' }
$tokenPath = Join-Path $state 'browser-token.txt'
if (!(Test-Path -LiteralPath $tokenPath)) {
    [guid]::NewGuid().ToString('N') | Set-Content -LiteralPath $tokenPath -NoNewline
}
$token = (Get-Content -LiteralPath $tokenPath -Raw).Trim()
Set-Content -LiteralPath (Join-Path $state 'browser-url.txt') -Value "http://localhost:8080/?token=$token" -NoNewline
$bridge = Join-Path $PSScriptRoot 'bt-bridge.exe'
$serverArgs = @('-cp', 'server\build\install\server\lib\*', 'com.playport.server.MainKt', '--wireless', '--http',
    '--bind', $bindIp, '--mdns', 'jmdns', '--wifi-ssid', $settings.ssid, '--wifi-channel', [string]$settings.channel,
    '--bt-bridge', $bridge, '--identity-dir', $identity, '--state-dir', $state,
    '--bt-address', $settings.phoneAddress, '--fps', '30')
$secret = [Runtime.InteropServices.Marshal]::SecureStringToBSTR((ConvertTo-SecureString $settings.protectedPassword))
$previousPass = $env:GTA_PLAYPORT_WIFI_PASSPHRASE
$previousToken = $env:GTA_PLAYPORT_BROWSER_TOKEN
Push-Location $root
try {
    $env:GTA_PLAYPORT_WIFI_PASSPHRASE = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($secret)
    $env:GTA_PLAYPORT_BROWSER_TOKEN = $token
    & $java @serverArgs
    exit $LASTEXITCODE
} finally {
    $env:GTA_PLAYPORT_WIFI_PASSPHRASE = $previousPass
    $env:GTA_PLAYPORT_BROWSER_TOKEN = $previousToken
    [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($secret)
    Pop-Location
}
