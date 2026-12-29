# Run in an x64 Visual Studio Developer PowerShell.
param([string]$OutputDirectory = (Join-Path $PSScriptRoot 'bin\native'))
$ErrorActionPreference = 'Stop'
$probeOutput = $OutputDirectory
New-Item -ItemType Directory -Path $probeOutput -Force | Out-Null
Push-Location $probeOutput
try {
    & cl.exe /nologo /O2 /EHsc /std:c++17 /LD (Join-Path $PSScriptRoot 'audio.cpp') /Fe:_audio2.dll /link /NOENTRY "/DEF:$(Join-Path $PSScriptRoot 'audio.def')"
    if ($LASTEXITCODE -ne 0) { throw 'Synthetic audio build failed' }
    # Use the same test process contract as Eve-O-Mock. The driver distinguishes
    # the DXGI fixture from the interactive mock with an explicit --probe flag.
    & cl.exe /nologo /O2 /EHsc /std:c++17 (Join-Path $PSScriptRoot 'probe.cpp') /Fe:ExeFile.exe /link d3d11.lib dxgi.lib user32.lib
    if ($LASTEXITCODE -ne 0) { throw 'Native probe build failed' }
} finally { Pop-Location }
