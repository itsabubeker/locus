# Builds Locus with the C# compiler that ships with Windows, then runs the tests.
param([switch]$Run)
$ErrorActionPreference = 'Stop'

$framework = "$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$out = "$PSScriptRoot\build"
New-Item -ItemType Directory -Force $out | Out-Null

function Invoke-Compiler([string[]]$Arguments) {
    & "$framework\csc.exe" /nologo /optimize+ /warnaserror+ /codepage:65001 "/lib:$framework\WPF" `
        /r:System.Runtime.Serialization.dll /r:System.Xml.dll @Arguments
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

Invoke-Compiler @('/target:exe', "/out:$out\Locus.Tests.exe", "$PSScriptRoot\src\Core\*.cs", "$PSScriptRoot\src\Setup\Installer.cs", "$PSScriptRoot\tests\*.cs")
& "$out\Locus.Tests.exe"
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$xaml = Get-ChildItem "$PSScriptRoot\src\App\*.xaml" | ForEach-Object { "/resource:$($_.FullName),$($_.Name)" }
Invoke-Compiler (@('/target:winexe', "/out:$out\Locus.exe", "/win32manifest:$PSScriptRoot\src\App\app.manifest",
    "/win32icon:$PSScriptRoot\assets\locus.ico",
    '/r:PresentationFramework.dll', '/r:PresentationCore.dll', '/r:WindowsBase.dll', '/r:System.Xaml.dll') +
    $xaml + @("$PSScriptRoot\src\Core\*.cs", "$PSScriptRoot\src\App\*.cs"))

Invoke-Compiler @('/target:winexe', "/out:$out\LocusSetup.exe", "/win32manifest:$PSScriptRoot\src\Setup\setup.manifest",
    "/win32icon:$PSScriptRoot\assets\locus.ico", "/resource:$out\Locus.exe,Locus.exe",
    '/r:PresentationFramework.dll', '/r:PresentationCore.dll', '/r:WindowsBase.dll', '/r:System.Xaml.dll', "$PSScriptRoot\src\Setup\*.cs")

foreach ($name in 'Locus.exe', 'LocusSetup.exe') { Write-Host ("Built build\$name ({0:N0} KB)" -f ((Get-Item "$out\$name").Length / 1KB)) }
if ($Run) { Start-Process "$out\Locus.exe" }
