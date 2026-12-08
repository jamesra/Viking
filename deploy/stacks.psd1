# Viking stack registry, read by nornir-docker's stack.ps1 (Import-PowerShellDataFile).
#
# Each key is a stack name. stack.ps1 runs a compose stack as
#   docker compose -p <stack> <env files> -f <ComposeFiles...> [--profile <each of Profiles>] <action>
# where <env files> is one --env-file per host and stack env file that exists (Get-StackEnvFileArgs in
# connectomes-deploy lib/StackLib.ps1),
# from the repo root named by RepoRootVar, with NORNIR_DOCKER_USER_ROOT, STACK_NAME, STACK_RUN_DIR,
# STACK_SECRETS_DIR, STACK_DATA_DIR, STACK_LOGS_DIR, DOCKER_CERTS_DIR and VIKING_REPO_ROOT_HOST exported.
#
# Fields
#   Engine        compose | iis
#   ComposeFiles  relative to the repo root, forward slashes (compose resolves paths inside a file
#                 relative to that file's folder)
#   Profiles      compose profiles stack.ps1 turns on by default
#   Required      env keys (host.env + run env + host secrets.env) that must be non-empty
#   GeneratedSecrets  secret keys `stack.ps1 secrets new <stack>` generates; VIKING_<CLIENT>_CLIENT_SECRET keys go to
#                 the host secrets.env (Run/_host/secrets/secrets.env) so the consuming stack reads the same name
#   Example       run env template to copy to Run/<stack>/<stack>.run.env
#   Secrets       files expected in STACK_SECRETS_DIR
#   HealthUrl     checked after `up`; {VAR} is replaced from the env. Empty = no HTTP check.
#   Deploy        (iis) pwsh script, relative to the repo root
#   Ports         host ports the stack publishes (firewall / conflict checks)
#   Os            host OSes the stack runs on
#
# Shared keys every stack reads from host.env (deploy/examples/example.viking-host.env):
# VIKING_DOMAIN, VIKING_HOSTNAME_*, TLS_CERT_NAME. Docs: Documentation/source/deployment/.
@{
    Stacks = @{
        'viking-proxy' = @{
            Engine       = 'compose'
            RepoRootVar  = 'VIKING_REPO_ROOT_HOST'
            ComposeFiles = @('Servers/proxy/docker-compose.yml')
            # models.d: host name -> upstream lines other stacks write (segmentation.map).
            DataDirs     = @('models.d')
            Profiles     = @()
            # VIKING_COMPUTE_HOST / VIKING_IIS_HOST only supply default upstreams; a host without them (HypV1) sets the
            # VIKING_UPSTREAM_* keys instead (example.viking-proxy.run.env).
            Required     = @('VIKING_DOMAIN')
            Example      = 'deploy/examples/example.viking-proxy.run.env'
            Secrets      = @()
            HealthUrl    = 'http://127.0.0.1/healthz'
            Ports        = @(80, 443)
            Os           = @('linux', 'windows')
            Description  = 'nginx: SNI passthrough on 443 to every Viking service, ACME HTTP-01 webroot and https redirect on 80'
        }

        'viking-docs' = @{
            Engine       = 'compose'
            RepoRootVar  = 'VIKING_REPO_ROOT_HOST'
            ComposeFiles = @('Servers/docs/docker-compose.yml')
            Profiles     = @()
            # Joins viking-proxy's network (viking-proxy_default): start viking-proxy first. The proxy routes the
            # bare domain here only when its run env sets VIKING_UPSTREAM_LANDING=viking-docs:8450.
            Required     = @('VIKING_DOMAIN', 'TLS_CERT_NAME')
            Example      = 'deploy/examples/example.viking-docs.run.env'
            Secrets      = @()
            # Not published on the host; the compose healthcheck probes https://127.0.0.1:8450/ in the container.
            HealthUrl    = ''
            Ports        = @()
            Os           = @('linux')
            Description  = 'Documentation site on the bare domain: nginx (TLS on 8450, passed through by viking-proxy) plus a git sync of the built site'
        }

        'viking-certs' = @{
            Engine       = 'compose'
            RepoRootVar  = 'VIKING_REPO_ROOT_HOST'
            ComposeFiles = @('Servers/certbot/docker-compose.yml')
            # names.d: extra host names for the certificate, one per line (segmentation.names).
            DataDirs     = @('names.d')
            Profiles     = @()
            Required     = @('VIKING_DOMAIN', 'TLS_MODE', 'TLS_CERT_NAME')
            Example      = 'deploy/examples/example.viking-certs.run.env'
            Secrets      = @()
            HealthUrl    = ''
            Ports        = @()
            Os           = @('linux', 'windows')
            Description  = 'Single certificate renewer (letsencrypt | acme-eab | manual): publishes DOCKER_CERTS_DIR/<TLS_CERT_NAME>/ and restarts viking.tls-reload containers'
        }

        'viking-identity' = @{
            Engine       = 'compose'
            RepoRootVar  = 'VIKING_REPO_ROOT_HOST'
            ComposeFiles = @('Servers/IdentityServer/docker-compose-all.yml')
            Profiles     = @()
            Required     = @(
                'VIKING_DOMAIN', 'VIKING_HOSTNAME_IDENTITY', 'TLS_CERT_NAME',
                'SQL_SERVER_HOST', 'SQL_SERVER_USER', 'SQL_SERVER_PASSWORD',
                'SQL_SERVER_IDENTITY_DB', 'SQL_SERVER_GRANTS_DB',
                'IDENTITY_SERVER_SECRET', 'IDENTITY_SERVER_API_SECRET', 'IDENTITY_SERVER_MVC_SECRET',
                'IDENTITY_SERVER_RO_VIKING_SECRET'
            )
            # The shared client secrets (VIKING_CORRECTIONS/SEGMENTATION/GALLERY_TEM/GALLERY_SEM_CLIENT_SECRET,
            # VIKING_REVIEW_CLIENT_SECRET, VIKING_REVIEW_AGENT_WORKSTATION/BUILD2_CLIENT_SECRET) are
            # optional here: empty = that client is not served. They are not generated by a routine
            # `secrets new`; generate one by naming it: `stack.ps1 secrets new viking-identity <KEY>`.
            GeneratedSecrets = @()
            Example      = 'deploy/examples/example.viking-identity.run.env'
            Secrets      = @('secrets.json', 'Duende_License.key')
            HealthUrl    = 'https://{VIKING_HOSTNAME_IDENTITY}/.well-known/openid-configuration'
            Ports        = @(5001, 6001, 4001)
            Os           = @('linux', 'windows')
            Description  = 'Duende IdentityServer (OIDC issuer, WebApi, Management)'
        }

        'viking-annotation' = @{
            Engine       = 'compose'
            RepoRootVar  = 'VIKING_REPO_ROOT_HOST'
            ComposeFiles = @('Servers/GrpcAnnotationService/docker-compose.yml')
            # 'local-sql' adds a throwaway SQL Server container; production uses external SQL.
            Profiles     = @()
            Required     = @(
                'VIKING_HOSTNAME_ANNOTATION', 'TLS_CERT_NAME',
                'ConnectionStrings__AnnotationConnection',
                # VIKING_ANNOTATION_CLIENT_SECRET is not a new secret: it is viking-identity's
                # IDENTITY_SERVER_API_SECRET (introspection as API resource Viking.Annotation). Copy it into
                # the host secrets.env before `secrets new viking-annotation`, which would otherwise generate
                # a random value Identity does not know.
                'IdentityServer__ClientId', 'VIKING_ANNOTATION_CLIENT_SECRET',
                # The server does not start without it (VolumeRightsAuthorization).
                'IdentityServer__AnnotationServerName'
            )
            Example      = 'deploy/examples/example.viking-annotation.run.env'
            Secrets      = @()
            HealthUrl    = 'https://{VIKING_HOSTNAME_ANNOTATION}/'
            Ports        = @(5011)
            Os           = @('linux', 'windows')
            Description  = 'gRPC annotation service (Viking annotation API) with optional local SQL (profile local-sql)'
        }

        'viking-corrections' = @{
            Engine       = 'compose'
            RepoRootVar  = 'VIKING_REPO_ROOT_HOST'
            ComposeFiles = @('Servers/GrpcSectionCorrectionService/docker-compose.yml')
            Profiles     = @()
            Required     = @(
                'VIKING_HOSTNAME_CORRECTIONS', 'TLS_CERT_NAME',
                'VIKING_CORRECTIONS_CLIENT_SECRET', 'CorrectionService__Name'
            )
            Example      = 'deploy/examples/example.viking-corrections.run.env'
            Secrets      = @()
            HealthUrl    = 'https://{VIKING_HOSTNAME_CORRECTIONS}/'
            Ports        = @(41443)
            Os           = @('linux', 'windows')
            Description  = 'gRPC section-correction service (builds and serves residual correction maps)'
        }

        # 'viking-segmentation' moved to Sam2Trainer's deploy/stacks.psd1 (2026-11-20) with the server itself
        # (Sam2Trainer/SegmentationServer). connectomes-deploy loads it through SAM2TRAINER_REPO_ROOT_HOST.

        'viking-iis' = @{
            Engine       = 'iis'
            RepoRootVar  = 'VIKING_REPO_ROOT_HOST'
            ComposeFiles = @()
            Profiles     = @()
            Required     = @('VIKING_HOSTNAME_WEBSVC', 'VIKING_IIS_DEPLOY_ROOT')
            Example      = 'deploy/examples/example.viking-iis.run.env'
            Secrets      = @()
            Deploy       = 'deploy/Deploy-VikingIis.ps1'
            HealthUrl    = 'https://{VIKING_HOSTNAME_WEBSVC}/'
            Ports        = @(80, 443)
            Os           = @('windows')
            Description  = 'Legacy IIS: WCF annotation, OData, DataExport and tiles (websvc.<domain> through the proxy)'
        }
    }
}
