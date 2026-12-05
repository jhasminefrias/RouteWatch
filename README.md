# RouteWatch

Desktop shipment monitoring application built with C#/.NET 10, Avalonia UI, CommunityToolkit.Mvvm, Entity Framework Core, SQLite, and xUnit.

## Team & Acknowledgments

- **Name:** Jhasmine S. Frias


## Prerequisites

- Windows x64
- .NET 10 SDK (`dotnet --version` >= `10.0`)
- Optional for live local testing and MA-01: the included `HubLink-Local-Server` (`Start-HubLink.cmd` on port `5080`, or `Start-HubLink-5081.cmd` on port `5081`)

## Configuration

`RouteWatch.Desktop/appsettings.json` is copied next to the executable at build and publish time:

```json
{
  "ApiBaseAddress": "http://127.0.0.1:5080",
  "DefaultBranch": "BR-001"
}
```

- `ApiBaseAddress`: Base URL of the HubLink service.
- `DefaultBranch`: Initial branch code (`BR-` followed by three digits, e.g., `BR-001`).
- Both values can also be changed in the application window for the current session.
- Local SQLite data is stored in `%LOCALAPPDATA%\RouteWatch-Student\shipments.db`.

## Build & Automated Tests

From the `RouteWatch-Starter` directory:

```powershell
dotnet restore RouteWatch.sln
dotnet build RouteWatch.sln
dotnet test RouteWatch.sln
```

All eight required test cases (`TC-01` through `TC-08`) in `RouteWatch.Tests/ShipmentTests.cs` use `FakeHttpHandler`, deterministic JSON fixtures under `RouteWatch.Tests/Fixtures`, and isolated temporary SQLite databases (no live HubLink server required).

## Launch Application

From `RouteWatch-Starter`:

```powershell
dotnet run --project RouteWatch.Desktop
```

If testing live retrieval or MA-01, start `HubLink-Local-Server/Start-HubLink.cmd` first (or `Start-HubLink-5081.cmd` if port `5080` is occupied, and update `Service address` to `http://127.0.0.1:5081`).

## Publish Self-Contained Windows x64 Release

```powershell
dotnet publish .\RouteWatch.Desktop\RouteWatch.Desktop.csproj `
    -c Release -r win-x64 --self-contained true -o .\publish\win-x64
```

To run the published release outside Visual Studio, copy the entire `publish\win-x64` folder and launch `RouteWatch.Desktop.exe`.
