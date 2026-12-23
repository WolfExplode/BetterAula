# Builds dist\BetterAula.exe: one portable file that runs on 64-bit Windows 10/11 without installing anything.
#   .\build.ps1              self-contained (larger, no prerequisites)
#   .\build.ps1 -Small       needs the .NET 8 Desktop Runtime
# If the app is running, the new version is left as dist\BetterAula.new.exe and the app offers to restart into it.
param([switch]$Small)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot

# Publish elsewhere first, so a failed build leaves dist\ alone.
$stage = Join-Path $PSScriptRoot 'src\BetterAula\obj\publish-out'
$publish = @('publish', 'src\BetterAula\BetterAula.csproj', '-c', 'Release', '-r', 'win-x64', '-o', $stage,
    '-p:PublishSingleFile=true', '-p:DebugType=none', '-nologo')
if ($Small) { $publish += @('--self-contained', 'false') }
else { $publish += @('--self-contained', 'true', '-p:IncludeNativeLibrariesForSelfExtract=true', '-p:EnableCompressionInSingleFile=true') }
dotnet @publish
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }

$dist = Join-Path $PSScriptRoot 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null
$built = Join-Path $stage 'BetterAula.exe'
$exe = Join-Path $dist 'BetterAula.exe'
$waiting = Join-Path $dist 'BetterAula.new.exe'
$size = '{0:N1} MB' -f ((Get-Item -LiteralPath $built).Length / 1MB)
try {
    Copy-Item -LiteralPath $built -Destination $exe -Force
    if (Test-Path -LiteralPath $waiting) { Remove-Item -LiteralPath $waiting -Force }
    Write-Host "Built $exe ($size)"
} catch [System.IO.IOException], [System.UnauthorizedAccessException] {
    # Copy under another name first: the app must never see a half-written update.
    $partial = Join-Path $dist 'BetterAula.partial'
    Copy-Item -LiteralPath $built -Destination $partial -Force
    Move-Item -LiteralPath $partial -Destination $waiting -Force
    Write-Host "Built $waiting ($size). BetterAula is running; use its restart button to switch."
}
