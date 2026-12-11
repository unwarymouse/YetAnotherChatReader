<#
Builds a ready-to-run copy of the app and zips it:
    dist/YetAnotherChatReader-win-x64.zip

Unzip anywhere and run YetAnotherChatReader.exe. The zip carries its own
.NET runtime, the espeak-ng phonemizer Piper needs, the Help documents,
the license files and empty voices/, soundbites/ and music/ folders (each
with a README.txt). No Piper voice, sound bite or music ships by default:
the app starts with a Windows SAPI5 voice. -WithVoices copies the Piper
voices from voices/ into the zip (check each voice's license first).

The Visual C++ runtime DLLs the native libraries load are copied from the
Visual Studio redist folder (VC\Redist\MSVC\<version>\x64\Microsoft.VC14*.CRT,
found with vswhere). Without Visual Studio they are left out with a warning,
and users need the Visual C++ 2015-2022 x64 Redistributable installed.

Requires: the .NET 10 SDK, and third_party/espeak-ng built once with
tools/build-espeak.ps1.
#>
param(
    # Ship the Piper voices found in voices/ (off by default).
    [switch]$WithVoices,
    # Kept for older scripts: leaving the voices out is now the default.
    [switch]$NoVoices
)
$ErrorActionPreference = 'Stop'

$root  = Split-Path -Parent $PSScriptRoot
$name  = 'YetAnotherChatReader'
$dist  = Join-Path $root 'dist'
$stage = Join-Path $dist $name
$zip   = Join-Path $dist "$name-win-x64.zip"

if (-not (Test-Path (Join-Path $root 'third_party\espeak-ng\espeak-ng.dll'))) {
    throw 'third_party\espeak-ng\espeak-ng.dll is missing - run tools\build-espeak.ps1 first.'
}

if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
if (Test-Path $zip)   { Remove-Item -Force $zip }

dotnet publish (Join-Path $root 'src\Yacr.App') -c Release -r win-x64 --self-contained true `
    -p:DebugType=none -p:DebugSymbols=false -o $stage --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }

foreach ($needed in 'YetAnotherChatReader.exe', 'espeak-ng.dll', 'espeak-ng-data\phontab',
                    'onnxruntime.dll', 'README.md', 'QUICKSTART.md', 'InlineTags.md') {
    if (-not (Test-Path (Join-Path $stage $needed))) { throw "Published folder is missing $needed" }
}

# The license, the third-party notices and the license texts they refer to.
Copy-Item (Join-Path $root 'LICENSE') $stage
Copy-Item (Join-Path $root 'THIRD-PARTY-NOTICES.md') $stage

# Starting settings: the app copies them to settings.json on first run,
# so unzipping a newer release over an install keeps the user's own.
Copy-Item (Join-Path $root 'settings.default.json') $stage
Copy-Item (Join-Path $root 'licenses') $stage -Recurse -Force

# ONNX Runtime's own third-party notices, from its NuGet package.
$ortVersion = ([xml](Get-Content (Join-Path $root 'src\Yacr.Audio\Yacr.Audio.csproj'))).Project.ItemGroup.PackageReference |
    Where-Object { $_.Include -eq 'Microsoft.ML.OnnxRuntime' } | Select-Object -First 1 -ExpandProperty Version
$nugetRoot = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget\packages' }
$ortPackage = Join-Path $nugetRoot "microsoft.ml.onnxruntime\$ortVersion"
$ortLicenses = Join-Path $stage 'licenses\onnxruntime'
$ortCopied = $false
foreach ($file in 'LICENSE', 'ThirdPartyNotices.txt') {
    $source = Join-Path $ortPackage $file
    if ($ortVersion -and (Test-Path $source)) {
        New-Item -ItemType Directory -Force $ortLicenses | Out-Null
        Copy-Item $source $ortLicenses
        $ortCopied = $true
    }
}
if (-not $ortCopied) {
    Write-Warning "ONNX Runtime license files not found in $ortPackage; licenses\onnxruntime is missing from the zip."
}

# The Visual C++ runtime the two native DLLs load, from Visual Studio's
# redistributable folder (System32 copies are not meant to be passed on).
# Without Visual Studio they are left out: users then need the Visual C++
# 2015-2022 x64 Redistributable, which most Windows installs already have.
$crtDlls = 'vcruntime140.dll', 'vcruntime140_1.dll', 'msvcp140.dll', 'msvcp140_1.dll'
$crt = $null
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (Test-Path $vswhere) {
    foreach ($vs in & $vswhere -all -products * -property installationPath) {
        $redist = Join-Path $vs 'VC\Redist\MSVC'
        if (-not (Test-Path $redist)) { continue }
        $versions = Get-ChildItem $redist -Directory | Where-Object { $_.Name -as [version] } |
            Sort-Object { [version]$_.Name } -Descending
        foreach ($version in $versions) {
            $found = Get-ChildItem (Join-Path $version.FullName 'x64') -Directory -Filter 'Microsoft.VC14*.CRT' -ErrorAction SilentlyContinue |
                Sort-Object Name -Descending | Select-Object -First 1
            if ($found) { $crt = $found.FullName; break }
        }
        if ($crt) { break }
    }
}
if ($crt) {
    foreach ($dll in $crtDlls) {
        $source = Join-Path $crt $dll
        if (Test-Path $source) { Copy-Item $source $stage -Force }
        else { Write-Warning "$dll not found in $crt" }
    }
} else {
    Write-Warning ('Visual Studio VC++ redist folder not found (vswhere / VC\Redist\MSVC\*\x64\Microsoft.VC14*.CRT); ' +
        'the VC++ runtime DLLs are not in the zip. Users need the Visual C++ 2015-2022 x64 Redistributable.')
}

# The app treats the folder that holds voices\ as its home. No voice,
# sound bite or music ships by default; each folder gets its README.txt.
foreach ($folder in 'voices', 'soundbites', 'music') {
    New-Item -ItemType Directory -Force (Join-Path $stage $folder) | Out-Null
    Copy-Item (Join-Path $root "$folder\README.txt") (Join-Path $stage $folder)
}
if ($WithVoices -and -not $NoVoices) {
    # The app finds voices in subfolders of voices\ too: keep the layout.
    $voicesRoot = Join-Path $root 'voices'
    foreach ($onnx in Get-ChildItem -LiteralPath $voicesRoot -Filter '*.onnx' -File -Recurse) {
        $target = Join-Path (Join-Path $stage 'voices') $onnx.DirectoryName.Substring($voicesRoot.Length).TrimStart('\')
        New-Item -ItemType Directory -Force $target | Out-Null
        foreach ($file in $onnx.FullName, "$($onnx.FullName).json", ($onnx.FullName -replace '\.onnx$', '.MODEL_CARD')) {
            if (Test-Path -LiteralPath $file) { Copy-Item -LiteralPath $file $target }
        }
    }
}

# Entries are written one by one with forward slashes: Windows PowerShell's
# CreateFromDirectory writes backslashes, which other unzip tools mishandle.
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$prefix  = $dist.TrimEnd('\').Length + 1
$archive = [System.IO.Compression.ZipFile]::Open($zip, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($item in Get-ChildItem $stage -Recurse -Force) {
        $entry = $item.FullName.Substring($prefix).Replace('\', '/')
        if ($item.PSIsContainer) {
            # Only empty folders need an entry of their own.
            if (-not (Get-ChildItem $item.FullName -Force | Select-Object -First 1)) {
                $archive.CreateEntry("$entry/") | Out-Null
            }
        } else {
            [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                $archive, $item.FullName, $entry, [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
        }
    }
} finally {
    $archive.Dispose()
}

$size = [math]::Round((Get-Item $zip).Length / 1MB, 1)
Write-Host "Wrote $zip ($size MB)"
