<#
.SYNOPSIS
    Builds, packages, and Authenticode-signs a Viking Velopack release.

.DESCRIPTION
    Run this from Clients\Viking\Viking before DeployVelopack.ps1. It:

    1. Installs the Velopack CLI (vpk) if it is missing.
    2. Builds Viking.csproj for net48 into bin\<Configuration>\net48.
    3. Pre-signs every .exe/.dll in that output that has no valid embedded signature yet with the ECC HSM cert
       (YubiKey PIN once per batch). Microsoft and other vendor binaries keep their publisher's signature.
    4. Looks for a previous Viking-*-full.nupkg under .\releases, or downloads one from ReleaseUrl,
       so vpk can emit a delta package.
    5. Runs vpk pack into .\releases (Viking-win-Setup.exe, .nupkg, RELEASES).
    6. Signs Viking-win-Setup.exe. NuGet packages are ZIP files and cannot be signed with signtool.

    Prerequisites: .NET SDK, Windows SDK (signtool.exe), a connected YubiKey for the default cert.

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

.PARAMETER CertificateThumbprint
    SHA-1 thumbprint of the code-signing certificate in the Windows cert store
    (40 hex digits). Default is the Viking ECC HSM cert.

.PARAMETER TimestampUrl
    RFC 3161 timestamp URL passed to signtool /t. Default: http://timestamp.digicert.com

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
    .\PublishVelopack.ps1 -Help

    Print usage and parameter descriptions.

.EXAMPLE
    .\PublishVelopack.ps1

    Release build, version from Viking.csproj, default signing cert.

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
    Signing prompts for the YubiKey PIN; keep the key plugged in through Step 5 and Step 7.
    -TestChannel skips signing entirely.
    Does not upload anything. Use DeployVelopack.ps1 next.

.LINK
    DeployVelopack.ps1
#>

[CmdletBinding(PositionalBinding = $false)]
param(
    [switch]$Help,
    [string]$Configuration = "Release",
    [ValidatePattern('(?i)^[0-9a-f]{40}$')]
    [string]$CertificateThumbprint = "41403cbc59209b576efe575775abe8f4a42da6ba",
    [string]$TimestampUrl = "http://timestamp.digicert.com",
    [string]$Version = "",
    [string]$ReleaseUrl = "",
    [switch]$TestChannel
)

if ($Help) {
    Get-Help -Name $PSCommandPath -Full
    exit 0
}

$ErrorActionPreference = "Stop"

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
    Write-Host "Certificate Thumbprint: $CertificateThumbprint" -ForegroundColor Yellow
    Write-Host "Timestamp URL: $TimestampUrl" -ForegroundColor Yellow
} else {
    Write-Host "Signing: skipped (test channel)" -ForegroundColor Yellow
}
Write-Host ""

# Check if project file exists
if (-not (Test-Path $projectPath)) {
    Write-Host "Error: Project file not found at $projectPath" -ForegroundColor Red
    exit 1
}

# Step 1: Check for Velopack CLI
Write-Host "Step 1: Checking for Velopack CLI (vpk)..." -ForegroundColor Green
$vpkInstalled = dotnet tool list -g | Select-String "vpk"
if (-not $vpkInstalled) {
    Write-Host "Velopack CLI not found. Installing..." -ForegroundColor Yellow
    dotnet tool install -g vpk
    if ($LASTEXITCODE -ne 0) {
        Write-Host "Error: Failed to install Velopack CLI" -ForegroundColor Red
        exit 1
    }
    Write-Host "Velopack CLI installed successfully!" -ForegroundColor Green
} else {
    Write-Host "Velopack CLI found" -ForegroundColor Gray
}

