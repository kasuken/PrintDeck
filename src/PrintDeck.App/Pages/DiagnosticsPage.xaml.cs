using System.Collections.ObjectModel;
using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using PrintDeck.Core.Diagnostics;
using PrintDeck.Services;
using Windows.ApplicationModel.DataTransfer;

namespace PrintDeck.Pages;

public sealed class CheckRow
{
    public CheckRow(DiagnosticResult result) => Result = result;

    public DiagnosticResult Result { get; }

    public string Glyph => Result.Outcome switch
    {
        CheckOutcome.Pass => "",
        CheckOutcome.Warning => "",
        CheckOutcome.Fail => "",
        _ => "",
    };

    public Brush Brush => (Brush)Application.Current.Resources[Result.Outcome switch
    {
        CheckOutcome.Pass => "SystemFillColorSuccessBrush",
        CheckOutcome.Warning => "SystemFillColorCautionBrush",
        CheckOutcome.Fail => "SystemFillColorCriticalBrush",
        _ => "SystemFillColorNeutralBrush",
    }];

    public Visibility HintVisibility => string.IsNullOrEmpty(Result.Hint) ? Visibility.Collapsed : Visibility.Visible;
}

public sealed partial class DiagnosticsPage : Page
{
    private readonly PrinterService _printer = PrinterService.Instance;
    private readonly ObservableCollection<CheckRow> _rows = [];
    private readonly ObservableCollection<LogEntry> _log = [];
    private CancellationTokenSource? _run;

    public DiagnosticsPage()
    {
        InitializeComponent();
        Results.ItemsSource = _rows;
        LogList.ItemsSource = _log;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        _log.Clear();
        foreach (var entry in _printer.Log.Reverse()) _log.Add(entry);
        _printer.LogAdded += OnLog;
        RunButton.IsEnabled = _printer.Connection is not null;
        if (_printer.Connection is null) RunLabel.Text = "Set up the printer first";
        if (App.SnapshotFolder is not null && _printer.Connection is not null) OnRun(this, new RoutedEventArgs());
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        _printer.LogAdded -= OnLog;
        _run?.Cancel();
    }

    private void OnLog(LogEntry entry) => DispatcherQueue.TryEnqueue(() =>
    {
        _log.Insert(0, entry);
        while (_log.Count > 300) _log.RemoveAt(_log.Count - 1);
    });

    private async void OnRun(object sender, RoutedEventArgs e)
    {
        if (_printer.Connection is not { } conn) return;
        _run?.Cancel();
        var cts = _run = new CancellationTokenSource();
        _rows.Clear();
        Intro.Visibility = Visibility.Collapsed;
        RunButton.IsEnabled = false;
        CopyButton.IsEnabled = false;
        RunLabel.Text = "Checking…";
        _printer.AddLog("info", "Running diagnostics");
        try
        {
            await foreach (var r in PrinterDiagnostics.RunAllAsync(conn, cts.Token))
                _rows.Add(new CheckRow(r));
            _rows.Add(new CheckRow(_printer.DescribeStudioHelper()));
            if (App.SnapshotFolder is not null) { ResultsScroll.UpdateLayout(); ResultsScroll.ChangeView(null, ResultsScroll.ScrollableHeight, null, true); }
            var fails = _rows.Count(r => r.Result.Outcome == CheckOutcome.Fail);
            var warns = _rows.Count(r => r.Result.Outcome == CheckOutcome.Warning);
            _printer.AddLog(fails > 0 ? "warn" : "ok", $"Diagnostics finished: {fails} failed, {warns} warnings");
        }
        catch (OperationCanceledException) { }
        finally
        {
            RunButton.IsEnabled = true;
            CopyButton.IsEnabled = _rows.Count > 0;
            RunLabel.Text = "Run again";
        }
    }

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        // The report never contains the access code, so it is safe to paste into a forum post.
        var sb = new StringBuilder();
        sb.AppendLine($"PrintDeck diagnostics, {DateTime.Now:yyyy-MM-dd HH:mm}");
        sb.AppendLine($"Printer {_printer.Connection?.Serial} at {_printer.Connection?.Host}, firmware {_printer.State.Current.FirmwareVersion}");
        sb.AppendLine();
        foreach (var r in _rows.Select(x => x.Result))
        {
            sb.AppendLine($"[{r.Outcome}] {r.Title}: {r.Detail}");
            if (!string.IsNullOrEmpty(r.Hint)) sb.AppendLine($"    Hint: {r.Hint}");
        }
        sb.AppendLine();
        sb.AppendLine("Connection log:");
        foreach (var l in _log.Reverse()) sb.AppendLine($"{l.Time} {l.Message}");
        var package = new DataPackage();
        package.SetText(sb.ToString());
        Clipboard.SetContent(package);
    }
}
