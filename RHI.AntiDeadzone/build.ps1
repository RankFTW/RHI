# Builds all proxies from source using the static CRT. Use -Test to run both
# x86 and x64 functional tests in the local output directories.
param([switch] $Test)
$ErrorActionPreference = 'Stop'
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$vsPath = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$vsPath) { throw 'Install Visual Studio C++ Build Tools with the Windows SDK.' }

$originalPath = $env:PATH
$env:PATH = "$(Split-Path $vswhere);$originalPath"
Push-Location $PSScriptRoot
try {
    foreach ($arch in 'x64', 'x86') {
        $out = "bin\$arch"
        New-Item -ItemType Directory -Force $out | Out-Null
        $vcvars = Join-Path $vsPath 'VC\Auxiliary\Build\vcvarsall.bat'
        # The explicit conversions of GetProcAddress results to matching Windows
        # ABI function pointers are intentional (MSVC warning C4191).
        $cpp = "cl.exe /nologo /std:c++20 /EHsc /W4 /WX /wd4191 /O2 /Gy /MT /DUNICODE /D_UNICODE /Fo$out\\"
        $link = "link.exe /nologo /dll /Brepro /opt:ref /opt:icf $out\version.res"
        $steps = @(
            "call `"$vcvars`" $arch >nul"
            "rc.exe /nologo /fo $out\version.res version.rc"
            "$cpp /c XInput.cpp Gamepads.cpp DualSense.cpp Version.cpp DInput8.cpp"
            "$link $out\XInput.obj /def:xinput.def /out:$out\xinput.dll"
            "$link $out\XInput.obj /def:xinput9_1_0.def /out:$out\xinput9_1_0.dll"
            "$link $out\Version.obj $out\Gamepads.obj $out\DualSense.obj runtimeobject.lib hid.lib user32.lib /def:version.def /out:$out\version.dll"
            "$link $out\DInput8.obj dxguid.lib /def:dinput8.def /out:$out\dinput8.dll"
        )
        if ($Test) {
            $steps += "$cpp /DADZ_TESTS tests.cpp runtimeobject.lib dxguid.lib hid.lib user32.lib /Fe$out\tests.exe"
        }
        Write-Host "RHI Anti-Deadzone $arch"
        & cmd.exe /d /c ($steps -join ' && ')
        if ($LASTEXITCODE -ne 0) { throw "Anti-Deadzone $arch failed ($LASTEXITCODE)." }
        if ($Test) {
            Push-Location $out
            try {
                & .\tests.exe
                if ($LASTEXITCODE -ne 0) { throw "Anti-Deadzone $arch tests failed ($LASTEXITCODE)." }
            } finally { Pop-Location }
        }
    }
} finally {
    $env:PATH = $originalPath
    Pop-Location
}
