using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using RouteWatch.Core;
using RouteWatch.Desktop;
using Xunit;

namespace RouteWatch.Tests;

public sealed class ShipmentTests
{
    private static void AssertShipmentEqual(Shipment expected, Shipment actual)
    {
        Assert.Equal(expected.TrackingNumber, actual.TrackingNumber);
        Assert.Equal(expected.BranchCode, actual.BranchCode);
        Assert.Equal(expected.Origin, actual.Origin);
        Assert.Equal(expected.Destination, actual.Destination);
        Assert.Equal(expected.Status, actual.Status);
        Assert.Equal(expected.LastUpdatedUtc, actual.LastUpdatedUtc);
        Assert.Equal(TimeSpan.Zero, actual.LastUpdatedUtc.Offset);
    }

    private static List<List<string>> ParseCsv(string csv)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < csv.Length; i++)
        {
            var c = csv[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < csv.Length && csv[i + 1] == '"')
                    {
                        field.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    field.Append(c);
                }
            }
            else
            {
                if (c == '"')
                {
                    inQuotes = true;
                }
                else if (c == ',')
                {
                    row.Add(field.ToString());
                    field.Clear();
                }
                else if (c == '\r')
                {
                    if (i + 1 < csv.Length && csv[i + 1] == '\n') i++;
                    row.Add(field.ToString());
                    field.Clear();
                    rows.Add(row);
                    row = [];
                }
                else if (c == '\n')
                {
                    row.Add(field.ToString());
                    field.Clear();
                    rows.Add(row);
                    row = [];
                }
                else
                {
                    field.Append(c);
                }
            }
        }

        Assert.False(inQuotes, "CSV contains an unclosed quoted field.");
        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            rows.Add(row);
        }

        return rows;
    }

    [Fact]
    public async Task TC01_ValidApiResponseProcessing()
    {
        await using var env = new TestEnvironment();
        await env.Service.InitializeAsync();
        env.Handler.Status = HttpStatusCode.OK;
        env.Handler.Body = TestEnvironment.Fixture("branch-001.json");

        var count = await env.Service.RefreshAsync("http://hublink.test", "BR-001");

        Assert.Equal(2, count);
        Assert.NotNull(env.Handler.LastRequest);
        Assert.Equal("/api/shipments", env.Handler.LastRequest!.AbsolutePath);
        Assert.Equal("?branchCode=BR-001", env.Handler.LastRequest.Query);

        var stored = await env.Service.GetBranchAsync("BR-001");
        Assert.Equal(2, stored.Count);

        AssertShipmentEqual(new Shipment
        {
            TrackingNumber = "TRACK-01",
            BranchCode = "BR-001",
            Origin = "Cagayan de Oro",
            Destination = "Valencia",
            Status = "Pending",
            LastUpdatedUtc = DateTimeOffset.Parse("2026-11-10T08:30:00Z")
        }, stored[0]);

        AssertShipmentEqual(new Shipment
        {
            TrackingNumber = "TRACK-02",
            BranchCode = "BR-001",
            Origin = "Depot, North",
            Destination = "Dock \"A\"",
            Status = "InTransit",
            LastUpdatedUtc = DateTimeOffset.Parse("2026-11-10T09:15:00Z")
        }, stored[1]);

        // Equivalent valid non-fixture payload on another branch (BR-003) should also generalize.
        env.Handler.Body = """{"branchCode":"BR-003","shipments":[{"trackingNumber":"GEN-900","branchCode":"BR-003","origin":"Malaybalay","destination":"Maramag","status":"Exception","lastUpdatedUtc":"2026-11-15T12:45:30Z"}]}""";
        var br3Count = await env.Service.RefreshAsync("http://hublink.test", "BR-003");
        Assert.Equal(1, br3Count);
        var br3Stored = await env.Service.GetBranchAsync("BR-003");
        Assert.Single(br3Stored);
        Assert.Equal("GEN-900", br3Stored[0].TrackingNumber);

        // Response for a different branch must be rejected without modifying existing BR-001 data.
        env.Handler.Body = TestEnvironment.Fixture("branch-002.json");
        await Assert.ThrowsAsync<InvalidDataException>(() => env.Service.RefreshAsync("http://hublink.test", "BR-001"));

        var afterMismatch = await env.Service.GetBranchAsync("BR-001");
        Assert.Equal(2, afterMismatch.Count);
        AssertShipmentEqual(stored[0], afterMismatch[0]);
        AssertShipmentEqual(stored[1], afterMismatch[1]);
        Assert.Empty(await env.Service.GetBranchAsync("BR-002"));
    }

    [Fact]
    public async Task TC02_HttpFailurePreservation()
    {
        await using var env = new TestEnvironment();
        await env.Service.InitializeAsync();
        env.Handler.Status = HttpStatusCode.OK;
        env.Handler.Body = TestEnvironment.Fixture("branch-001.json");
        await env.Service.RefreshAsync("http://hublink.test", "BR-001");
        var before = await env.Service.GetBranchAsync("BR-001");

        // Even if an error HTTP response carries a valid empty shipment JSON body, it must fail and preserve data.
        env.Handler.Status = HttpStatusCode.InternalServerError;
        env.Handler.Body = TestEnvironment.Fixture("empty-001.json");
        await Assert.ThrowsAsync<HttpRequestException>(() => env.Service.RefreshAsync("http://hublink.test", "BR-001"));

        env.Handler.Status = HttpStatusCode.BadRequest;
        env.Handler.Body = """{"error":"Simulated bad request."}""";
        await Assert.ThrowsAsync<HttpRequestException>(() => env.Service.RefreshAsync("http://hublink.test", "BR-001"));

        var after = await env.Service.GetBranchAsync("BR-001");
        Assert.Equal(before.Count, after.Count);
        for (var i = 0; i < before.Count; i++)
            AssertShipmentEqual(before[i], after[i]);
    }

    [Fact]
    public async Task TC03_InvalidJsonRecovery()
    {
        await using var env = new TestEnvironment();
        await env.Service.InitializeAsync();
        env.Handler.Status = HttpStatusCode.OK;
        env.Handler.Body = TestEnvironment.Fixture("branch-001.json");
        await env.Service.RefreshAsync("http://hublink.test", "BR-001");
        var before = await env.Service.GetBranchAsync("BR-001");

        env.Handler.Status = HttpStatusCode.OK;
        env.Handler.Body = TestEnvironment.Fixture("invalid.json");
        await Assert.ThrowsAsync<InvalidDataException>(() => env.Service.RefreshAsync("http://hublink.test", "BR-001"));

        var after = await env.Service.GetBranchAsync("BR-001");
        Assert.Equal(before.Count, after.Count);
        for (var i = 0; i < before.Count; i++)
            AssertShipmentEqual(before[i], after[i]);
    }

    [Fact]
    public async Task TC04_IdempotentSynchronization()
    {
        await using var env = new TestEnvironment();
        await env.Service.InitializeAsync();
        env.Handler.Status = HttpStatusCode.OK;
        env.Handler.Body = TestEnvironment.Fixture("branch-001.json");

        // Refresh branch-001.json twice.
        Assert.Equal(2, await env.Service.RefreshAsync("http://hublink.test", "BR-001"));
        Assert.Equal(2, await env.Service.RefreshAsync("http://hublink.test", "BR-001"));

        var afterRepeat = await env.Service.GetBranchAsync("BR-001");
        Assert.Equal(2, afterRepeat.Count);
        Assert.Equal(["TRACK-01", "TRACK-02"], afterRepeat.Select(s => s.TrackingNumber).ToArray());

        // Apply update payload: updates TRACK-01, inserts TRACK-03, retains omitted TRACK-02.
        env.Handler.Body = TestEnvironment.Fixture("branch-001-update.json");
        Assert.Equal(2, await env.Service.RefreshAsync("http://hublink.test", "BR-001"));

        var afterUpdate = await env.Service.GetBranchAsync("BR-001");
        Assert.Equal(3, afterUpdate.Count);
        Assert.Equal(["TRACK-01", "TRACK-02", "TRACK-03"], afterUpdate.Select(s => s.TrackingNumber).ToArray());

        AssertShipmentEqual(new Shipment
        {
            TrackingNumber = "TRACK-01",
            BranchCode = "BR-001",
            Origin = "Cagayan de Oro",
            Destination = "Valencia",
            Status = "Delivered",
            LastUpdatedUtc = DateTimeOffset.Parse("2026-11-12T10:00:00Z")
        }, afterUpdate[0]);

        AssertShipmentEqual(new Shipment
        {
            TrackingNumber = "TRACK-02",
            BranchCode = "BR-001",
            Origin = "Depot, North",
            Destination = "Dock \"A\"",
            Status = "InTransit",
            LastUpdatedUtc = DateTimeOffset.Parse("2026-11-10T09:15:00Z")
        }, afterUpdate[1]);

        AssertShipmentEqual(new Shipment
        {
            TrackingNumber = "TRACK-03",
            BranchCode = "BR-001",
            Origin = "Iligan",
            Destination = "Butuan",
            Status = "Exception",
            LastUpdatedUtc = DateTimeOffset.Parse("2026-11-12T11:00:00Z")
        }, afterUpdate[2]);

        // Empty response must not delete previously stored shipments.
        env.Handler.Body = TestEnvironment.Fixture("empty-001.json");
        Assert.Equal(0, await env.Service.RefreshAsync("http://hublink.test", "BR-001"));

        var afterEmpty = await env.Service.GetBranchAsync("BR-001");
        Assert.Equal(3, afterEmpty.Count);
        for (var i = 0; i < afterUpdate.Count; i++)
            AssertShipmentEqual(afterUpdate[i], afterEmpty[i]);
    }

    [Fact]
    public async Task TC05_BranchIsolation()
    {
        await using var env = new TestEnvironment();
        await env.Service.InitializeAsync();
        env.Handler.Status = HttpStatusCode.OK;

        env.Handler.Body = TestEnvironment.Fixture("branch-001.json");
        await env.Service.RefreshAsync("http://hublink.test", "BR-001");

        env.Handler.Body = TestEnvironment.Fixture("branch-002.json");
        await env.Service.RefreshAsync("http://hublink.test", "BR-002");

        var br1 = await env.Service.GetBranchAsync("BR-001");
        var br2 = await env.Service.GetBranchAsync("BR-002");
        var br999 = await env.Service.GetBranchAsync("BR-999");

        Assert.Equal(2, br1.Count);
        Assert.All(br1, s => Assert.Equal("BR-001", s.BranchCode));
        Assert.Equal(["TRACK-01", "TRACK-02"], br1.Select(s => s.TrackingNumber).ToArray());
        Assert.Equal("Cagayan de Oro", br1[0].Origin);
        Assert.Equal("Pending", br1[0].Status);

        Assert.Single(br2);
        Assert.All(br2, s => Assert.Equal("BR-002", s.BranchCode));
        Assert.Equal("TRACK-01", br2[0].TrackingNumber);
        Assert.Equal("Davao", br2[0].Origin);
        Assert.Equal("Tagum", br2[0].Destination);
        Assert.Equal("Delivered", br2[0].Status);

        Assert.Empty(br999);

        var br1Summary = ShipmentReports.Summarize(br1);
        Assert.Equal(new ShipmentSummary(Total: 2, Pending: 1, InTransit: 1, Delivered: 0, Exception: 0), br1Summary);
        Assert.Single(ShipmentReports.Filter(br1, "Pending"));

        var br2Summary = ShipmentReports.Summarize(br2);
        Assert.Equal(new ShipmentSummary(Total: 1, Pending: 0, InTransit: 0, Delivered: 1, Exception: 0), br2Summary);
        Assert.Empty(ShipmentReports.Filter(br2, "Pending"));
        Assert.Single(ShipmentReports.Filter(br2, "Delivered"));
    }

    [Fact]
    public async Task TC06_FilteringAndSummaryAccuracy()
    {
        await using var env = new TestEnvironment();
        await env.Service.InitializeAsync();
        env.Handler.Status = HttpStatusCode.OK;
        env.Handler.Body = TestEnvironment.Fixture("branch-001.json");
        await env.Service.RefreshAsync("http://hublink.test", "BR-001");

        var vm = new MainViewModel(env.Service) { BranchCode = "BR-001" };
        await vm.LoadCommand.ExecuteAsync(null);

        Assert.Equal(["TRACK-01", "TRACK-02"], vm.VisibleShipments.Select(s => s.TrackingNumber).ToArray());
        Assert.Equal(2, vm.TotalCount);
        Assert.Equal(1, vm.PendingCount);
        Assert.Equal(1, vm.InTransitCount);
        Assert.Equal(0, vm.DeliveredCount);
        Assert.Equal(0, vm.ExceptionCount);
        Assert.Equal(2, vm.VisibleCount);

        vm.SelectedStatus = "InTransit";
        Assert.Equal(["TRACK-02"], vm.VisibleShipments.Select(s => s.TrackingNumber).ToArray());
        Assert.Equal(1, vm.VisibleCount);
        Assert.Equal(2, vm.TotalCount);
        Assert.Equal(1, vm.PendingCount);
        Assert.Equal(1, vm.InTransitCount);
        Assert.Equal(0, vm.DeliveredCount);
        Assert.Equal(0, vm.ExceptionCount);

        vm.SelectedStatus = "All";
        Assert.Equal(["TRACK-01", "TRACK-02"], vm.VisibleShipments.Select(s => s.TrackingNumber).ToArray());
        Assert.Equal(2, vm.VisibleCount);
        Assert.Equal(2, vm.TotalCount);
        Assert.Equal(1, vm.PendingCount);
        Assert.Equal(1, vm.InTransitCount);
        Assert.Equal(0, vm.DeliveredCount);
        Assert.Equal(0, vm.ExceptionCount);

        // Also check after applying update so Delivered and Exception counts are exercised independently of filter.
        env.Handler.Body = TestEnvironment.Fixture("branch-001-update.json");
        await env.Service.RefreshAsync("http://hublink.test", "BR-001");
        await vm.LoadCommand.ExecuteAsync(null);
        vm.SelectedStatus = "Exception";

        Assert.Equal(["TRACK-03"], vm.VisibleShipments.Select(s => s.TrackingNumber).ToArray());
        Assert.Equal(1, vm.VisibleCount);
        Assert.Equal(3, vm.TotalCount);
        Assert.Equal(0, vm.PendingCount);
        Assert.Equal(1, vm.InTransitCount);
        Assert.Equal(1, vm.DeliveredCount);
        Assert.Equal(1, vm.ExceptionCount);
    }

    [Fact]
    public async Task TC07_CsvExportCorrectness()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "routewatch-csv-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            await using var env = new TestEnvironment();
            await env.Service.InitializeAsync();

            var t1 = DateTimeOffset.Parse("2026-11-10T09:15:00Z");
            var t2 = DateTimeOffset.Parse("2026-11-11T14:22:33.125Z");
            var subset = new[]
            {
                new Shipment
                {
                    TrackingNumber = "TRACK-02",
                    BranchCode = "BR-001",
                    Origin = "Depot, North",
                    Destination = "Dock \"A\"",
                    Status = "InTransit",
                    LastUpdatedUtc = t1
                },
                new Shipment
                {
                    TrackingNumber = "TRACK-04",
                    BranchCode = "BR-001",
                    Origin = "Bay 3\nLevel 2",
                    Destination = "Hub, \"Main\"\nGate 1",
                    Status = "Delivered",
                    LastUpdatedUtc = t2
                }
            };

            var outputPath = Path.Combine(tempDir, "export.csv");
            var vm = new MainViewModel(env.Service)
            {
                ChooseExportFileAsync = _ => Task.FromResult<string?>(outputPath)
            };
            foreach (var item in subset)
                vm.VisibleShipments.Add(item);

            await vm.ExportCommand.ExecuteAsync(null);
            Assert.True(File.Exists(outputPath));

            var csvText = await File.ReadAllTextAsync(outputPath);
            var rows = ParseCsv(csvText);

            Assert.Equal(3, rows.Count);
            Assert.Equal(["TrackingNumber", "Origin", "Destination", "Status", "LastUpdatedUtc"], rows[0]);

            Assert.Equal(["TRACK-02", "Depot, North", "Dock \"A\"", "InTransit", "2026-11-10T09:15:00Z"], rows[1]);
            Assert.Equal(["TRACK-04", "Bay 3\nLevel 2", "Hub, \"Main\"\nGate 1", "Delivered", "2026-11-11T14:22:33.125Z"], rows[2]);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public async Task TC08_PersistenceAcrossApplicationSessions()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "routewatch-session-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var dbPath = Path.Combine(tempDir, "shipments.db");
        var connString = $"Data Source={dbPath};Pooling=False";

        try
        {
            // Session 1: initialize, refresh from fake API, and dispose.
            using (var handler = new FakeHttpHandler { Status = HttpStatusCode.OK, Body = TestEnvironment.Fixture("branch-001.json") })
            using (var client = new HttpClient(handler))
            {
                var options1 = new DbContextOptionsBuilder<ShipmentDb>().UseSqlite(connString).Options;
                var service1 = new ShipmentService(client, options1);
                await service1.InitializeAsync();
                var count = await service1.RefreshAsync("http://hublink.test", "BR-001");
                Assert.Equal(2, count);
            }

            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            // Session 2: reopen the same SQLite database with a brand new context/service.
            using (var handler2 = new FakeHttpHandler { Status = HttpStatusCode.ServiceUnavailable })
            using (var client2 = new HttpClient(handler2))
            {
                var options2 = new DbContextOptionsBuilder<ShipmentDb>().UseSqlite(connString).Options;
                var service2 = new ShipmentService(client2, options2);
                var persisted = await service2.GetBranchAsync("BR-001");

                Assert.Equal(2, persisted.Count);
                AssertShipmentEqual(new Shipment
                {
                    TrackingNumber = "TRACK-01",
                    BranchCode = "BR-001",
                    Origin = "Cagayan de Oro",
                    Destination = "Valencia",
                    Status = "Pending",
                    LastUpdatedUtc = DateTimeOffset.Parse("2026-11-10T08:30:00Z")
                }, persisted[0]);

                AssertShipmentEqual(new Shipment
                {
                    TrackingNumber = "TRACK-02",
                    BranchCode = "BR-001",
                    Origin = "Depot, North",
                    Destination = "Dock \"A\"",
                    Status = "InTransit",
                    LastUpdatedUtc = DateTimeOffset.Parse("2026-11-10T09:15:00Z")
                }, persisted[1]);
            }
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }
}
