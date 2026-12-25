<#
.SYNOPSIS
    Shared steps for packing and deploying a Velopack release of a Viking-family desktop app.

.DESCRIPTION
    The release steps of Viking's PublishVelopack.ps1 and DeployVelopack.ps1, lifted out so other apps (Hamr first)
    release the same way: find signtool, pre-sign unsigned binaries with the ECC HSM certificate in one signtool run
    (one YubiKey PIN), find or download the previous full package for deltas, run vpk pack, sign and alias the
    Setup.exe, copy the release to a feed share and verify it.

    An app's own Publish/Deploy scripts build the app, choose its pack id, title, icon, main exe and feed, and call
    these functions. An unsigned channel skips Invoke-VelopackPreSign and leaves out -Sign on Invoke-VelopackPack.

.NOTES
    Import with: Import-Module (Join-Path $PSScriptRoot '..\..\VelopackRelease\VelopackRelease.psm1') -Force
    Used by Viking's and Hamr's PublishVelopack.ps1. The signing certificate and timestamp server are defined here only.
    Runs in Windows PowerShell 5.1 (Viking's PublishVelopack.cmd) and PowerShell 7.
#>

Set-StrictMode -Version Latest

# The University of Pittsburgh ECC code-signing certificate (YubiKey).
$script:CertificateThumbprint = '41403cbc59209b576efe575775abe8f4a42da6ba'
# RFC 3161. Any public timestamp server fits any certificate. Measured 2026-12-24 on five files: DigiCert 0.5 s, Sectigo 30 s.
$script:TimestampUrl = 'http://timestamp.digicert.com'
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

function Get-UnsignedFiles {
    <# .SYNOPSIS The subset of FilePaths with no valid embedded signature. #>
    param([string[]]$FilePaths)
    if (-not $script:SignToolPath) { Find-SignTool | Out-Null }
    $signed = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    # One signtool run per file takes 15 times as long. 100 paths of up to 260 characters fit Windows' 32,767 per command line.
    $filesPerRun = 100
    # An unsigned file is an error to signtool, and Windows PowerShell stops a script on error text by default.
    $ErrorActionPreference = 'Continue'
    for ($i = 0; $i -lt $FilePaths.Count; $i += $filesPerRun) {
        $some = $FilePaths[$i..([math]::Min($i + $filesPerRun, $FilePaths.Count) - 1)]
        & $script:SignToolPath verify /pa @some 2>$null | ForEach-Object {
            if ("$_" -match '^Successfully verified: (.+?)\s*$') { [void]$signed.Add($matches[1]) }
        }
    }
    return @($FilePaths | Where-Object { -not $signed.Contains($_) })
}

function Invoke-VelopackSign {
    <#
    .SYNOPSIS Signs FilePaths in one signtool run, so the YubiKey PIN is asked once; retries what stays unsigned.
    .DESCRIPTION signtool runs as its own process on this console. PowerShell's call operator often breaks YubiKey PIN
    caching or hides the PIN dialog.
    #>
    param([Parameter(Mandatory)][string[]]$FilePaths, [int]$MaxAttempts = 10)
    if (-not $script:SignToolPath) { Find-SignTool | Out-Null }
    $unsigned = $FilePaths
    for ($attempt = 1; $attempt -le $MaxAttempts; $attempt++) {
        Write-Host "Signing $($unsigned.Count) file(s). Enter the YubiKey PIN when the Windows dialog appears (check behind other windows)." -ForegroundColor Yellow
        $time = [System.Diagnostics.Stopwatch]::StartNew()
        $arguments = "sign /sha1 $script:CertificateThumbprint /tr $script:TimestampUrl /td SHA256 /fd SHA256 " +
            (($unsigned | ForEach-Object { "`"$_`"" }) -join ' ')
        $exitCode = (Start-Process -FilePath $script:SignToolPath -ArgumentList $arguments -NoNewWindow -Wait -PassThru).ExitCode
        # The files decide, not the exit code: a run that stopped halfway leaves some of them signed.
        $unsigned = @(Get-UnsignedFiles -FilePaths $unsigned)
        if ($unsigned.Count -eq 0) {
            Write-Host "Signed in $([math]::Round($time.Elapsed.TotalSeconds)) s, PIN entry included" -ForegroundColor Green
            return
        }
        Write-Host "Attempt $attempt failed (signtool exit code $exitCode); $($unsigned.Count) file(s) still unsigned." -ForegroundColor Yellow
        Start-Sleep -Seconds 1
    }
    throw "Failed to sign $($unsigned.Count) file(s): $($unsigned -join ', '). Check the YubiKey. If no PIN dialog appeared, run the script from its own console window."
}

function Invoke-VelopackPreSign {
    <#
    .SYNOPSIS Signs every .exe/.dll in PublishDir that has no valid signature yet.
    .DESCRIPTION Files that already verify keep their signature: vendor binaries keep their publisher's, and our own
    unchanged files stay byte-identical, which keeps them out of the Velopack delta.
    #>
    param(
        [Parameter(Mandatory)][string]$PublishDir,
        # Native libraries that signtool cannot sign.
        [string[]]$ExcludePatterns = @('MathNet\.Numerics\.MKL\.dll$', 'libMathNetNumericsMKL\.dll$', 'libiomp5md\.dll$')
    )
    $files = @(Get-ChildItem -Path $PublishDir -Recurse -File -Include *.exe, *.dll |
        Where-Object { $n = $_.Name; -not ($ExcludePatterns | Where-Object { $n -match $_ }) } |
        ForEach-Object FullName)
    if ($files.Count -eq 0) { throw "No .exe or .dll to sign in $PublishDir" }
    $unsigned = @(Get-UnsignedFiles -FilePaths $files)
    Write-Host "Keeping the signature on $($files.Count - $unsigned.Count) file(s)" -ForegroundColor Gray
    if ($unsigned.Count -gt 0) { Invoke-VelopackSign -FilePaths $unsigned }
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

function Remove-UndeployedVelopackPack {
    <#
    .SYNOPSIS Drops Version from ReleaseDir when it was packed there but never deployed, so vpk can pack it again.
    .DESCRIPTION vpk refuses a version its release folder already lists. A version the feed at ReleaseUrl lists is never
    removed: users have it, and repacking it would ship different files under the same version.
    #>
    param([Parameter(Mandatory)][string]$ReleaseDir, [Parameter(Mandatory)][string]$Version, [Parameter(Mandatory)][string]$ReleaseUrl)
    $indexPath = Join-Path $ReleaseDir 'releases.win.json'
    if (-not (Test-Path $indexPath)) { return }
    $index = Get-Content $indexPath -Raw | ConvertFrom-Json
    $stale = @($index.Assets | Where-Object Version -eq $Version)
    if ($stale.Count -eq 0) { return }

    try { $deployed = @((Invoke-RestMethod -Uri "$ReleaseUrl/releases.win.json" -UseBasicParsing).Assets) }
    catch {
        # A feed that does not exist yet has deployed nothing; any other failure leaves the question open.
        if (-not $_.Exception.PSObject.Properties['Response'] -or [int]$_.Exception.Response.StatusCode -ne 404) {
            throw "$ReleaseDir already holds $Version, and $ReleaseUrl could not be read to check whether it was deployed: $($_.Exception.Message)"
        }
        $deployed = @()
    }
    if (@($deployed | Where-Object Version -eq $Version).Count -gt 0) { throw "Version $Version is already deployed to $ReleaseUrl. Raise the version." }

    Write-Host "Version $Version was packed before but never deployed; replacing it." -ForegroundColor Yellow
    foreach ($asset in $stale) {
        $path = Join-Path $ReleaseDir $asset.FileName
        if (Test-Path $path) { Remove-Item -LiteralPath $path -Force }
    }
    $index.Assets = @($index.Assets | Where-Object Version -ne $Version)
    [System.IO.File]::WriteAllText($indexPath, ($index | ConvertTo-Json -Depth 5 -Compress))
}

function Invoke-VelopackPack {
    <#
    .SYNOPSIS Runs vpk pack into ReleaseDir and returns the path of the Setup.exe it made.
    .DESCRIPTION Keeps earlier .nupkg files and RELEASES (needed for deltas), removes old Setup.exe files and versioned
    subfolders first. When PublicSetupName differs from Velopack's <PackId>-win-Setup.exe, a copy under that name is
    made as well (the feed's public install link). vpk warns that files will not be signed: they already are, by
    Invoke-VelopackPreSign.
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
        # Feed the release goes to; asked whether Version is out when it was packed here before.
        [Parameter(Mandatory)][string]$ReleaseUrl,
        # Sign the Setup.exe (a second PIN).
        [switch]$Sign,
        [string]$Runtime = 'win-x64'
    )
    if (-not (Test-Path (Join-Path $PackDir $MainExe))) { throw "Main executable $MainExe not found in $PackDir" }
    New-Item -ItemType Directory -Path $ReleaseDir -Force | Out-Null
    Remove-UndeployedVelopackPack -ReleaseDir $ReleaseDir -Version $Version -ReleaseUrl $ReleaseUrl
    Get-ChildItem -Path $ReleaseDir -Filter '*Setup.exe' -File | Remove-Item -Force
    Get-ChildItem -Path $ReleaseDir -Directory | Where-Object Name -match '^\d+\.\d+\.\d+$' | Remove-Item -Recurse -Force

    $packArgs = @('pack', '--packId', $PackId, '--packTitle', $PackTitle, '--packVersion', $Version,
                  '--packDir', $PackDir, '--mainExe', $MainExe, '--runtime', $Runtime, '--outputDir', $ReleaseDir)
    if ($IconPath -and (Test-Path $IconPath)) { $packArgs += @('--icon', $IconPath) }
    vpk @packArgs | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "vpk pack failed with exit code $LASTEXITCODE" }

    $setupName = "$PackId-win-Setup.exe"
    $setup = Join-Path $ReleaseDir $setupName
    $inVersionDir = Join-Path (Join-Path $ReleaseDir $Version) $setupName
    if (-not (Test-Path $setup) -and (Test-Path $inVersionDir)) { Move-Item $inVersionDir $setup -Force }
    if (-not (Test-Path $setup)) { throw "vpk did not produce $setupName in $ReleaseDir" }
    if ($Sign) { Invoke-VelopackSign -FilePaths $setup }

    if ($PublicSetupName -and $PublicSetupName -ne $setupName) {
        Copy-Item -LiteralPath $setup -Destination (Join-Path $ReleaseDir $PublicSetupName) -Force
    }
    return $setup
}

function Publish-VelopackFeed {
    <#
    .SYNOPSIS Copies what users download from a release folder to a feed share: the newest full package, every delta
    and the public Setup.exe.
    .DESCRIPTION An installed app updates from its own copy of its full package plus the deltas since, or from the newest
    full package, so older full packages only fill the server's disk. They are left out of the feed's index and removed
    from the feed; ReleaseDir keeps them. Deltas the feed already lists stay listed.
    Packages and Setup.exe go first, each checked that it arrived whole, and the index last, so a copy that stops
    (a full disk) leaves the feed offering the release before.
    #>
    param([Parameter(Mandatory)][string]$ReleaseDir, [Parameter(Mandatory)][string]$ServerPath,
          [Parameter(Mandatory)][string]$SetupName)
    $indexName = 'releases.win.json'
    $indexPath = Join-Path $ReleaseDir $indexName
    foreach ($f in $indexPath, (Join-Path $ReleaseDir $SetupName)) {
        if (-not (Test-Path $f)) { throw "$f not found; run the publish script first." }
    }
    New-Item -ItemType Directory -Path $ServerPath -Force | Out-Null

    $index = Get-Content $indexPath -Raw | ConvertFrom-Json
    $newestFull = $index.Assets | Where-Object Type -eq 'Full' | Sort-Object { [version]$_.Version } -Descending | Select-Object -First 1
    if (-not $newestFull) { throw "$indexPath lists no full package." }
    $deltas = @($index.Assets | Where-Object Type -eq 'Delta')
    foreach ($name in @($newestFull.FileName) + @($deltas | ForEach-Object FileName) + $SetupName) {
        $from = Join-Path $ReleaseDir $name
        $to = Join-Path $ServerPath $name
        $hash = (Get-FileHash -LiteralPath $from).Hash
        if ((Test-Path $to) -and (Get-FileHash -LiteralPath $to).Hash -eq $hash) { continue }
        Copy-Item -LiteralPath $from -Destination $to -Force
        if ((Get-FileHash -LiteralPath $to).Hash -ne $hash) { throw "$name did not arrive whole at $ServerPath" }
        Write-Host "Copied $name" -ForegroundColor Gray
    }

    $serverIndexPath = Join-Path $ServerPath $indexName
    if (Test-Path $serverIndexPath) {
        $listed = @($deltas | ForEach-Object FileName)
        $deltas += @((Get-Content $serverIndexPath -Raw | ConvertFrom-Json).Assets | Where-Object {
            $_.Type -eq 'Delta' -and $listed -notcontains $_.FileName -and (Test-Path (Join-Path $ServerPath $_.FileName)) })
    }
    $index.Assets = @($newestFull) + @($deltas | Sort-Object { [version]$_.Version } -Descending)
    # RELEASES is the same list for apps installed before Velopack; it holds full packages only.
    $legacy = Get-Content (Join-Path $ReleaseDir 'RELEASES') | Where-Object { $_ -like "* $($newestFull.FileName) *" }
    $texts = [ordered]@{ 'RELEASES' = "$legacy"; $indexName = ($index | ConvertTo-Json -Depth 5 -Compress) }
    foreach ($name in $texts.Keys) {
        # Written beside the old file and moved over it, so a full disk cannot leave a cut-off index.
        $to = Join-Path $ServerPath $name
        [System.IO.File]::WriteAllText("$to.new", $texts[$name])
        Move-Item -LiteralPath "$to.new" -Destination $to -Force
    }

    $fullName = "^$([regex]::Escape($newestFull.PackageId))-(\d+\.\d+\.\d+)-full\.nupkg$"
    Get-ChildItem -LiteralPath $ServerPath -File |
        Where-Object { $_.Name -match $fullName -and [version]$matches[1] -lt [version]$newestFull.Version } |
        ForEach-Object {
            Remove-Item -LiteralPath $_.FullName -Force
            Write-Host "Removed $($_.Name), which $($newestFull.FileName) replaces" -ForegroundColor Gray
        }
    Write-Host "Deployed to $ServerPath" -ForegroundColor Green
}

Export-ModuleMember -Function Install-VelopackCli, ConvertTo-VelopackVersion, Invoke-VelopackPreSign,
    Invoke-VelopackSign, Get-PreviousVelopackPackage, Invoke-VelopackPack, Publish-VelopackFeed
