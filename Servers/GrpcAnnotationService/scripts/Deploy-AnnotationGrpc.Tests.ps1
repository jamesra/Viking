<#
.SYNOPSIS
    Pester tests for Deploy-AnnotationGrpc.ps1: its helpers, and the start step with docker faked.

.DESCRIPTION
    Loads the helper function definitions from the script through the PowerShell AST, so the
    helper tests never run the script's main body. The port helper is given its in-use list as an
    argument; the HTTPS probe is tested only against loopback listeners these tests open.

    The script-level settings the helpers read ($projectPrefix, $firstPort, $reservedPorts, $healthReplyMarker) are
    re-read from the script's own assignments, so a changed setting is tested, not a copy of it.

    The whole-script tests replace docker with a function named docker that records its
    arguments, so no real docker command runs: -WhatIf must skip `up`, a real run must call
    `up -d --build grpc-annotation-service`, and a running project must keep its port. -Status
    must print each project's endpoint and health line and call nothing but `compose ls` and `ps`.
    A first run (no env file yet) must take the Identity block from -Environment: Test keeps the
    template's DevTest block, Production lists the identity.codepharm.net introspection secret to fill in.
    An existing env file that names a lab SQL server must be refused under the default -Environment Test unless
    -ConfirmProduction is given, before any compose call.

    The Production guard is tested in a child PowerShell process, with arguments that stop the
    script before docker: -Environment Production without -ConfirmProduction (or with -Remove)
    must be refused with a non-zero exit, and Test, the default, and Production with
    -ConfirmProduction must not be.

    Written for Pester 3.4 (the version shipped with Windows PowerShell); the same syntax runs on
    PowerShell 7 with that module.

.EXAMPLE
    Invoke-Pester .\Servers\GrpcAnnotationService\scripts\Deploy-AnnotationGrpc.Tests.ps1
#>

# $env:DEPLOY_SCRIPT_UNDER_TEST lets the mutation check point the tests at a scratch copy.
$scriptPath = if ($env:DEPLOY_SCRIPT_UNDER_TEST) { $env:DEPLOY_SCRIPT_UNDER_TEST }
              else { Join-Path $PSScriptRoot 'Deploy-AnnotationGrpc.ps1' }

$tokens = $null
$errors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile($scriptPath, [ref]$tokens, [ref]$errors)
if ($errors.Count -gt 0) { throw "Cannot parse ${scriptPath}: $($errors[0].Message)" }

$helperNames = 'Get-ProjectName', 'Find-FreePort', 'Get-UnfilledKeys', 'Get-ComposeVariables',
               'Invoke-ComposeService', 'Get-PublishedPort', 'Get-ServicePorts', 'Test-HttpsHealth',
               'Wait-ServiceReady', 'Start-ComposeProject', 'Get-StatusLine',
               'Read-EnvFileValues', 'Get-HostComposeVariables', 'Get-MissingComposeInputs', 'Get-MissingServiceKeys',
               'Get-TemplateLinesForEnvironment', 'Get-ProductionTargets', 'Get-SourceRevision'
$helperSource = $ast.FindAll({
        param($node)
        $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $helperNames -contains $node.Name
    }, $true) | ForEach-Object { $_.Extent.Text }

# Top-level assignments of the settings the helpers read, evaluated without running anything else.
$settingNames = 'projectPrefix', 'firstPort', 'reservedPorts', 'serviceName', 'healthReplyMarker'
$settingSource = $ast.EndBlock.Statements |
    Where-Object {
        $_ -is [System.Management.Automation.Language.AssignmentStatementAst] -and
        $_.Left -is [System.Management.Automation.Language.VariableExpressionAst] -and
        $settingNames -contains $_.Left.VariablePath.UserPath
    } | ForEach-Object { $_.Extent.Text }

# The text the real service answers GET /health with when its database connects: the reply prefix read from
# AnnotationDatabaseHealthCheck.cs (so the probe is tested against it, not a copy) followed by Healthy.
$healthCheckPath = Join-Path $PSScriptRoot '..\AnnotationDatabaseHealthCheck.cs'
if ((Get-Content -LiteralPath $healthCheckPath -Raw) -notmatch 'const string ReplyPrefix\s*=\s*"([^"]+)"') {
    throw "Cannot find the GET /health reply prefix in $healthCheckPath"
}
$serviceHealthyText = $Matches[1] + 'Healthy'
$healthyReply = "HTTP/1.1 200 OK`r`nContent-Type: text/plain`r`nConnection: close`r`n`r`n$serviceHealthyText"

<#
.SYNOPSIS
    Starts a loopback TLS server for one connection; returns its parts for Complete-/Stop-LoopbackTlsServer.
.DESCRIPTION
    Uses a throwaway self-signed certificate whose name is not "localhost" (the probe must accept
    any certificate). The server runs on its own runspace so the server and client sides of the
    handshake run at the same time. The certificate is re-imported from PFX because Schannel on
    .NET Framework cannot use an ephemeral key.

    Without Response the server closes right after the handshake, as a TLS listener that does not
    route requests yet. With Response it reads the request headers, writes Response, keeps the
    connection open for HoldMilliseconds, and Complete-LoopbackTlsServer returns the request text it read.
    Response may be several strings: each is written on its own, 50 ms apart, so the probe gets
    them in separate reads (Kestrel sends the real reply in two).
#>
function Start-LoopbackTlsServer([string[]] $Response, [int] $HoldMilliseconds = 0) {
    $s = @{ Rsa = [System.Security.Cryptography.RSA]::Create(2048) }
    $request = [System.Security.Cryptography.X509Certificates.CertificateRequest]::new('CN=pester', $s.Rsa,
        [System.Security.Cryptography.HashAlgorithmName]::SHA256, [System.Security.Cryptography.RSASignaturePadding]::Pkcs1)
    $s.Ephemeral = $request.CreateSelfSigned([DateTimeOffset]::UtcNow.AddDays(-1), [DateTimeOffset]::UtcNow.AddDays(1))
    $s.Cert = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new(
        $s.Ephemeral.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Pfx, 'pester'), 'pester',
        [System.Security.Cryptography.X509Certificates.X509KeyStorageFlags]::Exportable)
    $s.Listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
    $s.Listener.Start()
    $s.Port = $s.Listener.LocalEndpoint.Port
    $s.Server = [powershell]::Create().AddScript({
        param($listener, $cert, $response, $holdMilliseconds)
        $client = $listener.AcceptTcpClient()
        try {
            $client.GetStream().ReadTimeout = 10000
            $ssl = [System.Net.Security.SslStream]::new($client.GetStream(), $false)
            $ssl.AuthenticateAsServer($cert)
            if ($response) {
                $buffer = New-Object byte[] 4096
                $request = ''
                while (-not $request.Contains("`r`n`r`n")) {
                    $n = $ssl.Read($buffer, 0, $buffer.Length)
                    if ($n -le 0) { break }
                    $request += [System.Text.Encoding]::ASCII.GetString($buffer, 0, $n)
                }
                $written = 0
                foreach ($part in $response) {
                    if ($written++ -gt 0) { Start-Sleep -Milliseconds 50 }
                    $bytes = [System.Text.Encoding]::ASCII.GetBytes($part)
                    $ssl.Write($bytes, 0, $bytes.Length)
                    $ssl.Flush()
                }
                if ($holdMilliseconds -gt 0) { Start-Sleep -Milliseconds $holdMilliseconds }
                $request
            }
            $ssl.Dispose()
        }
        finally { $client.Dispose() }
    }).AddArgument($s.Listener).AddArgument($s.Cert).AddArgument($Response).AddArgument($HoldMilliseconds)
    $s.Handle = $s.Server.BeginInvoke()
    return $s
}

