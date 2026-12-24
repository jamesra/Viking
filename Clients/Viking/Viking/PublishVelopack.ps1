<#
.SYNOPSIS
    Builds, packages, and Authenticode-signs a Viking Velopack release.

.DESCRIPTION
    Run this from Clients\Viking\Viking before DeployVelopack.ps1. It:

    The signing, packing and delta steps are shared with Hamr: Clients\VelopackRelease\VelopackRelease.psm1, which also
    names the certificate and the timestamp server.

    1. Installs the Velopack CLI (vpk) if it is missing.
    2. Builds Viking.csproj for net48 into bin\<Configuration>\net48.
    3. Pre-signs every .exe/.dll in that output that has no valid embedded signature yet with the ECC HSM cert
       (YubiKey PIN once per batch). Microsoft and other vendor binaries keep their publisher's signature.
    4. Looks for a previous Viking-*-full.nupkg under .\releases, or downloads one from ReleaseUrl,
       so vpk can emit a delta package.
    5. Runs vpk pack into .\releases (Viking-win-Setup.exe, .nupkg, RELEASES).
    6. Signs Viking-win-Setup.exe. NuGet packages are ZIP files and cannot be signed with signtool.

    Prerequisites: .NET SDK, Windows SDK (signtool.exe), a connected YubiKey.

    After a successful pack, deploy with:
        .\DeployVelopack.ps1 -ServerPath '\\server\share\Software\Viking'

    Show this help:
        .\PublishVelopack.ps1 -?
        .\PublishVelopack.ps1 -Help
        Get-Help .\PublishVelopack.ps1 -Full

.PARAMETER Help
    Writes this help and exits without building.

.PARAMETER Configuration
    dotnet build configuration. Default: Release.

.PARAMETER Version
    Velopack pack version as SemVer X.Y.Z. A four-part ApplicationVersion from Viking.csproj
    (X.Y.Z.W) is trimmed to X.Y.Z. If omitted, ApplicationVersion is read from the csproj.

.PARAMETER ReleaseUrl
    HTTP base used by vpk download when .\releases has no older full package.
    Default: http://websvc.codepharm.net/Software/Viking
    With -TestChannel, defaults to http://websvc.codepharm.net/Software/VikingTest

