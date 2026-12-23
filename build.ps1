# Builds dist\BetterAula.exe: one portable file that runs on 64-bit Windows 10/11 without installing anything.
#   .\build.ps1              self-contained (larger, no prerequisites)
#   .\build.ps1 -Small       needs the .NET 8 Desktop Runtime
param([switch]$Small)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot

$out = Join-Path $PSScriptRoot 'dist'
if (Test-Path -LiteralPath $out) { Remove-Item -LiteralPath $out -Recurse -Force }
$publish = @('publish', 'src\BetterAula\BetterAula.csproj', '-c', 'Release', '-r', 'win-x64', '-o', $out,
    '-p:PublishSingleFile=true', '-p:DebugType=none', '-nologo')
if ($Small) { $publish += @('--self-contained', 'false') }
else { $publish += @('--self-contained', 'true', '-p:IncludeNativeLibrariesForSelfExtract=true', '-p:EnableCompressionInSingleFile=true') }
dotnet @publish
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
$exe = Join-Path $out 'BetterAula.exe'
Write-Host ("Built {0} ({1:N1} MB)" -f $exe, ((Get-Item -LiteralPath $exe).Length / 1MB))
