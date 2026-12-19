# Builds RHI.QuickSwitch.addon64 (x64) and RHI.QuickSwitch.addon32 (x86) Release, static CRT /MT.
$ErrorActionPreference = 'Stop'
$dir = $PSScriptRoot
$outDir = Join-Path $dir 'bin'
New-Item -ItemType Directory -Force $outDir | Out-Null

$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$vsPath = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $vsPath) { throw 'MSVC Build Tools (VC.Tools.x86.x64) not found.' }

$src = Join-Path $dir 'QuickSwitch.cpp'
$reshadeInc = 'G:\ReLimiter\ReLimiter\deps\reshade\include'
$appDir = Join-Path (Split-Path $dir -Parent) 'RenoDXCommander'
$pubDir = 'C:\Users\Mark\OneDrive\Documents\RDXC\Publish\RHI'

foreach ($arch in @(
    @{ Vcvars = 'VC\Auxiliary\Build\vcvars64.bat'; Out = 'RHI.QuickSwitch.addon64'; Obj = 'QuickSwitch64.obj' },
    @{ Vcvars = 'VC\Auxiliary\Build\vcvars32.bat'; Out = 'RHI.QuickSwitch.addon32'; Obj = 'QuickSwitch32.obj' }
)) {
    $vcvars = Join-Path $vsPath $arch.Vcvars
    if (-not (Test-Path $vcvars)) { throw "$($arch.Vcvars) not found at $vcvars" }

    $addon = Join-Path $outDir $arch.Out
    $obj = Join-Path $outDir $arch.Obj
    $cmd = "`"$vcvars`" >nul && cl.exe /nologo /O2 /MT /EHsc /std:c++20 /I`"$reshadeInc`" /LD `"$src`" /Fo:`"$obj`" /Fe:`"$addon`" dxgi.lib user32.lib kernel32.lib /link /OPT:REF /OPT:ICF"
    cmd.exe /c $cmd
    if ($LASTEXITCODE -ne 0) { throw "cl.exe failed for $($arch.Out) with exit code $LASTEXITCODE" }

    if (Test-Path $appDir) {
        Copy-Item $addon (Join-Path $appDir $arch.Out) -Force
        Write-Host "Copied to $appDir\$($arch.Out)"
    }
    if (Test-Path $pubDir) {
        Copy-Item $addon (Join-Path $pubDir $arch.Out) -Force
        Write-Host "Copied to $pubDir\$($arch.Out)"
    }
    Get-Item $addon | Select-Object FullName, Length, LastWriteTime
}
