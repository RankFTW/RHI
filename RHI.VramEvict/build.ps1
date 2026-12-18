# Builds RHI.VramEvict.dll (x64 Release, static CRT /MT) using MSVC Build Tools.
$ErrorActionPreference = 'Stop'
$dir = $PSScriptRoot
$outDir = Join-Path $dir 'bin'
New-Item -ItemType Directory -Force $outDir | Out-Null

$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$vsPath = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $vsPath) { throw 'MSVC Build Tools (VC.Tools.x86.x64) not found.' }
$vcvars = Join-Path $vsPath 'VC\Auxiliary\Build\vcvars64.bat'
if (-not (Test-Path $vcvars)) { throw "vcvars64.bat not found at $vcvars" }

$src = Join-Path $dir 'VramEvict.cpp'
$addon = Join-Path $outDir 'RHI.VramEvict.addon64'
$obj = Join-Path $outDir 'VramEvict.obj'
$reshadeInc = 'G:\ReLimiter\ReLimiter\deps\reshade\include'

$cmd = "`"$vcvars`" >nul && cl.exe /nologo /O2 /MT /EHsc /std:c++20 /I`"$reshadeInc`" /LD `"$src`" /Fo:`"$obj`" /Fe:`"$addon`" dxgi.lib user32.lib kernel32.lib /link /OPT:REF /OPT:ICF"
cmd.exe /c $cmd
if ($LASTEXITCODE -ne 0) { throw "cl.exe failed with exit code $LASTEXITCODE" }

# Copy beside published RHI.exe and into test game folders if present
$pubDir = 'C:\Users\Mark\OneDrive\Documents\RDXC\Publish\RHI'
if (Test-Path $pubDir) {
    Copy-Item $addon (Join-Path $pubDir 'RHI.VramEvict.addon64') -Force
    Write-Host "Copied to $pubDir\RHI.VramEvict.addon64"
}
foreach ($testDir in @(
    'E:\SteamLibrary\steamapps\common\Vahrins Call\VahrinsCall\Binaries\Win64',
    'D:\SteamLibrary\steamapps\common\Zero Parades'
)) {
    if (Test-Path $testDir) {
        Copy-Item $addon (Join-Path $testDir 'RHI.VramEvict.addon64') -Force
        Write-Host "Copied to $testDir\RHI.VramEvict.addon64"
    }
}
Get-Item $addon | Select-Object FullName, Length, LastWriteTime