# Step 2: Find signtool.exe (production only)
Write-Host ""
if ($TestChannel) {
    Write-Host "Step 2: Skipping signtool lookup (unsigned test channel)" -ForegroundColor Green
    $signtoolPath = $null
} else {
Write-Host "Step 2: Finding signtool.exe..." -ForegroundColor Green

$signtoolPath = $null
$sdkVersions = @("10.0.26100.0", "10.0.22621.0", "10.0.22000.0", "10.0.19041.0", "10.0.18362.0")
$architectures = @("x64", "x86")

foreach ($sdkVer in $sdkVersions) {
    foreach ($arch in $architectures) {
        $path = "${env:ProgramFiles(x86)}\Windows Kits\10\bin\$sdkVer\$arch\signtool.exe"
        if (Test-Path $path) {
            $signtoolPath = $path
            break
        }
    }
    if ($signtoolPath) { break }
}

if (-not $signtoolPath) {
    foreach ($arch in $architectures) {
        $path = "${env:ProgramFiles(x86)}\Windows Kits\10\bin\$arch\signtool.exe"
        if (Test-Path $path) {
            $signtoolPath = $path
            break
        }
    }
}

if (-not $signtoolPath) {
    Write-Host "Error: signtool.exe not found." -ForegroundColor Red
    Write-Host "Please install the Windows SDK." -ForegroundColor Yellow
    exit 1
}

Write-Host "Found signtool: $signtoolPath" -ForegroundColor Gray
}

# Helper function to display progress in Velopack-style format
function Write-VelopackProgress {
    param(
        [string]$Activity,
        [int]$PercentComplete,
        [TimeSpan]$ElapsedTime
    )
    
    # Calculate number of dashes (40 total for the bar)
    $dashCount = [math]::Round(($PercentComplete / 100) * 40)
    $dashes = "-" * [math]::Min($dashCount, 40)
    $spaces = " " * [math]::Max(0, 40 - $dashCount)
    
    # Format elapsed time as hh:mm:ss (matching Velopack's format)
    $hours = [int]$ElapsedTime.TotalHours
    $minutes = $ElapsedTime.Minutes
    $seconds = $ElapsedTime.Seconds
    $elapsedStr = "{0:D2}:{1:D2}:{2:D2}" -f $hours, $minutes, $seconds
    
    # Write progress line
    $progressLine = "$Activity $dashes$spaces $PercentComplete% $elapsedStr"
    Write-Host $progressLine -NoNewline
    Write-Host "`r" -NoNewline
}

# Helper function to check if a file is signed
function Test-FileSigned {
    param([string]$FilePath)
    
    if (-not (Test-Path $FilePath)) {
        return $false
    }
    
    # Use signtool verify to check if file is signed
    # Suppress all output (stdout and stderr) and check exit code
    # signtool returns 0 if signed, non-zero if unsigned (which is expected)
    # Temporarily change error action to prevent any error handling issues
    $oldErrorAction = $ErrorActionPreference
    try {
        $ErrorActionPreference = "SilentlyContinue"
        $null = & $signtoolPath verify /pa "$FilePath" *>$null
        $isSigned = $LASTEXITCODE -eq 0
    } catch {
        # If verify fails for any reason, assume unsigned
        $isSigned = $false
    } finally {
        $ErrorActionPreference = $oldErrorAction
    }
    return $isSigned
}

# Helper function to get unsigned files from a list
function Get-UnsignedFiles {
    param([string[]]$FilePaths)
    
    $unsignedFiles = @()
    $totalFiles = $FilePaths.Count
    $currentFile = 0
    
    foreach ($filePath in $FilePaths) {
        $currentFile++
        $percentComplete = [math]::Round(($currentFile / $totalFiles) * 100)
        Write-Progress -Activity "Checking signed files" -Status "File $currentFile of $totalFiles ($percentComplete%)" -PercentComplete $percentComplete
        
        if (-not (Test-FileSigned -FilePath $filePath)) {
            $unsignedFiles += $filePath
        }
    }
    
    Write-Progress -Activity "Checking signed files" -Completed
    return $unsignedFiles
}

# Helper function to find the most recent previous version's full package
function Get-PreviousReleasePackage {
    param(
        [string]$ReleaseDir,
        [string]$CurrentVersion,
        [string]$PackId = "Viking"
    )
    
    if (-not (Test-Path $ReleaseDir)) {
        return $null
    }
    
    # Look for previous full packages (Viking-{version}-full.nupkg)
    $fullPackages = Get-ChildItem -Path $ReleaseDir -Filter "$PackId-*-full.nupkg" -File | 
        Where-Object { 
            # Extract version from filename and compare
            if ($_.Name -match "$PackId-([\d\.]+)-full\.nupkg$") {
                $packageVersion = $matches[1]
                # Compare versions (simple string comparison works for SemVer)
                return $packageVersion -lt $CurrentVersion
            }
            return $false
        } | 
        Sort-Object { 
            # Sort by version (extract and compare)
            if ($_.Name -match "$PackId-([\d\.]+)-full\.nupkg$") {
                return $matches[1]
            }
            return "0.0.0"
        } -Descending
    
    if ($fullPackages.Count -gt 0) {
        return $fullPackages[0]
    }
    
    return $null
}

