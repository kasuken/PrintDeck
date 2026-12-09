using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using PrintDeck.Core.Workshop;

namespace PrintDeck.Services;

public sealed record SpoolRow(FilamentSpool Spool, string Currency)
{
    public string Name => Spool.Name;
    public string Description => $"{Spool.Material} / {(string.IsNullOrWhiteSpace(Spool.Location) ? "No location" : Spool.Location)}";
    public string Weight => $"{Spool.RemainingGrams:0.#} g";
    public string Capacity => $"of {Spool.CapacityGrams:0.#} g";
    public string Stock => Spool.IsLow ? "Low stock" : "In stock";
    public string Price => $"{Spool.Price:0.00} {Currency} / spool";
    public double Percent => Spool.RemainingPercent;
    public Brush Color => Ui.Brush(Ui.ParseColor(Spool.ColorHex, Ui.Transparent));
    public Visibility WarningVisibility => Spool.IsLow ? Visibility.Visible : Visibility.Collapsed;
}

public sealed record PlanRow(PlannedPrint Print, string Position, string Detail, string Status, string Cost, bool NeedsAttention)
{
    public string Name => Print.Name;
    public Visibility WarningVisibility => NeedsAttention ? Visibility.Visible : Visibility.Collapsed;

    public static PlanRow Queued(QueueEntry entry, int index, string currency)
    {
        var print = entry.Print;
        var status = entry.Spool is null ? "Choose a spool"
            : !entry.HasEstimates ? "Add time and filament estimates"
            : !entry.MaterialMatches ? $"Material mismatch: needs {print.Material}"
            : !entry.HasEnough ? $"Short by {-entry.GramsAfter:0.#} g across the queue"
            : $"{entry.GramsAfter:0.#} g left after this and earlier plans";
        var detail = $"{print.Grams:0.#} g / {print.Hours:0.##} h / {entry.Spool?.Name ?? "No spool assigned"}";
        return new(print, (index + 1).ToString("00"), detail, status,
            entry.Cost is { } cost ? $"{cost.Total:0.00} {currency}" : "Cost unknown", !entry.Ready);
    }

    public static PlanRow History(PlannedPrint print) => new(print,
        print.Outcome == PrintOutcome.Completed ? "OK" : "!",
        $"{print.RecordedAt:dd MMM yyyy, HH:mm} / {print.UsedGrams:0.#} g / {print.ElapsedHours:0.##} h",
        $"{(print.Outcome == PrintOutcome.Completed ? "Completed" : "Failed / cancelled")} / {print.RecordedSpool}",
        print.RecordedCost is { } cost ? $"{cost:0.00} {print.RecordedCurrency}" : "Cost unknown",
        print.Outcome == PrintOutcome.Failed);
}

public sealed record MaintenanceRow(MaintenanceTask Task, decimal TotalHours)
{
    public string Name => Task.Name;
    public string Interval => $"Every {Task.IntervalHours:0.#} logged hours";
    public string LastService => Task.LastServicedAt is { } at ? $"Last serviced {at:dd MMM yyyy, HH:mm}" : "Not serviced since reminder was added";
    public decimal Remaining => Task.HoursUntilDue(TotalHours);
    public bool IsDue => Remaining <= 0;
    public string Due => Remaining < 0 ? $"{-Remaining:0.#} h overdue" : Remaining == 0 ? "Due now" : $"In {Remaining:0.#} h";
    public double Percent => Math.Clamp((double)((Task.IntervalHours - Remaining) / Task.IntervalHours * 100), 0, 100);
    public Visibility WarningVisibility => IsDue ? Visibility.Visible : Visibility.Collapsed;
}
