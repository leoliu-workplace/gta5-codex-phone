param(
    [Parameter(Mandatory)][string]$Destination,
    [string]$JavaHome,
    [switch]$RunTests
)
$ErrorActionPreference = 'Stop'
$pinned = '9a0882dd0ffe48e467b59d58b12d81391df55ade'
$origin = 'https://github.com/youcci/playport.git'
$root = [IO.Path]::GetFullPath($Destination)
$git = (Get-Command git.exe).Source
$npm = (Get-Command npm.cmd).Source
if (!$JavaHome) { $JavaHome = $env:JAVA_HOME }
if (!$JavaHome) { throw 'Set -JavaHome to the installed JDK 25 directory.' }
$java = Join-Path $JavaHome 'bin\java.exe'
if (!(Test-Path -LiteralPath $java -PathType Leaf)) { throw "java.exe missing in JDK: $JavaHome" }
if (!(Test-Path -LiteralPath $root)) {
    & $git clone --quiet $origin $root
    if ($LASTEXITCODE) { throw 'PlayPort clone failed.' }
    & $git -C $root checkout --quiet --detach $pinned
    if ($LASTEXITCODE) { throw 'Pinned PlayPort checkout failed.' }
}
$actual = & $git -C $root rev-parse HEAD
if ($LASTEXITCODE -or $actual -ne $pinned) { throw 'Use a new dedicated directory or the pinned PlayPort checkout.' }

foreach ($name in @('windows.patch','audio-clock.patch','windows-tests.patch','windows-settings.patch')) {
    $patch = Join-Path $PSScriptRoot $name
    & $git -C $root apply --reverse --check $patch 2>$null
    if ($LASTEXITCODE -eq 0) { continue }
    & $git -C $root apply --check $patch
    if ($LASTEXITCODE) { throw "PlayPort files conflict with $name. Preserve that checkout and use a new directory." }
    & $git -C $root apply $patch
    if ($LASTEXITCODE) { throw "PlayPort patch failed: $name" }
}

$windows = Join-Path $root 'windows'
$state = Join-Path $root 'local-state'
New-Item -ItemType Directory -Path $windows,$state -Force | Out-Null
$personal = Join-Path $root '.git/info/exclude'
if ((Get-Content -LiteralPath $personal -Raw) -notmatch '(?m)^/local-state/') {
    Add-Content -LiteralPath $personal -Value @('', '/local-state/', '/windows/*.exe')
}
foreach ($name in @('bt-bridge.cs','start-playport.ps1','Pair-PlayPort.ps1')) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $name) -Destination (Join-Path $windows $name) -Force
}

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$bridge = Join-Path $windows 'bt-bridge.exe'
& $csc /nologo /platform:x64 "/out:$bridge" (Join-Path $windows 'bt-bridge.cs')
if ($LASTEXITCODE) { throw 'Windows Bluetooth bridge build failed.' }
$web = Join-Path $root 'web'
Push-Location $web
try {
    & $npm ci --no-audit --no-fund
    if ($LASTEXITCODE) { throw 'npm ci failed. Check Node.js version and network.' }
    if ($RunTests) {
        & $npm test
        if ($LASTEXITCODE) { throw 'PlayPort web tests failed.' }
    }
    & $npm run build
    if ($LASTEXITCODE) { throw 'PlayPort web build failed.' }
} finally { Pop-Location }

Push-Location $root
try {
    $tasks = @(':server:installDist')
    if ($RunTests) { $tasks += @(':protocol:test', ':server:test') }
    & $java -classpath 'gradle\wrapper\gradle-wrapper.jar' org.gradle.wrapper.GradleWrapperMain @tasks --console=plain
    if ($LASTEXITCODE) { throw 'PlayPort Java build failed. Check JDK and Gradle network.' }
} finally { Pop-Location }
Set-Content -LiteralPath (Join-Path $state 'jdk-path.txt') -Encoding UTF8 -Value ([IO.Path]::GetFullPath($JavaHome))
Write-Host "PlayPort built in $root"
Write-Host "Complete pairing setup with: $windows\Pair-PlayPort.ps1"