<#
.SYNOPSIS
    Waits for the server's connection to finish and returns the request it read; rethrows a server-side failure.
.DESCRIPTION
    Throws instead of waiting forever when nothing connected (a probe that never ran).
#>
function Complete-LoopbackTlsServer($Server) {
    if (-not $Server.Handle.AsyncWaitHandle.WaitOne(20000)) { throw 'The loopback TLS server got no connection.' }
    $Server.Server.EndInvoke($Server.Handle)
}

<#
.SYNOPSIS
    Stops and disposes the server; stopping the listener first unblocks AcceptTcpClient if nothing connected.
#>
function Stop-LoopbackTlsServer($Server) {
    $Server.Listener.Stop(); $Server.Server.Dispose(); $Server.Cert.Dispose(); $Server.Ephemeral.Dispose(); $Server.Rsa.Dispose()
}

Describe 'Deploy-AnnotationGrpc helper loading' {
    It 'finds all eighteen helpers and all five settings in the script' {
        @($helperSource).Count | Should Be 18
        @($settingSource).Count | Should Be 5
    }
}

Describe 'Deploy-AnnotationGrpc helpers' {
    . ([scriptblock]::Create(($settingSource -join "`n")))
    . ([scriptblock]::Create(($helperSource -join "`n")))

    Context 'Get-ProjectName' {
        It 'prefixes and lowercases the database name' {
            Get-ProjectName 'RC3' | Should BeExactly 'viking-annotation-rc3'
        }
        It 'keeps underscores and hyphens' {
            Get-ProjectName 'My_Db-2' | Should BeExactly 'viking-annotation-my_db-2'
        }
        It 'lowercases invariantly (Turkish dotted I)' {
            $old = [System.Threading.Thread]::CurrentThread.CurrentCulture
            try {
                [System.Threading.Thread]::CurrentThread.CurrentCulture = [System.Globalization.CultureInfo]::GetCultureInfo('tr-TR')
                Get-ProjectName 'DBI' | Should BeExactly 'viking-annotation-dbi'
            }
            finally { [System.Threading.Thread]::CurrentThread.CurrentCulture = $old }
        }
    }

    Context 'Find-FreePort' {
        It 'starts at the HTTPS port 5011 when nothing is in use' {
            Find-FreePort @() | Should Be 5011
        }
        It 'never returns the old h2c port 5010' {
            Find-FreePort @(5010) | Should Be 5011
        }
        It 'skips a busy port, one at a time' {
            Find-FreePort @(5011) | Should Be 5012
            Find-FreePort @(5011, 5012, 5014) | Should Be 5013
        }
        It 'skips the reserved Identity DevTest port 5020' {
            Find-FreePort @(5011..5019) | Should Be 5021
        }
        It 'never gives a volume the DevTest gRPC test stack port 5019' {
            Find-FreePort @(5011..5018) | Should Be 5021
        }
        It 'always returns a port that is free, not reserved and at least the first port' {
            foreach ($busy in @(@(), @(5011), @(5011, 5013), @(5011..5030), @(5019, 5020, 5021))) {
                $p = Find-FreePort $busy
                ($busy -contains $p) | Should Be $false
                ($reservedPorts -contains $p) | Should Be $false
                ($p -ge $firstPort) | Should Be $true
            }
        }
        It 'throws when every port is taken' {
            { Find-FreePort @($firstPort..65535) } | Should Throw 'No free port found.'
        }
    }

    Context 'Get-UnfilledKeys' {
        It 'returns the key names that still hold a REPLACE_WITH_ placeholder' {
            $lines = @('A=REPLACE_WITH_PASSWORD', 'B=real', 'C = REPLACE_WITH_X')
            $keys = @(Get-UnfilledKeys $lines)
            $keys.Count | Should Be 2
            $keys[0] | Should BeExactly 'A'
            $keys[1] | Should BeExactly 'C'
        }
        It 'ignores commented lines' {
            @(Get-UnfilledKeys @('# A=REPLACE_WITH_X', '   #B=REPLACE_WITH_Y')).Count | Should Be 0
        }
        It 'finds a placeholder embedded inside a longer value' {
            $keys = @(Get-UnfilledKeys @('ConnectionStrings__X=Server=s;Password=REPLACE_WITH_PW;'))
            $keys.Count | Should Be 1
            $keys[0] | Should BeExactly 'ConnectionStrings__X'
        }
        It 'splits on the first = only and never returns values' {
            $keys = @(Get-UnfilledKeys @('K=a=b=REPLACE_WITH_Z'))
            $keys[0] | Should BeExactly 'K'
        }
        It 'returns an empty array when nothing is unfilled' {
            @(Get-UnfilledKeys @('A=1', '', 'B=2')).Count | Should Be 0
        }
        It 'does not flag other REPLACE_ text, only the REPLACE_WITH_ marker' {
            @(Get-UnfilledKeys @('A=REPLACE_ME')).Count | Should Be 0
        }
        It 'trims leading whitespace from key names' {
            @(Get-UnfilledKeys @('   A=REPLACE_WITH_X'))[0] | Should BeExactly 'A'
        }
    }

    Context 'Get-TemplateLinesForEnvironment' {
        $template = @(Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\config-template\build\docker-env-template.txt'))
        $activeIdentity = { param($l) @($l | Where-Object { $_ -match '^\s*(IdentityServer__|VIKING_IDENTITY_URL|VIKING_ANNOTATION_CLIENT_SECRET)' }) }
        $sample = @('# --- Identity ---', 'VIKING_IDENTITY_URL=http://devtest/', 'Other=1',
                    '# VIKING_IDENTITY_URL=https://prod/', '#IdentityServer__ClientId=REPLACE_WITH_ID',
                    '# see Servers/IdentityServer/DevTest', '# Other=2')

        It 'returns the template unchanged for Test' {
            $out = @(Get-TemplateLinesForEnvironment $template 'Test')
            ($out -join "`n") | Should BeExactly ($template -join "`n")
        }
        It 'keeps the template''s DevTest Identity block active for Test' {
            $id = & $activeIdentity @(Get-TemplateLinesForEnvironment $template 'Test')
            ($id -join "`n") | Should Match ([regex]::Escape('VIKING_IDENTITY_URL=https://host.docker.internal:5020/'))
        }
        It 'makes the template''s identity.codepharm.net block the only active Identity block for Production' {
            $out = @(Get-TemplateLinesForEnvironment $template 'Production')
            $id = & $activeIdentity $out
            @($id | Where-Object { $_ -like 'VIKING_IDENTITY_URL=*' }) -join '|' | Should BeExactly 'VIKING_IDENTITY_URL=https://identity.codepharm.net:5001/'
            @($id | Where-Object { $_ -like 'IdentityServer__AllowHttpMetadata=*' }) -join '|' | Should BeExactly 'IdentityServer__AllowHttpMetadata=false'
            ($id -join "`n") | Should Not Match 'host\.docker\.internal|DevTestIntrospectionSecret'
            $keys = @($id | ForEach-Object { ($_ -split '=', 2)[0] })
            @($keys | Sort-Object -Unique).Count | Should Be $keys.Count
        }
        It 'lists the Production server name and introspection secret as unfilled, beside the template''s other placeholders' {
            # The client id is the fixed API resource name Viking.Annotation; only its secret is filled in.
            $keys = @(Get-UnfilledKeys @(Get-TemplateLinesForEnvironment $template 'Production'))
            $keys -join ',' | Should BeExactly ((@(Get-UnfilledKeys $template) + 'IdentityServer__AnnotationServerName' + 'VIKING_ANNOTATION_CLIENT_SECRET') -join ',')
        }
        It 'changes only IdentityServer__ lines, and only by adding or removing the comment marker' {
            $out = @(Get-TemplateLinesForEnvironment $sample 'Production')
            $out.Count | Should Be $sample.Count
            $out -join "`n" | Should BeExactly (@('# --- Identity ---', '# VIKING_IDENTITY_URL=http://devtest/', 'Other=1',
                    'VIKING_IDENTITY_URL=https://prod/', 'IdentityServer__ClientId=REPLACE_WITH_ID',
                    '# see Servers/IdentityServer/DevTest', '# Other=2') -join "`n")
        }
        It 'leaves every line alone for an environment other than Production' {
            (@(Get-TemplateLinesForEnvironment $sample 'Test') -join "`n") | Should BeExactly ($sample -join "`n")
            (@(Get-TemplateLinesForEnvironment $sample '') -join "`n") | Should BeExactly ($sample -join "`n")
        }
        It 'takes Production in any case, as the script''s ValidateSet does' {
            $out = @(Get-TemplateLinesForEnvironment $sample 'production')
            $out[1] | Should BeExactly '# VIKING_IDENTITY_URL=http://devtest/'
            $out[3] | Should BeExactly 'VIKING_IDENTITY_URL=https://prod/'
        }
        It 'leaves a line alone when the IdentityServer__ key is not at its start' {
            $midLine = @('Other=1 # VIKING_IDENTITY_URL=https://prod/', 'Note=VIKING_IDENTITY_URL=http://devtest/')
            (@(Get-TemplateLinesForEnvironment $midLine 'Production') -join "`n") | Should BeExactly ($midLine -join "`n")
        }
    }

    Context 'Get-MissingServiceKeys' {
        It 'names the Identity server name when the env file does not set it' {
            @(Get-MissingServiceKeys @{ VIKING_IDENTITY_URL = 'https://x/' }) -join ',' | Should BeExactly 'IdentityServer__AnnotationServerName'
        }
        It 'returns nothing when the name is set' {
            @(Get-MissingServiceKeys @{ IdentityServer__AnnotationServerName = 'RC2' }).Count | Should Be 0
        }
    }

    Context 'Get-SourceRevision' {
        It 'returns STACK_SOURCE_REVISION from the environment when set' {
            $saved = $env:STACK_SOURCE_REVISION
            try { $env:STACK_SOURCE_REVISION = 'abc123'; Get-SourceRevision $TestDrive | Should BeExactly 'abc123' }
            finally { $env:STACK_SOURCE_REVISION = $saved }
        }
        It 'returns the checkout HEAD (40 hex, optional -dirty) for the repo' {
            $saved = $env:STACK_SOURCE_REVISION
            try {
                $env:STACK_SOURCE_REVISION = $null
                Get-SourceRevision (Split-Path $scriptPath -Parent) | Should Match '^[0-9a-f]{40}(-dirty)?$'
            }
            finally { $env:STACK_SOURCE_REVISION = $saved }
        }
        It 'returns an empty string outside git' {
            $saved = $env:STACK_SOURCE_REVISION
            try { $env:STACK_SOURCE_REVISION = $null; Get-SourceRevision $env:SystemRoot | Should BeExactly '' }
            finally { $env:STACK_SOURCE_REVISION = $saved }
        }
    }

    Context 'Get-ProductionTargets' {
        It 'returns nothing for the local test SQL and the DevTest issuer' {
            $values = @{
                ConnectionStrings__AnnotationConnection = 'Server=annotation-sql,1433;Database=AnnotationTest;User ID=sa'
                VIKING_IDENTITY_URL                     = 'https://host.docker.internal:5020/'
            }
            @(Get-ProductionTargets $values).Count | Should Be 0
        }
        It 'flags a lab SQL server even when the issuer is DevTest (an existing RC1.env re-run as Test)' {
            $values = @{
                ConnectionStrings__AnnotationConnection = 'Server=192.168.0.110,1433;Database=RC1;User ID=x'
                VIKING_IDENTITY_URL                     = 'https://localhost:5020/'
            }
            @(Get-ProductionTargets $values) | Should Be @('SQL server 192.168.0.110')
        }
        It 'flags the production Identity issuer' {
            $values = @{ VIKING_IDENTITY_URL = 'https://identity.codepharm.net:5001/' }
            @(Get-ProductionTargets $values) | Should Be @('Identity issuer identity.codepharm.net')
        }
        It 'reads Data Source, tcp: and a named instance' {
            @(Get-ProductionTargets @{ ConnectionStrings__AnnotationConnection = 'Data Source=tcp:sqlhost\INST,1433;' }) |
                Should Be @('SQL server sqlhost')
        }
        It 'never returns a value other than the host name' {
            $values = @{ ConnectionStrings__AnnotationConnection = 'Server=lab;Password=SuperSecret' }
            (@(Get-ProductionTargets $values) -join ' ') | Should Not Match 'SuperSecret'
        }
    }

    Context 'Get-ComposeVariables' {
        It 'maps the HTTPS port and env file to the GRPC_ANNOTATION_* variables' {
            $v = Get-ComposeVariables 5011 'D:\Docker\Builds\GrpcAnnotationService\RC3.env'
            $v.Contains('GRPC_ANNOTATION_HTTP_PORT') | Should Be $false
            $v['GRPC_ANNOTATION_HTTPS_PORT'] | Should BeExactly '5011'
            $v['GRPC_ANNOTATION_ENV_FILE'] | Should BeExactly 'D:/Docker/Builds/GrpcAnnotationService/RC3.env'
        }
        It 'sets exactly those two variables, in order, as strings' {
            $v = Get-ComposeVariables 5100 'C:\x.env'
            @($v.Keys) -join ',' | Should BeExactly 'GRPC_ANNOTATION_HTTPS_PORT,GRPC_ANNOTATION_ENV_FILE'
            foreach ($value in $v.Values) { $value.GetType().Name | Should Be 'String' }
        }
        It 'leaves ANNOTATION_SQL_* unset' {
            $v = Get-ComposeVariables 5011 'C:\x.env'
            @($v.Keys | Where-Object { $_ -like 'ANNOTATION_SQL_*' }).Count | Should Be 0
        }
    }

    Context 'Get-PublishedPort' {
        $ports = '0.0.0.0:5011->443/tcp, [::]:5011->443/tcp, 0.0.0.0:5010->80/tcp, [::]:5010->80/tcp'
        It 'returns the host port mapped to 80/tcp, as for a project deployed before the service was HTTPS only' {
            Get-PublishedPort $ports 80 | Should Be 5010
        }
        It 'returns the host port mapped to 443/tcp, once, despite the IPv4 and IPv6 rows' {
            $p = @(Get-PublishedPort $ports 443)
            $p.Count | Should Be 1
            $p[0] | Should Be 5011
        }
        It 'reads an IPv6-only mapping' {
            Get-PublishedPort '[::]:6011->443/tcp' 443 | Should Be 6011
        }
        It 'returns $null when the container port is not published' {
            Get-PublishedPort '0.0.0.0:5011->443/tcp' 80 | Should Be $null
            Get-PublishedPort '0.0.0.0:5010->80/tcp, [::]:5010->80/tcp' 443 | Should Be $null
            Get-PublishedPort '' 443 | Should Be $null
        }
        It 'does not take a container port that only ends in the one asked for' {
            Get-PublishedPort '0.0.0.0:6080->8080/tcp, 0.0.0.0:6180->180/tcp' 80 | Should Be $null
            Get-PublishedPort '0.0.0.0:6443->8443/tcp, 0.0.0.0:6444->1443/tcp' 443 | Should Be $null
        }
        It 'does not take a container port that only starts with the one asked for' {
            Get-PublishedPort '0.0.0.0:5443->4430/tcp' 443 | Should Be $null
        }
        It 'ignores a UDP mapping of the same port' {
            Get-PublishedPort '0.0.0.0:7443->443/udp' 443 | Should Be $null
        }
    }

    Context 'Get-ServicePorts' {
        $calls = New-Object System.Collections.ArrayList
        $fake = @{ out = @() }
        function docker { [void]$calls.Add(@($args) -join ' '); $fake.out }

        It 'asks docker ps for the running service containers of the project only' {
            $calls.Clear(); $fake.out = @('0.0.0.0:5011->443/tcp')
            $r = @(Get-ServicePorts 'viking-annotation-rc3')
            $calls.Count | Should Be 1
            $calls[0] | Should BeExactly 'ps --filter label=com.docker.compose.project=viking-annotation-rc3 --filter label=com.docker.compose.service=grpc-annotation-service --format {{.Ports}}'
            $r.Count | Should Be 1
            $r[0] | Should BeExactly '0.0.0.0:5011->443/tcp'
        }
        It 'returns one entry per running container, and none when no container runs' {
            $fake.out = @('0.0.0.0:5011->443/tcp', '')
            @(Get-ServicePorts 'p').Count | Should Be 2
            $fake.out = @()
            @(Get-ServicePorts 'p').Count | Should Be 0
        }
    }

    Context 'Get-StatusLine' {
        It 'reports stopped, without probing, when no service container runs' {
            Mock Test-HttpsHealth { $true }
            Get-StatusLine @() 2000 | Should BeExactly '  Endpoint: none  Health: stopped'
            Get-StatusLine $null 2000 | Should BeExactly '  Endpoint: none  Health: stopped'
            Assert-MockCalled Test-HttpsHealth -Exactly 0 -Scope It
        }
        It 'reports the endpoint and ready when GET /health answers' {
            Mock Test-HttpsHealth { $true }
            Get-StatusLine @('0.0.0.0:5011->443/tcp, [::]:5011->443/tcp') 2000 |
                Should BeExactly '  Endpoint: https://localhost:5011/  Health: ready'
            Assert-MockCalled Test-HttpsHealth -Exactly 1 -Scope It -ParameterFilter { $Port -eq 5011 -and $TimeoutMilliseconds -eq 2000 }
        }
        It 'reports the endpoint and not ready when GET /health does not answer' {
            Mock Test-HttpsHealth { $false }
            Get-StatusLine @('0.0.0.0:6011->443/tcp') 750 |
                Should BeExactly '  Endpoint: https://localhost:6011/  Health: not ready'
            Assert-MockCalled Test-HttpsHealth -Exactly 1 -Scope It -ParameterFilter { $Port -eq 6011 -and $TimeoutMilliseconds -eq 750 }
        }
        It 'reads the HTTPS port from any running container of the project' {
            Mock Test-HttpsHealth { $true }
            Get-StatusLine @('', '0.0.0.0:6011->443/tcp') 2000 |
                Should BeExactly '  Endpoint: https://localhost:6011/  Health: ready'
        }
        It 'reports no endpoint and not ready, without probing, when HTTPS is not published' {
            Mock Test-HttpsHealth { $true }
            Get-StatusLine @('0.0.0.0:5010->80/tcp, [::]:5010->80/tcp') 2000 |
                Should BeExactly '  Endpoint: none  Health: not ready'
            Get-StatusLine @('') 2000 | Should BeExactly '  Endpoint: none  Health: not ready'
            Assert-MockCalled Test-HttpsHealth -Exactly 0 -Scope It
        }
    }

    Context 'Wait-ServiceReady' {
        Mock Start-Sleep {}

        It 'returns $true without sleeping when the first probe answers' {
            Mock Test-HttpsHealth { $true }
            Wait-ServiceReady 5011 10 2 | Should Be $true
            Assert-MockCalled Test-HttpsHealth -Exactly 1 -Scope It -ParameterFilter { $Port -eq 5011 -and $TimeoutMilliseconds -eq 3000 }
            Assert-MockCalled Start-Sleep -Exactly 0 -Scope It
        }
        It 'keeps probing until the port answers' {
            $state = @{ n = 0 }
            Mock Test-HttpsHealth { $state.n++; $state.n -ge 3 }
            Wait-ServiceReady 5011 10 2 | Should Be $true
            Assert-MockCalled Test-HttpsHealth -Exactly 3 -Scope It
            Assert-MockCalled Start-Sleep -Exactly 2 -Scope It -ParameterFilter { $Seconds -eq 2 }
        }
        It 'gives up after ceiling(timeout / interval) probes' {
            Mock Test-HttpsHealth { $false }
            Wait-ServiceReady 5011 10 3 | Should Be $false
            Assert-MockCalled Test-HttpsHealth -Exactly 4 -Scope It
            Assert-MockCalled Start-Sleep -Exactly 3 -Scope It
        }
        It 'probes at least once when the timeout is shorter than the interval' {
            Mock Test-HttpsHealth { $false }
            Wait-ServiceReady 5011 0 2 | Should Be $false
            Assert-MockCalled Test-HttpsHealth -Exactly 1 -Scope It
        }
    }

    # Pester 3.4 keeps a Mock made inside an It for the rest of its Context, so these tests, which
    # sleep for real, have their own Context and run in this order.
    Context 'Wait-ServiceReady deadline (real clock)' {
        Mock Start-Sleep {}

        It 'ends at the deadline when every probe runs to its own timeout' {
            # A probe against a port that accepts TCP but never answers takes its whole timeout
            # (3000 ms when none is passed). Counting attempts alone, this wait took 2 x 3 s = 6 s.
            Mock Test-HttpsHealth {
                $ms = if ($TimeoutMilliseconds -gt 0) { $TimeoutMilliseconds } else { 3000 }
                [System.Threading.Thread]::Sleep($ms)
                $false
            }
            $clock = [System.Diagnostics.Stopwatch]::StartNew()
            Wait-ServiceReady 5011 2 1 | Should Be $false
            $clock.Elapsed.TotalSeconds | Should BeLessThan 2.5
            Assert-MockCalled Test-HttpsHealth -Exactly 1 -Scope It -ParameterFilter { $TimeoutMilliseconds -le 2000 }
            Assert-MockCalled Start-Sleep -Exactly 0 -Scope It
        }
        It 'does not sleep when the next probe would start after the deadline' {
            Mock Test-HttpsHealth { [System.Threading.Thread]::Sleep(1500); $false }
            Wait-ServiceReady 5011 2 1 | Should Be $false
            Assert-MockCalled Test-HttpsHealth -Exactly 1 -Scope It
            Assert-MockCalled Start-Sleep -Exactly 0 -Scope It
        }
        It 'gives the last probe only the time left before the deadline' {
            Mock Start-Sleep { [System.Threading.Thread]::Sleep(1200) }
            Mock Test-HttpsHealth { $false }
            Wait-ServiceReady 5011 2 1 | Should Be $false
            Assert-MockCalled Test-HttpsHealth -Exactly 2 -Scope It
            Assert-MockCalled Test-HttpsHealth -Exactly 1 -Scope It -ParameterFilter { $TimeoutMilliseconds -ge 1 -and $TimeoutMilliseconds -le 800 }
        }
        It 'never passes a timeout below 1 ms when a sleep runs past the deadline' {
            # A negative timeout would make the connect wait forever (-1) or throw.
            Mock Start-Sleep { [System.Threading.Thread]::Sleep(2500) }
            Mock Test-HttpsHealth { $false }
            Wait-ServiceReady 5011 2 1 | Should Be $false
            Assert-MockCalled Test-HttpsHealth -Exactly 1 -Scope It -ParameterFilter { $TimeoutMilliseconds -eq 1 }
        }
    }

    Context 'Test-HttpsHealth' {
        It 'returns $false for a port that accepts TCP but never answers TLS (as Docker does before the service listens)' {
            $listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
            $listener.Start()
            try {
                Test-HttpsHealth $listener.LocalEndpoint.Port 500 | Should Be $false
                # The probe connected to this port (the connection waits in the backlog).
                $listener.Pending() | Should Be $true
            }
            finally { $listener.Stop() }
        }
        It 'returns $false for a closed port' {
            $listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
            $listener.Start()
            $port = $listener.LocalEndpoint.Port
            $listener.Stop()
            Test-HttpsHealth $port 500 | Should Be $false
        }
        It 'returns $true when GET /health answers 200 with the service''s text, whatever name the certificate carries' {
            $tls = Start-LoopbackTlsServer $healthyReply
            try {
                Test-HttpsHealth $tls.Port 5000 | Should Be $true
                $request = @(Complete-LoopbackTlsServer $tls) -join ''
                $request | Should Match '^GET /health HTTP/1\.1\r\n'
                $request | Should Not Match '(?im)^Authorization:'
            }
            finally { Stop-LoopbackTlsServer $tls }
        }
        It 'sends the Host header Kestrel requires and asks the server to close the connection' {
            # Kestrel answers an HTTP/1.1 request that has no Host header with 400, so the real service would never be ready.
            $tls = Start-LoopbackTlsServer $healthyReply
            try {
                Test-HttpsHealth $tls.Port 5000 | Should Be $true
                $request = @(Complete-LoopbackTlsServer $tls) -join ''
                $request | Should Match "\r\nHost: localhost:$($tls.Port)\r\n"
                $request | Should Match '\r\nConnection: close\r\n\r\n$'
            }
            finally { Stop-LoopbackTlsServer $tls }
        }
        It 'returns $true as soon as the text arrives, though the server keeps the connection open past the timeout' {
            $tls = Start-LoopbackTlsServer $healthyReply 3000
            try {
                Test-HttpsHealth $tls.Port 1500 | Should Be $true
                Complete-LoopbackTlsServer $tls | Out-Null
            }
            finally { Stop-LoopbackTlsServer $tls }
        }
        It 'returns $true when the reply arrives in many small reads and the service''s text comes last' {
            # More reads than fill the 64 KiB limit if each one were counted as a whole 4096-byte buffer.
            $parts = @("HTTP/1.1 200 OK`r`nContent-Type: text/plain`r`n`r`n") + @(1..17 | ForEach-Object { 'x' * 10 }) + @($serviceHealthyText)
            $tls = Start-LoopbackTlsServer $parts
            try {
                Test-HttpsHealth $tls.Port 5000 | Should Be $true
                Complete-LoopbackTlsServer $tls | Out-Null
            }
            finally { Stop-LoopbackTlsServer $tls }
        }
        It 'returns $false when the TLS handshake completes but GET /health gets no reply (the old handshake-only check said ready)' {
            $tls = Start-LoopbackTlsServer
            try {
                Test-HttpsHealth $tls.Port 2000 | Should Be $false
                Complete-LoopbackTlsServer $tls
            }
            finally { Stop-LoopbackTlsServer $tls }
        }
        It 'returns $false when GET /health answers with a status other than 200' {
            $tls = Start-LoopbackTlsServer ($healthyReply -replace '^HTTP/1\.1 200 OK', 'HTTP/1.1 503 Service Unavailable')
            try {
                Test-HttpsHealth $tls.Port 5000 | Should Be $false
                Complete-LoopbackTlsServer $tls | Out-Null
            }
            finally { Stop-LoopbackTlsServer $tls }
        }
        It 'returns $false when GET /health answers 200 without the service''s text (another server on the port)' {
            $tls = Start-LoopbackTlsServer "HTTP/1.1 200 OK`r`nContent-Type: text/html`r`nConnection: close`r`n`r`n<html>Welcome to nginx!</html>"
            try {
                Test-HttpsHealth $tls.Port 5000 | Should Be $false
                Complete-LoopbackTlsServer $tls | Out-Null
            }
            finally { Stop-LoopbackTlsServer $tls }
        }
        It 'returns $false when the service''s text is in the reply but the status is not 200' {
            $tls = Start-LoopbackTlsServer "HTTP/1.1 404 Not Found`r`nConnection: close`r`n`r`nHTTP/1.1 200 OK $serviceHealthyText"
            try {
                Test-HttpsHealth $tls.Port 5000 | Should Be $false
                Complete-LoopbackTlsServer $tls | Out-Null
            }
            finally { Stop-LoopbackTlsServer $tls }
        }
        It 'stops reading after 64 KiB without the service''s text instead of waiting out the timeout' {
            $tls = Start-LoopbackTlsServer ("HTTP/1.1 200 OK`r`n`r`n" + ('x' * 70000)) 6000
            try {
                $clock = [System.Diagnostics.Stopwatch]::StartNew()
                Test-HttpsHealth $tls.Port 5000 | Should Be $false
                $clock.Elapsed.TotalSeconds | Should BeLessThan 3
                Complete-LoopbackTlsServer $tls | Out-Null
            }
            finally { Stop-LoopbackTlsServer $tls }
        }
        It 'returns $false when /health answers 503 Unhealthy (the service cannot connect to its database)' {
            $prefix = $serviceHealthyText.Substring(0, $serviceHealthyText.Length - 'Healthy'.Length)
            $tls = Start-LoopbackTlsServer "HTTP/1.1 503 Service Unavailable`r`nContent-Type: text/plain`r`nConnection: close`r`n`r`n${prefix}Unhealthy"
            try {
                Test-HttpsHealth $tls.Port 5000 | Should Be $false
                Complete-LoopbackTlsServer $tls | Out-Null
            }
            finally { Stop-LoopbackTlsServer $tls }
        }
        It 'waits for exactly the text the real service''s /health answers when healthy' {
            $healthReplyMarker | Should BeExactly $serviceHealthyText
        }
    }

    Context 'Invoke-ComposeService' {
        # Join-Path needs an existing drive, not an existing folder.
        $repoRoot = 'C:\repo'
        $calls = New-Object System.Collections.ArrayList
        $fake = @{ exit = 0 }
        function docker { [void]$calls.Add(@{ args = @($args); port = $env:GRPC_ANNOTATION_HTTPS_PORT }); $global:LASTEXITCODE = $fake.exit }

        It 'runs docker compose for the project and stack file with the arguments in order' {
            $calls.Clear(); $fake.exit = 0
            Invoke-ComposeService 'viking-annotation-rc3' @{} @('up', '-d', '--build', 'grpc-annotation-service')
            $calls.Count | Should Be 1
            $calls[0].args -join ' ' | Should BeExactly 'compose --project-name viking-annotation-rc3 -f C:\repo\Servers\GrpcAnnotationService\docker-compose.yml up -d --build grpc-annotation-service'
        }
        It 'sets the variables only for the call and restores the previous values' {
            $calls.Clear(); $fake.exit = 0
            $old = $env:GRPC_ANNOTATION_HTTPS_PORT
            $env:GRPC_ANNOTATION_HTTPS_PORT = 'before'
            try {
                Invoke-ComposeService 'p' @{ GRPC_ANNOTATION_HTTPS_PORT = '6010' } @('config', '--quiet')
                $calls[0].port | Should BeExactly '6010'
                $env:GRPC_ANNOTATION_HTTPS_PORT | Should BeExactly 'before'
            }
            finally { $env:GRPC_ANNOTATION_HTTPS_PORT = $old }
        }
        It 'throws naming the subcommand on a non-zero exit, and still restores the variables' {
            $calls.Clear(); $fake.exit = 3
            $old = $env:GRPC_ANNOTATION_HTTPS_PORT
            $env:GRPC_ANNOTATION_HTTPS_PORT = 'before'
            try {
                { Invoke-ComposeService 'p' @{ GRPC_ANNOTATION_HTTPS_PORT = '6010' } @('up', '-d') } |
                    Should Throw 'docker compose up failed for p (exit 3).'
                $env:GRPC_ANNOTATION_HTTPS_PORT | Should BeExactly 'before'
            }
            finally { $env:GRPC_ANNOTATION_HTTPS_PORT = $old; $global:LASTEXITCODE = 0 }
        }
    }

    Context 'Start-ComposeProject' {
        $order = New-Object System.Collections.ArrayList
        Mock Invoke-ComposeService { [void]$order.Add('compose ' + ($Arguments -join ' ')) }

        It 'runs up -d --build, then waits on the HTTPS port and prints that endpoint' {
            $order.Clear()
            Mock Wait-ServiceReady { [void]$order.Add('wait'); $true }
            $out = Start-ComposeProject 'viking-annotation-rc3' @{ A = '1' } 5011 30 6>&1 | Out-String
            @($order) -join ';' | Should BeExactly 'compose up -d --build grpc-annotation-service;wait'
            Assert-MockCalled Invoke-ComposeService -Exactly 1 -Scope It -ParameterFilter { $ProjectName -eq 'viking-annotation-rc3' -and $Variables['A'] -eq '1' }
            Assert-MockCalled Wait-ServiceReady -Exactly 1 -Scope It -ParameterFilter { $Port -eq 5011 -and $TimeoutSeconds -eq 30 }
            $out | Should Match ([regex]::Escape('Viking endpoint: https://localhost:5011/'))
        }
        It 'throws with the endpoint and a logs hint when the port does not answer in time' {
            Mock Wait-ServiceReady { $false }
            { Start-ComposeProject 'viking-annotation-rc3' @{} 5011 30 6>$null } |
                Should Throw 'viking-annotation-rc3 did not answer Healthy on https://localhost:5011/health within 30 s (not listening, or it cannot connect to its database). Check: docker compose --project-name viking-annotation-rc3 logs grpc-annotation-service'
        }
        It 'does not wait when up fails' {
            Mock Invoke-ComposeService { throw 'docker compose up failed' }
            Mock Wait-ServiceReady { $true }
            { Start-ComposeProject 'p' @{} 5011 30 6>$null } | Should Throw 'docker compose up failed'
            Assert-MockCalled Wait-ServiceReady -Exactly 0 -Scope It
        }
    }
}

Describe 'Deploy-AnnotationGrpc start step (docker faked)' {
    $calls = New-Object System.Collections.ArrayList
    $fake = @{ ps = '' }
    # Shadows docker.exe for the script: records every call and never runs a real docker command.
    # `up` always fails, so a run that reaches it stops before waiting on a port.
    function docker {
        $a = @($args)
        [void]$calls.Add(@{ args = $a; port = $env:GRPC_ANNOTATION_HTTPS_PORT })
        $global:LASTEXITCODE = 0
        if ($a[0] -eq 'ps') { return $fake.ps }
        if ($a -contains 'up') { $global:LASTEXITCODE = 1 }
    }
    $envPath = Join-Path $TestDrive 'Pester.env'
    Set-Content -LiteralPath $envPath -Value @('ConnectionStrings__AnnotationConnection=Server=annotation-sql;Database=Pester;Password=x', 'VIKING_IDENTITY_URL=https://host.docker.internal:5020/', 'IdentityServer__AnnotationServerName=Pester', 'VIKING_ANNOTATION_CLIENT_SECRET=x')
    # Same file pointed at a lab SQL server: it reaches production whatever -Environment says.
    $labEnvPath = Join-Path $TestDrive 'PesterLab.env'
    Set-Content -LiteralPath $labEnvPath -Value @('ConnectionStrings__AnnotationConnection=Server=192.168.0.110,1433;Database=Pester;Password=x', 'VIKING_IDENTITY_URL=https://host.docker.internal:5020/', 'IdentityServer__AnnotationServerName=Pester', 'VIKING_ANNOTATION_CLIENT_SECRET=x')
    $composeCalls = { @($calls | Where-Object { $_.args[0] -eq 'compose' } | ForEach-Object { $_.args[5..($_.args.Count - 1)] -join ' ' }) }

    It 'refuses an env file that reaches production under the default -Environment Test, before any compose call' {
        $calls.Clear(); $fake.ps = ''
        { & $scriptPath -Database Pester -EnvFile $labEnvPath -WhatIf 6>$null } | Should Throw 'reaches production (SQL server 192.168.0.110)'
        @(& $composeCalls).Count | Should Be 0
    }
    It 'refuses -Remove of a project whose env file reaches production, under the default -Environment Test' {
        $calls.Clear(); $fake.ps = ''
        { & $scriptPath -Database Pester -EnvFile $labEnvPath -Remove -WhatIf 6>$null } | Should Throw 'Refusing to remove viking-annotation-pester'
        @($calls).Count | Should Be 0
    }
    It 'removes a test project without -ConfirmProduction' {
        $calls.Clear(); $fake.ps = ''
        { & $scriptPath -Database Pester -EnvFile $envPath -Remove -WhatIf 6>$null } | Should Not Throw
    }
    It 'refuses an env file without the Identity server name, before any compose call' {
        $calls.Clear(); $fake.ps = ''
        $namelessEnv = Join-Path $TestDrive 'PesterNameless.env'
        Set-Content -LiteralPath $namelessEnv -Value @(Get-Content -LiteralPath $envPath | Where-Object { $_ -notlike 'IdentityServer__AnnotationServerName=*' })
        { & $scriptPath -Database Pester -EnvFile $namelessEnv 6>$null } | Should Throw 'does not set IdentityServer__AnnotationServerName'
        @(& $composeCalls).Count | Should Be 0
    }
    It 'accepts that env file with -ConfirmProduction' {
        $calls.Clear(); $fake.ps = ''
        & $scriptPath -Database Pester -EnvFile $labEnvPath -ConfirmProduction -WhatIf 6>$null
        @(& $composeCalls).Count | Should Be 1
    }
    It '-WhatIf checks the configuration and skips up' {
        $calls.Clear(); $fake.ps = ''
        & $scriptPath -Database Pester -EnvFile $envPath -WhatIf 6>$null
        $c = @(& $composeCalls)
        $c.Count | Should Be 1
        $c[0] | Should BeExactly 'config --quiet grpc-annotation-service'
    }
    It 'a real run starts grpc-annotation-service with up -d --build, after the config check' {
        $calls.Clear(); $fake.ps = ''
        # Guard: never reach a real docker up.
        (Get-Command docker).CommandType | Should Be 'Function'
        { & $scriptPath -Database Pester -EnvFile $envPath 6>$null } | Should Throw 'docker compose up failed for viking-annotation-pester (exit 1).'
        $c = @(& $composeCalls)
        $c.Count | Should Be 2
        $c[0] | Should BeExactly 'config --quiet grpc-annotation-service'
        $c[1] | Should BeExactly 'up -d --build grpc-annotation-service'
        $global:LASTEXITCODE = 0
    }
    It 'a running project keeps the HTTPS port it publishes' {
        $calls.Clear(); $fake.ps = '0.0.0.0:6011->443/tcp'
        & $scriptPath -Database Pester -EnvFile $envPath -WhatIf 6>$null
        $ps = @($calls | Where-Object { $_.args[0] -eq 'ps' })
        $ps.Count | Should Be 1
        ($ps[0].args -join ' ') | Should Match 'label=com\.docker\.compose\.project=viking-annotation-pester'
        @($calls | Where-Object { $_.args[0] -eq 'compose' })[0].port | Should BeExactly '6011'
    }
    It '-Port may name the port the running project already listens on' {
        # A loopback listener stands in for the running project's HTTPS port.
        $listeners = $null
        for ($p = 42010; $p -lt 42100 -and -not $listeners; $p++) {
            try {
                $a = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, $p); $a.Start()
                $listeners = @($a)
            }
            catch { }
        }
        $port = $listeners[0].LocalEndpoint.Port
        try {
            $calls.Clear(); $fake.ps = "0.0.0.0:$port->443/tcp"
            & $scriptPath -Database Pester -EnvFile $envPath -Port $port -WhatIf 6>$null
            @($calls | Where-Object { $_.args[0] -eq 'compose' })[0].port | Should BeExactly ([string]$port)
            $fake.ps = ''
            { & $scriptPath -Database Pester -EnvFile $envPath -Port $port -WhatIf 6>$null } | Should Throw 'already in use'
        }
        finally { $listeners | ForEach-Object { $_.Stop() } }
    }
    It 'first run -WhatIf for Test lists the connection string and the DevTest hint, and creates nothing' {
        $calls.Clear(); $fake.ps = ''
        $newEnv = Join-Path $TestDrive 'NewTest.env'
        $out = & $scriptPath -Database Pester -EnvFile $newEnv -WhatIf 6>&1 | Out-String
        $out | Should Match '(?m)^  ConnectionStrings__AnnotationConnection\r?$'
        $out | Should Not Match 'IdentityServer__Client'
        $out | Should Match ([regex]::Escape('template defaults are the DevTest test'))
        Test-Path -LiteralPath $newEnv | Should Be $false
        @(& $composeCalls).Count | Should Be 0
    }
    It 'first run -WhatIf for Production lists the identity.codepharm.net introspection secret to fill in' {
        $calls.Clear(); $fake.ps = ''
        $newEnv = Join-Path $TestDrive 'NewProduction.env'
        $out = & $scriptPath -Database Pester -Environment Production -ConfirmProduction -EnvFile $newEnv -WhatIf 6>&1 | Out-String
        $out | Should Match '(?m)^  ConnectionStrings__AnnotationConnection\r?$'
        $out | Should Not Match '(?m)^  IdentityServer__ClientId\r?$'
        $out | Should Match '(?m)^  VIKING_ANNOTATION_CLIENT_SECRET\r?$'
        $out | Should Not Match 'DevTest'
        Test-Path -LiteralPath $newEnv | Should Be $false
        @(& $composeCalls).Count | Should Be 0
    }
    It 'first run for Production writes the identity.codepharm.net block active and the DevTest block commented' {
        $calls.Clear(); $fake.ps = ''
        $newEnv = Join-Path $TestDrive 'WrittenProduction.env'
        & $scriptPath -Database Pester -Environment Production -ConfirmProduction -EnvFile $newEnv 6>$null
        $written = @(Get-Content -LiteralPath $newEnv)
        @($written | Where-Object { $_ -match '^VIKING_IDENTITY_URL=' }) -join '|' | Should BeExactly 'VIKING_IDENTITY_URL=https://identity.codepharm.net:5001/'
        @($written | Where-Object { $_ -match '^# VIKING_IDENTITY_URL=https://host\.docker\.internal:5020/$' }).Count | Should Be 1
        @($written | Where-Object { $_ -match '^ConnectionStrings__AnnotationConnection=.*Database=Pester;' }).Count | Should Be 1
        @(& $composeCalls).Count | Should Be 0
    }
}

