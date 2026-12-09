using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using PrintDeck.Controls;
using PrintDeck.Core.Commands;
using PrintDeck.Core.Mqtt;
using PrintDeck.Core.State;
using PrintDeck.Services;

namespace PrintDeck.Pages;

public sealed record FanRow(string Name, int Percent)
{
    public string Label => $"{Percent} %";
}

public sealed partial class DashboardPage : Page
{
    private static readonly TimeSpan ChartWindow = TimeSpan.FromMinutes(10);
    private readonly PrinterService _printer = PrinterService.Instance;
    private CancellationTokenSource? _camera;
    private PrinterSnapshot _snapshot = PrinterSnapshot.Empty;
    private bool _updating;
    private DateTimeOffset _lastChartDraw;
    private string _thumbKey = "";

    public DashboardPage()
    {
        InitializeComponent();
        SizeChanged += (_, e) => ApplyLayout(e.NewSize.Width);
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        _printer.State.Changed += OnState;
        _printer.LinkChanged += OnLink;
        _printer.HistoryChanged += OnHistory;
        Render(_printer.State.Current);
        RenderCharts();
        OnLink(_printer.Link);
        StartCamera();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        _printer.State.Changed -= OnState;
        _printer.LinkChanged -= OnLink;
        _printer.HistoryChanged -= OnHistory;
        _camera?.Cancel();
    }

    private void OnState(PrinterSnapshot s) => DispatcherQueue.TryEnqueue(() => Render(s));

    private void OnHistory()
    {
        if ((DateTimeOffset.Now - _lastChartDraw).TotalSeconds < 2) return;
        _lastChartDraw = DateTimeOffset.Now;
        DispatcherQueue.TryEnqueue(RenderCharts);
    }

    private void OnLink(MqttLinkStatus s) => DispatcherQueue.TryEnqueue(() =>
    {
        if (s.State is MqttLinkState.Connected or MqttLinkState.Connecting)
        {
            if (Feedback.Tag as string == "link") Feedback.IsOpen = false;
            if (s.State == MqttLinkState.Connected && _camera is null or { IsCancellationRequested: true }) StartCamera();
            return;
        }
        if (_printer.Connection is null)
        {
            ShowFeedback("Set up your printer", "Open Settings and enter the printer's IP address and access code.", InfoBarSeverity.Informational, "link");
            return;
        }
        ShowFeedback(s.State switch
        {
            MqttLinkState.Refused => "The printer refused the connection",
            MqttLinkState.AuthFailed => "The access code was rejected",
            _ => "Can't reach the printer",
        }, s.Message + " Diagnostics can check what is wrong.", InfoBarSeverity.Error, "link");
    });

