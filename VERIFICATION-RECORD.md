# RouteWatch — Test and Verification Record

- **Name:** Jhasmine S. Frias
- **Date:** `2026-12-05`
- **Target SDK / Runtime:** `.NET 10.0.400` (`win-x64`, self-contained release)

---

## 1. Automated Test Execution (`TC-01` through `TC-08`)

**Command executed:**

```powershell
dotnet test RouteWatch.sln --verbosity normal
```

**Observed result:** `Passed: 9, Failed: 0, Skipped: 0, Total: 9` (all tests use fake HTTP handlers and isolated temporary SQLite databases; no live HubLink server required).

| Test ID | Test Method | Verified Behavior | Result | Duration |
|---|---|---|---|---|
| Example | `ExampleHttpHandlerTest.FakeHandlerReturnsTheConfiguredReply` | Starter Arrange-Act-Assert handler smoke test | Passed | 15 ms |
| TC-01 | `ShipmentTests.TC01_ValidApiResponseProcessing` | Requests `/api/shipments?branchCode=BR-001`, persists all fields and UTC offsets, generalizes to `BR-003`, rejects mismatched branch (`branch-002.json`) without modifying stored data | Passed | 533 ms |
| TC-02 | `ShipmentTests.TC02_HttpFailurePreservation` | Throws `HttpRequestException` on HTTP 500 (even with valid `empty-001.json` body) and HTTP 400; preserves existing stored records unchanged | Passed | 222 ms |
| TC-03 | `ShipmentTests.TC03_InvalidJsonRecovery` | Throws `InvalidDataException` on `invalid.json`; preserves existing stored records unchanged | Passed | 447 ms |
| TC-04 | `ShipmentTests.TC04_IdempotentSynchronization` | Repeated `branch-001.json` creates no duplicates; `branch-001-update.json` updates `TRACK-01`, inserts `TRACK-03`, retains omitted `TRACK-02`; `empty-001.json` deletes nothing | Passed | 512 ms |
| TC-05 | `ShipmentTests.TC05_BranchIsolation` | `GetBranchAsync`, `ShipmentReports.Filter`, and `ShipmentReports.Summarize` isolate `BR-001`, `BR-002` (both containing `TRACK-01`), and `BR-999` | Passed | 400 ms |
| TC-06 | `ShipmentTests.TC06_FilteringAndSummaryAccuracy` | `MainViewModel` filtering (`InTransit`, `Exception`, `All`) updates `VisibleShipments` while summary counts (`Total`, `Pending`, `InTransit`, `Delivered`, `Exception`) reflect the full branch collection | Passed | 699 ms |
| TC-07 | `ShipmentTests.TC07_CsvExportCorrectness` | `MainViewModel.ExportCommand` / `ShipmentReports.Csv` exports exact header `TrackingNumber,Origin,Destination,Status,LastUpdatedUtc`, preserves UTC timestamps, and RFC-4180 escapes commas, quotes, and newlines | Passed | 887 ms |
| TC-08 | `ShipmentTests.TC08_PersistenceAcrossApplicationSessions` | Disposing initial `ShipmentService` / `HttpClient` and reopening the same file-backed SQLite DB retrieves all persisted records intact | Passed | 1 s |

---

## 2. Defects Diagnosed & Repaired

1. **Branch Isolation (`RouteWatch.Core/ShipmentService.cs`):** `GetBranchAsync` omitted `.Where(x => x.BranchCode == branch)`, returning shipments from all branches.
2. **HTTP Failure Handling (`RouteWatch.Core/ShipmentService.cs`):** `RefreshAsync` did not check `response.EnsureSuccessStatusCode()`, treating non-2xx responses with valid JSON bodies as successes.
3. **Invalid JSON Handling (`RouteWatch.Core/ShipmentService.cs`):** `RefreshAsync` caught `JsonException` and returned `0`, masking malformed payloads as successful empty refreshes.
4. **Idempotent Upsert (`RouteWatch.Core/ShipmentService.cs` & `ShipmentDb.cs`):** `RefreshAsync` always inserted new `Shipment` rows instead of updating existing `(BranchCode, TrackingNumber)` records; added unique composite index in `ShipmentDb`.
5. **Summary Accuracy (`RouteWatch.Core/ShipmentReports.cs`):** `Summarize` counted `Delivered` instead of `InTransit` for the `InTransit` metric.
6. **CSV Escaping (`RouteWatch.Core/ShipmentReports.cs`):** `Escape` returned raw values without RFC-4180 quoting/escaping for commas, quotation marks, and newlines.
7. **Startup Configuration Message Preservation (`RouteWatch.Desktop/App.axaml.cs`, `MainViewModel.cs`, `MainWindow.axaml.cs`):** Initial `MainWindow` load overwrote startup `appsettings.json` error messages and did not flag incomplete/invalid config values; also trimmed leading/trailing textbox whitespace in `MainViewModel`.

---

## 3. Self-Contained Publish Verification

**Command executed:**

```powershell
dotnet publish .\RouteWatch.Desktop\RouteWatch.Desktop.csproj -c Release -r win-x64 --self-contained true -o .\publish\win-x64
```

**Observed build/publish output:** `243` files generated in `publish\win-x64`, including `RouteWatch.Desktop.exe`, `RouteWatch.Desktop.dll`, `RouteWatch.Core.dll`, `appsettings.json`, `coreclr.dll`, `hostfxr.dll`, `e_sqlite3.dll`, `libSkiaSharp.dll`, `libHarfBuzzSharp.dll`, and `av_libglesv2.dll`.

---

## 4. Manual Acceptance Checks

### MA-01 — Responsive External Operations
- **Method:**
  1. Started `HubLink-Local-Server\Start-HubLink.cmd`.
  2. Launched RouteWatch (`RouteWatch.Desktop.exe`), confirmed **Service address** (`http://127.0.0.1:5080`) and **Branch code** (`BR-001`), checked **Use delay test (MA-01)**, and clicked **Refresh from service**.
  3. During the ~10-second delayed refresh, interacted with the **Status** filter dropdown and verified the UI remained responsive while action buttons prevented overlapping refreshes.
  4. Confirmed completion feedback and saved `BR-001` records, then unchecked **Use delay test (MA-01)**.
  5. Stopped the local HubLink service and clicked **Refresh from service**, confirming a failure message was displayed while previously saved records remained visible without being misrepresented as newly retrieved.
- **Result:** `Pass` — *Notes:* `Verified interactively with HubLink-Local-Server: UI remained responsive during the 10-second delay test, overlapping actions stayed disabled, completion updated saved records, and stopping the service produced an error message while preserving previously saved records.`

### MA-02 — Self-Contained Application Release
- **Method:**
  1. Opened `publish\win-x64` outside Visual Studio and launched `RouteWatch.Desktop.exe`.
  2. Verified `appsettings.json` defaults loaded, refreshed and loaded saved records, tested status filtering and **Export CSV**, and closed/reopened `RouteWatch.Desktop.exe` to confirm local SQLite persistence across sessions.
  3. Verified required runtime, native SQLite (`e_sqlite3.dll`), Avalonia/SkiaSharp DLLs, and `appsettings.json` assets are included (`243` files in `publish\win-x64`).
- **Result:** `Pass` — *Notes:* `Verified on Windows x64 outside Visual Studio: self-contained RouteWatch.Desktop.exe launched cleanly, loaded configuration, retrieved/persisted shipments across restarts, filtered statuses, and exported CSV. (Not separately tested on a second machine without .NET 10 installed.)`
