using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PrintDeck.Core.State;
using PrintDeck.Services;

namespace PrintDeck.Controls;

public sealed partial class PrinterDetailsPanel : UserControl
{
    public PrinterDetailsPanel()
    {
        InitializeComponent();
        SizeChanged += (_, e) =>
        {
            var narrow = e.NewSize.Width < 850;
            Place(JobSection, 0, 0, narrow);
            Place(CameraSection, narrow ? 1 : 0, narrow ? 0 : 1, narrow);
            Place(DeviceSection, narrow ? 2 : 0, narrow ? 0 : 2, narrow);
        };
    }

    public void Render(PrinterSnapshot s)
    {
        var t = s.Telemetry;
        Summary.Text = s.HasData
            ? $"{(t.Plate is { } plate ? $"Plate {plate}" : "Plate not reported")} / {TelemetryPresentation.Humanize(t.BedType)} / {TelemetryPresentation.Value(s.CameraResolution)} camera"
            : "Waiting for a printer report";
        var job = new List<TelemetryFact>
        {
            new("Source", TelemetryPresentation.Humanize(t.PrintType)),
            new("File preparation", t.PreparationPercent is { } percent ? $"{percent}%" : TelemetryPresentation.Unknown),
            new("Speed multiplier", s.SpeedPercent > 0 ? $"{s.SpeedPercent}%" : TelemetryPresentation.Unknown),
            new("AMS selected", TelemetryPresentation.OnOff(t.UseAms)),
        };
        job.AddRange(t.Options.Select(o => new TelemetryFact(o.Name, TelemetryPresentation.OnOff(o.Enabled))));
        TelemetryPresentation.SetFacts(JobFacts, job);
        Stages.Text = t.StageSequence.Count == 0 ? TelemetryPresentation.Unknown
            : string.Join("\n", t.StageSequence.Select((code, index) => $"{index + 1}. {StageNames.DescribeCode(code)}"));
        TelemetryPresentation.SetFacts(CameraFacts,
        [
            new("Wi-Fi", TelemetryPresentation.Wifi(s)),
            new("Resolution", TelemetryPresentation.Value(s.CameraResolution)),
            new("Recording", TelemetryPresentation.OnOff(t.CameraRecording)),
            new("Camera timelapse", TelemetryPresentation.OnOff(t.CameraTimelapse)),
            new("Remote camera service", TelemetryPresentation.OnOff(t.RemoteCameraService)),
            new("SD card", t.SdCardPresent switch { true => "Inserted", false => "Not inserted", _ => TelemetryPresentation.Unknown }),
            new("Last message", s.LastMessageAt?.ToString("HH:mm:ss") ?? TelemetryPresentation.Unknown),
            new("Last full report", s.LastFullReportAt?.ToString("HH:mm:ss") ?? TelemetryPresentation.Unknown),
        ]);
        TelemetryPresentation.SetFacts(DeviceFacts,
        [
            new("Model", TelemetryPresentation.Value(s.Model)),
            new("Firmware", TelemetryPresentation.Value(s.FirmwareVersion)),
            new("Update state", TelemetryPresentation.Humanize(t.UpgradeStatus) + (t.UpgradePercent is { } progress ? $" / {progress}%" : "")),
            new("Update required", t.UpgradeRequired switch { true => "Yes", false => "No", _ => TelemetryPresentation.Unknown }),
            new("Update message", string.IsNullOrEmpty(t.UpgradeMessage) ? "None reported" : t.UpgradeMessage),
            new("Transfer", TelemetryPresentation.Humanize(t.UploadStatus) + (t.UploadPercent is { } upload ? $" / {upload}%" : "")),
            new("Transfer message", string.IsNullOrEmpty(t.UploadMessage) ? "None reported" : t.UploadMessage),
            new("Chamber field", s.Chamber is { } chamber ? $"{chamber:0.#} °C (model-dependent)" : TelemetryPresentation.Unknown),
            new("Job / profile K", $"{t.FlowK?.ToString("0.0000") ?? "?"} / {s.ActiveSpool?.FlowK?.ToString("0.0000") ?? "?"}"),
            new("AMS / RFID codes", $"{t.AmsStatus?.ToString() ?? "?"} / {t.RfidStatus?.ToString() ?? "?"}"),
            new("Printer queue", t.PrinterQueueTotal is { } count ? $"{count} reported (not workshop plans)" : TelemetryPresentation.Unknown),
            new("Printer time counter", t.PrinterTimeCounter is { } time ? $"{time} (raw; units not assumed)" : TelemetryPresentation.Unknown),
        ]);
    }

    private static void Place(FrameworkElement element, int row, int column, bool narrow)
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        Grid.SetColumnSpan(element, narrow ? 3 : 1);
    }

    private void OnExplore(object sender, RoutedEventArgs e) => (Ui.MainWindow as MainWindow)?.Navigate("health");
}
