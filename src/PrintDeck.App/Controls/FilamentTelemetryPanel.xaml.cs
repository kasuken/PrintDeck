using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PrintDeck.Core.State;
using PrintDeck.Services;

namespace PrintDeck.Controls;

public sealed partial class FilamentTelemetryPanel : UserControl
{
    public FilamentTelemetryPanel() => InitializeComponent();

    public void Render(PrinterSnapshot s)
    {
        var spool = s.ActiveSpool;
        Material.Text = spool is { IsEmpty: false } ? spool.Type : "Not reported";
        Feed.Text = TelemetryPresentation.Feed(s);
        SpoolColor.Fill = Ui.Brush(Ui.ParseColor(spool?.ColorHex, Ui.Transparent));
        TelemetryPresentation.SetFacts(Facts,
        [
            new("Filament sensor", s.Telemetry.FilamentDetected switch { true => "Detected", false => "Not detected", _ => TelemetryPresentation.Unknown }),
            new("Remaining", spool?.RemainPercent is { } remain ? $"{remain}% reported" : TelemetryPresentation.Unknown),
            new("Profile range", spool?.NozzleMin is { } min && spool.NozzleMax is { } max ? $"{min}-{max} °C" : TelemetryPresentation.Unknown),
            new("Nozzle", string.IsNullOrEmpty(s.NozzleDiameter) ? TelemetryPresentation.Unknown : $"{s.NozzleDiameter} mm / {s.NozzleType}"),
        ]);
        AmsSummary.Text = s.Telemetry.AmsUnitCount switch
        {
            0 => "No AMS units reported",
            { } count => $"{count} AMS unit(s) / {s.AmsSpools.Count} reported slots",
            _ => "AMS connection not reported",
        };
        AmsDetails.Visibility = s.AmsSpools.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        TelemetryPresentation.SetFacts(Slots, s.AmsSpools.Select(slot =>
            new TelemetryFact(slot.Slot + (slot == spool ? " / active" : ""),
                $"{TelemetryPresentation.Value(slot.Type)} / {slot.ColorHex}" +
                (slot.RemainPercent is { } percent ? $" / {percent}% reported" : ""))).ToArray());
    }
}