    private void Render(PrinterSnapshot s)
    {
        _snapshot = s;
        _updating = true;
        try
        {
            var busy = s.IsBusy;
            JobTitle.Text = s.HasData
                ? busy || s.Job is JobState.Finished or JobState.Failed ? (string.IsNullOrEmpty(s.JobName) ? "Printing" : s.JobName) : "Ready to print"
                : "Your print workspace";
            JobSubtitle.Text = !s.HasData
                ? "Plan prints and manage your workshop while the printer is offline."
                : s.Job switch
                {
                    JobState.Running => s.Stage,
                    JobState.Paused => s.Stage,
                    JobState.Preparing => s.Stage,
                    JobState.Finished => "Finished. Take the print off the plate before starting the next one.",
                    JobState.Failed => "The last print failed.",
                    _ => $"{(string.IsNullOrEmpty(s.Model) ? "Printer" : s.Model)} is idle. Start a print from Files.",
                };

            PercentText.Text = s.HasData && (busy || s.Job == JobState.Finished) ? s.Percent.ToString() : "–";
            PercentSign.Visibility = PercentText.Text == "–" ? Visibility.Collapsed : Visibility.Visible;
            LayerText.Text = s.TotalLayers > 0 && (busy || s.Job == JobState.Finished)
                ? $"Layer {s.Layer:N0} of {s.TotalLayers:N0}" : "No print running";
            RemainText.Text = busy && s.RemainingMinutes > 0 ? $"{Ui.FormatDuration(TimeSpan.FromMinutes(s.RemainingMinutes))} left" : "";
            EtaText.Text = s.EstimatedFinish is { } eta
                ? $"Done around {eta:HH:mm}{(eta.Date != DateTimeOffset.Now.Date ? $" on {eta:dddd}" : "")}" : "";
            ErrorText.Text = string.IsNullOrEmpty(s.PrintErrorCode) ? "" : $"Printer error {s.PrintErrorCode}. See Health for details.";
            ErrorText.Visibility = string.IsNullOrEmpty(s.PrintErrorCode) ? Visibility.Collapsed : Visibility.Visible;

            var filament = Ui.FilamentAccent(s.ExternalSpool?.ColorHex, Ui.IsDark(this));
            Layers.Fill = Ui.Brush(filament);
            Layers.TotalLayers = busy || s.Job == JobState.Finished ? s.TotalLayers : 0;
            Layers.Layer = s.Layer;
            Layers.IsActive = s.Job == JobState.Running;

            PauseButton.IsEnabled = s.Job is JobState.Running or JobState.Paused;
            StopButton.IsEnabled = busy;
            PauseLabel.Text = s.Job == JobState.Paused ? "Resume" : "Pause";
            PauseGlyph.Glyph = s.Job == JobState.Paused ? "" : "";
            SpeedBox.IsEnabled = s.Job is JobState.Running or JobState.Paused;
            if (s.SpeedLevel is >= 1 and <= 4) SpeedBox.SelectedIndex = s.SpeedLevel - 1;

            NozzleNow.Text = s.HasData ? $"{s.Nozzle.Current:0}°" : "–";
            NozzleTarget.Text = s.Nozzle.IsHeating ? $"target {s.Nozzle.Target:0}°" : s.HasData ? "off" : "";
            BedNow.Text = s.HasData ? $"{s.Bed.Current:0}°" : "–";
            BedTarget.Text = s.Bed.IsHeating ? $"target {s.Bed.Target:0}°" : s.HasData ? "off" : "";

            FanList.ItemsSource = s.Fans.Select(f => new FanRow(f.Name, f.Percent)).ToList();
            LightSwitch.IsEnabled = s.HasChamberLight;
            LightSwitch.IsOn = s.ChamberLightOn;
            WifiText.Text = s.WifiDbm is { } dbm ? $"Wi-Fi {dbm} dBm, {(dbm >= -55 ? "strong" : dbm >= -67 ? "good" : dbm >= -75 ? "fair" : "weak")}" : "Wi-Fi";
            WifiGlyph.Glyph = s.WifiDbm switch { >= -55 => "", >= -67 => "", >= -75 => "", _ => "" };

            var spool = s.ExternalSpool;
            SpoolType.Text = spool is null || spool.IsEmpty ? "No filament set" : spool.Name ?? spool.Type;
            SpoolSlot.Text = spool is null || spool.IsEmpty ? "External spool" : $"{spool.Type} on the external spool";
            SpoolTemps.Text = spool?.NozzleMin is { } min && spool.NozzleMax is { } max ? $"Nozzle {min}–{max} °C" : "";
            SpoolColor.Fill = spool is null || spool.IsEmpty
                ? (Brush)Application.Current.Resources["ControlFillColorDisabledBrush"]
                : Ui.Brush(Ui.ParseColor(spool.ColorHex, Ui.Transparent));
            NozzleInfo.Text = string.IsNullOrEmpty(s.NozzleDiameter) ? "" : $"{s.NozzleDiameter} mm {s.NozzleType} nozzle";

            var thumbKey = busy || s.Job == JobState.Finished ? $"{s.JobName}|{s.GcodeFile}" : "";
            if (thumbKey != _thumbKey)
            {
                _thumbKey = thumbKey;
                PlateThumbFrame.Visibility = Visibility.Collapsed;
                if (thumbKey.Length > 1) _ = LoadThumbnailAsync(s, thumbKey);
            }
        }
        finally
        {
            _updating = false;
        }
    }

    private async Task LoadThumbnailAsync(PrinterSnapshot s, string key)
    {
        var bytes = await _printer.GetJobThumbnailAsync(s);
        if (key != _thumbKey || bytes is null) return;
        PlateThumb.Source = await Ui.ToBitmapAsync(bytes);
        PlateThumbFrame.Visibility = Visibility.Visible;
    }

    private void RenderCharts()
    {
        var since = DateTimeOffset.Now - ChartWindow;
        var samples = _printer.Samples.Where(x => x.At >= since).ToList();
        NozzleChart.SetPoints(samples.Select(x => new ChartPoint(x.At, x.Nozzle, x.NozzleTarget)).ToList());
        BedChart.SetPoints(samples.Select(x => new ChartPoint(x.At, x.Bed, x.BedTarget)).ToList());
    }

    private void StartCamera()
    {
        _camera?.Cancel();
        if (_printer.CreateCamera() is not { } camera)
        {
            CameraOverlay.Visibility = Visibility.Visible;
            CameraRing.IsActive = false;
            CameraMessage.Text = "Set up the printer in Settings to see the camera.";
            return;
        }
        var cts = _camera = new CancellationTokenSource();
        _ = RunCameraAsync(camera, cts.Token);
    }

