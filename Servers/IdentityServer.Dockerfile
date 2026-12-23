# Multi-service Dockerfile for Identity Server components
# This Dockerfile builds and runs IdentityServerStandalone, WebApi, and IdentityServer
# Build context must be Servers/. Direct build from Servers/: docker build -f IdentityServer.dockerfile -t identity-all-services:latest .
# Compose: run from IdentityServer/; uses context: .. and dockerfile: ../IdentityServer.dockerfile
# Targets: final (default, last stage) and debug (adds vsdbg, curl and dos2unix): --target debug.

# Build arguments for port configuration
ARG IDENTITY_STANDALONE_HTTPS_PORT=5001
ARG IDENTITY_WEBAPI_HTTPS_PORT=6001
ARG IDENTITY_MANAGEMENT_HTTPS_PORT=443
ARG IDENTITY_ENABLE_REMOTE_DEBUG=false
ARG REMOTE_DEBUG_PORT=4024
# Environment configuration - can be overridden by build args
ARG ASPNETCORE_ENVIRONMENT=Production
ARG HOSTING_ENVIRONMENT=Docker

# Patch tags, not 10.0: a host with an older cached 10.0 would otherwise build on it without --pull.
FROM mcr.microsoft.com/dotnet/aspnet:10.0.16 AS base
WORKDIR /app

ENV ASPNETCORE_ENVIRONMENT=$ASPNETCORE_ENVIRONMENT
ENV HOSTING_ENVIRONMENT=$HOSTING_ENVIRONMENT
ENV IDENTITY_ENABLE_REMOTE_DEBUG=$IDENTITY_ENABLE_REMOTE_DEBUG
ENV REMOTE_DEBUG_PORT=$REMOTE_DEBUG_PORT

