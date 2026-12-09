using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using PrintDeck.Core.State;
using PrintDeck.Services;
using Windows.ApplicationModel.DataTransfer;

namespace PrintDeck.Pages;

public sealed record AlertRow(string Title, string Detail, string Code, string Glyph, Brush Brush);

public sealed record FactRow(string Label, string Value);

public sealed partial class HealthPage : Page
{
    private readonly PrinterService _printer = PrinterService.Instance;
    private DateTimeOffset _lastRaw;

    public HealthPage() => InitializeComponent();

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        _printer.State.Changed += OnState;
        Render(_printer.State.Current, force: true);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e) => _printer.State.Changed -= OnState;

    private void OnState(PrinterSnapshot s) => DispatcherQueue.TryEnqueue(() => Render(s, force: false));

    private void Render(PrinterSnapshot s, bool force)
    {
        var alerts = new List<AlertRow>();
        if (!string.IsNullOrEmpty(s.PrintErrorCode))
            alerts.Add(new AlertRow($"Print error {s.PrintErrorCode}", "Reported by the printer for the current or last job.",
                s.PrintErrorCode, "", Res("SystemFillColorCriticalBrush")));
        foreach (var a in s.Alerts)
        {
            var critical = a.Severity is "Fatal" or "Serious";
            alerts.Add(new AlertRow($"HMS {a.FullCode}", $"{a.Severity} alert from the {a.Module.ToLowerInvariant()}.",
                a.FullCode, critical ? "" : "", Res(critical ? "SystemFillColorCriticalBrush" : "SystemFillColorCautionBrush")));
        }
        AlertList.ItemsSource = alerts;
        NoAlerts.Visibility = alerts.Count == 0 && s.Telemetry.HasHealthReport ? Visibility.Visible : Visibility.Collapsed;
        AwaitingAlerts.Visibility = alerts.Count == 0 && !s.Telemetry.HasHealthReport ? Visibility.Visible : Visibility.Collapsed;

        var conn = _printer.Connection;
        var facts = new List<FactRow>
        {
            new("Model", Or(s.Model)),
            new("Serial number", Or(conn?.Serial)),
            new("IP address", Or(conn?.Host)),
            new("Firmware", Or(s.FirmwareVersion)),
        };
        facts.AddRange(s.Firmware.Where(m => m.Name != "ota").Select(m => new FactRow($"Module {m.Name}", $"{m.Software} ({m.Hardware})")));
        facts.Add(new("Nozzle", string.IsNullOrEmpty(s.NozzleDiameter) ? "–" : $"{s.NozzleDiameter} mm, {s.NozzleType}"));
        facts.Add(new("SD card", s.Telemetry.SdCardPresent switch { true => "Inserted", false => "Not inserted", _ => "Not reported" }));
        facts.Add(new("Camera", $"{TelemetryPresentation.Value(s.CameraResolution)}, recording {TelemetryPresentation.OnOff(s.Telemetry.CameraRecording)}, timelapse {TelemetryPresentation.OnOff(s.Telemetry.CameraTimelapse)}"));
        facts.Add(new("Wi-Fi", s.WifiDbm is { } dbm ? $"{dbm} dBm" : "–"));
        facts.Add(new("State", s.HasData ? $"{s.RawState} ({s.Stage})" : "–"));
        facts.Add(new("Last full report", s.LastFullReportAt is { } t ? t.ToString("HH:mm:ss") : "–"));
        FactList.ItemsSource = facts;

        Summary.Text = alerts.Count switch
        {
            0 when s.Telemetry.HasHealthReport => "No reported alerts. Explore device details and every field below.",
            0 => "Waiting for an explicit health report. Missing fields are not an all-clear.",
            1 => "1 active alert.",
            _ => $"{alerts.Count} active alerts.",
        };

        if (FreezeToggle.IsChecked != true && (force || (DateTimeOffset.Now - _lastRaw).TotalSeconds >= 3))
        {
            _lastRaw = DateTimeOffset.Now;
            var raw = _printer.State.RawJson();
            if (RawBox.Text != raw) RawBox.Text = raw;
            ReportFields.Update(raw);
            RawMeta.Text = $"{_printer.State.MessageCount:N0} messages received, last at {_printer.State.LastMessageAt:HH:mm:ss}";
        }
    }

    private static Brush Res(string key) => (Brush)Application.Current.Resources[key];

    private static string Or(string? v) => string.IsNullOrEmpty(v) ? "–" : v;

    private void OnCopyCode(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is string code) Copy(code);
    }

    private void OnCopyRaw(object sender, RoutedEventArgs e) => Copy(RawBox.Text);

    private static void Copy(string text)
    {
        var package = new DataPackage();
        package.SetText(text);
        Clipboard.SetContent(package);
    }
}
