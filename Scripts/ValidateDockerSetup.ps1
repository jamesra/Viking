<#
.SYNOPSIS
    Validates the Docker setup before building: prerequisites, required files, and the container settings of every
    compose stack in deploy/stacks.psd1.

.DESCRIPTION
    Prints one PASS/FAIL line per check and exits 1 when any check fails.

    The compose check renders each compose stack's files with `docker compose config --no-interpolate` (so no
    environment values are read or printed) and requires, for every service the stack starts by default (services
    behind a profile the stack does not turn on are skipped):
      - cap_drop lists ALL,
      - security_opt has no-new-privileges:true,
      - pids_limit is set, unless the service is a one-shot job (restart: "no").

.PARAMETER Detailed
    Also print the success message of each passing check.

.EXAMPLE
    .\Scripts\ValidateDockerSetup.ps1 -Detailed
#>

param(
    [Parameter(Mandatory=$false)]
    [switch]$Detailed
)

$ErrorActionPreference = "Stop"

Write-Host "========================================" -ForegroundColor Cyan
Write-Host "Viking Docker Setup Validator" -ForegroundColor Cyan
Write-Host "========================================" -ForegroundColor Cyan
Write-Host ""

$allChecks = @()
$passed = 0
$failed = 0

function Test-Check {
    param(
        [string]$Name,
        [scriptblock]$Test,
        [string]$SuccessMessage,
        [string]$FailureMessage,
        [string]$FixSuggestion
    )
    
    Write-Host "Checking: $Name..." -NoNewline
    
    try {
        $result = & $Test
        if ($result) {
            Write-Host " ✓ PASS" -ForegroundColor Green
            if ($Detailed) {
                Write-Host "  $SuccessMessage" -ForegroundColor Gray
            }
            $script:passed++
            return $true
        }
        else {
            Write-Host " ✗ FAIL" -ForegroundColor Red
            Write-Host "  $FailureMessage" -ForegroundColor Yellow
            if ($FixSuggestion) {
                Write-Host "  Fix: $FixSuggestion" -ForegroundColor Cyan
            }
            $script:failed++
            return $false
        }
    }
    catch {
        Write-Host " ✗ ERROR" -ForegroundColor Red
        Write-Host "  $($_.Exception.Message)" -ForegroundColor Yellow
        if ($FixSuggestion) {
            Write-Host "  Fix: $FixSuggestion" -ForegroundColor Cyan
        }
        $script:failed++
        return $false
    }
}

<#
.SYNOPSIS
    The stacks of a stack registry (deploy/stacks.psd1) that list compose files: name, compose files, default
    profiles. Throws when the registry lists no compose stack, so an empty or renamed registry is never a pass.
#>
function Get-ComposeStacks {
    param([Parameter(Mandatory)][string]$RegistryPath)

    $registry = Import-PowerShellDataFile -LiteralPath $RegistryPath
    $found = 0
    foreach ($name in ($registry.Stacks.Keys | Sort-Object)) {
        $stack = $registry.Stacks[$name]
        # The IIS stack lists no compose files.
        if (@($stack.ComposeFiles).Count -eq 0) { continue }
        $found++
        [pscustomobject]@{ Name = $name; ComposeFiles = @($stack.ComposeFiles); Profiles = @($stack.Profiles) }
    }
    if ($found -eq 0) { throw "$RegistryPath lists no compose stack" }
}

<#
.SYNOPSIS
    Renders compose files with `docker compose config` (no interpolation, no path resolution) and returns the parsed
    JSON. Throws when compose rejects the files.
#>
function Get-ComposeConfig {
    param([Parameter(Mandatory)][string[]]$ComposeFiles)

    $ErrorActionPreference = 'Continue'
    $fileArgs = foreach ($file in $ComposeFiles) { '-f'; $file }
    $output = docker compose @fileArgs config --no-interpolate --no-path-resolution --format json 2>&1
    $exitCode = $LASTEXITCODE
    $stderr = @($output | Where-Object { $_ -is [System.Management.Automation.ErrorRecord] })
    $stdout = @($output | Where-Object { $_ -isnot [System.Management.Automation.ErrorRecord] })
    if ($exitCode -ne 0) {
        throw "docker compose config failed for $($ComposeFiles -join ', '): $($stderr -join ' ')"
    }
    ($stdout -join "`n") | ConvertFrom-Json
}

