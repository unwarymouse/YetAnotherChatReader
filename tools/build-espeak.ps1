<#
Builds espeak-ng.dll + espeak-ng-data from the exact espeak-ng commit that
piper-tts 1.4.2 (OHF-Voice/piper1-gpl) links against, so the C# phonemizer
produces the same phonemes the Piper voices were trained on.

Requires: git, Visual Studio (or Build Tools) with the C++ workload.
Output:   third_party/espeak-ng/{espeak-ng.dll, espeak-ng-data/}
#>
param(
    [string]$Commit = '212928b394a96e8fd2096616bfd54e17845c48f6'
)
$ErrorActionPreference = 'Stop'

$root  = Split-Path -Parent $PSScriptRoot
$tp    = Join-Path $root 'third_party'
$src   = Join-Path $tp 'espeak-ng-src'
$build = Join-Path $tp 'espeak-ng-build'
$inst  = Join-Path $tp 'espeak-ng-install'
$out   = Join-Path $tp 'espeak-ng'

$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (-not (Test-Path $vswhere)) { throw 'vswhere.exe not found - install Visual Studio with the C++ workload.' }
$vs = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $vs) { throw 'No Visual Studio installation with C++ tools found.' }
$cmake = Join-Path $vs 'Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe'
if (-not (Test-Path $cmake)) { throw "cmake.exe not found under $vs" }

New-Item -ItemType Directory -Force $tp | Out-Null
if (-not (Test-Path (Join-Path $src '.git'))) {
    git init -q $src
    git -C $src remote add origin https://github.com/espeak-ng/espeak-ng.git
}
git -C $src fetch -q --depth 1 origin $Commit
if ($LASTEXITCODE -ne 0) { throw 'git fetch failed' }
git -C $src checkout -q FETCH_HEAD
if ($LASTEXITCODE -ne 0) { throw 'git checkout failed' }

& $cmake -S $src -B $build -A x64 `
    "-DCMAKE_INSTALL_PREFIX=$inst" `
    -DBUILD_SHARED_LIBS:BOOL=ON `
    -DUSE_ASYNC:BOOL=OFF -DUSE_MBROLA:BOOL=OFF -DUSE_LIBSONIC:BOOL=OFF `
    -DUSE_LIBPCAUDIO:BOOL=OFF -DUSE_KLATT:BOOL=OFF -DUSE_SPEECHPLAYER:BOOL=OFF `
    -DEXTRA_cmn:BOOL=ON -DEXTRA_ru:BOOL=ON
if ($LASTEXITCODE -ne 0) { throw 'cmake configure failed' }
& $cmake --build $build --config Release
if ($LASTEXITCODE -ne 0) { throw 'cmake build failed' }
& $cmake --install $build --config Release
if ($LASTEXITCODE -ne 0) { throw 'cmake install failed' }

$dll = Get-ChildItem -Path $inst, $build -Recurse -Filter 'espeak-ng.dll' | Select-Object -First 1
if (-not $dll) { throw 'espeak-ng.dll was not produced' }
$data = Get-ChildItem -Path $inst, $build -Recurse -Directory -Filter 'espeak-ng-data' |
    Where-Object { Test-Path (Join-Path $_.FullName 'phontab') } | Select-Object -First 1
if (-not $data) { throw 'espeak-ng-data was not produced' }

if (Test-Path $out) { Remove-Item -Recurse -Force $out }
New-Item -ItemType Directory -Force $out | Out-Null
Copy-Item $dll.FullName (Join-Path $out 'espeak-ng.dll')
Copy-Item $data.FullName (Join-Path $out 'espeak-ng-data') -Recurse
Write-Host "espeak-ng ready: $out"
