using System.Text.Json.Serialization;

namespace PrintDeck.Core.Workshop;

public sealed record FilamentSpool(
    Guid Id, string Name, string Material, string ColorHex, string Location,
    decimal CapacityGrams, decimal RemainingGrams, decimal Price, decimal LowStockGrams)
{
    [JsonIgnore] public bool IsLow => RemainingGrams <= LowStockGrams;
    [JsonIgnore] public double RemainingPercent => CapacityGrams > 0 ? (double)(RemainingGrams / CapacityGrams * 100) : 0;
}

public sealed record CostRates(string Currency = "USD", decimal ElectricityPerKwh = 0, decimal PrinterWatts = 0);

public enum PrintOutcome { Planned, Completed, Failed }

public sealed record PlannedPrint(
    Guid Id, string Name, Guid? SpoolId, string Material, decimal Grams, decimal Hours,
    string Notes = "", string Source = "", PrintOutcome Outcome = PrintOutcome.Planned,
    DateTimeOffset? RecordedAt = null, decimal? UsedGrams = null, decimal? ElapsedHours = null,
    decimal? RecordedCost = null, string RecordedCurrency = "", string RecordedSpool = "")
{
    public PlannedPrint PlanAgain(IReadOnlyList<FilamentSpool> spools)
    {
        if (Outcome == PrintOutcome.Planned) throw new InvalidOperationException("Select a recorded result to plan again.");
        return new(Guid.NewGuid(), Name, spools.Any(s => s.Id == SpoolId) ? SpoolId : null,
            Material, Grams, Hours, Notes, Source);
    }
}

public sealed record MaintenanceTask(
    Guid Id, string Name, decimal IntervalHours, decimal LastServiceHours,
    DateTimeOffset? LastServicedAt = null, string Notes = "")
{
    public decimal HoursUntilDue(decimal totalHours) => IntervalHours - (totalHours - LastServiceHours);
}

public sealed record WorkshopData
{
    [JsonRequired] public int Version { get; init; } = 1;
    [JsonRequired] public IReadOnlyList<FilamentSpool> Spools { get; init; } = [];
    [JsonRequired] public IReadOnlyList<PlannedPrint> Prints { get; init; } = [];
    [JsonRequired] public IReadOnlyList<MaintenanceTask> Maintenance { get; init; } = [];
    [JsonRequired] public CostRates Rates { get; init; } = new();

    [JsonIgnore] public decimal LoggedHours => Prints.Sum(p => p.ElapsedHours ?? 0);
    [JsonIgnore] public int DueCount => Maintenance.Count(t => t.HoursUntilDue(LoggedHours) <= 0);
}

public sealed record PrintEstimate(decimal MaterialCost, decimal EnergyCost)
{
    public decimal Total => MaterialCost + EnergyCost;

    public static PrintEstimate Calculate(FilamentSpool spool, decimal grams, decimal hours, CostRates rates) =>
        new(grams / spool.CapacityGrams * spool.Price, hours * rates.PrinterWatts / 1000 * rates.ElectricityPerKwh);
}

public sealed record QueueEntry(PlannedPrint Print, FilamentSpool? Spool, decimal? GramsAfter, PrintEstimate? Cost)
{
    public bool MaterialMatches => Spool is not null &&
        (string.IsNullOrWhiteSpace(Print.Material) || string.Equals(Print.Material, Spool.Material, StringComparison.OrdinalIgnoreCase));
    public bool HasEnough => GramsAfter is >= 0;
    public bool HasEstimates => Print.Grams > 0 && Print.Hours > 0;
    public bool Ready => MaterialMatches && HasEnough && HasEstimates;

    public static IReadOnlyList<QueueEntry> Build(WorkshopData data)
    {
        var reserved = new Dictionary<Guid, decimal>();
        var spools = data.Spools.ToDictionary(s => s.Id);
        var result = new List<QueueEntry>();
        foreach (var print in data.Prints.Where(p => p.Outcome == PrintOutcome.Planned))
        {
            var spool = print.SpoolId is { } id ? spools.GetValueOrDefault(id) : null;
            decimal? after = null;
            PrintEstimate? cost = null;
            if (spool is not null)
            {
                reserved[spool.Id] = reserved.GetValueOrDefault(spool.Id) + print.Grams;
                after = spool.RemainingGrams - reserved[spool.Id];
                if (print.Grams > 0 && print.Hours > 0)
                    cost = PrintEstimate.Calculate(spool, print.Grams, print.Hours, data.Rates);
            }
            result.Add(new(print, spool, after, cost));
        }
        return result;
    }
}
