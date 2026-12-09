using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PrintDeck.Core.Workshop;

/// <summary>Local planning data only. Never connects to or sends commands to a printer.</summary>
public sealed class WorkshopStore(string folder)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };
    private readonly string _path = Path.Combine(folder, "workshop.json");

    public WorkshopData Read()
    {
        if (!File.Exists(_path)) return new();
        using var stream = OpenRead();
        var data = JsonSerializer.Deserialize<WorkshopData>(stream, JsonOptions)
            ?? throw new InvalidDataException("The workshop file is empty. Restore it from a backup.");
        Validate(data);
        return data;
    }

    public void SaveSpool(FilamentSpool spool, FilamentSpool? expected = null) => Update(data =>
    {
        if (expected is not null && data.Spools.FirstOrDefault(s => s.Id == expected.Id) != expected)
            throw new InvalidOperationException("This spool changed while you were editing. Cancel, refresh and reopen it.");
        return data with { Spools = ReplaceOrAdd(data.Spools, spool, s => s.Id) };
    });

    public void DeleteSpool(Guid id) => Update(data =>
    {
        if (!data.Spools.Any(s => s.Id == id)) throw new InvalidOperationException("This spool no longer exists. Refresh the page.");
        if (data.Prints.Any(p => p.Outcome == PrintOutcome.Planned && p.SpoolId == id))
            throw new InvalidOperationException("This spool is assigned to queued prints. Reassign or remove those prints first.");
        return data with { Spools = data.Spools.Where(s => s.Id != id).ToArray() };
    });

    public void SavePrint(PlannedPrint print, PlannedPrint? expected = null) => Update(data =>
    {
        if (expected is not null && data.Prints.FirstOrDefault(p => p.Id == expected.Id) != expected)
            throw new InvalidOperationException("This plan changed while you were editing. Cancel, refresh and reopen it.");
        if (print.Outcome != PrintOutcome.Planned || data.Prints.Any(p => p.Id == print.Id && p.Outcome != PrintOutcome.Planned))
            throw new InvalidOperationException("Recorded results cannot be edited as queued prints.");
        return data with { Prints = ReplaceOrAdd(data.Prints, print, p => p.Id) };
    });

    public void DeletePrint(Guid id) => Update(data =>
    {
        RequirePlanned(data, id);
        return data with { Prints = data.Prints.Where(p => p.Id != id).ToArray() };
    });

    public void MovePrint(Guid id, int direction) => Update(data =>
    {
        if (direction is not (-1 or 1)) throw new ArgumentOutOfRangeException(nameof(direction));
        RequirePlanned(data, id);
        var prints = data.Prints.ToArray();
        var indices = Enumerable.Range(0, prints.Length).Where(i => prints[i].Outcome == PrintOutcome.Planned).ToArray();
        var position = Array.FindIndex(indices, i => prints[i].Id == id);
        var next = position + direction;
        if (next >= 0 && next < indices.Length)
            (prints[indices[position]], prints[indices[next]]) = (prints[indices[next]], prints[indices[position]]);
        return data with { Prints = prints };
    });

    public void RecordResult(Guid id, PrintOutcome outcome, decimal usedGrams, decimal elapsedHours, string notes, PlannedPrint? expected = null) => Update(data =>
    {
        if (outcome is not (PrintOutcome.Completed or PrintOutcome.Failed))
            throw new ArgumentException("Choose completed or failed.");
        CheckAmount(usedGrams, "Filament used", 0, 100_000);
        CheckAmount(elapsedHours, "Elapsed hours", 0, 100_000);
        var print = RequirePlanned(data, id);
        if (expected is not null && print != expected)
            throw new InvalidOperationException("This plan changed while the result dialog was open. Cancel, refresh and reopen it.");
        var spool = data.Spools.FirstOrDefault(s => s.Id == print.SpoolId);
        if (spool is not null && usedGrams > spool.RemainingGrams)
            throw new InvalidOperationException("Usage exceeds the spool's remaining weight. Correct the weight in Filament or the usage here.");
        var recorded = print with
        {
            Outcome = outcome, UsedGrams = usedGrams, ElapsedHours = elapsedHours,
            Notes = notes, RecordedAt = DateTimeOffset.Now,
            RecordedCost = spool is null ? null : PrintEstimate.Calculate(spool, usedGrams, elapsedHours, data.Rates).Total,
            RecordedCurrency = data.Rates.Currency, RecordedSpool = spool?.Name ?? "Unassigned"
        };
        return data with
        {
            Prints = data.Prints.Select(p => p.Id == id ? recorded : p).ToArray(),
            Spools = data.Spools.Select(s => s.Id == spool?.Id ? s with { RemainingGrams = s.RemainingGrams - usedGrams } : s).ToArray()
        };
    });

    public void SaveMaintenance(MaintenanceTask task, MaintenanceTask? expected = null) => Update(data =>
    {
        var existing = data.Maintenance.FirstOrDefault(t => t.Id == task.Id);
        if (expected is not null && existing != expected)
            throw new InvalidOperationException("This reminder changed while you were editing. Cancel, refresh and reopen it.");
        task = task with
        {
            LastServiceHours = existing?.LastServiceHours ?? data.LoggedHours,
            LastServicedAt = existing?.LastServicedAt
        };
        return data with { Maintenance = ReplaceOrAdd(data.Maintenance, task, t => t.Id) };
    });

    public void Service(Guid id) => Update(data =>
    {
        if (!data.Maintenance.Any(t => t.Id == id)) throw new InvalidOperationException("This reminder no longer exists.");
        return data with
        {
            Maintenance = data.Maintenance.Select(t => t.Id == id
                ? t with { LastServiceHours = data.LoggedHours, LastServicedAt = DateTimeOffset.Now } : t).ToArray()
        };
    });

    public void DeleteMaintenance(Guid id) => Update(data =>
    {
        if (!data.Maintenance.Any(t => t.Id == id)) throw new InvalidOperationException("This reminder no longer exists. Refresh the page.");
        return data with { Maintenance = data.Maintenance.Where(t => t.Id != id).ToArray() };
    });

    public void SaveRates(CostRates rates, CostRates? expected = null) => Update(data =>
    {
        if (expected is not null && data.Rates != expected)
            throw new InvalidOperationException("Cost settings changed in another window. Cancel and reopen this dialog.");
        return data with { Rates = rates };
    });

    public string ExportJson() => JsonSerializer.Serialize(Read(), JsonOptions);

    public string GetRevision() => Revision(ReadExistingBytes());

    public static WorkshopData ValidateBackup(string json)
    {
        var data = JsonSerializer.Deserialize<WorkshopData>(json, JsonOptions)
            ?? throw new InvalidDataException("The backup is empty.");
        Validate(data);
        return data;
    }

    /// <summary>Replaces the workshop only after validation; preserves even a corrupt original for recovery.</summary>
    public string? RestoreBackup(string json, string expectedRevision)
    {
        var data = ValidateBackup(json);
        Directory.CreateDirectory(folder);
        using var guard = new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var original = ReadExistingBytes();
        if (Revision(original) != expectedRevision)
            throw new InvalidOperationException("Workshop data changed while the restore dialog was open. Reopen the backup and review it again.");
        string? backup = null;
        if (original is not null)
        {
            backup = Path.Combine(folder, $"workshop-before-restore-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.json");
            File.WriteAllBytes(backup, original);
        }
        WriteAtomic(data);
        return backup;
    }

    private FileStream OpenRead() => new(_path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);

    private byte[]? ReadExistingBytes()
    {
        if (!File.Exists(_path)) return null;
        using var stream = OpenRead();
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static string Revision(byte[]? bytes) => bytes is null ? "" : Convert.ToHexString(SHA256.HashData(bytes));

    private void Update(Func<WorkshopData, WorkshopData> change)
    {
        Directory.CreateDirectory(folder);
        // Serialize writers across app instances; reload inside the lock to avoid stale-page overwrites.
        using var guard = new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var updated = change(Read());
        Validate(updated);
        WriteAtomic(updated);
    }

    private void WriteAtomic(WorkshopData updated)
    {
        var temporary = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, updated, JsonOptions);
                stream.Flush(flushToDisk: true);
            }
            if (File.Exists(_path)) File.Replace(temporary, _path, destinationBackupFileName: null);
            else File.Move(temporary, _path);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private static PlannedPrint RequirePlanned(WorkshopData data, Guid id) =>
        data.Prints.FirstOrDefault(p => p.Id == id && p.Outcome == PrintOutcome.Planned)
        ?? throw new InvalidOperationException("This print is no longer in the queue. Refresh the page.");

    private static T[] ReplaceOrAdd<T>(IReadOnlyList<T> items, T item, Func<T, Guid> id) =>
        items.Any(x => id(x) == id(item))
            ? items.Select(x => id(x) == id(item) ? item : x).ToArray()
            : [.. items, item];

    private static void Validate(WorkshopData data)
    {
        if (data.Version != 1) throw new InvalidDataException("This workshop file uses an unsupported version. It has not been changed.");
        if (data.Spools is null || data.Prints is null || data.Maintenance is null || data.Rates is null)
            throw new InvalidDataException("The workshop file is incomplete. Restore it from a backup.");
        var spoolIds = CheckIds(data.Spools.Select(s => s?.Id), "spool");
        CheckIds(data.Prints.Select(p => p?.Id), "print");
        CheckIds(data.Maintenance.Select(t => t?.Id), "reminder");
        CheckText(data.Rates.Currency, "Currency", 12);
        CheckAmount(data.Rates.ElectricityPerKwh, "Electricity price", 0, 10_000);
        CheckAmount(data.Rates.PrinterWatts, "Printer power", 0, 100_000);
        foreach (var spool in data.Spools)
        {
            CheckText(spool.Name, "Spool name", 120);
            CheckText(spool.Material, "Material", 40);
            if (spool.ColorHex is null || !System.Text.RegularExpressions.Regex.IsMatch(spool.ColorHex, "^#[0-9a-fA-F]{6}$"))
                throw new ArgumentException("Choose a six-digit filament colour, such as #2878D4.");
            CheckAmount(spool.CapacityGrams, "Original filament weight", 1, 100_000);
            CheckAmount(spool.RemainingGrams, "Remaining weight", 0, spool.CapacityGrams);
            CheckAmount(spool.LowStockGrams, "Low-stock threshold", 0, spool.CapacityGrams);
            CheckAmount(spool.Price, "Spool price", 0, 1_000_000);
        }
        foreach (var print in data.Prints)
        {
            CheckText(print.Name, "Print name", 160);
            CheckAmount(print.Grams, "Estimated filament", 0, 100_000);
            CheckAmount(print.Hours, "Estimated hours", 0, 100_000);
            if (!Enum.IsDefined(print.Outcome)) throw new InvalidDataException("A print has an unknown result.");
            if (print.Outcome == PrintOutcome.Planned)
            {
                if (print.SpoolId is { } id && !spoolIds.Contains(id))
                    throw new ArgumentException("Choose a spool that still exists.");
                if (print.RecordedAt is not null || print.UsedGrams is not null || print.ElapsedHours is not null || print.RecordedCost is not null)
                    throw new InvalidDataException("A queued print cannot contain a recorded result.");
            }
            else
            {
                if (print.RecordedAt is null || print.UsedGrams is null || print.ElapsedHours is null)
                    throw new InvalidDataException("A recorded print is missing its usage or completion date.");
                CheckAmount(print.UsedGrams.Value, "Recorded filament", 0, 100_000);
                CheckAmount(print.ElapsedHours.Value, "Recorded hours", 0, 100_000);
                if (print.RecordedCost < 0) throw new InvalidDataException("A recorded cost cannot be negative.");
            }
        }
        var loggedHours = data.LoggedHours;
        foreach (var task in data.Maintenance)
        {
            CheckText(task.Name, "Reminder name", 120);
            CheckAmount(task.IntervalHours, "Service interval", 0.1m, 100_000);
            CheckAmount(task.LastServiceHours, "Last service counter", 0, loggedHours);
        }
    }

    private static HashSet<Guid> CheckIds(IEnumerable<Guid?> ids, string kind)
    {
        var seen = new HashSet<Guid>();
        foreach (var id in ids)
            if (id is null || id == Guid.Empty || !seen.Add(id.Value))
                throw new InvalidDataException($"The workshop file contains an invalid or duplicate {kind}.");
        return seen;
    }

    private static void CheckText(string? text, string label, int maximum)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > maximum)
            throw new ArgumentException($"{label} is required and must be at most {maximum} characters.");
    }

    private static void CheckAmount(decimal amount, string label, decimal minimum, decimal maximum)
    {
        if (amount < minimum || amount > maximum)
            throw new ArgumentException($"{label} must be between {minimum:0.##} and {maximum:0.##}.");
    }
}