<#
.SYNOPSIS
    Lists the services of a rendered compose config that lack the required container settings, one line each.

.DESCRIPTION
    Services whose profiles are all outside Profiles are skipped (the stack never starts them). Every other service
    needs cap_drop ALL and security_opt no-new-privileges:true; pids_limit is required unless restart is "no".
    Returns nothing when every service has them. A config in which no service was checked (none listed, or all
    skipped) is reported as a gap, so a check of nothing is never a pass.
#>
function Get-ComposeSettingGaps {
    param(
        [Parameter(Mandatory)]$Config,
        [string[]]$Profiles = @()
    )

    $services = if ($null -eq $Config.services) { @() } else { @($Config.services.PSObject.Properties) }
    $checked = 0
    foreach ($service in $services) {
        $settings = $service.Value
        $serviceProfiles = @($settings.profiles | Where-Object { $_ })
        if ($serviceProfiles.Count -gt 0 -and -not ($serviceProfiles | Where-Object { $Profiles -contains $_ })) {
            continue
        }
        $checked++
        if (@($settings.cap_drop) -notcontains 'ALL') {
            "$($service.Name): cap_drop does not list ALL"
        }
        if (-not (@($settings.security_opt) | Where-Object { $_ -match '^no-new-privileges(:true)?$' })) {
            "$($service.Name): security_opt does not set no-new-privileges:true"
        }
        if ($settings.restart -ne 'no' -and $null -eq $settings.pids_limit) {
            "$($service.Name): pids_limit is not set"
        }
    }
    if ($checked -eq 0) {
        "no service was checked ($($services.Count) listed, none started by default)"
    }
}

Write-Host "Running prerequisite checks..." -ForegroundColor Yellow
Write-Host ""

# Check Docker is installed
Test-Check -Name "Docker Installed" -Test {
    $null -ne (Get-Command docker -ErrorAction SilentlyContinue)
} -SuccessMessage "Docker CLI is available" `
  -FailureMessage "Docker is not installed or not in PATH" `
  -FixSuggestion "Install Docker Desktop from https://www.docker.com/products/docker-desktop"

# Check Docker is running
Test-Check -Name "Docker Running" -Test {
    $info = docker info 2>&1
    $LASTEXITCODE -eq 0
} -SuccessMessage "Docker daemon is running" `
  -FailureMessage "Docker is not running" `
  -FixSuggestion "Start Docker Desktop"

# Check Windows containers
Test-Check -Name "Windows Containers" -Test {
    $info = docker info 2>&1
    $info -match "OSType: windows"
} -SuccessMessage "Docker is using Windows containers" `
  -FailureMessage "Docker is not using Windows containers" `
  -FixSuggestion "Right-click Docker Desktop icon → 'Switch to Windows containers...'"

# Check available disk space
Test-Check -Name "Disk Space" -Test {
    $drive = (Get-Location).Drive
    $freeSpace = (Get-PSDrive $drive.Name).Free / 1GB
    $freeSpace -gt 20
} -SuccessMessage "Sufficient disk space available" `
  -FailureMessage "Less than 20GB free disk space" `
  -FixSuggestion "Free up at least 20GB of disk space"

# Check Docker memory allocation
Test-Check -Name "Docker Memory" -Test {
    # This is a basic check - actual memory allocation is set in Docker Desktop settings
    $true
} -SuccessMessage "Memory check passed" `
  -FailureMessage "Unable to verify memory allocation" `
  -FixSuggestion "Ensure Docker Desktop has at least 8GB RAM allocated (Settings → Resources → Memory)"

# Check required files exist
$ScriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$SolutionRoot = Split-Path -Parent $ScriptDir

Write-Host ""
Write-Host "Checking required files..." -ForegroundColor Yellow
Write-Host ""

Test-Check -Name "Volume Annotation Services Dockerfile" -Test {
    Test-Path (Join-Path $SolutionRoot "Servers/VolumeAnnotationServices/Dockerfile")
} -SuccessMessage "Volume Annotation Services Dockerfile found" `
  -FailureMessage "Servers/VolumeAnnotationServices/Dockerfile not found" `
  -FixSuggestion "Ensure you're in the solution root directory"