.PARAMETER TestChannel
    Build the unsigned "Viking Test" side-by-side channel (pack id VikingTest, Start menu
    "Viking Test", viking-test://, feed Software/VikingTest). Skips Authenticode signing.
    Output goes to .\releases-test. Does not touch the production Software/Viking feed.

.EXAMPLE
    .\PublishVelopack.cmd
    Builds Release (default) when no configuration is specified.
.EXAMPLE
    .\PublishVelopack.ps1 -Help

    Print usage and parameter descriptions.

.EXAMPLE
    .\PublishVelopack.ps1

    Release build, version from Viking.csproj, signed.

.EXAMPLE
    .\PublishVelopack.ps1 -TestChannel

    Unsigned Viking Test pack for the Software/VikingTest feed (no YubiKey).

.EXAMPLE
    .\PublishVelopack.ps1 -Configuration Release -Version "1.2.1"

    Pack as 1.2.1 instead of the csproj ApplicationVersion.

.EXAMPLE
    .\PublishVelopack.ps1 -ReleaseUrl "http://websvc.codepharm.net/Software/Viking"

    Force previous-release download from that URL when local releases are empty.

.NOTES
    Output directory: Clients\Viking\Viking\releases (or releases-test with -TestChannel)
    Signing prompts for the YubiKey PIN; keep the key plugged in through Steps 5 and 6.
    -TestChannel skips signing entirely.
    Does not upload anything. Use DeployVelopack.ps1 next.

.LINK
    DeployVelopack.ps1
#>

[CmdletBinding(PositionalBinding = $false)]
param(
    [switch]$Help,
    [string]$Configuration = "Release",
    [string]$Version = "",
    [string]$ReleaseUrl = "",
    [switch]$TestChannel
)

if ($Help) {
    Get-Help -Name $PSCommandPath -Full
    exit 0
}

$ErrorActionPreference = "Stop"
Import-Module (Join-Path $PSScriptRoot '..\..\VelopackRelease\VelopackRelease.psm1') -Force

# Accept dotnet-style "--configuration Release" args (PowerShell 5.1 does not bind these to -Configuration).
for ($i = 0; $i -lt $args.Count; $i++) {
    $arg = $args[$i]
    if ($arg -match '^--?configuration$' -or $arg -eq '-c') {
        if ($i + 1 -lt $args.Count) {
            $Configuration = $args[$i + 1]
            $i++
        }
    }
}

# Default to Release when omitted or malformed (e.g. "--configuration" passed without a value).
$validConfigurations = @('Debug', 'Release')
if ([string]::IsNullOrWhiteSpace($Configuration) -or $Configuration.StartsWith('-') -or ($Configuration -notin $validConfigurations)) {
    if (-not [string]::IsNullOrWhiteSpace($Configuration) -and $Configuration -ne 'Release') {
        Write-Host "Warning: Unrecognized configuration '$Configuration'. Using Release." -ForegroundColor Yellow
    }
    $Configuration = 'Release'
}

$projectPath = Join-Path $PSScriptRoot "Viking.csproj"
$projectDir = $PSScriptRoot
$publishDir = Join-Path $projectDir "bin\$Configuration\net48"

$PackId = if ($TestChannel) { "VikingTest" } else { "Viking" }
$PackTitle = if ($TestChannel) { "Viking Test" } else { "Viking" }
$releaseDir = Join-Path $projectDir $(if ($TestChannel) { "releases-test" } else { "releases" })
$iconPath = Join-Path $projectDir $(if ($TestChannel) { "VikingTest.ico" } else { "Viking.ico" })
# Velopack names Setup from pack id (VikingTest-win-Setup.exe). The public test feed
# install link uses Viking-win-Setup.exe under Software/VikingTest (same as production filename, different folder).
$setupExeName = "$PackId-win-Setup.exe"
$publicSetupExeName = if ($TestChannel) { "Viking-win-Setup.exe" } else { $setupExeName }

if ([string]::IsNullOrWhiteSpace($ReleaseUrl)) {
    $ReleaseUrl = if ($TestChannel) {
        "http://websvc.codepharm.net/Software/VikingTest"
    } else {
        "http://websvc.codepharm.net/Software/Viking"
    }
}

Write-Host "========================================" -ForegroundColor Cyan
if ($TestChannel) {
    Write-Host "Viking Test Velopack Build (unsigned)" -ForegroundColor Cyan
} else {
    Write-Host "Viking Velopack Build and Sign" -ForegroundColor Cyan
}
Write-Host "========================================" -ForegroundColor Cyan
Write-Host "Configuration: $Configuration" -ForegroundColor Yellow
Write-Host "Pack id / title: $PackId / $PackTitle" -ForegroundColor Yellow
Write-Host "Release URL: $ReleaseUrl" -ForegroundColor Yellow
if (-not $TestChannel) {
    Write-Host "Signing: YubiKey certificate" -ForegroundColor Yellow
} else {
    Write-Host "Signing: skipped (test channel)" -ForegroundColor Yellow
}
Write-Host ""

# Check if project file exists
if (-not (Test-Path $projectPath)) {
    Write-Host "Error: Project file not found at $projectPath" -ForegroundColor Red
    exit 1
}

Install-VelopackCli

# Step 3: Get version from project if not provided
if ([string]::IsNullOrWhiteSpace($Version)) {
    Write-Host ""
    Write-Host "Step 3: Reading version from project file..." -ForegroundColor Green
    
    # Use XML parsing to get ApplicationVersion from the first PropertyGroup
    try {
        [xml]$projectXml = Get-Content $projectPath
        $Version = $projectXml.Project.PropertyGroup[0].ApplicationVersion
        
        # If first PropertyGroup doesn't have it, try finding it in any PropertyGroup
        if ([string]::IsNullOrWhiteSpace($Version)) {
            $Version = ($projectXml.Project.PropertyGroup | Where-Object { $_.ApplicationVersion } | Select-Object -First 1).ApplicationVersion
        }
    } catch {
        # Fallback to regex if XML parsing fails
        Write-Host "XML parsing failed, using regex fallback..." -ForegroundColor Yellow
        $projectContent = Get-Content $projectPath -Raw
        if ($projectContent -match '<ApplicationVersion>([^<]+)</ApplicationVersion>') {
            $Version = $matches[1].Trim()
        }
    }
    
    if ([string]::IsNullOrWhiteSpace($Version)) {
        Write-Host "Error: Could not determine version from project file" -ForegroundColor Red
        exit 1
    }
    
    Write-Host "Raw version from project: $Version" -ForegroundColor Gray
} else {
    Write-Host ""
    Write-Host "Step 3: Using provided version: $Version" -ForegroundColor Green
}
$Version = ConvertTo-VelopackVersion $Version

# Step 4: Build the project
Write-Host ""
Write-Host "Step 4: Building project..." -ForegroundColor Green
Write-Host "This may take a few minutes..." -ForegroundColor Gray

$buildArgs = @("build", $projectPath, "-c", $Configuration)
if ($TestChannel) {
    $buildArgs += "/p:VikingTestChannel=true"
    Write-Host "MSBuild: VikingTestChannel=true" -ForegroundColor Cyan
}

dotnet @buildArgs

if ($LASTEXITCODE -ne 0) {
    Write-Host "Error: Build failed with exit code $LASTEXITCODE" -ForegroundColor Red
    exit $LASTEXITCODE
}

Write-Host "Build completed successfully!" -ForegroundColor Green

# Verify build output directory exists
if (-not (Test-Path $publishDir)) {
    Write-Host "Error: Build output directory not found at $publishDir" -ForegroundColor Red
    Write-Host "The build output should be in the bin directory." -ForegroundColor Yellow
    exit 1
}

# Verify main executable exists
$mainExeCheck = Join-Path $publishDir "Viking.exe"
if (-not (Test-Path $mainExeCheck)) {
    Write-Host "Error: Viking.exe not found at $mainExeCheck" -ForegroundColor Red
    Write-Host "Build may not have completed successfully." -ForegroundColor Yellow
    exit 1
}

Write-Host "Build output verified: Viking.exe found" -ForegroundColor Gray

# Step 4b: Build VikingAU and copy to distribution
Write-Host ""
Write-Host "Step 4b: Building VikingAU and copying to distribution..." -ForegroundColor Green

$vikingAuProjectPath = Join-Path (Split-Path (Split-Path $projectDir -Parent) -Parent) "VikingAU\VikingAU.csproj"
if (Test-Path $vikingAuProjectPath) {
    dotnet build $vikingAuProjectPath -c $Configuration -f net48
    if ($LASTEXITCODE -ne 0) {
        Write-Host "Error: VikingAU build failed with exit code $LASTEXITCODE" -ForegroundColor Red
        exit $LASTEXITCODE
    }
    $vikingAuOutputDir = Join-Path (Split-Path $vikingAuProjectPath -Parent) "bin\$Configuration\net48"
    $vikingAuExe = Join-Path $vikingAuOutputDir "VikingAU.exe"
    $vikingAuConfigExe = Join-Path $vikingAuOutputDir "VikingAU.exe.config"
    $vikingAuConfigDll = Join-Path $vikingAuOutputDir "VikingAU.dll.config"
    if (Test-Path $vikingAuExe) {
        Copy-Item $vikingAuExe $publishDir -Force
        if (Test-Path $vikingAuConfigExe) {
            Copy-Item $vikingAuConfigExe $publishDir -Force
        } elseif (Test-Path $vikingAuConfigDll) {
            Copy-Item $vikingAuConfigDll (Join-Path $publishDir "VikingAU.exe.config") -Force
        }
        Write-Host "VikingAU.exe copied to distribution" -ForegroundColor Green
    } else {
        Write-Host "Warning: VikingAU.exe not found at $vikingAuExe" -ForegroundColor Yellow
    }
} else {
    Write-Host "Warning: VikingAU project not found at $vikingAuProjectPath" -ForegroundColor Yellow
}

# Step 5: Pre-sign all files with HSM certificate (production only)
Write-Host ""
if ($TestChannel) {
    Write-Host "Step 5: Skipping Authenticode pre-sign (unsigned test channel)" -ForegroundColor Green
    Write-Host "Windows will show the usual unsigned-publisher warning on install." -ForegroundColor Yellow
} else {
    Write-Host "Step 5: Pre-signing all files with HSM certificate..." -ForegroundColor Green
    Invoke-VelopackPreSign -PublishDir $publishDir
}

# Step 6: Package with Velopack, and sign the Setup.exe (production only)
Write-Host ""
Write-Host "Step 6: Packaging with Velopack..." -ForegroundColor Green
Get-PreviousVelopackPackage -ReleaseDir $releaseDir -PackId $PackId -Version $Version -ReleaseUrl $ReleaseUrl | Out-Null
Invoke-VelopackPack -PackId $PackId -PackTitle $PackTitle -Version $Version -PackDir $publishDir -MainExe "Viking.exe" `
    -ReleaseDir $releaseDir -IconPath $iconPath -PublicSetupName $publicSetupExeName -ReleaseUrl $ReleaseUrl -Sign:(-not $TestChannel) | Out-Null

# Summary
Write-Host ""
Write-Host "========================================" -ForegroundColor Cyan
if ($TestChannel) {
    Write-Host "Viking Test Build Complete (unsigned)!" -ForegroundColor Green
} else {
    Write-Host "Build and Sign Complete!" -ForegroundColor Green
}
Write-Host "========================================" -ForegroundColor Cyan

Write-Host "Release directory: $releaseDir" -ForegroundColor Cyan
Write-Host "Version: $Version" -ForegroundColor Cyan
Write-Host "Pack id: $PackId ($PackTitle)" -ForegroundColor Cyan
Write-Host ""
Write-Host "Next steps:" -ForegroundColor Yellow
Write-Host "1. Review the files in: $releaseDir" -ForegroundColor White
if ($TestChannel) {
    Write-Host "2. Run DeployVelopack.ps1 -TestChannel -ServerPath '\\server\share\Software\VikingTest'" -ForegroundColor White
} else {
    Write-Host "2. Run DeployVelopack.ps1 to deploy to the server" -ForegroundColor White
}
Write-Host ""
