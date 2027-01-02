$ErrorActionPreference = 'Stop'
$dir = $PSScriptRoot
$bin = Join-Path $dir 'bin'
New-Item -ItemType Directory -Force (Join-Path $bin 'generated') | Out-Null
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$vs = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$vs) { throw 'Install MSVC x64 Build Tools.' }
$vc = Join-Path $vs 'VC\Auxiliary\Build\vcvars64.bat'
$exe = Join-Path $bin 'RHI.Capture.exe'
Push-Location $bin
try {
    $previousPath = $env:Path
    $env:Path = (Split-Path $vswhere) + ';' + $env:Path
    $compiler = 'cl.exe /nologo /O2 /MT /EHsc /std:c++20 /utf-8 /W3 /WX /Igenerated'
    $link = 'd3d11.lib dxgi.lib mfplat.lib mfreadwrite.lib mfuuid.lib mf.lib ole32.lib avrt.lib mmdevapi.lib windowsapp.lib advapi32.lib user32.lib kernel32.lib windowscodecs.lib /link /OPT:REF /OPT:ICF'
    $commands = @(
        ('"{0}" >nul' -f $vc)
        'fxc.exe /nologo /WX /O3 /T cs_5_0 /E main /Fh generated\color_convert_cs.h /Vn ConvertCS ..\src\color_convert.hlsl'
        "$compiler ..\audio_test.cpp /Fe:audio_test.exe $link"
        '.\audio_test.exe'
        "$compiler ..\src\main.cpp /Fe:RHI.Capture.exe $link"
    )
    & cmd.exe /d /c ($commands -join ' && ')
    if ($LASTEXITCODE) { throw "Native build failed ($LASTEXITCODE)" }
} finally { $env:Path = $previousPath; Pop-Location }
foreach ($dest in @((Join-Path (Split-Path $dir -Parent) 'RenoDXCommander'), 'C:\Users\Mark\OneDrive\Documents\RDXC\Publish\RHI')) {
    if (Test-Path -LiteralPath $dest) { Copy-Item -LiteralPath $exe -Destination $dest -Force }
}
Get-Item $exe | Select-Object FullName,Length,LastWriteTime