# Helper function to download previous release using vpk download
function Download-PreviousRelease {
    param(
        [string]$ReleaseDir,
        [string]$ReleaseUrl,
        [string]$PackId = "Viking"
    )
    
    Write-Host "Attempting to download previous release from: $ReleaseUrl" -ForegroundColor Gray
    
    # Ensure release directory exists
    if (-not (Test-Path $ReleaseDir)) {
        New-Item -ItemType Directory -Path $ReleaseDir -Force | Out-Null
    }
    
    # Use vpk download to fetch the latest release
    # This will download the full package needed for delta generation
    # vpk 1.x requires a source subcommand (http) and has no --packId; a missing feed must not abort the
    # pack, so stderr from a failed download is tolerated and judged by exit code below.
    $oldDownloadErrorAction = $ErrorActionPreference
    try {
        $ErrorActionPreference = "Continue"
        vpk download http `
            --url $ReleaseUrl `
            --outputDir $ReleaseDir 2>&1 | Out-Host
    }
    finally {
        $ErrorActionPreference = $oldDownloadErrorAction
    }
    
    if ($LASTEXITCODE -eq 0) {
        # Check if we got a full package
        $downloadedPackage = Get-ChildItem -Path $ReleaseDir -Filter "$PackId-*-full.nupkg" -File | 
            Sort-Object LastWriteTime -Descending | 
            Select-Object -First 1
        
        if ($downloadedPackage) {
            Write-Host "Successfully downloaded previous release: $($downloadedPackage.Name)" -ForegroundColor Green
            return $downloadedPackage
        } else {
            Write-Host "Warning: vpk download completed but no full package found" -ForegroundColor Yellow
            return $null
        }
    } else {
        Write-Host "Warning: Failed to download previous release (exit code $LASTEXITCODE)" -ForegroundColor Yellow
        Write-Host "This is not an error - delta packages will not be generated for this release" -ForegroundColor Gray
        return $null
    }
}