Describe 'Deploy-AnnotationGrpc -Status (docker faked)' {
    $calls = New-Object System.Collections.ArrayList
    # A loopback port with no listener stands in for a running project whose service does not answer;
    # the script's own Test-HttpsHealth probes it.
    $listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
    $listener.Start()
    $closedPort = $listener.LocalEndpoint.Port
    $listener.Stop()
    $fake = @{
        ls = '[{"Name":"viking-annotation-rc3","Status":"running(1)"},{"Name":"identityserver","Status":"running(2)"},{"Name":"viking-annotation-old","Status":"exited(1)"}]'
        ps = @{ 'viking-annotation-rc3' = "0.0.0.0:6010->80/tcp, [::]:6010->80/tcp, 0.0.0.0:$closedPort->443/tcp, [::]:$closedPort->443/tcp" }
    }
    # Shadows docker.exe for the script: records every call and never runs a real docker command.
    function docker {
        $a = @($args)
        [void]$calls.Add($a -join ' ')
        $global:LASTEXITCODE = 0
        if ($a[0] -eq 'compose' -and $a[1] -eq 'ls') { return $fake.ls }
        if ($a[0] -eq 'ps' -and $a -contains '--all') { return '  fake-container  fake-status' }
        if ($a[0] -eq 'ps') {
            $project = ($a | Where-Object { $_ -like 'label=com.docker.compose.project=*' }) -replace '^.*=', ''
            if ($fake.ps.ContainsKey($project)) { return $fake.ps[$project] }
        }
    }

    It 'prints an endpoint and health line under each viking-annotation-* project and nothing for others' {
        $calls.Clear()
        $out = & $scriptPath -Status 6>&1 | Out-String
        $rc3 = $out.IndexOf('viking-annotation-rc3  [running(1)]')
        $rc3Health = $out.IndexOf("  Endpoint: https://localhost:$closedPort/  Health: not ready")
        $old = $out.IndexOf('viking-annotation-old  [exited(1)]')
        $oldHealth = $out.IndexOf('  Endpoint: none  Health: stopped')
        $rc3 | Should Not Be -1
        $rc3 | Should BeLessThan $rc3Health
        $rc3Health | Should BeLessThan $old
        $old | Should BeLessThan $oldHealth
        @([regex]::Matches($out, 'Health: ')).Count | Should Be 2
        $out | Should Not Match 'identityserver'
    }
    It 'reports ready, with its endpoint, for a project whose GET /health answers with the service''s text' {
        $tls = Start-LoopbackTlsServer $healthyReply
        $saved = $fake.ls
        try {
            $fake.ls = '[{"Name":"viking-annotation-live","Status":"running(1)"}]'
            $fake.ps['viking-annotation-live'] = "0.0.0.0:6010->80/tcp, 0.0.0.0:$($tls.Port)->443/tcp, [::]:$($tls.Port)->443/tcp"
            $out = & $scriptPath -Status 6>&1 | Out-String
            # Asserted before Complete-LoopbackTlsServer, which waits up to 20 s and then throws if nothing connected.
            $out | Should Match ([regex]::Escape("  Endpoint: https://localhost:$($tls.Port)/  Health: ready"))
            Complete-LoopbackTlsServer $tls | Out-Null
        }
        finally { $fake.ls = $saved; Stop-LoopbackTlsServer $tls }
    }
    It 'only reads: calls docker compose ls once and otherwise only docker ps' {
        $calls.Clear()
        & $scriptPath -Status 6>$null | Out-Null
        @($calls | Where-Object { $_ -like 'compose ls *' }).Count | Should Be 1
        @($calls | Where-Object { $_ -notlike 'compose ls *' -and $_ -notlike 'ps *' }).Count | Should Be 0
    }
    It 'says so when no viking-annotation-* project exists' {
        $saved = $fake.ls
        try {
            $fake.ls = '[{"Name":"identityserver","Status":"running(2)"}]'
            $out = & $scriptPath -Status 6>&1 | Out-String
            $out | Should Match 'No viking-annotation-\* deployments found\.'
            $out | Should Not Match 'Health: '
        }
        finally { $fake.ls = $saved }
    }
}