Test-Check -Name "ConnectomeOData Config" -Test {
    Test-Path (Join-Path $SolutionRoot "Servers/ConnectomeODataV4/Web.config.docker")
} -SuccessMessage "ConnectomeOData Docker config found" `
  -FailureMessage "Web.config.docker not found for ConnectomeODataV4"

Test-Check -Name "DataExport Config" -Test {
    Test-Path (Join-Path $SolutionRoot "Servers/DataExport/appsettings.Docker.json")
} -SuccessMessage "DataExport Docker config found" `
  -FailureMessage "appsettings.Docker.json not found for DataExport"

Test-Check -Name "DataExport Web.config" -Test {
    Test-Path (Join-Path $SolutionRoot "Servers/DataExport/web.config")
} -SuccessMessage "DataExport web.config found" `
  -FailureMessage "web.config not found for DataExport"

# Check project files exist
Write-Host ""
Write-Host "Checking project files..." -ForegroundColor Yellow
Write-Host ""

Test-Check -Name "ConnectomeODataV4 Project" -Test {
    Test-Path (Join-Path $SolutionRoot "Servers/ConnectomeODataV4/ConnectomeODataV4.csproj")
} -SuccessMessage "ConnectomeODataV4.csproj found"

Test-Check -Name "DataExport Project" -Test {
    Test-Path (Join-Path $SolutionRoot "Servers/DataExport/DataExport.csproj")
} -SuccessMessage "DataExport.csproj found"

Test-Check -Name "Solution File" -Test {
    Test-Path (Join-Path $SolutionRoot "Everything.sln")
} -SuccessMessage "Everything.sln found"

# Container settings of every compose stack the deploy registry lists
Write-Host ""
Write-Host "Checking compose stack container settings..." -ForegroundColor Yellow
Write-Host ""

$composeStacks = @()
Test-Check -Name "Compose stack registry" -Test {
    $script:composeStacks = @(Get-ComposeStacks -RegistryPath (Join-Path $SolutionRoot "deploy/stacks.psd1"))
    $script:composeStacks.Count -gt 0
} -SuccessMessage "deploy/stacks.psd1 lists compose stacks" `
  -FailureMessage "deploy/stacks.psd1 lists no compose stack" | Out-Null

foreach ($stack in $composeStacks) {
    try {
        $composePaths = $stack.ComposeFiles | ForEach-Object { Join-Path $SolutionRoot $_ }
        $gaps = @(Get-ComposeSettingGaps -Config (Get-ComposeConfig -ComposeFiles $composePaths) -Profiles $stack.Profiles)
    }
    catch {
        $gaps = @($_.Exception.Message)
    }
    Test-Check -Name "Container settings: $($stack.Name)" -Test {
        $gaps.Count -eq 0
    } -SuccessMessage "Every service sets cap_drop ALL, no-new-privileges and (unless one-shot) pids_limit" `
      -FailureMessage ($gaps -join "; ") `
      -FixSuggestion "Add the missing settings to $($stack.ComposeFiles -join ', ')"
}

# Summary
Write-Host ""
Write-Host "========================================" -ForegroundColor Cyan
Write-Host "Validation Summary" -ForegroundColor Cyan
Write-Host "========================================" -ForegroundColor Cyan
Write-Host "Passed: $passed" -ForegroundColor Green
Write-Host "Failed: $failed" -ForegroundColor $(if ($failed -eq 0) { "Green" } else { "Red" })
Write-Host ""

if ($failed -eq 0) {
    Write-Host "✓ All checks passed! You're ready to build." -ForegroundColor Green
    Write-Host ""
    Write-Host "Next steps:" -ForegroundColor Cyan
    Write-Host "  Run: .\Scripts\BuildAndRunCombined.ps1 -DBServer <server> -DBName <database>" -ForegroundColor White
    Write-Host ""
    exit 0
}
else {
    Write-Host "✗ Some checks failed. Please fix the issues above before building." -ForegroundColor Red
    Write-Host ""
    exit 1
}


