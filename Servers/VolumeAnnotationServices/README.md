# Viking Volume Annotation Services - Docker Container

This directory contains the Dockerfile and configuration for building a unified Docker container that hosts **two services for connectome data access**: OData and DataExport.

The WCF AnnotationService used to be a third service in this image. WCF is retired on dev: the WCF server is built and
deployed from Viking-Net4.8 (`Servers/AnnotationService`), and annotation reads and writes go through the gRPC annotation
service (`Servers/GrpcAnnotationService`).

## Services Included

### 1. **ConnectomeODataV4** (`/odata`)
- **Type**: ASP.NET Web API with OData v4 (.NET Framework 4.8)
- **Purpose**: Provides RESTful OData access to connectome data
- **Endpoints**: OData v4 compliant API for:
  - Structures
  - Locations
  - Structure links
  - Location links
  - Structure types
  - Spatial caches
- **Features**: Full OData query capabilities ($filter, $select, $expand, etc.)
- **CORS**: Enabled for cross-origin access

### 2. **DataExport** (`/dataexport`)
- **Type**: ASP.NET Core Web API (.NET 9.0)
- **Purpose**: Exports morphology and network data
- **Endpoints**: RESTful API for:
  - Morphology export (swc, collada, obj formats)
  - Network/circuit export (graph, motif, connectivity)
  - Neuron data retrieval
- **Performance**: Optimized for large data exports

## Architecture

Both services are hosted in a single Windows Server Core container using IIS:

```
┌─────────────────────────────────────────┐
│   Windows Server Core + IIS             │
├─────────────────────────────────────────┤
│  ┌───────────────────────────────────┐  │
│  │  Default Web Site (Port 80/443)   │  │
│  ├───────────────────────────────────┤  │
│  │  /odata                           │  │
│  │  ├─ ConnectomeODataPool           │  │
│  │  │  (.NET 4.8, Web API)           │  │
│  │  └─ ConnectomeODataV4.dll          │  │
│  ├───────────────────────────────────┤  │
│  │  /dataexport                      │  │
│  │  ├─ DataExportPool                │  │
│  │  │  (ASP.NET Core 9.0)            │  │
│  │  └─ DataExport.dll                 │  │
│  └───────────────────────────────────┘  │
└─────────────────────────────────────────┘
```

## Building the Image

From the **solution root directory**:

```powershell
# Using the automated script (recommended)
.\Scripts\BuildAndRunCombined.ps1

# Or manually with Docker CLI
docker build -f Servers/VolumeAnnotationServices/Dockerfile -t viking-annotation-services:latest .
```

## Running the Container

```powershell
# Using the automated script
.\Scripts\BuildAndRunCombined.ps1 -Action run

# Or manually
docker run -d `
  --name viking-annotation-services `
  -p 8080:80 `
  -p 8443:443 `
  -v "C:\path\to\odata\Web.config:C:\inetpub\wwwroot\odata\Web.config:ro" `
  viking-annotation-services:latest
```

## Accessing the Services

Once running, services are available at:

| Service | URL | Description |
|---------|-----|-------------|
| **OData Root** | http://localhost:8080/odata | OData service document |
| **OData Metadata** | http://localhost:8080/odata/$metadata | Entity model |
| **OData Structures** | http://localhost:8080/odata/Structures | Example query |
| **DataExport** | http://localhost:8080/dataexport | API root |
| **DataExport Morphology** | http://localhost:8080/dataexport/Morphology/{id} | Morphology export |
| **DataExport Network** | http://localhost:8080/dataexport/Network | Network export |

## Configuration

### Database Connection (Required)

This image is untested (2026-12-06). OData connects to SQL Server; DataExport reads OData by URL.

- **OData** (net48) reads its connection string only from `/inetpub/wwwroot/odata/Web.config`, which the image
  copies from `Servers/ConnectomeODataV4/Web.config.docker` (integrated security to `localhost`). A
  `ConnectionStrings__ConnectomeEntities` environment variable has **no effect**: the Web.config has no
  configuration builders. Mount or bake in a Web.config with your connection string (a SQL login).
- **DataExport** (net9.0) takes `AppSettings__VolumeURL`, `AppSettings__ODataURL` and `AppSettings__AnnotationURL`
  as environment variables, or `/inetpub/wwwroot/dataexport/appsettings.json`.

### Identity Server (Optional)

For JWT authentication:
```yaml
environment:
  - IdentityServer__Authority=https://your-identity-server/
  - IdentityServer__Audience=Viking.Annotation.API
```

### Volume URLs

For cross-service references:
```yaml
environment:
  - AppSettings__VolumeURL=http://localhost
  - AppSettings__ODataURL=http://localhost/odata
```

## Testing

Validate the deployment:

```powershell
# Run automated tests
.\Scripts\TestDockerImage.ps1

# Manual tests
Invoke-WebRequest http://localhost:8080/odata/$metadata
Invoke-WebRequest http://localhost:8080/dataexport
```

## Troubleshooting

### View Logs
```powershell
docker logs -f viking-annotation-services
```

### Check IIS Status
```powershell
docker exec viking-annotation-services powershell Get-Service W3SVC
```

### Check Application Pools
```powershell
docker exec viking-annotation-services powershell "Import-Module WebAdministration; Get-ChildItem IIS:\AppPools"
```

### Restart Container
```powershell
docker restart viking-annotation-services
```

### Access Container Shell
```powershell
docker exec -it viking-annotation-services powershell
```

## Build Stages

The Dockerfile uses a multi-stage build:

1. **build-framework**: Builds the .NET Framework 4.8 service (ConnectomeODataV4)
2. **build-core**: Builds .NET 9.0 service (DataExport)
3. **runtime**: Creates final image with IIS hosting all services

This approach:
- Keeps final image size smaller
- Separates build and runtime dependencies
- Enables parallel builds

## Requirements

- **Docker Desktop** with Windows containers enabled
- **8GB+ RAM** allocated to Docker
- **20GB+ free disk space**
- **SQL Server** database (local or remote)
- **Windows Server Core** compatible host

## Performance Considerations

- **Startup Time**: 60-90 seconds for IIS and app pools to initialize
- **Memory Usage**: 4-6 GB typical
- **Image Size**: ~3-4 GB
- **Build Time**: 20-30 minutes (first build), 5-10 minutes (cached)

## Related Documentation

- `../../Documentation/source/deployment/iis_legacy_services.rst` - Production deployment of the IIS services (replaces the removed DOCKER-COMBINED-QUICKSTART.md)
- `../../Scripts/BuildAndRunCombined.ps1` - Build automation script
- `../../Scripts/ValidateDockerSetup.ps1` - Prerequisites validation
- `../../Scripts/TestDockerImage.ps1` - Deployment testing

## Support

For issues, check:
1. Container logs: `docker logs viking-annotation-services`
2. Windows Event Log inside container
3. IIS logs at `C:\inetpub\logs\LogFiles`
4. Application-specific logs

## Version

- **Container Version**: 1.0
- **.NET Framework**: 4.8
- **.NET**: 9.0
- **IIS**: Windows Server Core LTSC 2022
- **OData**: v4 (7.21.6)