# Helper function to sign files in a batch
function Sign-FilesBatch {
    param(
        [string[]]$FilePaths,
        [Parameter(Mandatory = $true)]
        [string]$Thumbprint,
        [string]$TimestampServer,
        [int]$AttemptNumber = 1,
        [int]$MaxAttempts = 10,
        [switch]$CheckUnsignedAfterFailure = $false
    )
    
    if ($FilePaths.Count -eq 0) {
        return @{ Success = $true; UnsignedFiles = @() }
    }
    
    $totalFiles = $FilePaths.Count
    
    if ($AttemptNumber -eq 1) {
        Write-Host "Signing $totalFiles file(s) in batch (you will be prompted for PIN once)..." -ForegroundColor Gray
        Write-Host "Please enter your YubiKey PIN when prompted..." -ForegroundColor Yellow
    } else {
        Write-Host "Batch signing attempt $AttemptNumber of $MaxAttempts ($totalFiles file(s))..." -ForegroundColor Gray
        Write-Host "Please enter your YubiKey PIN when prompted..." -ForegroundColor Yellow
    }
    
    # Show progress indicator in Velopack style
    $activityName = "Code-sign application"
    $startTime = Get-Date
    $signedCount = 0
    
    Write-Host ""
    
    # Start progress at 0%
    Write-VelopackProgress -Activity $activityName -PercentComplete 0 -ElapsedTime (New-TimeSpan)
    
    # Capture signtool output and parse progress from "Successfully signed:" messages
    # Suppress terminating errors so we can handle them gracefully and continue with retries
    $hasError = $false
    $signtoolExitCode = 0
    
    try {
        # Temporarily change error action to continue so signtool errors don't stop the script
        $oldErrorAction = $ErrorActionPreference
        $ErrorActionPreference = "Continue"
        
        & $signtoolPath sign `
            /sha1 $Thumbprint `
            /t $TimestampServer `
            /fd SHA256 `
            $FilePaths 2>&1 | ForEach-Object {
                # Parse output line by line
                $line = $_
                
                # Check if this line indicates a successfully signed file
                if ($line -match "Successfully signed:\s+(.+)") {
                    $signedCount++
                    $percentComplete = [math]::Round(($signedCount / $totalFiles) * 100)
                    $elapsedTime = (Get-Date) - $startTime
                    
                    # If we had an error, move to a new line before updating progress
                    if ($hasError) {
                        Write-Host ""
                        $hasError = $false
                    }
                    
                    # Update progress bar with current progress
                    Write-VelopackProgress -Activity $activityName -PercentComplete $percentComplete -ElapsedTime $elapsedTime
                }
                elseif ($line -match "Error|Warning|SignTool Error") {
                    # Error messages - output on a new line and mark that we had an error
                    if (-not $hasError) {
                        Write-Host "" # Move to new line first
                    }
                    Write-Host $line
                    $hasError = $true
                }
            }
        
        # Capture the exit code
        $signtoolExitCode = $LASTEXITCODE
        
        # Restore error action preference
        $ErrorActionPreference = $oldErrorAction
    }
    catch {
        # If we catch an exception, capture it but don't stop execution
        $signtoolExitCode = $LASTEXITCODE
        if ($hasError -eq $false) {
            Write-Host ""
        }
        Write-Host $_.Exception.Message
        $hasError = $true
    }
    finally {
        # Ensure error action is restored
        $ErrorActionPreference = "Stop"
    }
    
    # If we ended with an error, move to a new line before final progress update
    if ($hasError) {
        Write-Host ""
    }
    
    # Set LASTEXITCODE for the calling code to check
    $global:LASTEXITCODE = $signtoolExitCode
    
    # Update progress to 100% after completion
    $elapsedTime = (Get-Date) - $startTime
    Write-VelopackProgress -Activity $activityName -PercentComplete 100 -ElapsedTime $elapsedTime
    Write-Host "" # New line after progress
    
    if ($signtoolExitCode -eq 0) {
        # First attempt succeeded, assume all files are signed (don't check individually)
        return @{ Success = $true; UnsignedFiles = @() }
    } else {
        # Signing failed
        if ($CheckUnsignedAfterFailure) {
            # Only check which files are unsigned on first failure (slow operation)
            Write-Host "Batch signing failed. Checking which files are still unsigned..." -ForegroundColor Yellow
            $stillUnsigned = Get-UnsignedFiles -FilePaths $FilePaths
            if ($stillUnsigned.Count -gt 0) {
                Write-Host "Found $($stillUnsigned.Count) unsigned file(s). Failed file(s):" -ForegroundColor Yellow
                foreach ($failedFile in $stillUnsigned) {
                    $fileName = [System.IO.Path]::GetFileName($failedFile)
                    Write-Host "  - $fileName" -ForegroundColor Yellow
                }
            }
            return @{ Success = $false; UnsignedFiles = $stillUnsigned }
        } else {
            # On retries, assume all files in the list are still unsigned (already checked)
            Write-Host "Batch signing failed. Retrying $($FilePaths.Count) file(s)..." -ForegroundColor Yellow
            return @{ Success = $false; UnsignedFiles = $FilePaths }
        }
    }
}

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
    
    # Convert 4-part version to 3-part SemVer if needed (e.g., 1.2.0.0 -> 1.2.0)
    if ($Version -match '^(\d+)\.(\d+)\.(\d+)\.(\d+)$') {
        $Version = "$($matches[1]).$($matches[2]).$($matches[3])"
        Write-Host "Converted to SemVer: $Version" -ForegroundColor Gray
    } elseif ($Version -notmatch '^\d+\.\d+\.\d+$') {
        Write-Host "Error: Version format '$Version' is not SemVer compliant" -ForegroundColor Red
        Write-Host "Expected format: X.Y.Z (e.g., 1.2.0)" -ForegroundColor Red
        exit 1
    }
} else {
    Write-Host ""
    Write-Host "Step 3: Using provided version: $Version" -ForegroundColor Green
    
    # Ensure provided version is SemVer format
    if ($Version -match '^(\d+)\.(\d+)\.(\d+)\.(\d+)$') {
        $Version = "$($matches[1]).$($matches[2]).$($matches[3])"
        Write-Host "Converted to SemVer: $Version" -ForegroundColor Gray
    } elseif ($Version -notmatch '^\d+\.\d+\.\d+$') {
        Write-Host "Error: Version format '$Version' is not SemVer compliant" -ForegroundColor Red
        Write-Host "Expected format: X.Y.Z (e.g., 1.2.0)" -ForegroundColor Red
        exit 1
    }
}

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

