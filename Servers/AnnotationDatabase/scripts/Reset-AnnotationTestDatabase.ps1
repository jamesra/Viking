<#
.SYNOPSIS
    Drops and recreates AnnotationTest in the local annotation-sql container from the deploy script, with the seed
    rows the gRPC integration tests assume.

.DESCRIPTION
    Start-AnnotationTestStack.ps1 runs this before every test run, so each run starts from the same data and from the
    schema deployed databases have. Steps:
      1. Drop AnnotationTest and the container's VikingShared catalog, then create an empty VikingShared with
         AnnotationTest as its only member (Servers/SQL/DatabaseCreateUpdate/CreateUpdateSharedCatalog.sql), so the structure
         type IDs start at 1.
      2. Build it with Servers/SQL/DatabaseCreateUpdate/CreateUpdateDatabase.sql, the script that creates and upgrades
         every real annotation database. The template database name and Windows data folder are replaced with
         AnnotationTest and the container's /var/opt/mssql/data/. The script's two CREATE LOGIN statements fail the
         container's password policy; those logins are not used here.
      3. Check that DBVersion reached the highest step in the script.
      4. Insert StructureType 1, Structure 1 and Location 1 (test-seed.sql).
    It works only through `docker exec` into the container, so it cannot reach any other SQL Server, and it drops only
    AnnotationTest and the container's own VikingShared.

.PARAMETER ContainerName
    The local SQL Server container (profile local-sql of Servers/GrpcAnnotationService/docker-compose.yml).

.PARAMETER EnvFile
    Env file with MSSQL_SA_PASSWORD.

.EXAMPLE
    .\Servers\AnnotationDatabase\scripts\Reset-AnnotationTestDatabase.ps1
#>
[CmdletBinding()]
param(
    [string] $ContainerName = "viking-annotation-sql",
    [string] $EnvFile = "D:\Docker\Builds\AnnotationSql\.env"
)

$ErrorActionPreference = "Stop"

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..\..\..")).Path
$createUpdate = Join-Path $repoRoot "Servers\SQL\DatabaseCreateUpdate\CreateUpdateDatabase.sql"
$sharedCatalog = Join-Path $repoRoot "Servers\SQL\DatabaseCreateUpdate\CreateUpdateSharedCatalog.sql"
$seed = Join-Path $PSScriptRoot "test-seed.sql"

if (-not (Test-Path $EnvFile)) {
    throw "Missing env file: $EnvFile. Copy Servers/AnnotationDatabase/config-template/build/env-template.txt there first."
}
$saPassword = $null
Get-Content $EnvFile | ForEach-Object {
    if ($_ -match '^\s*MSSQL_SA_PASSWORD=(.+)\s*$') {
        $saPassword = $Matches[1].Trim().Trim('"').Trim("'")
    }
}
if ([string]::IsNullOrWhiteSpace($saPassword)) {
    throw "MSSQL_SA_PASSWORD not found in $EnvFile"
}

$sqlcmd = @("exec", "-i", $ContainerName, "/opt/mssql-tools18/bin/sqlcmd", "-S", "localhost", "-U", "sa", "-P", $saPassword, "-C")

# ROLLBACK IMMEDIATE ends connections a previous run left open, which would otherwise block the drop.
$drop = @"
IF DB_ID(N'AnnotationTest') IS NOT NULL
BEGIN
    ALTER DATABASE [AnnotationTest] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
    DROP DATABASE [AnnotationTest];
END
IF DB_ID(N'VikingShared') IS NOT NULL
BEGIN
    ALTER DATABASE [VikingShared] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
    DROP DATABASE [VikingShared];
END
"@
Write-Host "Dropping AnnotationTest and VikingShared in '$ContainerName' ..."
docker @sqlcmd -b -Q $drop
if ($LASTEXITCODE -ne 0) {
    throw "Could not drop AnnotationTest in '$ContainerName' (sqlcmd exit $LASTEXITCODE). Is the container running and healthy?"
}

# The server connects as sa (sysadmin), so no editor login is needed.
Write-Host "Creating an empty VikingShared catalog from $sharedCatalog ..."
Get-Content -Raw $sharedCatalog | docker @sqlcmd -I -b -v SEED_DATABASE=none MEMBERS=AnnotationTest EDITOR_LOGINS=none | Out-Null
if ($LASTEXITCODE -ne 0) {
    throw "CreateUpdateSharedCatalog.sql failed (sqlcmd exit $LASTEXITCODE)."
}

Write-Host "Building AnnotationTest from $createUpdate ..."
$script = Get-Content -Raw $createUpdate
# The script's sqlcmd variables have no defaults. A new database needs its name, folder and scale; the test database uses
# RC1's scale (2.176 nm per pixel, 70 nm sections). The two login passwords are fresh random ones each run (nothing logs
# in with them).
$scriptVars = @("-v", "DATABASE_NAME=AnnotationTest", "DATABASE_DIRECTORY=/var/opt/mssql/data/",
                "XY_SCALE_NM=2.176", "Z_SCALE_NM=70",
                "SECURITY_LOGIN_PASSWORD=$([guid]::NewGuid().ToString('N'))Aa1!",
                "MATLAB_LOGIN_PASSWORD=$([guid]::NewGuid().ToString('N'))Aa1!")
# No -b: the script runs on past the CREATE LOGIN failures; the DBVersion check below decides whether it worked.
$output = $script | docker @sqlcmd -I @scriptVars 2>&1
$lastStep = ([regex]::Matches((Get-Content -Raw $createUpdate), 'DBVersionID\s*=\s*(\d+)') | ForEach-Object { [int]$_.Groups[1].Value } | Measure-Object -Maximum).Maximum
$reached = (docker @sqlcmd -h -1 -W -Q "SET NOCOUNT ON; SELECT MAX(DBVersionID) FROM AnnotationTest.dbo.DBVersion" | Select-Object -First 1)
if ("$reached".Trim() -ne "$lastStep") {
    $output | Select-String -Pattern '^Msg \d+, Level 1[1-9]' -Context 0, 1 | Select-Object -First 20 | Out-Host
    throw "CreateUpdateDatabase.sql stopped at DBVersion '$reached', not $lastStep. The first errors are above."
}
Write-Host "AnnotationTest is at DBVersion $reached."

Write-Host "Seeding StructureType 1, Structure 1, Location 1 ..."
Get-Content -Raw $seed | docker @sqlcmd -I -b -d AnnotationTest
if ($LASTEXITCODE -ne 0) {
    throw "test-seed.sql failed (sqlcmd exit $LASTEXITCODE)."
}
Write-Host "AnnotationTest is reset."
