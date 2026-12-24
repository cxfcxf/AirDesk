#Requires -Version 7.0
$ErrorActionPreference='Stop'
$oldPath=$env:PATH
$oldPkgConfig=$env:PKG_CONFIG_PATH
Push-Location $PSScriptRoot
try {
    $commit='026f9ba0a59d41002958e32f594c50d4be12c687'
    if (!(Test-Path uxplay.tar.gz)) {
        curl.exe -fsSL --retry 3 "https://codeload.github.com/FDH2/UxPlay/tar.gz/$commit" -o uxplay.tar.gz
        if ($LASTEXITCODE) {throw 'UxPlay download failed'}
    }
    if ((Get-FileHash uxplay.tar.gz).Hash -ne '5E9827A8B425B81725869F86C1B21612EA2A6CACDCAEE3ED424A4B791EE4E93B') {throw 'Check UxPlay source archive'}
    if (!(Test-Path uxplay/uxplay.cpp)) {
        New-Item -ItemType Directory uxplay -Force | Out-Null
        tar.exe -xf uxplay.tar.gz --strip-components=1 -C uxplay
        if ($LASTEXITCODE) {throw 'Extraction failed'}
    }
    .\fetch.ps1
    $env:PATH="$pwd\ucrt64\bin;"+$env:PATH
    $env:PKG_CONFIG_PATH="$pwd\ucrt64\lib\pkgconfig"
    node integrate.cjs
    if ($LASTEXITCODE) {throw 'Integration failed'}
    cmake -G Ninja -S uxplay -B out -DCMAKE_BUILD_TYPE=Release -DNO_MARCH_NATIVE=ON -DCMAKE_PREFIX_PATH="$pwd/ucrt64"
    if ($LASTEXITCODE) {throw 'Configuration failed'}
    cmake --build out -j 6
    if ($LASTEXITCODE) {throw 'Compilation failed'}
    node pack.cjs
    if ($LASTEXITCODE) {throw 'Packaging failed'}
    New-Item -ItemType Directory -Force -Path ../app/licenses | Out-Null
    Copy-Item ucrt64/share/licenses/* ../app/licenses -Recurse -Force
    Copy-Item uxplay/LICENSE ../app/licenses/UxPlay-GPLv3.txt -Force
    & ..\Build.ps1
} finally {
    $env:PATH=$oldPath
    $env:PKG_CONFIG_PATH=$oldPkgConfig
    Pop-Location
}
