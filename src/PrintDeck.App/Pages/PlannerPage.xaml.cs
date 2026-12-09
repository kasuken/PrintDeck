using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using PrintDeck.Core.Workshop;
using PrintDeck.Dialogs;
using PrintDeck.Services;

namespace PrintDeck.Pages;

public sealed partial class PlannerPage : Page
{
    private WorkshopData? _data;
    private IReadOnlyList<QueueEntry> _queue = [];
    private IReadOnlyList<PlanRow> _queueRows = [];
    private IReadOnlyList<PlanRow> _historyRows = [];
    private string _queueSummary = "";
    private string _historySummary = "";
    private PlanRow? Selected => PrintList.SelectedItem as PlanRow;
    private bool History => ViewBox.SelectedIndex == 1;

    public PlannerPage() => InitializeComponent();
    protected override void OnNavigatedTo(NavigationEventArgs e) => Reload();

    private void Reload()
    {
        _data = WorkshopUi.Read(Feedback);
        _queue = _data is null ? [] : QueueEntry.Build(_data);
        _queueRows = _data is { } workshop
            ? _queue.Select((p, i) => PlanRow.Queued(p, i, workshop.Rates.Currency)).ToArray() : [];
        _historyRows = _data?.Prints.Where(p => p.Outcome != PrintOutcome.Planned)
            .OrderByDescending(p => p.RecordedAt).Select(PlanRow.History).ToArray() ?? [];
        if (_data is { } data)
        {
            _queueSummary = $"{_queue.Count} planned / {_queue.Sum(p => p.Print.Hours):0.##} h / {_queue.Count(p => !p.Ready)} flagged";
            _historySummary = $"{data.Prints.Count(p => p.Outcome == PrintOutcome.Completed)} completed / {data.Prints.Count(p => p.Outcome == PrintOutcome.Failed)} failed / {data.LoggedHours:0.##} h logged";
            RatesText.Text = $"{data.Rates.Currency} / " + (data.Rates.ElectricityPerKwh == 0 || data.Rates.PrinterWatts == 0
                ? "Electricity excluded. Set your rates to include it."
                : $"{data.Rates.ElectricityPerKwh:0.####} per kWh at {data.Rates.PrinterWatts:0.#} W average");
        }
        Render();
    }

    private void Render()
    {
        if (_data is null)
        {
            PrintList.ItemsSource = null;
            Empty.Visibility = Visibility.Collapsed;
            Summary.Text = "Workshop data unavailable";
            RatesText.Text = "Restore a valid backup or repair the data file.";
            return;
        }
        var selected = Selected?.Print.Id;
        var term = Search.Text.Trim();
        var rows = (History ? _historyRows : _queueRows)
            .Where(r => $"{r.Name} {r.Print.Notes} {r.Status}".Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();
        PrintList.ItemsSource = rows;
        PrintList.SelectedItem = rows.FirstOrDefault(r => r.Print.Id == selected);
        Summary.Text = History ? _historySummary : _queueSummary;
        Empty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyTitle.Text = term.Length > 0 ? "No matching prints" : History ? "Keep a record of every attempt" : "What will you make next?";
        EmptyHint.Text = term.Length > 0 ? "Try another search."
            : History ? "Select a queued print and record its result. Actual usage, cost and notes will appear here."
            : "Plan a print here, or add a sliced plate from Files. Your queue stays on this PC, even when the printer is offline.";
        QueueActions.Visibility = History ? Visibility.Collapsed : Visibility.Visible;
        RepeatButton.Visibility = History ? Visibility.Visible : Visibility.Collapsed;
        UpdateSelection();
    }

    private void UpdateSelection()
    {
        var print = Selected?.Print;
        var planned = print?.Outcome == PrintOutcome.Planned;
        ResultButton.IsEnabled = EditButton.IsEnabled = RemoveButton.IsEnabled = planned;
        RepeatButton.IsEnabled = print is not null && !planned;
        var index = -1;
        for (var i = 0; i < _queue.Count; i++)
            if (_queue[i].Print.Id == print?.Id) { index = i; break; }
        UpButton.IsEnabled = planned && index > 0;
        DownButton.IsEnabled = planned && index >= 0 && index < _queue.Count - 1;
        Details.Text = print is null ? "" : string.Join("\n", new[] { print.Source, print.Notes }.Where(s => !string.IsNullOrWhiteSpace(s)));
        Details.Visibility = string.IsNullOrEmpty(Details.Text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnViewChanged(object sender, SelectionChangedEventArgs e) { if (_data is not null) Render(); }
    private void OnSearchChanged(object sender, TextChangedEventArgs e) { if (_data is not null) Render(); }
    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateSelection();
    private void OnRefresh(object sender, RoutedEventArgs e) => Reload();
    private async void OnExport(object sender, RoutedEventArgs e) => await WorkshopUi.ExportAsync(Feedback);
    private async void OnRestore(object sender, RoutedEventArgs e)
    {
        if (await WorkshopUi.RestoreAsync(Feedback)) Reload();
    }

    private async void OnRepeat(object sender, RoutedEventArgs e)
    {
        if (Selected is { } row && WorkshopUi.Read(Feedback) is { } data &&
            await PrintPlanDialog.ShowAsync(data, row.Print.PlanAgain(data.Spools), isNew: true)) Reload();
    }

    private async void OnAdd(object sender, RoutedEventArgs e)
    {
        if (WorkshopUi.Read(Feedback) is { } data && await PrintPlanDialog.ShowAsync(data)) Reload();
    }

    private async void OnEdit(object sender, RoutedEventArgs e)
    {
        if (Selected is { } row && WorkshopUi.Read(Feedback) is { } data && await PrintPlanDialog.ShowAsync(data, row.Print)) Reload();
    }

    private async void OnResult(object sender, RoutedEventArgs e)
    {
        if (Selected is { } row && await PrintResultDialog.ShowAsync(row.Print)) Reload();
    }

    private async void OnRates(object sender, RoutedEventArgs e)
    {
        if (WorkshopUi.Read(Feedback) is { } data && await CostRatesDialog.ShowAsync(data.Rates)) Reload();
    }

    private void OnUp(object sender, RoutedEventArgs e) => Move(-1);
    private void OnDown(object sender, RoutedEventArgs e) => Move(1);
    private void Move(int direction)
    {
        if (Selected is { } row && WorkshopUi.Write(Feedback, () => WorkshopUi.Store.MovePrint(row.Print.Id, direction))) Reload();
    }

    private async void OnRemove(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } row || !await Ui.ConfirmAsync("Remove this plan?", $"{row.Name} will be removed from the queue. No filament is deducted.", "Remove", true)) return;
        if (WorkshopUi.Write(Feedback, () => WorkshopUi.Store.DeletePrint(row.Print.Id))) Reload();
    }
}
