# Builds dist\ModernVirtualFarm-Setup.exe
# Needs a 32-bit capable MinGW compiler (llvm-mingw works) and .NET Framework 4.8.
param([string]$CC = 'i686-w64-mingw32-gcc')
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
New-Item -ItemType Directory -Force build, dist | Out-Null

& $CC -O2 -Wall -shared -static -s -o build\d3d8.dll src\d3d8.c src\anim.c src\d3d8.def -luser32
if ($LASTEXITCODE) { throw 'DLL build failed' }

$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /optimize /target:winexe /out:dist\ModernVirtualFarm-Setup.exe `
    /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll `
    /resource:build\d3d8.dll,d3d8.dll /resource:patches\layout.txt,layout.txt /resource:installer\widescreen.ini,widescreen.ini `
    installer\Program.cs installer\Art.cs installer\Enhance.cs
if ($LASTEXITCODE) { throw 'Installer build failed' }
Get-FileHash dist\ModernVirtualFarm-Setup.exe | Format-List Hash
