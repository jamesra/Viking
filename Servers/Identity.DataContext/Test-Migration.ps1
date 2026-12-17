<#
.SYNOPSIS
    Tests Identity's newest EF Core migration on a throwaway SQL Server: apply, revert, apply again, then check the
    model snapshot.

.DESCRIPTION
    Identity applies every new migration to the live database when its container starts, so a migration must be proven
    on a database nobody uses first. The how-to "Add an Identity migration" (connectomes-docs) lists the steps by hand;
    this script runs them in one go (review q001380):

      1. Starts a SQL Server 2022 container on a free loopback port, with a one-time sa password that is never written
         to disk or shown. Its database exists only for this run.
      2. Points the EF tool at it (ConnectionStrings__IdentityConnection, this process only) and runs
         "dotnet ef database update": every migration in order.
      3. Reverts the newest migration ("dotnet ef database update <previous>") and applies it again.
      4. Runs "dotnet ef migrations has-pending-model-changes": a model change without a migration fails here.
      5. Removes the container, also when a step failed.

    It tests the schema steps and any SQL in Up and Down on an empty database. A migration that moves data still needs
    rows to work on: run the steps by hand as the how-to describes.

    Needs Docker and the dotnet-ef tool ("dotnet tool install --global dotnet-ef"). Never touches another database.

.EXAMPLE
    pwsh Servers/Identity.DataContext/Test-Migration.ps1

    Exits 0 when every step passed; otherwise names the failed step and exits 1.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$project = $PSScriptRoot
$image = 'mcr.microsoft.com/mssql/server:2022-latest'
$container = "identity-migration-test-$PID"

function Invoke-Step([string]$Name, [scriptblock]$Command)
{
    Write-Host "== $Name"
    & $Command
    if ($LASTEXITCODE -ne 0)
    {
        throw "Step failed: $Name (exit code $LASTEXITCODE)"
    }
}

function Get-FreeLoopbackPort
{
    $listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
    $listener.Start()
    try { return $listener.LocalEndpoint.Port } finally { $listener.Stop() }
}

function New-SaPassword
{
    # SQL Server requires three of: upper case, lower case, digits, symbols.
    $bytes = [System.Security.Cryptography.RandomNumberGenerator]::GetBytes(18)
    return 'Mt1!' + ([Convert]::ToBase64String($bytes) -replace '[+/=]', 'x')
}

$previousConnection = $env:ConnectionStrings__IdentityConnection
$started = $false
try
{
    $port = Get-FreeLoopbackPort
    $password = New-SaPassword

    Write-Host "== Starting $container on 127.0.0.1:$port"
    # The password goes to Docker through this process's environment, not the command line.
    $env:MSSQL_SA_PASSWORD = $password
    docker run -d --rm --name $container -e ACCEPT_EULA=Y -e MSSQL_SA_PASSWORD -p "127.0.0.1:${port}:1433" $image | Out-Null
    Remove-Item Env:MSSQL_SA_PASSWORD
    if ($LASTEXITCODE -ne 0) { throw "Could not start the SQL Server container ($image)." }
    $started = $true

    # SQL Server takes 10-30 s to accept logins. Poll it, bounded at 2 minutes.
    $ready = $false
    $env:SQLCMDPASSWORD = $password
    for ($i = 0; $i -lt 60 -and -not $ready; $i++)
    {
        [System.Threading.Thread]::Sleep(2000)
        docker exec -e SQLCMDPASSWORD $container /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -Q 'SELECT 1' -b *> $null
        $ready = $LASTEXITCODE -eq 0
    }
    Remove-Item Env:SQLCMDPASSWORD
    if (-not $ready) { throw "SQL Server in $container did not accept logins within 2 minutes." }

    $env:ConnectionStrings__IdentityConnection =
        "Server=127.0.0.1,$port;Database=IdentityMigrationTest;User ID=sa;Password=$password;MultipleActiveResultSets=true;TrustServerCertificate=True"

    Push-Location $project
    try
    {
        Invoke-Step 'Apply every migration' { dotnet ef database update }

        $listJson = dotnet ef migrations list --json --no-build 2>$null | Out-String
        if ($LASTEXITCODE -ne 0) { throw 'Step failed: list migrations' }
        # The tool prints log lines before the JSON array.
        $migrations = @(($listJson.Substring($listJson.IndexOf('['))) | ConvertFrom-Json)
        if ($migrations.Count -lt 2) { throw "Need at least two migrations to revert one; found $($migrations.Count)." }
        $newest = $migrations[-1].id
        $previous = $migrations[-2].id
        Write-Host "   newest $newest, previous $previous"

        Invoke-Step "Revert $newest" { dotnet ef database update $previous --no-build }
        Invoke-Step "Apply $newest again" { dotnet ef database update --no-build }

        Invoke-Step 'Check the snapshot matches the model' { dotnet ef migrations has-pending-model-changes --no-build }
    }
    finally
    {
        Pop-Location
    }

    Write-Host "PASSED: $newest applies, reverts and applies again; the model has no changes without a migration."
    $exitCode = 0
}
catch
{
    Write-Host "FAILED: $($_.Exception.Message)" -ForegroundColor Red
    $exitCode = 1
}
finally
{
    if ($null -eq $previousConnection) { Remove-Item Env:ConnectionStrings__IdentityConnection -ErrorAction SilentlyContinue }
    else { $env:ConnectionStrings__IdentityConnection = $previousConnection }

    if ($started)
    {
        # --rm deletes the container and its database once it stops.
        docker stop $container *> $null
    }
}

exit $exitCode