# Install supervisor for process management (it also brings python3, which the health check uses).
# The remote debugger, curl and dos2unix are only in the debug target at the end of this file.
# upgrade: take the Debian security updates released since the base image was built.
RUN apt-get update && apt-get upgrade -y && apt-get install -y supervisor && rm -rf /var/lib/apt/lists/*

# Create directories for each service
RUN mkdir -p /app/identity-standalone /app/identity-webapi /app/identity-server /app/DataProtectionKeys

# Set environment variables from build arguments
ENV ASPNETCORE_ENVIRONMENT=$ASPNETCORE_ENVIRONMENT
ENV HOSTING_ENVIRONMENT=$HOSTING_ENVIRONMENT
ENV IDENTITY_ENABLE_REMOTE_DEBUG=$IDENTITY_ENABLE_REMOTE_DEBUG
ENV REMOTE_DEBUG_PORT=$REMOTE_DEBUG_PORT

# Expose ports for all services (HTTP, HTTPS, and single Debug port)
EXPOSE 4001 5001 6001 443 4024

FROM mcr.microsoft.com/dotnet/sdk:10.0.405 AS build
# Pass build arguments to build stage
ARG ASPNETCORE_ENVIRONMENT
ARG BUILD_CONFIGURATION=Release

# BUILD_CONFIGURATION is passed from docker-compose

# Install curl for health checks
RUN apt-get update && apt-get install -y curl && rm -rf /var/lib/apt/lists/*

WORKDIR /src

RUN mkdir IdentityServer

# Copy project sources (publish restores as needed)
COPY Identity.DataContext/ Identity.DataContext/
COPY Identity.Models/ Identity.Models/
COPY IdentityServer/Identity.Configuration/ IdentityServer/Identity.Configuration/
# The TLS chain loader shared by the Kestrel servers (linked into Identity.Configuration as source).
COPY Shared/ Shared/
COPY IdentityServer/Viking.Identity.Server.Extensions/ IdentityServer/Viking.Identity.Server.Extensions/

COPY IdentityServer/IdentityServerStandalone/ IdentityServer/IdentityServerStandalone/
COPY IdentityServer/Viking.Identity.Server.WebApi/ IdentityServer/Viking.Identity.Server.WebApi/
COPY IdentityServer/Viking.Identity.Server.WebManagement/ IdentityServer/Viking.Identity.Server.WebManagement/
COPY IdentityServer/KeyGenerator/ IdentityServer/KeyGenerator/

# Publish all services (restore+compile in one step per project)
FROM build AS publish
ARG BUILD_CONFIGURATION=Release

WORKDIR "/src/IdentityServer/IdentityServerStandalone"
RUN dotnet publish "IdentityServerStandalone.csproj" -c $BUILD_CONFIGURATION -o /app/publish/identity-standalone /p:UseAppHost=false --runtime linux-x64 --self-contained false /p:DebugType=portable

WORKDIR "/src/IdentityServer/Viking.Identity.Server.WebApi"
RUN dotnet publish "Viking.Identity.Server.WebApi.csproj" -c $BUILD_CONFIGURATION -o /app/publish/identity-webapi /p:UseAppHost=false --runtime linux-x64 --self-contained false /p:DebugType=portable

WORKDIR "/src/IdentityServer/Viking.Identity.Server.WebManagement"
RUN dotnet publish "IdentityManagementWebsite.csproj" -c $BUILD_CONFIGURATION -o /app/publish/identity-server /p:UseAppHost=false --runtime linux-x64 --self-contained false /p:DebugType=portable
# secrets.json is not copied into the image; load it at runtime via docker-compose volume from IDENTITY_CONFIG_PATH (e.g. D:/Docker/mounted-configs/IdentityServer)

# The Data Protection key generator ships as a tool and runs on first start (start-services.sh), so every
# deployment gets its own keys. Keys generated here would be baked into the image and shared by everyone who pulls it.
WORKDIR "/src/IdentityServer/KeyGenerator"
RUN dotnet publish "KeyGenerator.csproj" -c $BUILD_CONFIGURATION -o /app/publish/keygen /p:UseAppHost=false --runtime linux-x64 --self-contained false

# The common-password list the management site refuses (CommonPasswordValidator): the latest copy at every build, from
# SecLists (Daniel Miessler and contributors, MIT licence). ADD checks the URL on each build, so an update is picked up.
# Kept: passwords of 15 characters or more, IdentityPolicy.PasswordMinLength. The build stops when fewer than 3000 are
# left, the number OWASP ASVS 5.0 asks for, so a broken download never ships.
FROM build AS common-passwords
ADD https://raw.githubusercontent.com/danielmiessler/SecLists/master/Passwords/Common-Credentials/xato-net-10-million-passwords-1000000.txt /tmp/list.txt
RUN tr -d '\r' < /tmp/list.txt | grep -aE '^.{15,}$' > /common-passwords.txt; \
    n=$(wc -l < /common-passwords.txt); echo "common passwords of 15 or more characters: $n"; \
    [ "$n" -ge 3000 ] || { echo "The SecLists password list looks wrong: only $n usable entries." >&2; exit 1; }

# App stage: everything the service needs. The targets "final" (default) and "debug" at the end build on it.
FROM base AS app
# Pass build arguments to final stage
ARG ASPNETCORE_ENVIRONMENT
ARG HOSTING_ENVIRONMENT
ARG IDENTITY_ENABLE_REMOTE_DEBUG
ARG REMOTE_DEBUG_PORT

# Set environment variables from build arguments
ENV ASPNETCORE_ENVIRONMENT=$ASPNETCORE_ENVIRONMENT
ENV HOSTING_ENVIRONMENT=$HOSTING_ENVIRONMENT
ENV IDENTITY_ENABLE_REMOTE_DEBUG=$IDENTITY_ENABLE_REMOTE_DEBUG
ENV REMOTE_DEBUG_PORT=$REMOTE_DEBUG_PORT

WORKDIR /app

RUN mkdir /app/wwwroot/

# Copy published applications
COPY --from=publish /app/publish/identity-standalone /app/identity-standalone/
COPY --from=publish /app/publish/identity-webapi /app/identity-webapi/
COPY --from=publish /app/publish/identity-server /app/identity-server/
COPY --from=common-passwords /common-passwords.txt /app/identity-server/common-passwords.txt
COPY --from=publish /app/publish/keygen /app/keygen/

# Create supervisor configuration
RUN mkdir -p /etc/supervisor/conf.d

# Create supervisor configuration file
RUN cat > /etc/supervisor/conf.d/supervisord.conf <<EOF
[supervisord]
nodaemon=true
logfile=/var/log/supervisor/supervisord.log
pidfile=/app/supervisord.pid
loglevel=warn

[program:identity-standalone]
command=/app/run-identity-standalone.sh
directory=/app/identity-standalone
user=app
autostart=true
autorestart=true
startsecs=10
startretries=100
stdout_logfile=/dev/stdout
stdout_logfile_maxbytes=0
stderr_logfile=/dev/stderr
stderr_logfile_maxbytes=0
environment=ASPNETCORE_URLS="https://+:${IDENTITY_STANDALONE_HTTPS_PORT}",ASPNETCORE_ENVIRONMENT="${ASPNETCORE_ENVIRONMENT:-Development}",HOSTING_ENVIRONMENT="${HOSTING_ENVIRONMENT:-Docker}",IDENTITY_STANDALONE_HTTPS_PORT="${IDENTITY_STANDALONE_HTTPS_PORT}"

[program:identity-webapi]
command=/app/run-identity-webapi.sh
directory=/app/identity-webapi
user=app
autostart=true
autorestart=true
startsecs=10
startretries=100
stdout_logfile=/dev/stdout
stdout_logfile_maxbytes=0
stderr_logfile=/dev/stderr
stderr_logfile_maxbytes=0
environment=ASPNETCORE_URLS="https://+:${IDENTITY_WEBAPI_HTTPS_PORT}",ASPNETCORE_ENVIRONMENT="${ASPNETCORE_ENVIRONMENT:-Development}",HOSTING_ENVIRONMENT="${HOSTING_ENVIRONMENT:-Docker}",IDENTITY_WEBAPI_HTTPS_PORT="${IDENTITY_WEBAPI_HTTPS_PORT}"

[program:identity-server]
command=/app/run-identity-server.sh
directory=/app/identity-server
user=app
autostart=true
autorestart=true
startsecs=10
startretries=100
stdout_logfile=/dev/stdout
stdout_logfile_maxbytes=0
stderr_logfile=/dev/stderr
stderr_logfile_maxbytes=0
environment=ASPNETCORE_URLS="https://+:${IDENTITY_MANAGEMENT_HTTPS_PORT}",ASPNETCORE_ENVIRONMENT="${ASPNETCORE_ENVIRONMENT:-Development}",HOSTING_ENVIRONMENT="${HOSTING_ENVIRONMENT:-Docker}",IDENTITY_MANAGEMENT_HTTPS_PORT="${IDENTITY_MANAGEMENT_HTTPS_PORT}"
EOF
RUN chmod +x /etc/supervisor/conf.d/supervisord.conf

# Create log directories
RUN mkdir -p /var/log/supervisor /var/log/supervisor/identity-standalone /var/log/supervisor/identity-webapi /var/log/supervisor/identity-server

# Set proper ownership and permissions
RUN chown -R app:app /app
RUN chown -R app:app /var/log/supervisor
RUN chmod +x /app/identity-standalone/Viking.Identity.Server.Standalone.dll
RUN chmod +x /app/identity-webapi/Viking.Identity.Server.WebApi.dll
RUN chmod +x /app/identity-server/Viking.Identity.Server.WebManagement.dll

# Wait for external SQL Server before starting apps (host reboot / DB VM lag)
COPY IdentityServer/scripts/wait-for-sql.sh /app/wait-for-sql.sh
RUN sed -i 's/\r$//' /app/wait-for-sql.sh && chmod +x /app/wait-for-sql.sh && chown app:app /app/wait-for-sql.sh

# Create startup script
RUN echo '#!/bin/bash' > /app/start-services.sh && \
    echo 'echo "Starting Identity Server Services..."' >> /app/start-services.sh && \
    echo 'echo "DEBUG: Container environment variables:"' >> /app/start-services.sh && \
    echo 'echo "ASPNETCORE_ENVIRONMENT=${ASPNETCORE_ENVIRONMENT}"' >> /app/start-services.sh && \
    echo 'echo "HOSTING_ENVIRONMENT=${HOSTING_ENVIRONMENT}"' >> /app/start-services.sh && \
    echo '' >> /app/start-services.sh && \
    echo '# Start Visual Studio remote debugger if enabled (only the debug target has it)' >> /app/start-services.sh && \
    echo 'if [ -x /vsdbg/vsdbg ] && { [ "$IDENTITY_ENABLE_REMOTE_DEBUG" = "true" ] || [ "$ASPNETCORE_ENVIRONMENT" = "Development" ] || [ "$ASPNETCORE_ENVIRONMENT" = "Debug" ]; }; then' >> /app/start-services.sh && \
    echo '  DEBUG_PORT=${REMOTE_DEBUG_PORT:-4024}' >> /app/start-services.sh && \
    echo '  echo "Starting Visual Studio remote debugger on port $DEBUG_PORT..."' >> /app/start-services.sh && \
    echo '  /vsdbg/vsdbg --interpreter=vscode --pauseEngineForDebugger &' >> /app/start-services.sh && \
    echo '  echo "Waiting for remote debugger to initialize..."' >> /app/start-services.sh && \
    echo '  sleep 5' >> /app/start-services.sh && \
    echo '  echo "Remote debugger ready on port $DEBUG_PORT"' >> /app/start-services.sh && \
    echo 'fi' >> /app/start-services.sh && \
    echo '' >> /app/start-services.sh && \
    echo '# First start: create this deployment Data Protection key ring before the three apps start, so they share one key' >> /app/start-services.sh && \
    echo 'DP_KEY_COUNT=$(find /app/DataProtectionKeys -maxdepth 1 -name "*.xml" 2>/dev/null | wc -l)' >> /app/start-services.sh && \
    echo 'if [ "$DP_KEY_COUNT" -eq 0 ]; then' >> /app/start-services.sh && \
    echo '  dotnet /app/keygen/KeyGenerator.dll /app/DataProtectionKeys VikingIdentityServer || exit 1' >> /app/start-services.sh && \
    echo 'fi' >> /app/start-services.sh && \
    echo '' >> /app/start-services.sh && \
    echo '# Wait for SQL Server (DB VM often starts after this container on host reboot)' >> /app/start-services.sh && \
    echo '/app/wait-for-sql.sh || exit 1' >> /app/start-services.sh && \
    echo '' >> /app/start-services.sh && \
    echo '# Start supervisor' >> /app/start-services.sh && \
    echo 'exec /usr/bin/supervisord -c /etc/supervisor/conf.d/supervisord.conf' >> /app/start-services.sh && \
    chmod +x /app/start-services.sh && \
    chown app:app /app/start-services.sh

# Create service wrapper scripts for logging with colors
RUN echo '#!/bin/bash' > /app/run-identity-standalone.sh && \
    echo '# Load environment variables from .env files' >> /app/run-identity-standalone.sh && \
    echo 'echo "[IS] Checking for .env files..."' >> /app/run-identity-standalone.sh && \
    echo 'echo "[IS] DEBUG: ASPNETCORE_ENVIRONMENT=${ASPNETCORE_ENVIRONMENT}"' >> /app/run-identity-standalone.sh && \
    echo 'echo "[IS] DEBUG: HOSTING_ENVIRONMENT=${HOSTING_ENVIRONMENT}"' >> /app/run-identity-standalone.sh && \
    echo 'source_env() { [ -f "$1" ] || return 0; t=$(mktemp); sed "s/\\r\$//" "$1" > "$t"; set -a; . "$t"; set +a; rm -f "$t"; }' >> /app/run-identity-standalone.sh && \
    echo 'if [ -f /app/.env ]; then echo "[IS] Found /app/.env - loading..."; source_env /app/.env; else echo "[IS] /app/.env not found"; fi' >> /app/run-identity-standalone.sh && \
    echo 'if [ -n "${ASPNETCORE_ENVIRONMENT}" ] && [ -f "/app/.env.${ASPNETCORE_ENVIRONMENT}" ]; then echo "[IS] Found /app/.env.${ASPNETCORE_ENVIRONMENT} - loading..."; source_env "/app/.env.${ASPNETCORE_ENVIRONMENT}"; else echo "[IS] /app/.env.${ASPNETCORE_ENVIRONMENT} not found"; fi' >> /app/run-identity-standalone.sh && \
    echo 'if [ -n "${HOSTING_ENVIRONMENT}" ] && [ -f "/app/.env.${HOSTING_ENVIRONMENT}" ]; then echo "[IS] Found /app/.env.${HOSTING_ENVIRONMENT} - loading..."; source_env "/app/.env.${HOSTING_ENVIRONMENT}"; else echo "[IS] /app/.env.${HOSTING_ENVIRONMENT} not found"; fi' >> /app/run-identity-standalone.sh && \
    echo 'ENV_FILES="/app/.env"' >> /app/run-identity-standalone.sh && \
    echo 'if [ -n "${ASPNETCORE_ENVIRONMENT}" ] && [ -f "/app/.env.${ASPNETCORE_ENVIRONMENT}" ]; then ENV_FILES="$ENV_FILES /app/.env.${ASPNETCORE_ENVIRONMENT}"; fi' >> /app/run-identity-standalone.sh && \
    echo 'if [ -n "${HOSTING_ENVIRONMENT}" ] && [ -f "/app/.env.${HOSTING_ENVIRONMENT}" ]; then ENV_FILES="$ENV_FILES /app/.env.${HOSTING_ENVIRONMENT}"; fi' >> /app/run-identity-standalone.sh && \
    echo 'ENV_NAMES=$(cat $ENV_FILES 2>/dev/null | sed "s/\\r\$//" | grep -v "^#" | grep -v "^$" | grep "=" | cut -d= -f1 | grep -E "^[A-Za-z_][A-Za-z0-9_]*$" | tr "\n" " "); if [ -n "$ENV_NAMES" ]; then export $ENV_NAMES; fi' >> /app/run-identity-standalone.sh && \
    echo 'cd /app/identity-standalone' >> /app/run-identity-standalone.sh && \
    echo 'dotnet Viking.Identity.Server.Standalone.dll 2>&1 | while IFS= read -r line; do echo -e "\033[32m[IS]\033[0m $line"; done' >> /app/run-identity-standalone.sh && \
    chmod +x /app/run-identity-standalone.sh && \
    chown app:app /app/run-identity-standalone.sh

RUN echo '#!/bin/bash' > /app/run-identity-webapi.sh && \
    echo '# Load environment variables from .env files' >> /app/run-identity-webapi.sh && \
    echo 'echo "[API] Checking for .env files..."' >> /app/run-identity-webapi.sh && \
    echo 'echo "[API] DEBUG: ASPNETCORE_ENVIRONMENT=${ASPNETCORE_ENVIRONMENT}"' >> /app/run-identity-webapi.sh && \
    echo 'echo "[API] DEBUG: HOSTING_ENVIRONMENT=${HOSTING_ENVIRONMENT}"' >> /app/run-identity-webapi.sh && \
    echo 'source_env() { [ -f "$1" ] || return 0; t=$(mktemp); sed "s/\\r\$//" "$1" > "$t"; set -a; . "$t"; set +a; rm -f "$t"; }' >> /app/run-identity-webapi.sh && \
    echo 'if [ -f /app/.env ]; then echo "[API] Found /app/.env - loading..."; source_env /app/.env; else echo "[API] /app/.env not found"; fi' >> /app/run-identity-webapi.sh && \
    echo 'if [ -n "${ASPNETCORE_ENVIRONMENT}" ] && [ -f "/app/.env.${ASPNETCORE_ENVIRONMENT}" ]; then echo "[API] Found /app/.env.${ASPNETCORE_ENVIRONMENT} - loading..."; source_env "/app/.env.${ASPNETCORE_ENVIRONMENT}"; else echo "[API] /app/.env.${ASPNETCORE_ENVIRONMENT} not found"; fi' >> /app/run-identity-webapi.sh && \
    echo 'if [ -n "${HOSTING_ENVIRONMENT}" ] && [ -f "/app/.env.${HOSTING_ENVIRONMENT}" ]; then echo "[API] Found /app/.env.${HOSTING_ENVIRONMENT} - loading..."; source_env "/app/.env.${HOSTING_ENVIRONMENT}"; else echo "[API] /app/.env.${HOSTING_ENVIRONMENT} not found"; fi' >> /app/run-identity-webapi.sh && \
    echo 'ENV_FILES="/app/.env"' >> /app/run-identity-webapi.sh && \
    echo 'if [ -n "${ASPNETCORE_ENVIRONMENT}" ] && [ -f "/app/.env.${ASPNETCORE_ENVIRONMENT}" ]; then ENV_FILES="$ENV_FILES /app/.env.${ASPNETCORE_ENVIRONMENT}"; fi' >> /app/run-identity-webapi.sh && \
    echo 'if [ -n "${HOSTING_ENVIRONMENT}" ] && [ -f "/app/.env.${HOSTING_ENVIRONMENT}" ]; then ENV_FILES="$ENV_FILES /app/.env.${HOSTING_ENVIRONMENT}"; fi' >> /app/run-identity-webapi.sh && \
    echo 'ENV_NAMES=$(cat $ENV_FILES 2>/dev/null | sed "s/\\r\$//" | grep -v "^#" | grep -v "^$" | grep "=" | cut -d= -f1 | grep -E "^[A-Za-z_][A-Za-z0-9_]*$" | tr "\n" " "); if [ -n "$ENV_NAMES" ]; then export $ENV_NAMES; fi' >> /app/run-identity-webapi.sh && \
    echo 'cd /app/identity-webapi' >> /app/run-identity-webapi.sh && \
    echo 'dotnet Viking.Identity.Server.WebApi.dll 2>&1 | while IFS= read -r line; do echo -e "\033[34m[API]\033[0m $line"; done' >> /app/run-identity-webapi.sh && \
    chmod +x /app/run-identity-webapi.sh && \
    chown app:app /app/run-identity-webapi.sh

RUN echo '#!/bin/bash' > /app/run-identity-server.sh && \
    echo '# Load environment variables from .env files' >> /app/run-identity-server.sh && \
    echo 'echo "[MGMT] Checking for .env files..."' >> /app/run-identity-server.sh && \
    echo 'echo "[MGMT] DEBUG: ASPNETCORE_ENVIRONMENT=${ASPNETCORE_ENVIRONMENT}"' >> /app/run-identity-server.sh && \
    echo 'echo "[MGMT] DEBUG: HOSTING_ENVIRONMENT=${HOSTING_ENVIRONMENT}"' >> /app/run-identity-server.sh && \
    echo 'source_env() { [ -f "$1" ] || return 0; t=$(mktemp); sed "s/\\r\$//" "$1" > "$t"; set -a; . "$t"; set +a; rm -f "$t"; }' >> /app/run-identity-server.sh && \
    echo 'if [ -f /app/.env ]; then echo "[MGMT] Found /app/.env - loading..."; source_env /app/.env; else echo "[MGMT] /app/.env not found"; fi' >> /app/run-identity-server.sh && \
    echo 'if [ -n "${ASPNETCORE_ENVIRONMENT}" ] && [ -f "/app/.env.${ASPNETCORE_ENVIRONMENT}" ]; then echo "[MGMT] Found /app/.env.${ASPNETCORE_ENVIRONMENT} - loading..."; source_env "/app/.env.${ASPNETCORE_ENVIRONMENT}"; else echo "[MGMT] /app/.env.${ASPNETCORE_ENVIRONMENT} not found"; fi' >> /app/run-identity-server.sh && \
    echo 'if [ -n "${HOSTING_ENVIRONMENT}" ] && [ -f "/app/.env.${HOSTING_ENVIRONMENT}" ]; then echo "[MGMT] Found /app/.env.${HOSTING_ENVIRONMENT} - loading..."; source_env "/app/.env.${HOSTING_ENVIRONMENT}"; else echo "[MGMT] /app/.env.${HOSTING_ENVIRONMENT} not found"; fi' >> /app/run-identity-server.sh && \
    echo 'ENV_FILES="/app/.env"' >> /app/run-identity-server.sh && \
    echo 'if [ -n "${ASPNETCORE_ENVIRONMENT}" ] && [ -f "/app/.env.${ASPNETCORE_ENVIRONMENT}" ]; then ENV_FILES="$ENV_FILES /app/.env.${ASPNETCORE_ENVIRONMENT}"; fi' >> /app/run-identity-server.sh && \
    echo 'if [ -n "${HOSTING_ENVIRONMENT}" ] && [ -f "/app/.env.${HOSTING_ENVIRONMENT}" ]; then ENV_FILES="$ENV_FILES /app/.env.${HOSTING_ENVIRONMENT}"; fi' >> /app/run-identity-server.sh && \
    echo 'ENV_NAMES=$(cat $ENV_FILES 2>/dev/null | sed "s/\\r\$//" | grep -v "^#" | grep -v "^$" | grep "=" | cut -d= -f1 | grep -E "^[A-Za-z_][A-Za-z0-9_]*$" | tr "\n" " "); if [ -n "$ENV_NAMES" ]; then export $ENV_NAMES; fi' >> /app/run-identity-server.sh && \
    echo 'cd /app/identity-server' >> /app/run-identity-server.sh && \
    echo 'dotnet Viking.Identity.Server.WebManagement.dll 2>&1 | while IFS= read -r line; do echo -e "\033[33m[MGMT]\033[0m $line"; done' >> /app/run-identity-server.sh && \
    chmod +x /app/run-identity-server.sh && \
    chown app:app /app/run-identity-server.sh

# Health check: each HTTPS port the processes bind must answer below HTTP 400 (redirects count as up and are
# not followed; no TLS verification for localhost). Python from supervisor's dependencies, so no curl in the image.
# The ports are the IDENTITY_*_CONTAINER_HTTPS_PORT settings the apps listen on (container environment, from the
# compose env_file), 5001 / 6001 / 4001 when unset.
# The .sh name stays because the compose files' healthchecks call /app/health-check.sh.
# Heredocs from Windows hosts can inject CRLF; strip it so the shebang is executable.
RUN cat > /app/health-check.sh <<'EOF'
#!/usr/bin/python3
import http.client, os, ssl, sys
ctx = ssl._create_unverified_context()
def port(name, default):
    return int(os.environ.get(name) or default)
checks = ((port("IDENTITY_STANDALONE_CONTAINER_HTTPS_PORT", 5001), "/.well-known/openid-configuration"),
          (port("IDENTITY_WEBAPI_CONTAINER_HTTPS_PORT", 6001), "/health"),
          (port("IDENTITY_MANAGEMENT_CONTAINER_HTTPS_PORT", 4001), "/"))
for port, path in checks:
    try:
        conn = http.client.HTTPSConnection("localhost", port, timeout=3, context=ctx)
        conn.request("GET", path)
        status = conn.getresponse().status
        conn.close()
    except Exception as e:
        sys.exit(f"https://localhost:{port}{path}: {e}")
    if status >= 400:
        sys.exit(f"https://localhost:{port}{path}: HTTP {status}")
EOF

RUN sed -i 's/\r$//' /app/health-check.sh /app/start-services.sh /app/wait-for-sql.sh \
        /app/run-identity-standalone.sh /app/run-identity-webapi.sh /app/run-identity-server.sh && \
    chmod +x /app/health-check.sh /app/start-services.sh /app/wait-for-sql.sh \
        /app/run-identity-standalone.sh /app/run-identity-webapi.sh /app/run-identity-server.sh

# SOURCE_REVISION: the Viking commit, passed by the compose build (STACK_SOURCE_REVISION from stack.ps1).
ARG SOURCE_REVISION=
LABEL org.opencontainers.image.source="https://github.com/jamesra/Viking" \
      org.opencontainers.image.title="viking-identity" \
      org.opencontainers.image.revision="${SOURCE_REVISION}"

# Switch to non-root user
USER 1654

# Use supervisor to manage all services
ENTRYPOINT ["/app/start-services.sh"]

# Debug target (docker build --target debug): the app plus the Visual Studio remote debugger, which
# start-services.sh starts when IDENTITY_ENABLE_REMOTE_DEBUG=true or ASPNETCORE_ENVIRONMENT is Development/Debug.
FROM app AS debug
USER root
RUN apt-get update && apt-get install -y curl dos2unix && rm -rf /var/lib/apt/lists/* && \
    curl -sSL https://aka.ms/getvsdbgsh | bash /dev/stdin -v latest -l /vsdbg && \
    chmod +x /vsdbg/vsdbg
USER 1654

# Default target, without debugging tools. Keep it the last stage: builds without --target (the compose files) get it.
FROM app AS final
