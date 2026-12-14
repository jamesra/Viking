<#
.SYNOPSIS
Tests CopyDatabaseUsersAndRoles.sql in a throwaway SQL Server container, which it removes afterwards.

.DESCRIPTION
Starts SQL Server 2022 (Developer) with a random sa password and no published port, builds two databases with
CreateUpdateDatabase.sql (CopySource and CopyTarget), gives the source users, roles and permissions
(CopyDatabaseUsersAndRoles.setup.sql), copies them, and checks the target (CopyDatabaseUsersAndRoles.check.sql).
Then it checks the refusals: a second run, swapped names and a missing variable must each fail and change nothing.
It never connects to any other SQL Server. Takes a few minutes, mostly CreateUpdateDatabase.sql.

.EXAMPLE
pwsh -File Servers/SQL/DatabaseCreateUpdate/tests/Test-CopyDatabaseUsersAndRoles.ps1
#>
[CmdletBinding()]
param(
    [string]$Image = 'mcr.microsoft.com/mssql/server:2022-latest'
)
$ErrorActionPreference = 'Stop'

$scriptDir = Split-Path -Parent $PSScriptRoot
$container = "copy-users-test-$([Guid]::NewGuid().ToString('N').Substring(0, 8))"
$saPassword = "Aa1!$([Guid]::NewGuid().ToString('N'))"
$sqlcmd = '/opt/mssql-tools18/bin/sqlcmd'

# Runs sqlcmd in the container; returns the output lines and leaves the exit code in $LASTEXITCODE.
function Invoke-ContainerSql {
    param([string]$File, [string[]]$Variables = @(), [string]$Database = 'master')
    $cmdArgs = @('exec', '-e', "SQLCMDPASSWORD=$saPassword", $container, $sqlcmd, '-S', 'localhost', '-U', 'sa', '-C', '-b', '-I',
        '-d', $Database, '-i', "/scripts/$File")
    if ($Variables.Count -gt 0) { $cmdArgs += '-v'; $cmdArgs += $Variables }
    & docker @cmdArgs 2>&1 | ForEach-Object { "$_" }
}

function Assert-Refused {
    param([string]$Label, [string[]]$Variables, [string]$Expected)
    $before = Get-TargetState
    $out = Invoke-ContainerSql -File 'CopyDatabaseUsersAndRoles.sql' -Variables $Variables
    if ($LASTEXITCODE -eq 0) { throw "$Label`: the copy ran instead of refusing.`n$($out -join "`n")" }
    if (-not ($out -match [regex]::Escape($Expected))) { throw "$Label`: refused without '$Expected'.`n$($out -join "`n")" }
    if ((Get-TargetState) -ne $before) { throw "$Label`: the refusal changed CopyTarget." }
    Write-Host "Refused as expected: $Label"
}

# Principals, memberships and permissions of CopyTarget as one string, to show a refusal changed nothing.
function Get-TargetState {
    $q = "SET NOCOUNT ON; SELECT (SELECT COUNT(*) FROM sys.database_principals), (SELECT COUNT(*) FROM sys.database_role_members), (SELECT COUNT(*) FROM sys.database_permissions)"
    (& docker exec -e "SQLCMDPASSWORD=$saPassword" $container $sqlcmd -S localhost -U sa -C -b -h -1 -d CopyTarget -Q $q 2>&1) -join ' '
}

try {
    docker run -d --name $container -e ACCEPT_EULA=Y -e "MSSQL_SA_PASSWORD=$saPassword" -e MSSQL_PID=Developer `
        -v "${scriptDir}:/scripts:ro" $Image | Out-Null
    $tries = 0
    do {
        $tries++
        [Threading.Thread]::Sleep(3000)
        & docker exec -e "SQLCMDPASSWORD=$saPassword" $container $sqlcmd -S localhost -U sa -C -Q 'SELECT 1' *> $null
    } while ($LASTEXITCODE -ne 0 -and $tries -lt 40)
    if ($LASTEXITCODE -ne 0) { throw 'SQL Server did not start.' }

    $loginVars = @("SECURITY_LOGIN_PASSWORD=Aa1!$([Guid]::NewGuid().ToString('N'))", "MATLAB_LOGIN_PASSWORD=Aa1!$([Guid]::NewGuid().ToString('N'))")
    foreach ($db in 'CopySource', 'CopyTarget') {
        $out = Invoke-ContainerSql -File 'CreateUpdateDatabase.sql' -Variables (@("DATABASE_NAME=$db", 'DATABASE_DIRECTORY=/var/opt/mssql/data/',
            'XY_SCALE_NM=2.176', 'Z_SCALE_NM=70') + $loginVars)
        if ($LASTEXITCODE -ne 0) { throw "CreateUpdateDatabase.sql failed for $db.`n$(($out | Select-Object -Last 30) -join "`n")" }
        Write-Host "Built $db"
    }
    $out = Invoke-ContainerSql -File 'tests/CopyDatabaseUsersAndRoles.setup.sql'
    if ($LASTEXITCODE -ne 0) { throw "Setup failed.`n$($out -join "`n")" }

    $copyVars = @('SOURCE_DATABASE_NAME=CopySource', 'DATABASE_NAME=CopyTarget')
    $out = Invoke-ContainerSql -File 'CopyDatabaseUsersAndRoles.sql' -Variables $copyVars
    $out | Write-Host
    if ($LASTEXITCODE -ne 0) { throw 'The copy failed.' }
    if ($out -match '^GRANT CONNECT') { throw 'The copy granted CONNECT that CREATE USER already gave.' }
    foreach ($expected in 'its login is not on this server', 'user without a server login', 'column permission',
        'the new database has no such securable', 'svc_reader [reports]: the new database has no such schema') {
        if (-not ($out -match [regex]::Escape($expected))) { throw "The copy's report lacks '$expected'." }
    }

    $out = Invoke-ContainerSql -File 'tests/CopyDatabaseUsersAndRoles.check.sql' -Database CopyTarget
    $out | Write-Host
    if ($LASTEXITCODE -ne 0) { throw 'The checks failed.' }

    Assert-Refused 'second run' $copyVars 'already has users'
    Assert-Refused 'swapped names' @('SOURCE_DATABASE_NAME=CopyTarget', 'DATABASE_NAME=CopySource') 'already has users'
    # With -b sqlcmd stops on the undefined variable itself; without -b (or in SSMS) the script's own check refuses.
    Assert-Refused 'missing variable' @('SOURCE_DATABASE_NAME=CopySource') "'DATABASE_NAME' scripting variable not defined"
    Assert-Refused 'same database' @('SOURCE_DATABASE_NAME=CopyTarget', 'DATABASE_NAME=CopyTarget') 'are the same database'
    Assert-Refused 'missing source' @('SOURCE_DATABASE_NAME=NoSuchVolume', 'DATABASE_NAME=CopyTarget') 'SOURCE_DATABASE_NAME database does not exist'
    Write-Host 'CopyDatabaseUsersAndRoles tests passed.'
}
finally {
    docker container rm -f $container *> $null
}
