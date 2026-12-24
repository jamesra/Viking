<#
.SYNOPSIS
    Builds and packs a Hamr (Viking Mesh) Velopack release: the unsigned Hamr Test channel, or a signed release.

.DESCRIPTION
    Hamr releases the way Viking does, through the shared steps in Clients\VelopackRelease\VelopackRelease.psm1.
    It:

    1. Installs the Velopack CLI (vpk) if it is missing.
    2. Publishes Hamr.csproj self-contained for win-x64 into bin\publish\<channel>, so users need no .NET runtime.
    3. Signed release only: pre-signs every unsigned .exe/.dll with the ECC HSM certificate (YubiKey PIN once).
    4. Finds the previous full package in the release folder, or downloads it from the feed, for a delta package.
    5. Runs vpk pack, and signs the Setup.exe on a signed release.

    -TestChannel: pack id HamrTest, Start menu "Hamr Test", feed Software/HamrTest, output .\releases-test, no
    signing. Public install file Hamr-win-Setup.exe.
    Without it: pack id VikingHamr, Start menu "Hamr", feed Software/Hamr, output .\releases, signed.

    Next: .\DeployVelopack.ps1 [-TestChannel] -ServerPath \\<host>\Software\HamrTest

.PARAMETER Configuration
    dotnet configuration. Default Release.

.PARAMETER Version
    Pack version X.Y.Z. Default: <Version> from Hamr.csproj.

.PARAMETER TestChannel
    Build the unsigned Hamr Test channel.

.EXAMPLE
    .\PublishVelopack.ps1 -TestChannel
#>

[CmdletBinding(PositionalBinding = $false)]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [string]$Version = '',
    [switch]$TestChannel
)

$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot '..\..\VelopackRelease\VelopackRelease.psm1') -Force

$projectPath = Join-Path $PSScriptRoot 'Hamr.csproj'
$channel = if ($TestChannel) { 'test' } else { 'release' }
$publishDir = Join-Path $PSScriptRoot "bin\publish\$channel"
$releaseDir = Join-Path $PSScriptRoot $(if ($TestChannel) { 'releases-test' } else { 'releases' })
# Velopack installs into %LOCALAPPDATA%\<pack id>.  Not 'Hamr': .NET keeps Hamr's user settings in that folder, so the
# installer would take a computer that once ran Hamr Test for one with Hamr installed.
$packId = if ($TestChannel) { 'HamrTest' } else { 'VikingHamr' }
$packTitle = if ($TestChannel) { 'Hamr Test' } else { 'Hamr' }
$feedUrl = if ($TestChannel) { 'https://websvc.codepharm.net/Software/HamrTest' } else { 'https://websvc.codepharm.net/Software/Hamr' }
$iconPath = Join-Path $PSScriptRoot '..\..\MonogameTestbed\Icon.ico'

if (-not $Version) { $Version = ([xml](Get-Content $projectPath)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1 }
$Version = ConvertTo-VelopackVersion $Version
Write-Host "Hamr $Version, pack id $packId, $(if ($TestChannel) { 'unsigned' } else { 'signed' })" -ForegroundColor Cyan

Install-VelopackCli

if (Test-Path $publishDir) { Remove-Item -LiteralPath $publishDir -Recurse -Force }
$publishArgs = @('publish', $projectPath, '-c', $Configuration, '-r', 'win-x64', '--self-contained', 'true', '-o', $publishDir)
if ($TestChannel) { $publishArgs += '/p:HamrTestChannel=true' }
dotnet @publishArgs
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

if (-not $TestChannel) { Invoke-VelopackPreSign -PublishDir $publishDir }

Get-PreviousVelopackPackage -ReleaseDir $releaseDir -PackId $packId -Version $Version -ReleaseUrl $feedUrl | Out-Null
$setup = Invoke-VelopackPack -PackId $packId -PackTitle $packTitle -Version $Version -PackDir $publishDir `
    -MainExe 'Hamr.exe' -ReleaseDir $releaseDir -IconPath $iconPath -PublicSetupName 'Hamr-win-Setup.exe'

if (-not $TestChannel) { Invoke-VelopackSignFile -FilePath $setup }

Write-Host "Packed $packId $Version into $releaseDir" -ForegroundColor Green
