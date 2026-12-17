<#
.SYNOPSIS
    Tests an Identity database migration in a throwaway SQL Server container: up, down and up again.

.DESCRIPTION
    Never touches a real database. The script:
      1. starts a new SQL Server container on a free 127.0.0.1 port, with a random sa password that is never printed;
      2. migrates an empty IdentityViking database to the migration before -Migration;
      3. runs each -SeedSql file (one sqlcmd call per file, so a failed insert in one file can't hide the others);
      4. applies -Migration (up), reverts it (down), and applies it again (up);
      5. runs each -CheckSql file and prints its output;
      6. removes the container (unless -Keep).
    It stops at the first step that fails.

    Seed rows: AspNetUsers rows need RegistrationDate, GivenName and FamilyName.

.PARAMETER Migration
    Migration to test (its name or full id). Default: the newest migration in Identity.DataContext.

.PARAMETER SeedSql
    SQL files run after the database reaches the previous migration, before the migration under test.

.PARAMETER CheckSql
    SQL files run after the last "up", to show what the migration did to the seeded rows.

.PARAMETER Keep
    Leave the container running and print how to connect (the password is in the container's MSSQL_SA_PASSWORD).

.EXAMPLE
    pwsh Servers/Identity.DataContext/scripts/Test-Migration.ps1 -SeedSql seed-users.sql -CheckSql check-groups.sql
#>
[CmdletBinding()]
param(
    [string]$Migration,
    [string[]]$SeedSql = @(),
    [string[]]$CheckSql = @(),
    [string]$Image = 'mcr.microsoft.com/mssql/server:2022-latest',
    [switch]$Keep
)

$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot

foreach ($file in $SeedSql + $CheckSql) {
    if (-not (Test-Path -LiteralPath $file)) { throw "SQL file not found: $file" }
}

# Migrations in order (no database needed).
Push-Location $project
try {
    $names = @(dotnet ef migrations list --no-connect --no-color --prefix-output 2>&1 |
        Where-Object { $_ -match '^data:\s+(\S+)' } | ForEach-Object { $Matches[1] })
    if ($LASTEXITCODE -ne 0 -or $names.Count -eq 0) { throw "dotnet ef migrations list failed (exit $LASTEXITCODE)." }
}
finally { Pop-Location }

if (-not $Migration) { $Migration = $names[-1] }
$index = [Array]::FindIndex([string[]]$names, [Predicate[string]] { param($n) $n -eq $Migration -or $n -like "*_$Migration" })
if ($index -lt 0) { throw "Migration '$Migration' not found. Known: $($names -join ', ')" }
$target = $names[$index]
$previous = if ($index -gt 0) { $names[$index - 1] } else { '0' }
Write-Host "Testing $target (previous: $previous)"

# Free loopback port and a random password (letters, digits and symbols to meet SQL Server's policy).
$listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
$listener.Start(); $port = $listener.LocalEndpoint.Port; $listener.Stop()
$password = 'Aa1!' + [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(18)).Replace('/', 'x').Replace('+', 'y')
$container = "identity-migration-test-$([Guid]::NewGuid().ToString('N').Substring(0, 8))"

$env:MSSQL_SA_PASSWORD = $password
docker run -d --name $container -e ACCEPT_EULA=Y -e MSSQL_SA_PASSWORD -p "127.0.0.1:${port}:1433" $Image | Out-Null
Remove-Item Env:MSSQL_SA_PASSWORD
if ($LASTEXITCODE -ne 0) { throw "docker run failed (exit $LASTEXITCODE)." }

# Runs a query or a file with sqlcmd inside the container and returns only its exit code; the output goes to the
# host (or nowhere with -Quiet). The password reaches sqlcmd through SQLCMDPASSWORD, never the command line.
function Invoke-ContainerSql {
    param([string]$Query, [string]$File, [string]$Database = 'master', [switch]$Quiet)
    $sqlArgs = @('exec', '-e', 'SQLCMDPASSWORD', $container, '/opt/mssql-tools18/bin/sqlcmd', '-S', 'localhost', '-U', 'sa', '-C', '-b', '-d', $Database)
    $env:SQLCMDPASSWORD = $password
    try {
        if ($File) {
            $inside = "/tmp/$([IO.Path]::GetFileName($File))"
            docker cp $File "${container}:$inside" | Out-Null
            $sqlArgs += @('-i', $inside)
        }
        else { $sqlArgs += @('-Q', $Query) }
        if ($Quiet) { docker @sqlArgs *> $null } else { docker @sqlArgs | Out-Host }
        return $LASTEXITCODE
    }
    finally { Remove-Item Env:SQLCMDPASSWORD -ErrorAction SilentlyContinue }
}

function Update-Database([string]$To) {
    Write-Host "dotnet ef database update $To"
    Push-Location $project
    try { dotnet ef database update $To --no-color; if ($LASTEXITCODE -ne 0) { throw "database update $To failed (exit $LASTEXITCODE)." } }
    finally { Pop-Location }
}

try {
    $tries = 0
    while ((Invoke-ContainerSql -Query 'SELECT 1' -Quiet) -ne 0) {
        if (++$tries -ge 60) { throw "SQL Server in $container did not start within 2 minutes." }
        [Threading.Thread]::Sleep(2000)
    }

    $env:ConnectionStrings__IdentityConnection =
        "Server=127.0.0.1,$port;Database=IdentityViking;User ID=sa;Password=$password;TrustServerCertificate=True;MultipleActiveResultSets=true"

    Update-Database $previous
    foreach ($file in $SeedSql) {
        Write-Host "Seed: $file"
        if ((Invoke-ContainerSql -File $file -Database 'IdentityViking') -ne 0) { throw "Seed $file failed." }
    }
    Update-Database $target
    Update-Database $previous
    Update-Database $target
    foreach ($file in $CheckSql) {
        Write-Host "Check: $file"
        if ((Invoke-ContainerSql -File $file -Database 'IdentityViking') -ne 0) { throw "Check $file failed." }
    }
    Write-Host "PASS: $target applied, reverted and applied again."
}
finally {
    Remove-Item Env:ConnectionStrings__IdentityConnection -ErrorAction SilentlyContinue
    if ($Keep) {
        Write-Host "Kept $container on 127.0.0.1,$port (user sa; password: docker exec $container printenv MSSQL_SA_PASSWORD)."
    }
    else {
        docker container rm -f $container | Out-Null
    }
}
