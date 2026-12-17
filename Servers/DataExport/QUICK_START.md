# DataExport Quick Start Guide

## Overview
DataExport is a modernized ASP.NET Core 9.0 web service for exporting neural network and morphology data in various formats (DOT, TLP, GraphML, JSON).

## Prerequisites
- .NET 9.0 SDK or later
- Visual Studio 2022 / VS Code / Rider

## Quick Start

### Running the Service
```bash
cd Servers/DataExport
dotnet run
```

The service will start on `http://localhost:62418` (configurable in `Properties/launchSettings.json`).

### Running Tests
```bash
cd Servers/DataExport.Tests
dotnet test
```

## API Endpoints

### Network Export
Export neural network connectivity graphs:

- `GET /Network/GetDot?id=180;476&hops=2` - Export as DOT format
- `GET /Network/GetTLP?id=180;476&hops=2` - Export as Tulip (TLP) format
- `GET /Network/GetGML?id=180;476&hops=2` - Export as GraphML format
- `GET /Network/GetJSON?id=180;476&hops=2` - Export as JSON format

The short form of each route works too: `GET /Network/dot`, `/Network/tlp`, `/Network/gml`,
`/Network/json`. Each also answers `POST` at the same address, taking the ID list from the
request body. See [Posting long ID lists](#posting-long-id-lists).

**Parameters:**
- `id` or `ids` - List of structure IDs separated by semicolons or commas
- `hops` - Number of network hops to traverse (default: 1)

### Morphology Export
Export morphological structure data:

- `GET /Morphology/GetTLP?id=180` - Export as Tulip (TLP) format with spatial data
- `GET /Morphology/GetJSON?id=180` - Export as JSON format
- `POST /Morphology/tlp` - Export as TLP, taking the ID list from the request body
- `POST /Morphology/json` - Export as JSON, taking the ID list from the request body

**Parameters:**
- `id` or `ids` - List of structure IDs separated by semicolons or commas
- `stick` or `Stick` - Set to 1 to generate stick figure representation

An ID entry that is not a number, and the `query` and `$query` parameters, would select structures with an
OData query. That is not supported yet, so such a request is refused with 501 and a ProblemDetails body naming
the entry; nothing is exported. This applies to Network and Morphology exports, GET and POST.

### Motif Export
Export motif pattern graphs:

- `GET /Motif/GetDot` - Export motif graph as DOT format
- `GET /Motif/GetTLP` - Export motif graph as Tulip format
- `GET /Motif/GetJSON` - Export motif graph as JSON format

A motif export always covers the whole volume, so it takes no IDs and offers no POST route.

### Posting long ID lists

IIS caps a query string near 2048 bytes, roughly 300 IDs. Every Network and Morphology export
also answers `POST` at the same URL, reading the ID list from the request body instead, so a
long list is one request producing one file. This matters most for Network, where `hops`
traversal covers only the IDs that arrive in a single request.

Two body formats are accepted. A raw `text/plain` body:

```bash
curl -X POST -H "Content-Type: text/plain" --data-binary @ids.txt \
  -OJ "http://localhost:62418/Morphology/tlp"
```

Or a `multipart/form-data` upload of a single `.txt` file:

```bash
curl -X POST -F "file=@ids.txt" -OJ "http://localhost:62418/Network/gml?hops=2"
```

The body holds IDs only, separated by semicolons, commas or newlines. Other parameters such as `hops`
and `stick` stay in the query string, and query IDs are merged with body IDs. The response is
the file itself, the same as for GET.

Because these endpoints are anonymous the body is bounded: at most 200 KB, at most 50,000 IDs,
valid UTF-8, and exactly one uploaded file ending in `.txt`. Violations return ProblemDetails
with 400, 413, or 415. A body that yields no ID is also rejected, since an empty ID set means
"export the whole volume" and would silently do the opposite of what was asked. To export a
whole volume, send no body. A body entry that is not a number is refused with 501, as it is in
the query string.

The legacy action names `PostTLP`, `PostJSON`, `PostDot` and `PostGML` still route, and now
read the body as well.

## Configuration

### appsettings.json
Main configuration file with default settings:

```json
{
  "AppSettings": {
    "VolumeURL": "https://codepharm.net/RC1",
    "AnnotationURL": "https://codepharm.net/RC1/Annotation",
    "ODataURL": "https://codepharm.net/RC1/OData"
  },
  "Corrections": {
    "ServiceUrl": "https://corrections.codepharm.net/",
    "VolumeName": "",
    "RootDirectory": "",
    "StosGroup": ""
  }
}
```

**Note:** Scale values (X/Y/Z) are automatically retrieved from the OData service and do not need to be configured.

#### AppSettings:AnnotationURL
Host that the `StructureURL` links in exported graphs point to. The OData address in those links is derived by replacing
`Annotation` with `OData`. When empty, the export uses `ODataURL`, then `VolumeURL`.

#### Corrections
Morphology exports (`/Morphology/*`) move each location by the published Neighbor residual field when one is available.
The field is looked up in this order, and the first source that yields one wins; with no source the graph is exported
uncorrected.

| Setting | Meaning |
|---|---|
| `Corrections:ServiceUrl` | Correction service to download the field from. Empty skips the service. Must be an absolute URL, otherwise it is skipped with a warning. |
| `Corrections:VolumeName` | Volume to request from the service. Empty derives it from the service's volume list and the OData URL. |
| `Corrections:StosGroup` | Published correction set to use, from the service or from `RootDirectory`. Empty uses the first set (service) or the first by name (directory). |
| `Corrections:RootDirectory` | Local directory of published correction sets, used when the service is skipped or fails (error, or no sections for the volume and group). Empty or missing leaves the graph uncorrected. |

The log states which source supplied the field.

#### Caching
The volume Scale and the residual field are each loaded on the first morphology export and shared by every request for
10 minutes (`MorphologyExportCache.Lifetime`); the first export after that loads them again. So a correction set
published, or a correction service that comes back, after DataExport started is used within 10 minutes, without a
restart. A load that completes with no field available (no source configured or found, or the service unreachable) is
cached as "no field" for the same 10 minutes. A load that fails (Scale, or a missing set under `RootDirectory`) is not
cached; the next request retries it.

### appsettings.Development.json
Development-specific overrides:

```json
{
  "AppSettings": {
    "VolumeURL": "https://webdev.codepharm.net/RC1Test",
    "ODataURL": "https://webdev.codepharm.net/RC1Test/OData"
  }
}
```

### Environment Variables
You can override any setting using environment variables:
```bash
export AppSettings__VolumeURL="https://custom.server.com"
export AppSettings__ODataURL="https://custom.server.com/OData"
```

## Output Files
Each export is written to a file with a unique name in the `Output/` directory in the application root,
streamed to the caller, and deleted when the response ends (also when the client aborts the download).
`Output/` is not served over HTTP; the caller gets the file only as the response.

### Download File Names
- **Network exports**: `nw-{IDs}_hops_{N} {timestamp}.{ext}`
- **Morphology exports**: `morph-{IDs} {timestamp}.{ext}`
- **Motif exports**: `motifs{N}{timestamp}.{ext}`

## Development

### Project Structure
```
DataExport/
├── Controllers/          # API controllers
│   ├── NetworkController.cs
│   ├── MorphologyController.cs
│   └── MotifController.cs
├── Utils/               # Utility classes
│   ├── ExportFile.cs
│   └── RequestVariables.cs
├── Resources/           # Color maps and resources
├── Scripts/             # Client-side JavaScript
├── Content/             # Static content
├── Output/              # Exports while they are streamed
├── GlobalUsings.cs      # Global using directives
├── Program.cs           # Application entry point
└── appsettings.json     # Configuration
```

### Adding New Export Formats

1. Add a new action method to the appropriate controller
2. Implement the export logic using existing patterns
3. Follow the naming conventions for output files
4. Add XML documentation to the method

Example:
```csharp
/// <summary>
/// Exports network data in custom format.
/// </summary>
/// <returns>The generated file for download.</returns>
[HttpGet]
public async Task<IActionResult> GetCustomFormat()
{
    ICollection<long> requestIDs = RequestVariables.GetIDsFromQueryData(Request.Query, GetODataUrl());
    string outputFilename = GetOutputFilename(requestIDs, "custom");

    NeuronGraph neuronGraph = await GetGraphAsync(requestIDs);
    CustomView view = CustomView.ToCustom(neuronGraph); // your export logic; SaveCustom(path) writes the file

    // Saves to a unique file under Output/, streams it as outputFilename, and deletes it afterwards.
    // The extension picks the media type (ExportFile.ContentTypeFor): .json is application/json, the rest text/plain.
    return ExportFile.Send(HttpContext, _env.ContentRootPath, outputFilename, view.SaveCustom);
}
```

## Troubleshooting

### Common Issues

**Issue**: Service fails to start
- **Solution**: Check that port 62418 is not in use, or modify `Properties/launchSettings.json`

**Issue**: Output files not being created
- **Solution**: Ensure the application has write permissions to the `Output/` directory

**Issue**: OData queries not working
- **Solution**: Verify the ODataURL in configuration points to a valid OData service

### Logging
Logs are output to the console. Adjust log levels in `appsettings.json`:

```json
{
  "Logging": {
    "LogLevel": {
      "Default": "Debug",
      "Microsoft.AspNetCore": "Information"
    }
  }
}
```

## Testing

### Unit Tests
```bash
cd Servers/DataExport.Tests
dotnet test
```

### Code Coverage
```bash
dotnet test --collect:"XPlat Code Coverage"
```

Coverage reports are generated in the `TestResults/` directory.

### Manual Testing
Use tools like:
- **Postman** - For API testing
- **curl** - For command-line testing
- **Browser** - For GET requests

Example curl command:
```bash
curl "http://localhost:62418/Network/GetJSON?id=180;476&hops=2" -o network.json
```

## Modern C# Features Used

This project leverages modern C# features:
- **File-scoped namespaces** - Reduces indentation
- **Global usings** - Eliminates repetitive using statements
- **Nullable reference types** - Prevents null reference exceptions
- **Pattern matching** - Simplifies conditional logic
- **Target-typed new** - Cleaner object instantiation
- **String interpolation** - More readable string formatting

## Additional Resources

- [ASP.NET Core Documentation](https://docs.microsoft.com/aspnet/core)
- [.NET 9.0 What's New](https://docs.microsoft.com/dotnet/core/whats-new/dotnet-9)
- [C# 12 Features](https://docs.microsoft.com/dotnet/csharp/whats-new/csharp-12)
- [Tulip Graph Format](https://tulip.labri.fr/)
- [DOT Graph Format](https://graphviz.org/doc/info/lang.html)

## Support

For issues or questions, refer to:
- Project documentation in `MODERNIZATION_SUMMARY.md`
- Code comments and XML documentation
- Team knowledge base




