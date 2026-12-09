using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using PrintDeck.Core.Workshop;
using PrintDeck.Dialogs;
using PrintDeck.Services;

namespace PrintDeck.Pages;

public sealed partial class FilamentPage : Page
{
    private WorkshopData? _data;
    private IReadOnlyList<SpoolRow> _rows = [];
    private SpoolRow? Selected => SpoolList.SelectedItem as SpoolRow;

    public FilamentPage() => InitializeComponent();
    protected override void OnNavigatedTo(NavigationEventArgs e) => Reload();

    private void Reload()
    {
        _data = WorkshopUi.Read(Feedback);
        _rows = _data is { } data ? data.Spools.OrderBy(s => s.Name).Select(s => new SpoolRow(s, data.Rates.Currency)).ToArray() : [];
        Summary.Text = _data is { } current
            ? $"{current.Spools.Count} spools / {current.Spools.Sum(s => s.RemainingGrams) / 1000:0.##} kg remaining / {current.Spools.Count(s => s.IsLow)} low"
            : "Workshop data unavailable";
        Render();
    }

    private void Render()
    {
        if (_data is null) { SpoolList.ItemsSource = null; Empty.Visibility = Visibility.Collapsed; return; }
        var selected = Selected?.Spool.Id;
        var term = Search.Text.Trim();
        var rows = _rows
            .Where(r => (!LowOnly.IsChecked.GetValueOrDefault() || r.Spool.IsLow) &&
                $"{r.Name} {r.Spool.Material} {r.Spool.Location}".Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();
        SpoolList.ItemsSource = rows;
        SpoolList.SelectedItem = rows.FirstOrDefault(r => r.Spool.Id == selected);
        Empty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyTitle.Text = _data.Spools.Count == 0 ? "Your shelf starts here" : "No matching spools";
        EmptyHint.Text = _data.Spools.Count == 0 ? "Add your first spool with its remaining weight. The planner will flag when there is not enough for the queue."
            : "Try another search or turn off the low-stock filter.";
    }

    private void OnFilterChanged(object sender, TextChangedEventArgs e) { if (_data is not null) Render(); }
    private void OnLowChanged(object sender, RoutedEventArgs e) { if (_data is not null) Render(); }
    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) =>
        EditButton.IsEnabled = DeleteButton.IsEnabled = Selected is not null;
    private void OnRefresh(object sender, RoutedEventArgs e) => Reload();

    private async void OnAdd(object sender, RoutedEventArgs e)
    {
        if (WorkshopUi.Read(Feedback) is { } data && await SpoolDialog.ShowAsync(data.Rates)) Reload();
    }

    private async void OnEdit(object sender, RoutedEventArgs e)
    {
        if (Selected is { } row && _data is { } data && await SpoolDialog.ShowAsync(data.Rates, row.Spool)) Reload();
    }

    private async void OnDelete(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } row || !await Ui.ConfirmAsync("Delete spool?", $"Remove {row.Name}? Recorded print history is kept.", "Delete", true)) return;
        if (WorkshopUi.Write(Feedback, () => WorkshopUi.Store.DeleteSpool(row.Spool.Id))) Reload();
    }
}
