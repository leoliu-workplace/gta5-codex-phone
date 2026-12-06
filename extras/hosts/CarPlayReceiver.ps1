param([Parameter(Mandatory = $true)][string]$Receiver)

$lock = [System.Threading.Mutex]::new($false, 'Local\GtaCarPlayPhoneReceiver')
$ownsLock = $false
try {
    try {
        $ownsLock = $lock.WaitOne(0)
    } catch [System.Threading.AbandonedMutexException] {
        $ownsLock = $true
    }
    if (!$ownsLock) { exit 78 }
    if (Get-NetTCPConnection -LocalPort 8080 -State Listen -ErrorAction SilentlyContinue) { exit 78 }
    & (Join-Path $Receiver 'windows\start-playport.ps1')
    exit $LASTEXITCODE
} finally {
    if ($ownsLock) { $lock.ReleaseMutex() }
    $lock.Dispose()
}
