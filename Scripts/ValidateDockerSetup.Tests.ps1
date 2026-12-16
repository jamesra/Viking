<#
.SYNOPSIS
    Pester tests for the compose container-settings check in ValidateDockerSetup.ps1.

.DESCRIPTION
    Loads the check's functions from the script through the PowerShell AST, so the script's own checks never run.

    Get-ComposeSettingGaps is tested on hand-written configs: each required setting missing is reported, a
    compliant service is not, one-shot services (restart "no") need no pids_limit, and profile-gated services are
    checked only when the stack turns their profile on.

    The registry tests render every compose stack in deploy/stacks.psd1 with docker compose (the CLI only; no
    daemon call, no containers) and expect no gaps, then render mutated copies of the annotation compose file
    (one setting removed each) and expect the gap for that setting.

    Written for Pester 3.4. Run it from PowerShell 7 (pwsh): ValidateDockerSetup.ps1 is UTF-8 without a byte order
    mark, which Windows PowerShell does not parse.

.EXAMPLE
    pwsh -c "Invoke-Pester .\Scripts\ValidateDockerSetup.Tests.ps1"
#>

# $env:VALIDATE_SCRIPT_UNDER_TEST lets the mutation check point the tests at a scratch copy.
$scriptPath = if ($env:VALIDATE_SCRIPT_UNDER_TEST) { $env:VALIDATE_SCRIPT_UNDER_TEST }
              else { Join-Path $PSScriptRoot 'ValidateDockerSetup.ps1' }

$tokens = $null
$errors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile($scriptPath, [ref]$tokens, [ref]$errors)
if ($errors.Count -gt 0) { throw "Cannot parse ${scriptPath}: $($errors[0].Message)" }

$helperNames = 'Get-ComposeStacks', 'Get-ComposeConfig', 'Get-ComposeSettingGaps'
$ast.FindAll({
        param($node)
        $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $helperNames -contains $node.Name
    }, $true) | ForEach-Object { . ([scriptblock]::Create($_.Extent.Text)) }

$repoRoot = Split-Path -Parent $PSScriptRoot
$registryPath = Join-Path $repoRoot 'deploy/stacks.psd1'

<#
.SYNOPSIS
    A one-service compose config object, as Get-ComposeConfig returns it, from a JSON object of service settings.
#>
function New-Config([string]$ServiceJson) {
    "{ ""services"": { ""svc"": $ServiceJson } }" | ConvertFrom-Json
}

$compliant = '{ "cap_drop": ["ALL"], "security_opt": ["no-new-privileges:true"], "pids_limit": 64 }'

Describe 'Get-ComposeSettingGaps' {
    It 'reports nothing for a service with every setting' {
        @(Get-ComposeSettingGaps -Config (New-Config $compliant)).Count | Should Be 0
    }

    It 'reports a missing cap_drop' {
        $gaps = @(Get-ComposeSettingGaps -Config (New-Config '{ "security_opt": ["no-new-privileges:true"], "pids_limit": 64 }'))
        $gaps | Should Be 'svc: cap_drop does not list ALL'
    }

    It 'reports a cap_drop that does not list ALL' {
        $gaps = @(Get-ComposeSettingGaps -Config (New-Config '{ "cap_drop": ["NET_RAW"], "security_opt": ["no-new-privileges:true"], "pids_limit": 64 }'))
        $gaps | Should Be 'svc: cap_drop does not list ALL'
    }

    It 'reports a missing or different no-new-privileges' {
        foreach ($opt in '', '"security_opt": ["no-new-privileges:false"],', '"security_opt": ["seccomp=unconfined"],') {
            $gaps = @(Get-ComposeSettingGaps -Config (New-Config "{ $opt ""cap_drop"": [""ALL""], ""pids_limit"": 64 }"))
            $gaps | Should Be 'svc: security_opt does not set no-new-privileges:true'
        }
    }

    It 'reports a missing pids_limit on a long-running service, with or without a restart policy' {
        foreach ($restart in '', '"restart": "unless-stopped",') {
            $gaps = @(Get-ComposeSettingGaps -Config (New-Config "{ $restart ""cap_drop"": [""ALL""], ""security_opt"": [""no-new-privileges:true""] }"))
            $gaps | Should Be 'svc: pids_limit is not set'
        }
    }

    It 'needs no pids_limit on a one-shot service (restart "no"), but still the other settings' {
        $oneShot = '{ "restart": "no", "cap_drop": ["ALL"], "security_opt": ["no-new-privileges:true"] }'
        @(Get-ComposeSettingGaps -Config (New-Config $oneShot)).Count | Should Be 0
        $gaps = @(Get-ComposeSettingGaps -Config (New-Config '{ "restart": "no" }'))
        $gaps.Count | Should Be 2
    }

    It 'skips a service behind a profile the stack does not turn on, and checks it when it does' {
        $config = New-Config '{ "profiles": ["local-sql"] }'
        $both = '{ "services": { "svc": ' + $compliant + ', "gated": { "profiles": ["local-sql"] } } }' | ConvertFrom-Json
        @(Get-ComposeSettingGaps -Config $both).Count | Should Be 0
        @(Get-ComposeSettingGaps -Config $both -Profiles 'other').Count | Should Be 0
        @(Get-ComposeSettingGaps -Config $both -Profiles 'local-sql').Count | Should Be 3
        @(Get-ComposeSettingGaps -Config $config -Profiles 'local-sql').Count | Should Be 3
    }

    It 'reports a config in which no service was checked (none listed, or every one skipped)' {
        $skipped = New-Config '{ "profiles": ["local-sql"] }'
        foreach ($config in $skipped, ('{ "services": {} }' | ConvertFrom-Json), ('{ "name": "x" }' | ConvertFrom-Json)) {
            $gaps = @(Get-ComposeSettingGaps -Config $config)
            $gaps.Count | Should Be 1
            $gaps[0] | Should Match '^no service was checked'
        }
    }
}

