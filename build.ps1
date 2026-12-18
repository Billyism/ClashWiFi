$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc)) {
    throw "csc.exe not found: $csc"
}

$srcDir = Join-Path $root 'src'
$distDir = Join-Path $root 'dist'
$testsDir = Join-Path $root 'tests'
if (-not (Test-Path -LiteralPath $distDir)) { New-Item -ItemType Directory -Path $distDir | Out-Null }

$allSrc = @(Get-ChildItem -LiteralPath $srcDir -Filter '*.cs' | ForEach-Object { $_.FullName })
$assetsDir = Join-Path $root 'assets'
$appIco = Join-Path $assetsDir 'app.ico'
$trayNormalIco = Join-Path $assetsDir 'tray_normal.ico'
$trayWorkIco = Join-Path $assetsDir 'tray_work.ico'
foreach ($ico in @($appIco, $trayNormalIco, $trayWorkIco)) {
    if (-not (Test-Path -LiteralPath $ico)) { throw "Icon asset not found: $ico" }
}

Write-Host '[1/2] Building tray app ...'
& $csc /nologo /target:winexe /optimize+ /utf8output /codepage:65001 `
    "/out:$distDir\ClashWifi.exe" `
    "/win32icon:$appIco" `
    "/resource:$appIco,ClashWifi.app.ico" `
    "/resource:$trayNormalIco,ClashWifi.tray_normal.ico" `
    "/resource:$trayWorkIco,ClashWifi.tray_work.ico" `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    @allSrc
if ($LASTEXITCODE -ne 0) { throw "tray app build failed ($LASTEXITCODE)" }

Write-Host '[2/2] Building test harness ...'
$coreSrc = @($allSrc | Where-Object { $_ -notmatch '\\Program\.cs$' -and $_ -notmatch '\\TrayApp\.cs$' })
$testMain = Join-Path $testsDir 'RunTests.cs'
& $csc /nologo /target:exe /optimize+ /utf8output /codepage:65001 `
    "/out:$testsDir\ClashWifi.Test.exe" `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll `
    @coreSrc $testMain
if ($LASTEXITCODE -ne 0) { throw "test harness build failed ($LASTEXITCODE)" }

Write-Host 'Build OK:'
Write-Host "  $distDir\ClashWifi.exe"
Write-Host "  $testsDir\ClashWifi.Test.exe"