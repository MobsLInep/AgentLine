# Compiles AgentLineHook.cs into agentline-hook.exe.
#
# Uses the C# compiler that ships with Windows (.NET Framework 4.x), so no .NET SDK
# is needed. Output goes to hooks\bin\ (ignored by git).
#
#   powershell -ExecutionPolicy Bypass -File hooks\build.ps1

$ErrorActionPreference = 'Stop'

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw "C# compiler not found at $csc (.NET Framework 4.x is part of Windows 10/11)." }

$source = Join-Path $PSScriptRoot 'AgentLineHook.cs'
$outDir = Join-Path $PSScriptRoot 'bin'
$out = Join-Path $outDir 'agentline-hook.exe'

New-Item -ItemType Directory -Path $outDir -Force | Out-Null
& $csc /nologo /optimize+ /target:exe /platform:anycpu /r:System.Web.Extensions.dll "/out:$out" $source
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
Write-Host "Built $out"
