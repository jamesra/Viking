<#
.SYNOPSIS
    Shared steps for packing and deploying a Velopack release of a Viking-family desktop app.

.DESCRIPTION
    The release steps of Viking's PublishVelopack.ps1 and DeployVelopack.ps1, lifted out so other apps (Hamr first)
    release the same way: find signtool, pre-sign unsigned binaries with the ECC HSM certificate in one signtool run
    (one YubiKey PIN), find or download the previous full package for deltas, run vpk pack, locate and alias the
    Setup.exe, copy the release folder to a feed share and verify it.

    An app's own Publish/Deploy scripts build the app, choose its pack id, title, icon, main exe and feed, and call
    these functions. Signing is skipped by not calling Invoke-VelopackPreSign / Invoke-VelopackSignFile.

.NOTES
    Import with: Import-Module (Join-Path $PSScriptRoot '..\..\VelopackRelease\VelopackRelease.psm1') -Force
    Viking's own scripts still carry their copy of these steps; moving them onto this module is planned work in
    Viking-Net4.8 first.
#>

Set-StrictMode -Version Latest

$script:DefaultCertificateThumbprint = '41403cbc59209b576efe575775abe8f4a42da6ba'
$script:DefaultTimestampUrl = 'http://timestamp.sectigo.com'
$script:SignToolPath = $null

function Install-VelopackCli {
    <# .SYNOPSIS Installs the vpk global tool when it is missing. #>
    if (-not (dotnet tool list -g | Select-String 'vpk')) {
        Write-Host 'Velopack CLI not found. Installing...' -ForegroundColor Yellow
        dotnet tool install -g vpk
        if ($LASTEXITCODE -ne 0) { throw 'Failed to install the Velopack CLI (vpk).' }
    }
}

function ConvertTo-VelopackVersion {
    <# .SYNOPSIS Returns X.Y.Z from an X.Y.Z or X.Y.Z.W version; throws on anything else. #>
    param([Parameter(Mandatory)][string]$Version)
    if ($Version -match '^(\d+)\.(\d+)\.(\d+)\.(\d+)$') { return "$($matches[1]).$($matches[2]).$($matches[3])" }
    if ($Version -match '^\d+\.\d+\.\d+$') { return $Version }
    throw "Version '$Version' is not SemVer X.Y.Z (or X.Y.Z.W)."
}

function Find-SignTool {
    <# .SYNOPSIS Finds signtool.exe in the Windows SDK and remembers it for the signing functions. #>
    $sdkVersions = @('10.0.26100.0', '10.0.22621.0', '10.0.22000.0', '10.0.19041.0', '10.0.18362.0')
    $candidates = foreach ($v in $sdkVersions) { foreach ($a in 'x64', 'x86') { "${env:ProgramFiles(x86)}\Windows Kits\10\bin\$v\$a\signtool.exe" } }
    $candidates += foreach ($a in 'x64', 'x86') { "${env:ProgramFiles(x86)}\Windows Kits\10\bin\$a\signtool.exe" }
    $script:SignToolPath = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $script:SignToolPath) { throw 'signtool.exe not found. Install the Windows SDK.' }
    return $script:SignToolPath
}

function Test-FileSigned {
    <# .SYNOPSIS True when signtool verifies an Authenticode signature on the file. #>
    param([string]$FilePath)
    if (-not (Test-Path $FilePath)) { return $false }
    $old = $ErrorActionPreference
    try {
        $ErrorActionPreference = 'SilentlyContinue'
        $null = & $script:SignToolPath verify /pa "$FilePath" *>$null
        return $LASTEXITCODE -eq 0
    } catch { return $false } finally { $ErrorActionPreference = $old }
}

function Get-UnsignedFiles {
    <# .SYNOPSIS The subset of FilePaths with no valid signature. #>
    param([string[]]$FilePaths)
    $unsigned = @()
    $i = 0
    foreach ($f in $FilePaths) {
        $i++
        Write-Progress -Activity 'Checking signed files' -Status "File $i of $($FilePaths.Count)" -PercentComplete ([math]::Round($i / $FilePaths.Count * 100))
        if (-not (Test-FileSigned -FilePath $f)) { $unsigned += $f }
    }
    Write-Progress -Activity 'Checking signed files' -Completed
    return $unsigned
}

