param([string]$Output = 'app\AirDesk.exe')
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    New-Item -ItemType Directory -Force -Path app | Out-Null
    $fx = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
    $options = @('/nologo','/target:winexe','/platform:x64','/optimize+','/codepage:65001',
                 "/out:$Output",'/resource:Main.xaml,Main.xaml','/resource:SessionFirewall.ps1,SessionFirewall.ps1',
                 '/reference:System.Xaml.dll',"/reference:$fx\WPF\PresentationFramework.dll",
                 "/reference:$fx\WPF\PresentationCore.dll","/reference:$fx\WPF\WindowsBase.dll")
    if (Test-Path AirDesk.ico) { $options += '/win32icon:AirDesk.ico' }
    & "$fx\csc.exe" @options AirDesk.cs MirrorWindow.cs SessionAccess.cs
    if ($LASTEXITCODE) { throw "C# compilation failed." }
} finally { Pop-Location }