# Step 5: Pre-sign all files with HSM certificate (production only)
Write-Host ""
if ($TestChannel) {
    Write-Host "Step 5: Skipping Authenticode pre-sign (unsigned test channel)" -ForegroundColor Green
    Write-Host "Windows will show the usual unsigned-publisher warning on install." -ForegroundColor Yellow
} else {
Write-Host "Step 5: Pre-signing all files with HSM certificate..." -ForegroundColor Green
Write-Host "This will require PIN entry, but only once for all files." -ForegroundColor Gray

# Find all signable files (.exe and .dll, excluding native DLLs that can't be signed)
$exeFiles = Get-ChildItem -Path $publishDir -Filter "*.exe" -Recurse -File
$dllFiles = Get-ChildItem -Path $publishDir -Filter "*.dll" -Recurse -File

# Filter out native DLLs that cannot be signed
$filesToSign = @()
$filesToSign += $exeFiles
$filesToSign += $dllFiles | Where-Object {
    $_.Name -notmatch "MathNet\.Numerics\.MKL\.dll$" -and
    $_.Name -notmatch "libMathNetNumericsMKL\.dll$" -and
    $_.Name -notmatch "libiomp5md\.dll$"
}

if ($filesToSign.Count -eq 0) {
    Write-Host "Warning: No files found to sign." -ForegroundColor Yellow
} else {
    Write-Host "Found $($filesToSign.Count) files to sign..." -ForegroundColor Gray
    
    # Build file list for signtool
    $filePaths = $filesToSign | ForEach-Object { $_.FullName }

    # Skip files that already verify as signed. signtool sign replaces an existing signature, so signing them put the
    # University certificate on Microsoft and other vendor binaries, but only when the first batch succeeded (retries
    # already skipped signed files), so releases differed. Our own files left unchanged since the last publish keep
    # their signature too and stay byte-identical, which keeps them out of the Velopack delta.
    Write-Host "Checking which of $($filePaths.Count) files are already signed..." -ForegroundColor Gray
    $unsignedFiles = @(Get-UnsignedFiles -FilePaths $filePaths)
    $alreadySignedCount = $filePaths.Count - $unsignedFiles.Count
    Write-Host "Keeping the existing signature on $alreadySignedCount file(s); signing $($unsignedFiles.Count) file(s)" -ForegroundColor Gray
    $signCount = $unsignedFiles.Count

    # Sign the remaining files in batches, retrying only unsigned files
    $maxAttempts = 10
    $attempt = 1
    $allSigned = ($unsignedFiles.Count -eq 0)
    
    while ($attempt -le $maxAttempts -and $unsignedFiles.Count -gt 0) {
        # Only check unsigned files on first failure, not on retries
        $checkUnsigned = ($attempt -eq 1)
        $result = Sign-FilesBatch -FilePaths $unsignedFiles -Thumbprint $CertificateThumbprint -TimestampServer $TimestampUrl -AttemptNumber $attempt -MaxAttempts $maxAttempts -CheckUnsignedAfterFailure:$checkUnsigned
        
        if ($result.Success) {
            $allSigned = $true
            break
        }
        
        $unsignedFiles = $result.UnsignedFiles
        
        if ($unsignedFiles.Count -gt 0) {
            $attempt++
            if ($attempt -le $maxAttempts) {
                Write-Host "" -ForegroundColor Yellow
                Write-Host "Attempt $($attempt - 1) failed. $($unsignedFiles.Count) file(s) remain unsigned. Retrying..." -ForegroundColor Yellow
                Start-Sleep -Seconds 1  # Brief pause between batch retries
            }
        }
    }
    
    if ($allSigned) {
        Write-Host "Successfully pre-signed $signCount file(s); $alreadySignedCount already signed" -ForegroundColor Green
        if ($attempt -gt 1) {
            Write-Host "(Completed after $attempt batch attempt(s))" -ForegroundColor Gray
        }
    } else {
        Write-Host "" -ForegroundColor Red
        Write-Host "Error: Failed to sign $($unsignedFiles.Count) file(s) after $maxAttempts batch attempts:" -ForegroundColor Red
        foreach ($failedFile in $unsignedFiles) {
            Write-Host "  - $failedFile" -ForegroundColor Red
        }
        Write-Host "" -ForegroundColor Red
        Write-Host "Check your YubiKey is connected and functioning properly." -ForegroundColor Yellow
        exit 1
    }
}
}