function Invoke-SignToolBatch {
    <#
    .SYNOPSIS Signs files in one signtool run through cmd.exe, so the YubiKey PIN is asked once.
    .DESCRIPTION PowerShell's call operator often breaks YubiKey PIN caching or hides the PIN dialog; cmd.exe keeps
    one native process and one PIN unlock for the whole list. Returns signtool's exit code.
    #>
    param([string[]]$FilePaths, [string]$Thumbprint, [string]$TimestampUrl)
    $quoted = ($FilePaths | ForEach-Object { '"{0}"' -f $_ }) -join ' '
    $cmdLine = '"{0}" sign /sha1 {1} /tr "{2}" /td SHA256 /fd SHA256 {3}' -f $script:SignToolPath, $Thumbprint, $TimestampUrl, $quoted
    Write-Host 'Enter the YubiKey PIN when the Windows dialog appears (check behind other windows).' -ForegroundColor Yellow
    $old = $ErrorActionPreference
    try { $ErrorActionPreference = 'Continue'; cmd.exe /c $cmdLine; return $LASTEXITCODE } finally { $ErrorActionPreference = $old }
}

function Invoke-VelopackPreSign {
    <#
    .SYNOPSIS Signs every .exe/.dll in PublishDir that has no valid signature yet, retrying up to 10 times.
    .DESCRIPTION Files that already verify keep their signature: vendor binaries keep their publisher's, and our own
    unchanged files stay byte-identical, which keeps them out of the Velopack delta.
    #>
    param(
        [Parameter(Mandatory)][string]$PublishDir,
        [string]$Thumbprint = $script:DefaultCertificateThumbprint,
        [string]$TimestampUrl = $script:DefaultTimestampUrl,
        [string[]]$ExcludePatterns = @('MathNet\.Numerics\.MKL\.dll$', 'libMathNetNumericsMKL\.dll$', 'libiomp5md\.dll$')
    )
    if (-not $script:SignToolPath) { Find-SignTool | Out-Null }
    $files = @(Get-ChildItem -Path $PublishDir -Recurse -File -Include *.exe, *.dll |
        Where-Object { $n = $_.Name; -not ($ExcludePatterns | Where-Object { $n -match $_ }) } |
        ForEach-Object FullName)
    $unsigned = @(Get-UnsignedFiles -FilePaths $files)
    Write-Host "Keeping the signature on $($files.Count - $unsigned.Count) file(s); signing $($unsigned.Count)" -ForegroundColor Gray
    for ($attempt = 1; $attempt -le 10 -and $unsigned.Count -gt 0; $attempt++) {
        if ((Invoke-SignToolBatch -FilePaths $unsigned -Thumbprint $Thumbprint -TimestampUrl $TimestampUrl) -eq 0) { return }
        $unsigned = @(Get-UnsignedFiles -FilePaths $unsigned)
        Write-Host "Attempt $attempt failed; $($unsigned.Count) file(s) still unsigned." -ForegroundColor Yellow
    }
    if ($unsigned.Count -gt 0) { throw "Failed to sign $($unsigned.Count) file(s): $($unsigned -join ', ')" }
}

function Invoke-VelopackSignFile {
    <# .SYNOPSIS Signs one file (the generated Setup.exe); throws on failure. #>
    param(
        [Parameter(Mandatory)][string]$FilePath,
        [string]$Thumbprint = $script:DefaultCertificateThumbprint,
        [string]$TimestampUrl = $script:DefaultTimestampUrl
    )
    if (-not $script:SignToolPath) { Find-SignTool | Out-Null }
    if ((Invoke-SignToolBatch -FilePaths @($FilePath) -Thumbprint $Thumbprint -TimestampUrl $TimestampUrl) -ne 0) {
        throw "Failed to sign $FilePath"
    }
}

function Get-PreviousVelopackPackage {
    <#
    .SYNOPSIS The newest <PackId>-X.Y.Z-full.nupkg in ReleaseDir older than Version, or, if none, the one vpk downloads
    from ReleaseUrl. Null when neither exists (first release, or feed unreachable): no delta is built then.
    #>
    param([Parameter(Mandatory)][string]$ReleaseDir, [Parameter(Mandatory)][string]$PackId,
          [Parameter(Mandatory)][string]$Version, [string]$ReleaseUrl)
    New-Item -ItemType Directory -Path $ReleaseDir -Force | Out-Null
    $current = [version]$Version
    $local = Get-ChildItem -Path $ReleaseDir -Filter "$PackId-*-full.nupkg" -File |
        Where-Object { $_.Name -match "^$([regex]::Escape($PackId))-(\d+\.\d+\.\d+)-full\.nupkg$" -and [version]$matches[1] -lt $current } |
        Sort-Object { [version]($_.Name -replace "^$([regex]::Escape($PackId))-|-full\.nupkg$", '') } -Descending |
        Select-Object -First 1
    if ($local) { return $local }
    if (-not $ReleaseUrl) { return $null }

    Write-Host "Downloading the previous release from $ReleaseUrl" -ForegroundColor Gray
    $old = $ErrorActionPreference
    try { $ErrorActionPreference = 'Continue'; vpk download http --url $ReleaseUrl --outputDir $ReleaseDir 2>&1 | Out-Host }
    finally { $ErrorActionPreference = $old }
    if ($LASTEXITCODE -ne 0) {
        Write-Host 'No previous release downloaded; this release has no delta package.' -ForegroundColor Yellow
        return $null
    }
    return Get-ChildItem -Path $ReleaseDir -Filter "$PackId-*-full.nupkg" -File | Sort-Object LastWriteTime -Descending | Select-Object -First 1
}