<#
.SYNOPSIS
    Runs Deploy-AnnotationGrpc.ps1 in a child PowerShell process; returns its exit code and combined output.
.DESCRIPTION
    A child process is the only way to see what an operator sees when the script throws before doing
    anything: parameter binding, the Production guard and the exit code are all real. Callers pass
    arguments that make the script stop before it reaches docker (a Production run without -ConfirmProduction,
    or an -EnvFile inside the repo), so no docker command can run.
#>
function Invoke-DeployScriptChild([string] $ArgumentText) {
    $shell = (Get-Process -Id $PID).Path
    $command = "& '$scriptPath' $ArgumentText"
    $output = & $shell -NoProfile -NonInteractive -Command $command 2>&1 | Out-String
    return @{ ExitCode = $LASTEXITCODE; Output = $output }
}

Describe 'Deploy-AnnotationGrpc Production guard (child process)' {
    $refusal = 'Refusing a Production deployment without -ConfirmProduction'
    # Inside the repo, so a run that passes the guard stops at the EnvFile check before reaching docker.
    $repoEnv = Join-Path (Resolve-Path (Join-Path $PSScriptRoot '..\..\..')).Path 'pester-child.env'

    It 'refuses -Environment Production without -ConfirmProduction, with a non-zero exit' {
        $r = Invoke-DeployScriptChild "-Database Pester -Environment Production -EnvFile '$repoEnv'"
        $r.ExitCode | Should Not Be 0
        $r.Output | Should Match $refusal
    }
    It 'refuses removing a Production project without -ConfirmProduction' {
        $r = Invoke-DeployScriptChild "-Database Pester -Environment Production -Remove"
        $r.ExitCode | Should Not Be 0
        $r.Output | Should Match $refusal
    }
    It 'passes the guard for -Environment Production -ConfirmProduction and stops later, at the EnvFile check' {
        $r = Invoke-DeployScriptChild "-Database Pester -Environment Production -ConfirmProduction -EnvFile '$repoEnv'"
        $r.ExitCode | Should Not Be 0
        $r.Output | Should Not Match $refusal
        $r.Output | Should Match 'EnvFile must be outside the repo'
    }
    It 'does not apply the guard to -Environment Test, which needs no -ConfirmProduction' {
        $r = Invoke-DeployScriptChild "-Database Pester -Environment Test -EnvFile '$repoEnv'"
        $r.Output | Should Not Match $refusal
        $r.Output | Should Match 'EnvFile must be outside the repo'
    }
    It 'does not apply the guard when -Environment is left at its default' {
        $r = Invoke-DeployScriptChild "-Database Pester -EnvFile '$repoEnv'"
        $r.Output | Should Not Match $refusal
        $r.Output | Should Match 'EnvFile must be outside the repo'
    }
}

