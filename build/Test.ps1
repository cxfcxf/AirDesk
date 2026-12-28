#Requires -Version 7.0
param([switch]$Video, [switch]$Discovery)
$ErrorActionPreference = 'Stop'
$fx = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$options = @('/nologo','/platform:x64','/target:exe','/codepage:65001',
             '/reference:System.Xaml.dll',"/reference:$fx\WPF\PresentationFramework.dll",
             "/reference:$fx\WPF\PresentationCore.dll","/reference:$fx\WPF\WindowsBase.dll")
Push-Location $PSScriptRoot
$savedPath=$env:PATH
$savedTmp=$env:TMP
$savedTemp=$env:TEMP
try {
    & "$fx\csc.exe" @options /main:PowerTest /out:PowerTest.exe /resource:..\Main.xaml,Main.xaml /resource:..\SessionFirewall.ps1,SessionFirewall.ps1 PowerTest.cs ..\AirDesk.cs ..\MirrorWindow.cs ..\SessionAccess.cs
    if ($LASTEXITCODE) { throw 'Power test compilation failed.' }
    .\PowerTest.exe
    if ($LASTEXITCODE) { throw 'Display power test failed.' }
    if ($Video) {
        $env:PATH="$pwd\ucrt64\bin;$savedPath"
        $env:TMP=$env:TEMP="$pwd"
        @'
#include "VideoCursor.h"
extern "C" __declspec(dllexport) void PollCursor(int playing) {
    airdesk_poll_cursor(playing != 0);
}
'@ | & .\ucrt64\bin\g++.exe -x c++ -shared -O2 -static -o TestCursor.dll -
        if ($LASTEXITCODE) { throw 'Video cursor test compilation failed.' }
        $env:PATH=$savedPath
        & "$fx\csc.exe" @options /out:VideoTest.exe VideoTest.cs ..\MirrorWindow.cs
        if ($LASTEXITCODE) { throw 'Video test compilation failed.' }
        .\VideoTest.exe
        if ($LASTEXITCODE) { throw 'Video window test failed.' }
    }
    if ($Discovery) {
        node discovery.cjs
        if ($LASTEXITCODE) { throw 'AirPlay discovery test failed.' }
    }
} finally {
    $env:PATH=$savedPath
    $env:TMP=$savedTmp
    $env:TEMP=$savedTemp
    Pop-Location
}