# Step 6: Package with Velopack (skip signing since files are already signed)
Write-Host ""
Write-Host "Step 6: Packaging with Velopack (files already signed)..." -ForegroundColor Green

# NOTE: Files are already pre-signed in Step 5, so we intentionally do NOT provide
# --signParams here. Velopack will warn "No signing parameters provided, X file(s) will not be signed"
# but this is EXPECTED and not an error - the files are already signed from Step 5.
# We skip signing during packaging to avoid multiple PIN prompts.

# Ensure release directory exists
if (-not (Test-Path $releaseDir)) {
    New-Item -ItemType Directory -Path $releaseDir -Force | Out-Null
}

# Check for previous release package (needed for delta generation)
Write-Host "Checking for previous release package..." -ForegroundColor Gray
$previousPackage = Get-PreviousReleasePackage -ReleaseDir $releaseDir -CurrentVersion $Version -PackId $PackId

if ($null -eq $previousPackage) {
    Write-Host "Previous release package not found locally." -ForegroundColor Yellow
    Write-Host "Attempting to download from server..." -ForegroundColor Gray
    $previousPackage = Download-PreviousRelease -ReleaseDir $releaseDir -ReleaseUrl $ReleaseUrl -PackId $PackId
    
    if ($null -eq $previousPackage) {
        Write-Host "No previous release available. Delta packages will not be generated for this release." -ForegroundColor Yellow
        Write-Host "This is normal for the first release or if the server is not accessible." -ForegroundColor Gray
    }
} else {
    Write-Host "Found previous release package: $($previousPackage.Name)" -ForegroundColor Green
    Write-Host "Delta packages will be generated automatically." -ForegroundColor Gray
}

# Preserve existing .nupkg files and RELEASES file for delta generation
# Only clean up files that would conflict with the new build (Setup.exe, versioned directories)
Write-Host "Preserving previous release packages for delta generation..." -ForegroundColor Gray

# Remove only Setup.exe files (we'll create a new one)
$setupFiles = Get-ChildItem -Path $releaseDir -Filter "*Setup.exe" -File
if ($setupFiles.Count -gt 0) {
    Write-Host "Removing old Setup.exe files..." -ForegroundColor Gray
    $setupFiles | Remove-Item -Force
}

# Remove versioned subdirectories if they exist (Velopack may create these)
$versionedDirs = Get-ChildItem -Path $releaseDir -Directory | Where-Object { $_.Name -match '^\d+\.\d+\.\d+$' }
if ($versionedDirs.Count -gt 0) {
    Write-Host "Removing old versioned directories..." -ForegroundColor Gray
    $versionedDirs | Remove-Item -Recurse -Force
}

# A pack that was never deployed leaves its version in releases.win.json, and vpk refuses to pack that version again
# ("There is a release in channel win which is equal or greater to the current version"). Drop that version's feed
# entries and packages so the rerun replaces it and builds its delta from the release before it. A version the server
# feed already lists is never removed: users have it, and repacking it would ship different files under the same version.
$localFeedPath = Join-Path $releaseDir "releases.win.json"
if (Test-Path $localFeedPath) {
    $localFeed = Get-Content $localFeedPath -Raw | ConvertFrom-Json
    $staleAssets = @($localFeed.Assets | Where-Object { $_.Version -eq $Version })
    if ($staleAssets.Count -gt 0) {
        try {
            $serverFeed = Invoke-RestMethod -Uri "$ReleaseUrl/releases.win.json" -UseBasicParsing
        } catch {
            Write-Host "Error: $releaseDir already holds version $Version and the server feed $ReleaseUrl could not be read to check whether it was deployed: $($_.Exception.Message)" -ForegroundColor Red
            exit 1
        }
        if (@($serverFeed.Assets | Where-Object { $_.Version -eq $Version }).Count -gt 0) {
            Write-Host "Error: version $Version is already deployed to $ReleaseUrl. Raise ApplicationVersion in Viking.csproj (or pass -Version)." -ForegroundColor Red
            exit 1
        }
        Write-Host "Version $Version was packed before but never deployed; replacing it:" -ForegroundColor Yellow
        foreach ($asset in $staleAssets) {
            $assetPath = Join-Path $releaseDir $asset.FileName
            if (Test-Path $assetPath) {
                Write-Host "  Removing $($asset.FileName)" -ForegroundColor Yellow
                Remove-Item -LiteralPath $assetPath -Force
            }
        }
        $localFeed.Assets = @($localFeed.Assets | Where-Object { $_.Version -ne $Version })
        [System.IO.File]::WriteAllText($localFeedPath, ($localFeed | ConvertTo-Json -Depth 5 -Compress))
        Write-Host "  Removed $($staleAssets.Count) $Version entr(ies) from releases.win.json" -ForegroundColor Yellow
    }
}

