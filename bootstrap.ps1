
[CmdletBinding()]
param(
    [ValidateSet('Doctor','Install','Launch')]
    [string]$Mode = 'Doctor',
    [string]$GameDir,
    [string]$Codex,
    [string]$ScriptHookZip,
    [ValidateSet('Douyin','CarPlay','Model3')]
    [string[]]$Extras,
    [string]$PlayPortRoot,
    [string]$Renderer,
    [string]$VehicleDlc,
    [string]$ArtworkDir,
    [switch]$BuildOnly
)

$ErrorActionPreference = 'Stop'

function Find-Python {
    $candidates = @()
    $py = Get-Command py.exe -ErrorAction SilentlyContinue
    if ($py) {
        foreach ($version in @('-3.11','-3.10','-3.12')) {
            $path = & $py.Source $version -c "import sys; print(sys.executable)" 2>$null
            if ($LASTEXITCODE -eq 0 -and $path) { $candidates += [string]($path | Select-Object -Last 1) }
        }
    }
    $python = Get-Command python.exe -ErrorAction SilentlyContinue
    if ($python -and $python.Source -notmatch '\\Microsoft\\WindowsApps\\') { $candidates += $python.Source }
    foreach ($version in @('311','310','312')) {
        $candidates += "$env:LOCALAPPDATA\Programs\Python\Python$version\python.exe"
    }
    foreach ($candidate in ($candidates | Select-Object -Unique)) {
        if (Test-Path -LiteralPath $candidate -PathType Leaf) {
            & $candidate -c "import sys; sys.exit(not (sys.maxsize > 2**32 and (3,10) <= sys.version_info[:2] <= (3,12)))"
            if ($LASTEXITCODE -eq 0) { return $candidate }
        }
    }
    return $null
}

function Install-Package([string]$Id) {
    $winget = Get-Command winget.exe -ErrorAction SilentlyContinue
    if (-not $winget) { throw "WinGet is unavailable. Install $Id from its official source and retry." }
    & $winget.Source install --id $Id --exact --source winget --accept-source-agreements --accept-package-agreements
    if ($LASTEXITCODE -ne 0) { throw "WinGet returned $LASTEXITCODE for $Id." }
}

$git = Get-Command git.exe -ErrorAction SilentlyContinue
$vc = Get-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64' -ErrorAction SilentlyContinue
$pythonPath = Find-Python
if ($Mode -eq 'Install') {
    if (-not $pythonPath) {
        Install-Package 'Python.Python.3.11'
        $pythonPath = Find-Python
    }
    if (-not $pythonPath) { throw 'Python install completed but the compatible executable is unavailable.' }
    $locate = @((Join-Path $PSScriptRoot 'setup_gta.py'), 'locate')
    if ($GameDir) { $locate += @('--game-dir', $GameDir) }
    & $pythonPath @locate
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    if (-not $git) {
        Install-Package 'Git.Git'
        foreach ($path in @("$env:ProgramFiles\Git\cmd", "$env:LOCALAPPDATA\Programs\Git\cmd")) {
            if (Test-Path -LiteralPath (Join-Path $path 'git.exe')) { $env:Path += ";$path" }
        }
    }
    if ($vc.Installed -ne 1 -or $vc.Major -lt 14) {
        Install-Package 'Microsoft.VCRedist.2015+.x64'
    }
    if (!$BuildOnly -and ($Extras -contains 'Douyin' -or $Extras -contains 'CarPlay' -or $PlayPortRoot)) {
        Push-Location $PSScriptRoot
        try {
            & $pythonPath -c 'from extras.install import webview_runtime; import sys; sys.exit(not webview_runtime())'
            if ($LASTEXITCODE -ne 0) { Install-Package 'Microsoft.EdgeWebView2Runtime' }
        } finally { Pop-Location }
    }
}
if (-not $pythonPath) {
    throw 'Windows x64 Python 3.10-3.12 is missing. Run this script with -Mode Install to install prerequisites.'
}

$arguments = @((Join-Path $PSScriptRoot 'setup_gta.py'), $Mode.ToLowerInvariant())
if ($GameDir) { $arguments += @('--game-dir', $GameDir) }
if ($Codex -and $Mode -ne 'Launch') { $arguments += @('--codex', $Codex) }
if ($Extras -and $Mode -ne 'Launch') { $arguments += '--extras'; $arguments += @($Extras | ForEach-Object { $_.ToLowerInvariant() }) }
if ($PlayPortRoot -and $Mode -ne 'Launch') { $arguments += @('--playport-root', $PlayPortRoot) }
if ($Renderer -and $Mode -ne 'Launch') { $arguments += @('--renderer', $Renderer) }
if ($Mode -eq 'Install') {
    if ($ScriptHookZip) { $arguments += @('--script-hook-zip', $ScriptHookZip) }
    if ($BuildOnly) { $arguments += '--build-only' }
    if ($VehicleDlc) { $arguments += @('--vehicle-dlc', $VehicleDlc) }
    if ($ArtworkDir) { $arguments += @('--artwork-dir', $ArtworkDir) }
}
if ($Mode -eq 'Doctor') {
    Write-Host "Visual C++ x64 v14 installed: $($vc.Installed -eq 1 -and $vc.Major -ge 14)"
    Write-Host "WinGet available: $(!!(Get-Command winget.exe -ErrorAction SilentlyContinue))"
}
& $pythonPath @arguments
exit $LASTEXITCODE
