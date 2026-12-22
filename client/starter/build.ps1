# Builds client\starter\HMM Reborn.exe (the setup folder's starter) with the .NET Framework 4 compiler of Windows.
$ErrorActionPreference = "Stop"
$here = $PSScriptRoot
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /target:winexe /optimize+ /platform:anycpu "/win32icon:$here\icon.ico" "/out:$here\HMM Reborn.exe" /r:System.Windows.Forms.dll "$here\Starter.cs"
if ($LASTEXITCODE) { throw "csc $LASTEXITCODE" }
Get-Item "$here\HMM Reborn.exe" | Select-Object Name, Length