function Invoke-VelopackPack {
    <#
    .SYNOPSIS Runs vpk pack into ReleaseDir and returns the path of the Setup.exe it made.
    .DESCRIPTION Keeps earlier .nupkg files and RELEASES (needed for deltas), removes old Setup.exe files and versioned
    subfolders first. When PublicSetupName differs from Velopack's <PackId>-win-Setup.exe, a copy under that name is
    made as well (the feed's public install link).
    #>
    param(
        [Parameter(Mandatory)][string]$PackId,
        [Parameter(Mandatory)][string]$PackTitle,
        [Parameter(Mandatory)][string]$Version,
        [Parameter(Mandatory)][string]$PackDir,
        [Parameter(Mandatory)][string]$MainExe,
        [Parameter(Mandatory)][string]$ReleaseDir,
        [string]$IconPath,
        [string]$PublicSetupName,
        [string]$Runtime = 'win-x64'
    )
    if (-not (Test-Path (Join-Path $PackDir $MainExe))) { throw "Main executable $MainExe not found in $PackDir" }
    New-Item -ItemType Directory -Path $ReleaseDir -Force | Out-Null
    Get-ChildItem -Path $ReleaseDir -Filter '*Setup.exe' -File | Remove-Item -Force
    Get-ChildItem -Path $ReleaseDir -Directory | Where-Object Name -match '^\d+\.\d+\.\d+$' | Remove-Item -Recurse -Force

    $packArgs = @('pack', '--packId', $PackId, '--packTitle', $PackTitle, '--packVersion', $Version,
                  '--packDir', $PackDir, '--mainExe', $MainExe, '--runtime', $Runtime, '--outputDir', $ReleaseDir)
    if ($IconPath -and (Test-Path $IconPath)) { $packArgs += @('--icon', $IconPath) }
    vpk @packArgs
    if ($LASTEXITCODE -ne 0) { throw "vpk pack failed with exit code $LASTEXITCODE" }

    $setupName = "$PackId-win-Setup.exe"
    $setup = Join-Path $ReleaseDir $setupName
    $inVersionDir = Join-Path (Join-Path $ReleaseDir $Version) $setupName
    if (-not (Test-Path $setup) -and (Test-Path $inVersionDir)) { Move-Item $inVersionDir $setup -Force }
    if (-not (Test-Path $setup)) { throw "vpk did not produce $setupName in $ReleaseDir" }

    if ($PublicSetupName -and $PublicSetupName -ne $setupName) {
        Copy-Item -LiteralPath $setup -Destination (Join-Path $ReleaseDir $PublicSetupName) -Force
    }
    return $setup
}

function Publish-VelopackFeed {
    <#
    .SYNOPSIS Copies a release folder to a feed share and checks RELEASES and the public Setup.exe arrived.
    #>
    param([Parameter(Mandatory)][string]$ReleaseDir, [Parameter(Mandatory)][string]$ServerPath,
          [Parameter(Mandatory)][string]$SetupName)
    foreach ($f in 'RELEASES', $SetupName) {
        if (-not (Test-Path (Join-Path $ReleaseDir $f))) { throw "$f not found in $ReleaseDir; run the publish script first." }
    }
    New-Item -ItemType Directory -Path $ServerPath -Force | Out-Null
    Copy-Item -Path (Join-Path $ReleaseDir '*') -Destination $ServerPath -Recurse -Force
    foreach ($f in 'RELEASES', $SetupName) {
        if (-not (Test-Path (Join-Path $ServerPath $f))) { throw "$f did not arrive at $ServerPath" }
    }
    Write-Host "Deployed to $ServerPath" -ForegroundColor Green
}

Export-ModuleMember -Function Install-VelopackCli, ConvertTo-VelopackVersion, Find-SignTool, Invoke-VelopackPreSign,
    Invoke-VelopackSignFile, Get-PreviousVelopackPackage, Invoke-VelopackPack, Publish-VelopackFeed