# Keep all .nupkg files and RELEASES file - these are needed for delta generation
$preservedNupkg = Get-ChildItem -Path $releaseDir -Filter "*.nupkg" -File
$preservedReleases = Get-ChildItem -Path $releaseDir -Filter "RELEASES" -File

if ($preservedNupkg.Count -gt 0) {
    Write-Host "Preserving $($preservedNupkg.Count) existing .nupkg file(s) for delta generation" -ForegroundColor Green
}
if ($preservedReleases.Count -gt 0) {
    Write-Host "Preserving RELEASES file" -ForegroundColor Green
}

Write-Host "Packaging application..." -ForegroundColor Gray
Write-Host "Using version: $Version" -ForegroundColor Cyan
Write-Host "Pack directory: $publishDir" -ForegroundColor Gray
Write-Host "Output directory: $releaseDir" -ForegroundColor Gray

# Validate version format before calling vpk
if ($Version -notmatch '^\d+\.\d+\.\d+$') {
    Write-Host "Error: Invalid version format '$Version'. Expected SemVer format (e.g., 1.2.0)" -ForegroundColor Red
    exit 1
}

# Check if main executable exists
$mainExePath = Join-Path $publishDir "Viking.exe"
if (-not (Test-Path $mainExePath)) {
    Write-Host "Error: Main executable not found at $mainExePath" -ForegroundColor Red
    Write-Host "Please ensure the build completed successfully." -ForegroundColor Yellow
    exit 1
}

# Don't provide any signing parameters - files are already pre-signed in Step 5 (production)
# or intentionally unsigned for the test channel.
if ($TestChannel) {
    Write-Host "Packing unsigned Viking Test (no --signParams)" -ForegroundColor Gray
} else {
    Write-Host "Skipping signing during packaging (files already pre-signed in Step 5)" -ForegroundColor Gray
    Write-Host "Note: Velopack may warn about unsigned files - this is expected and safe to ignore." -ForegroundColor Gray
}

$packArgs = @(
    "pack",
    "--packId", $PackId,
    "--packTitle", $PackTitle,
    "--packVersion", $Version,
    "--packDir", $publishDir,
    "--mainExe", "Viking.exe",
    # Viking ships 64-bit only; without --runtime vpk labels the package x86.
    "--runtime", "win-x64",
    "--outputDir", $releaseDir,
    "--verbose"
)
if (Test-Path $iconPath) {
    $packArgs += @("--icon", $iconPath)
    Write-Host "Icon: $iconPath" -ForegroundColor Gray
} else {
    Write-Host "Warning: icon not found at $iconPath; Velopack will use defaults" -ForegroundColor Yellow
}

vpk @packArgs

if ($LASTEXITCODE -ne 0) {
    Write-Host "Error: Velopack packaging failed with exit code $LASTEXITCODE" -ForegroundColor Red
    Write-Host "Check the error messages above for details." -ForegroundColor Yellow
    exit $LASTEXITCODE
}

# Verify output was created
# Velopack creates Setup.exe with pattern: {PackId}-win-Setup.exe
$setupExe = Join-Path $releaseDir $setupExeName
$versionedDir = Join-Path $releaseDir $Version
$setupExeInVersionedDir = Join-Path $versionedDir $setupExeName

