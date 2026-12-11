using PrintDeck.Core;
using PrintDeck.Core.Files;
using PrintDeck.Core.Workshop;
using System.Text.Json.Nodes;

if (args.Contains("--benchmark"))
{
    QueueBenchmark.Run();
    return 0;
}

TelemetryChecks.Run(Check);
AnnouncementChecks.Run(Check);
if (args.Contains("--telemetry")) return 0;

var folder = Path.Combine(Path.GetTempPath(), "PrintDeck-checks-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(folder);
try
{
    var store = new WorkshopStore(folder);
    var spool = new FilamentSpool(Guid.NewGuid(), "Ocean PLA", "PLA", "#2878D4", "Dry box", 1000, 150, 20, 100);
    store.SaveSpool(spool);
    store.SaveRates(new("EUR", 0.3m, 100));
    var first = new PlannedPrint(Guid.NewGuid(), "Bracket", spool.Id, "PLA", 100, 2);
    var second = new PlannedPrint(Guid.NewGuid(), "Tray", spool.Id, "PLA", 80, 1);
    store.SavePrint(first);
    store.SavePrint(second);
    var queue = QueueEntry.Build(store.Read());
    Check(queue[0].Ready && !queue[1].HasEnough && queue[1].GramsAfter == -30, "Queue reserves filament cumulatively");
    Check(queue[0].Cost?.Total == 2.06m, "Material and kWh costs use consistent units");
    store.MovePrint(second.Id, -1);
    Check(QueueEntry.Build(store.Read())[0].Print.Id == second.Id, "Queue reorder persists");
    Reject(() => store.DeleteSpool(spool.Id), "Assigned spool cannot be deleted");
    Reject(() => store.SaveSpool(spool with { RemainingGrams = -1 }), "Negative inventory rejected");
    Reject(() => store.SaveSpool(spool with { CapacityGrams = 0 }), "Zero capacity rejected");
    Reject(() => store.SaveRates(new("EUR", -1, 100)), "Negative energy rate rejected");
    var service = new MaintenanceTask(Guid.NewGuid(), "Inspect belts", 2, 0);
    store.SaveMaintenance(service);
    store.RecordResult(first.Id, PrintOutcome.Failed, 30, 2, "Adhesion issue");
    var data = new WorkshopStore(folder).Read();
    Check(data.Spools.Single().RemainingGrams == 120 && data.LoggedHours == 2 && data.DueCount == 1, "Failed prints account for actual waste, time and due maintenance");
    Check(data.Prints.Single(p => p.Id == first.Id).RecordedCost == 0.66m, "History freezes actual cost");
    var before = store.ExportJson();
    Reject(() => store.RecordResult(first.Id, PrintOutcome.Completed, 30, 2, ""), "Duplicate result rejected");
    Check(store.ExportJson() == before, "Duplicate result does not deduct twice");
    Reject(() => store.RecordResult(second.Id, PrintOutcome.Completed, 121, 1, ""), "Over-consumption rejected");
    Check(store.ExportJson() == before, "Rejected result is atomic");
    store.Service(service.Id);
    Check(store.Read().DueCount == 0 && store.Read().Maintenance[0].LastServiceHours == 2, "Service resets only its maintenance counter");
    store.SaveMaintenance(service with { Name = "Check belts", IntervalHours = 3 });
    Check(store.Read().Maintenance[0].LastServiceHours == 2, "Editing a reminder preserves service counter");
    store.SaveRates(new("USD", 1, 500));
    Check(store.Read().Prints.Single(p => p.Id == first.Id).RecordedCurrency == "EUR", "Rate edits do not relabel history");
    store.RecordResult(second.Id, PrintOutcome.Completed, 120, 1, "");
    Check(store.Read().Spools[0].RemainingGrams == 0 && store.Read().Spools[0].IsLow, "Exact remaining usage reaches empty and low stock");
    var unassigned = new PlannedPrint(Guid.NewGuid(), "Unassigned", null, "", 5, 1);
    store.SavePrint(unassigned);
    Check(!QueueEntry.Build(store.Read()).Single().Ready, "Unassigned spool is not ready");
    store.RecordResult(unassigned.Id, PrintOutcome.Completed, 5, 1, "");
    Check(store.Read().Prints.Single(p => p.Id == unassigned.Id).RecordedCost is null, "Unknown material cost is not reported as free");
    store.SaveSpool(spool with { RemainingGrams = 500 });
    var missing = new PlannedPrint(Guid.NewGuid(), "Missing estimates", spool.Id, "PLA", 0, 0);
    store.SavePrint(missing);
    var incomplete = QueueEntry.Build(store.Read()).Single();
    Check(!incomplete.Ready && incomplete.Cost is null, "Missing estimates are not ready or free");
    store.DeletePrint(missing.Id);
    var mismatch = new PlannedPrint(Guid.NewGuid(), "PETG part", spool.Id, "PETG", 10, 1);
    store.SavePrint(mismatch);
    Check(!QueueEntry.Build(store.Read()).Single().Ready, "Material mismatch is not ready");
    store.DeletePrint(mismatch.Id);
    store.DeleteSpool(spool.Id);
    Check(store.Read().Prints.Single(p => p.Id == first.Id).RecordedSpool == "Ocean PLA", "History survives deleting an unused spool");
    var result = store.Read().Prints.Single(p => p.Id == first.Id);
    var repeat = result.PlanAgain(store.Read().Spools);
    Check(repeat.Id != result.Id && repeat.SpoolId is null && repeat.Outcome == PrintOutcome.Planned &&
        repeat.RecordedAt is null && repeat.UsedGrams is null && repeat.RecordedCost is null &&
        repeat.Notes == result.Notes && repeat.Grams == result.Grams, "Plan again resets actuals and handles deleted spools");
    var sibling = new WorkshopStore(folder);
    store.SaveSpool(spool);
    sibling.SavePrint(new(Guid.NewGuid(), "Second instance", null, "", 10, 1));
    Check(store.Read().Spools.Count == 1, "Independent instances preserve each other's changes");
    var old = store.Read().Spools.Single();
    sibling.SaveSpool(old with { RemainingGrams = 140 });
    Reject(() => store.SaveSpool(old with { Name = "Stale edit" }, old), "Stale spool edit cannot overwrite newer usage");
    var queued = store.Read().Prints.Single(p => p.Outcome == PrintOutcome.Planned);
    sibling.SavePrint(queued with { SpoolId = spool.Id });
    Reject(() => store.RecordResult(queued.Id, PrintOutcome.Completed, 10, 1, "", queued), "Stale result cannot deduct a newly reassigned spool");
    Reject(() => store.SavePrint(queued with { Name = "Stale plan" }, queued), "Stale plan edit rejected");
    var staleRates = store.Read().Rates;
    sibling.SaveRates(staleRates with { PrinterWatts = 200 });
    Reject(() => store.SaveRates(staleRates with { PrinterWatts = 300 }, staleRates), "Stale cost settings rejected");
    var staleReminder = store.Read().Maintenance.Single();
    sibling.Service(staleReminder.Id);
    Reject(() => store.SaveMaintenance(staleReminder with { IntervalHours = 10 }, staleReminder),
        "Stale reminder cannot overwrite a newer service");
    using (var held = new FileStream(Path.Combine(folder, "workshop.json.lock"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        Reject(() => sibling.SaveRates(new()), "Concurrent writer lock is surfaced");
    var validBackup = store.ExportJson();
    var jsonPath = Path.Combine(folder, "workshop.json");
    File.WriteAllText(jsonPath, "{ broken");
    Reject(() => store.SaveSpool(spool), "Corrupt data cannot be overwritten");
    Check(File.ReadAllText(jsonPath) == "{ broken", "Corrupt file preserved");
    var recovery = store.RestoreBackup(validBackup, store.GetRevision());
    Check(recovery is not null && File.ReadAllText(recovery) == "{ broken" && store.ExportJson() == validBackup,
        "Restore validates data and preserves the corrupt original in a recovery file");
    var oldRevision = store.GetRevision();
    sibling.SaveRates(new("EUR", 0.5m, 75));
    var newer = store.ExportJson();
    Reject(() => store.RestoreBackup(validBackup, oldRevision), "Stale restore cannot overwrite newer changes");
    Check(store.ExportJson() == newer, "Stale restore leaves current data intact");
    Reject(() => store.RestoreBackup("{}", store.GetRevision()), "Unrelated JSON is not an empty workshop backup");
    Check(store.ExportJson() == newer, "Invalid backup leaves current data intact");
    File.WriteAllText(jsonPath, validBackup.Replace("\"Version\": 1", "\"Version\": 2"));
    Reject(() => store.SaveSpool(spool), "Future schema cannot be overwritten");
    var malformed = JsonNode.Parse(validBackup)!;
    malformed["Spools"] = new JsonArray((JsonNode?)null);
    File.WriteAllText(jsonPath, malformed.ToJsonString());
    Reject(() => store.Read(), "Malformed collection entries are reported");
    malformed["Spools"] = null;
    File.WriteAllText(jsonPath, malformed.ToJsonString());
    Reject(() => store.Read(), "Missing collections are reported");
    var cache = new FilePreviewCache(Path.Combine(folder, "cache"));
    var connection = new PrinterConnection("printer-a", "test-only", "serial-a");
    var entry = new RemoteEntry("part.3mf", "/part.3mf", false, 4, new DateTime(2026, 12, 9));
    var downloads = 0;
    async Task Download(string path, CancellationToken token)
    {
        downloads++;
        await File.WriteAllBytesAsync(path, [1, 2, 3, 4], token);
    }
    var hits = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => cache.GetAsync(connection, entry, Download)));
    var cached = hits[0];
    Check(downloads == 1 && hits.All(p => p == cached), "Concurrent preview requests reuse one complete download");
    var otherFolder = await cache.GetAsync(connection, entry with { FullPath = "/cache/part.3mf" }, Download);
    var otherPrinter = await cache.GetAsync(connection with { Serial = "serial-b" }, entry, Download);
    var revised = await cache.GetAsync(connection, entry with { Modified = entry.Modified?.AddMinutes(1) }, Download);
    Check(new[] { cached, otherFolder, otherPrinter, revised }.Distinct().Count() == 4,
        "Preview cache separates folders, printers and same-size revisions");
    try
    {
        await cache.GetAsync(connection, entry with { Size = 5 }, Download);
        throw new InvalidOperationException("An incomplete preview was accepted.");
    }
    catch (IOException) { Console.WriteLine("PASS: Incomplete preview download rejected"); }
    Check(!Directory.EnumerateFiles(Path.Combine(folder, "cache"), "*.partial").Any(), "Failed preview leaves no partial cache entries");
    using var cancelled = new CancellationTokenSource();
    var cancelledEntry = entry with { FullPath = "/cancelled.3mf" };
    try
    {
        await cache.GetAsync(connection, cancelledEntry, async (path, token) =>
        {
            await File.WriteAllBytesAsync(path, [1, 2, 3, 4], token);
            cancelled.Cancel();
        }, cancelled.Token);
        throw new InvalidOperationException("A cancelled preview was accepted.");
    }
    catch (OperationCanceledException) { Console.WriteLine("PASS: Cancelled preview is not published"); }
    var downloadsBeforeRetry = downloads;
    await cache.GetAsync(connection, cancelledEntry, Download);
    Check(downloads == downloadsBeforeRetry + 1 &&
        !Directory.EnumerateFiles(Path.Combine(folder, "cache"), "*.partial").Any(),
        "Cancelled preview cleans partials, releases the gate and can be retried");
    Console.WriteLine("All workshop checks passed.");
    return 0;
}
finally
{
    Directory.Delete(folder, recursive: true);
}

static void Check(bool condition, string name)
{
    if (!condition) throw new InvalidOperationException("FAILED: " + name);
    Console.WriteLine("PASS: " + name);
}

static void Reject(Action action, string name)
{
    try { action(); }
    catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or InvalidDataException or System.Text.Json.JsonException)
    {
        Console.WriteLine("PASS: " + name);
        return;
    }
    throw new InvalidOperationException("FAILED: " + name);
}
