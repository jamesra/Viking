<#
.SYNOPSIS
    Copies a packed Hamr release to its Velopack feed share.

.DESCRIPTION
    Run after PublishVelopack.ps1. Copies .\releases-test (with -TestChannel) or .\releases to ServerPath through the
    shared Publish-VelopackFeed step, then checks RELEASES and Hamr-win-Setup.exe arrived. It does not bump the
    version: raise <Version> in Hamr.csproj before the next release.

.PARAMETER ServerPath
    Feed folder, e.g. \\<host>\Software\HamrTest (test) or \\<host>\Software\Hamr (signed).

.PARAMETER TestChannel
    Deploy the unsigned Hamr Test release.

.EXAMPLE
    .\DeployVelopack.ps1 -TestChannel -ServerPath '\\<host>\Software\HamrTest'
#>

[CmdletBinding(PositionalBinding = $false)]
param(
    [Parameter(Mandatory)][string]$ServerPath,
    [switch]$TestChannel
)

$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot '..\..\VelopackRelease\VelopackRelease.psm1') -Force

$releaseDir = Join-Path $PSScriptRoot $(if ($TestChannel) { 'releases-test' } else { 'releases' })
$expectedLeaf = if ($TestChannel) { 'HamrTest' } else { 'Hamr' }
if ((Split-Path $ServerPath -Leaf) -ne $expectedLeaf) {
    throw "ServerPath must end in \$expectedLeaf for this channel (got $ServerPath)."
}

Publish-VelopackFeed -ReleaseDir $releaseDir -ServerPath $ServerPath -SetupName 'Hamr-win-Setup.exe'
Write-Host "Install: https://websvc.codepharm.net/Software/$expectedLeaf/Hamr-win-Setup.exe" -ForegroundColor Cyan