Describe 'deploy registry compose stacks' {
    $stacks = @(Get-ComposeStacks -RegistryPath $registryPath)

    It 'lists the compose stacks and leaves out the IIS stack' {
        $names = $stacks | ForEach-Object Name
        $names -contains 'viking-annotation' | Should Be $true
        $names -contains 'viking-proxy' | Should Be $true
        $names -contains 'viking-iis' | Should Be $false
    }

    It 'throws for a registry that lists no compose stack' {
        $empty = Join-Path $TestDrive 'stacks.psd1'
        Set-Content -LiteralPath $empty -Value "@{ Stacks = @{ 'only-iis' = @{ Engine = 'iis'; ComposeFiles = @() } } }"
        $message = try { Get-ComposeStacks -RegistryPath $empty; 'no exception' } catch { $_.Exception.Message }
        $message | Should Match 'lists no compose stack$'
    }

    foreach ($stack in $stacks) {
        It "$($stack.Name): every default service has the required settings" {
            $files = $stack.ComposeFiles | ForEach-Object { Join-Path $repoRoot $_ }
            $gaps = @(Get-ComposeSettingGaps -Config (Get-ComposeConfig -ComposeFiles $files) -Profiles $stack.Profiles)
            ($gaps -join '; ') | Should Be ''
        }
    }

    $annotationCompose = Join-Path $repoRoot 'Servers/GrpcAnnotationService/docker-compose.yml'
    $mutations = @(
        @{ Line = '    cap_drop: [ALL]';                                 Gap = 'grpc-annotation-service: cap_drop does not list ALL' }
        @{ Line = '    security_opt: ["no-new-privileges:true"]';        Gap = 'grpc-annotation-service: security_opt does not set no-new-privileges:true' }
        @{ Line = '    pids_limit: 512';                                 Gap = 'grpc-annotation-service: pids_limit is not set' }
    )
    foreach ($mutation in $mutations) {
        It "fails an annotation compose file without '$($mutation.Line.Trim())'" {
            $lines = Get-Content -LiteralPath $annotationCompose
            $lines -contains $mutation.Line | Should Be $true
            $mutated = Join-Path $TestDrive 'docker-compose.yml'
            $lines | Where-Object { $_ -ne $mutation.Line } | Set-Content -LiteralPath $mutated
            $gaps = @(Get-ComposeSettingGaps -Config (Get-ComposeConfig -ComposeFiles $mutated))
            $gaps | Should Be $mutation.Gap
        }
    }

    It 'throws when compose rejects a file' {
        $broken = Join-Path $TestDrive 'broken.yml'
        Set-Content -LiteralPath $broken -Value "services:`n  svc: [not, a, mapping]"
        $message = try { Get-ComposeConfig -ComposeFiles $broken; 'no exception' } catch { $_.Exception.Message }
        $message | Should Match '^docker compose config failed for .*must be a mapping'
    }
}
