$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$iss = Join-Path $root 'installer\ClashWifi.iss'
if (-not (Test-Path -LiteralPath $iss)) { throw "ISS script not found: $iss" }

# 1) Build the executable first
& (Join-Path $root 'build.ps1')

# 2) Locate ISCC.exe (Inno Setup compiler)
$candidates = New-Object System.Collections.Generic.List[string]
foreach ($key in @(
    'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*',
    'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*',
    'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*')) {
    try {
        Get-ItemProperty $key -ErrorAction SilentlyContinue | Where-Object { $_.DisplayName -match 'Inno Setup' -and $_.InstallLocation } | ForEach-Object {
            $p = Join-Path $_.InstallLocation 'ISCC.exe'
            if (Test-Path -LiteralPath $p) { $candidates.Add($p) }
        }
    } catch {}
}
foreach ($p in @(
    'D:\Program Files\Inno Setup 7\ISCC.exe',
    'C:\Program Files (x86)\Inno Setup 6\ISCC.exe',
    'C:\Program Files\Inno Setup 6\ISCC.exe',
    (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'))) {
    if (Test-Path -LiteralPath $p) { $candidates.Add($p) }
}
$iscc = $candidates | Select-Object -First 1
if (-not $iscc) { throw 'ISCC.exe not found. Install Inno Setup 6/7 first.' }

Write-Host "[installer] Using ISCC: $iscc"
& $iscc $iss
if ($LASTEXITCODE -ne 0) { throw "Inno Setup compile failed ($LASTEXITCODE)" }
Write-Host '[installer] Done. Output:'
Get-ChildItem (Join-Path $root 'dist\installer') -Filter 'ClashWiFi-Setup-*.exe' | Select-Object FullName, Length, LastWriteTime