# Also check for generic Setup.exe (in case Velopack changes naming)
$setupExeGeneric = Join-Path $releaseDir "Setup.exe"
$setupExeGenericVersioned = Join-Path $versionedDir "Setup.exe"

if (Test-Path $setupExe) {
    Write-Host "Found $setupExeName in release directory" -ForegroundColor Gray
} elseif (Test-Path $setupExeInVersionedDir) {
    Write-Host "Found $setupExeName in versioned subdirectory: $versionedDir" -ForegroundColor Gray
    Move-Item $setupExeInVersionedDir $setupExe -Force
} elseif (Test-Path $setupExeGeneric) {
    Write-Host "Found Setup.exe in release directory (using generic name)" -ForegroundColor Gray
    $setupExe = $setupExeGeneric
} elseif (Test-Path $setupExeGenericVersioned) {
    Write-Host "Found Setup.exe in versioned subdirectory (using generic name)" -ForegroundColor Gray
    Move-Item $setupExeGenericVersioned $setupExeGeneric -Force
    $setupExe = $setupExeGeneric
} else {
    Write-Host "Error: Setup.exe was not created" -ForegroundColor Red
    Write-Host "Searched for:" -ForegroundColor Yellow
    Write-Host "  - $setupExe" -ForegroundColor Yellow
    Write-Host "  - $setupExeInVersionedDir" -ForegroundColor Yellow
    Write-Host "  - $setupExeGeneric" -ForegroundColor Yellow
    Write-Host "  - $setupExeGenericVersioned" -ForegroundColor Yellow
    Write-Host ""
    Write-Host "Contents of releases directory:" -ForegroundColor Yellow
    Get-ChildItem $releaseDir -Recurse | Select-Object FullName, Length | Format-Table
    exit 1
}

Write-Host "Packaging completed successfully!" -ForegroundColor Green

if ($TestChannel -and $setupExe -and (Test-Path $setupExe)) {
    $publicSetupExe = Join-Path $releaseDir $publicSetupExeName
    if ((Split-Path -Leaf $setupExe) -ne $publicSetupExeName) {
        Copy-Item -LiteralPath $setupExe -Destination $publicSetupExe -Force
        Write-Host "Public test installer alias: $publicSetupExeName (install URL filename under Software/VikingTest)" -ForegroundColor Cyan
    }
}

# Step 7: Sign Velopack-generated Setup.exe (production only)
Write-Host ""
$script:signingSuccess = $false
if ($TestChannel) {
    Write-Host "Step 7: Skipping Setup.exe Authenticode sign (unsigned test channel)" -ForegroundColor Green
    $script:signingSuccess = $true
} else {
    Write-Host "Step 7: Signing Velopack-generated Setup.exe with ECC certificate..." -ForegroundColor Green
    Write-Host "Note: .nupkg files are ZIP archives and cannot be signed with signtool.exe" -ForegroundColor Gray

    if ($setupExe -and (Test-Path $setupExe)) {
        Write-Host "Found Setup.exe: $setupExe" -ForegroundColor Gray
        Write-Host "Please enter your YubiKey PIN when prompted..." -ForegroundColor Yellow

        & $signtoolPath sign `
            /sha1 $CertificateThumbprint `
            /t $TimestampUrl `
            /fd SHA256 `
            "$setupExe"

        if ($LASTEXITCODE -eq 0) {
            Write-Host "Successfully signed Setup.exe!" -ForegroundColor Green
            $script:signingSuccess = $true
        } else {
            Write-Host "Error: Failed to sign Setup.exe (exit code $LASTEXITCODE)" -ForegroundColor Red
            Write-Host "Check your YubiKey is connected and PIN is correct." -ForegroundColor Yellow
            exit $LASTEXITCODE
        }
    } else {
        Write-Host "Error: Setup.exe not found" -ForegroundColor Red
        exit 1
    }
}

# Summary
Write-Host ""
Write-Host "========================================" -ForegroundColor Cyan
if ($TestChannel) {
    Write-Host "Viking Test Build Complete (unsigned)!" -ForegroundColor Green
} elseif ($script:signingSuccess) {
    Write-Host "Build and Sign Complete!" -ForegroundColor Green
} else {
    Write-Host "Build Complete (Signing Failed)" -ForegroundColor Yellow
}
Write-Host "========================================" -ForegroundColor Cyan

if ($script:signingSuccess) {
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
}