    private async Task RunCameraAsync(Core.Camera.BambuCameraClient camera, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                CameraRing.IsActive = true;
                CameraMessage.Text = "Connecting to the camera…";
                await foreach (var frame in camera.StreamAsync(ct))
                {
                    var bitmap = await Ui.ToBitmapAsync(frame);
                    if (ct.IsCancellationRequested) return;
                    CameraImage.Source = bitmap;
                    CameraOverlay.Visibility = Visibility.Collapsed;
                    CameraStamp.Text = $"Camera, {DateTime.Now:HH:mm:ss}";
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                CameraOverlay.Visibility = Visibility.Visible;
                CameraRing.IsActive = false;
                CameraMessage.Text = $"Camera unavailable: {ex.Message} Retrying in 10 s. Only one app can watch the camera at a time.";
            }
            try { await Task.Delay(TimeSpan.FromSeconds(10), ct); } catch (OperationCanceledException) { return; }
        }
    }

    private void ApplyLayout(double width)
    {
        // Wide: camera and job side by side, four panels below. Medium: 2 × 2. Narrow: one column.
        var wide = width >= 1060;
        var narrow = width < 760;
        Place(CameraPanel, 2, 0, wide ? 2 : 4);
        Place(JobPanel, wide ? 2 : 3, wide ? 2 : 0, wide ? 2 : 4);
        if (wide)
        {
            Place(NozzlePanel, 3, 0, 1); Place(BedPanel, 3, 1, 1); Place(MachinePanel, 3, 2, 1); Place(SpoolPanel, 3, 3, 1);
        }
        else if (!narrow)
        {
            Place(NozzlePanel, 4, 0, 2); Place(BedPanel, 4, 2, 2); Place(MachinePanel, 5, 0, 2); Place(SpoolPanel, 5, 2, 2);
        }
        else
        {
            Place(NozzlePanel, 4, 0, 4); Place(BedPanel, 5, 0, 4); Place(MachinePanel, 6, 0, 4); Place(SpoolPanel, 7, 0, 4);
        }
        while (Layout.RowDefinitions.Count < 8) Layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        CameraPanel.Height = wide ? double.NaN : Math.Max(300, width * 9 / 16 * 0.8);
    }

    private static void Place(FrameworkElement e, int row, int col, int span)
    {
        Grid.SetRow(e, row);
        Grid.SetColumn(e, col);
        Grid.SetColumnSpan(e, span);
    }

    private void ShowFeedback(string title, string message, InfoBarSeverity severity, string tag = "cmd")
    {
        Feedback.Title = title;
        Feedback.Message = message;
        Feedback.Severity = severity;
        Feedback.Tag = tag;
        Feedback.IsOpen = true;
    }

    private async Task SendAsync(System.Text.Json.Nodes.JsonObject command, string description)
    {
        var reply = await _printer.SendAsync(command, description);
        ShowFeedback(description, reply.Describe(), reply.Succeeded ? InfoBarSeverity.Success : InfoBarSeverity.Warning);
    }

    private async void OnRefresh(object sender, RoutedEventArgs e)
    {
        await _printer.RefreshAsync();
        RenderCharts();
    }

    private async void OnPauseResume(object sender, RoutedEventArgs e)
    {
        if (_snapshot.Job == JobState.Paused)
        {
            if (await Ui.ConfirmAsync("Resume the print?", $"{_snapshot.JobName} continues from layer {_snapshot.Layer}.", "Resume"))
                await SendAsync(PrinterCommands.Resume(), "Resume print");
        }
        else if (await Ui.ConfirmAsync("Pause the print?", $"{_snapshot.JobName} pauses after the current move. You can resume it later.", "Pause"))
        {
            await SendAsync(PrinterCommands.Pause(), "Pause print");
        }
    }

    private async void OnStop(object sender, RoutedEventArgs e)
    {
        if (await Ui.ConfirmAsync("Stop the print?",
                $"{_snapshot.JobName} is cancelled at layer {_snapshot.Layer} of {_snapshot.TotalLayers}. A stopped print can't be resumed.",
                "Stop print", destructive: true))
            await SendAsync(PrinterCommands.Stop(), "Stop print");
    }

    private async void OnSpeedChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updating || SpeedBox.SelectedItem is not ComboBoxItem { Tag: string tag } item) return;
        var level = int.Parse(tag);
        if (level == _snapshot.SpeedLevel) return;
        await SendAsync(PrinterCommands.Speed(level), $"Set speed to {item.Content}");
    }

    private async void OnLightToggled(object sender, RoutedEventArgs e)
    {
        if (_updating || LightSwitch.IsOn == _snapshot.ChamberLightOn) return;
        await SendAsync(PrinterCommands.ChamberLight(LightSwitch.IsOn), LightSwitch.IsOn ? "Turn light on" : "Turn light off");
    }

    private async void OnApplyNozzle(object sender, RoutedEventArgs e)
    {
        NozzleFlyout.Hide();
        if (double.IsNaN(NozzleTargetBox.Value)) return;
        var t = (int)NozzleTargetBox.Value;
        if (_snapshot.IsBusy && !await Ui.ConfirmAsync("Change the nozzle temperature?",
                $"A print is running. Setting the nozzle to {t} °C overrides the sliced temperature.", "Set temperature")) return;
        await SendAsync(PrinterCommands.NozzleTarget(t), $"Set nozzle to {t} °C");
    }

    private async void OnApplyBed(object sender, RoutedEventArgs e)
    {
        BedFlyout.Hide();
        if (double.IsNaN(BedTargetBox.Value)) return;
        var t = (int)BedTargetBox.Value;
        if (_snapshot.IsBusy && !await Ui.ConfirmAsync("Change the bed temperature?",
                $"A print is running. Setting the bed to {t} °C overrides the sliced temperature.", "Set temperature")) return;
        await SendAsync(PrinterCommands.BedTarget(t), $"Set bed to {t} °C");
    }
}