Describe 'Deploy-AnnotationGrpc host settings' {
    . ([scriptblock]::Create(($settingSource -join "`n")))
    . ([scriptblock]::Create(($helperSource -join "`n")))
    $dir = Join-Path ([System.IO.Path]::GetTempPath()) ('pester-host-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $dir | Out-Null
    $hostEnv = Join-Path $dir 'host.env'
    $dbEnv = Join-Path $dir 'db.env'
    Set-Content -LiteralPath $hostEnv -Value @('# comment', 'VIKING_DOMAIN="example.org"', 'VIKING_HOSTNAME_IDENTITY=id.example.org', 'EMPTY=REPLACE_WITH_X')
    Set-Content -LiteralPath $dbEnv -Value @('VIKING_IDENTITY_URL=https://db-issuer/')

    It 'reads keys, strips quotes and skips comments and placeholders' {
        $v = Read-EnvFileValues $hostEnv
        $v['VIKING_DOMAIN'] | Should Be 'example.org'
        $v['VIKING_HOSTNAME_IDENTITY'] | Should Be 'id.example.org'
        $v.Contains('EMPTY') | Should Be $false
    }
    It 'returns nothing for a missing file' {
        (Read-EnvFileValues (Join-Path $dir 'none.env')).Count | Should Be 0
    }
    It 'takes host.env values and does not need the env file issuer when host.env has one' {
        $v = Get-HostComposeVariables $hostEnv $dbEnv
        $v['VIKING_HOSTNAME_IDENTITY'] | Should Be 'id.example.org'
        $v.Contains('VIKING_IDENTITY_URL') | Should Be $false
    }
    It 'falls back to the env file issuer when host.env has none' {
        $v = Get-HostComposeVariables (Join-Path $dir 'none.env') $dbEnv
        $v['VIKING_IDENTITY_URL'] | Should Be 'https://db-issuer/'
    }
    It 'takes the introspection secret from the env file' {
        Set-Content -LiteralPath $dbEnv -Value @('VIKING_IDENTITY_URL=https://db-issuer/', 'VIKING_ANNOTATION_CLIENT_SECRET=s')
        $saved = [Environment]::GetEnvironmentVariable('VIKING_ANNOTATION_CLIENT_SECRET')
        [Environment]::SetEnvironmentVariable('VIKING_ANNOTATION_CLIENT_SECRET', $null)
        try { (Get-HostComposeVariables $hostEnv $dbEnv)['VIKING_ANNOTATION_CLIENT_SECRET'] | Should Be 's' }
        finally { [Environment]::SetEnvironmentVariable('VIKING_ANNOTATION_CLIENT_SECRET', $saved) }
    }
    It 'reports a missing issuer and secret and accepts them given in the variables' {
        $saved = @{}
        foreach ($n in 'VIKING_IDENTITY_URL', 'VIKING_ANNOTATION_CLIENT_SECRET', 'VIKING_HOSTNAME_IDENTITY') {
            $saved[$n] = [Environment]::GetEnvironmentVariable($n); [Environment]::SetEnvironmentVariable($n, $null)
        }
        try {
            @(Get-MissingComposeInputs ([ordered]@{})).Count | Should Be 2
            @(Get-MissingComposeInputs ([ordered]@{ VIKING_IDENTITY_URL = 'https://x/' })).Count | Should Be 1
            @(Get-MissingComposeInputs ([ordered]@{ VIKING_IDENTITY_URL = 'https://x/'; VIKING_ANNOTATION_CLIENT_SECRET = 's' })).Count | Should Be 0
        }
        finally { foreach ($n in $saved.Keys) { [Environment]::SetEnvironmentVariable($n, $saved[$n]) } }
    }
    Remove-Item -LiteralPath $dir -Recurse -Force
}
