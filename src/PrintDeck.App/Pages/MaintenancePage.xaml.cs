using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using PrintDeck.Dialogs;
using PrintDeck.Services;

namespace PrintDeck.Pages;

public sealed partial class MaintenancePage : Page
{
    private MaintenanceRow? Selected => TaskList.SelectedItem as MaintenanceRow;
    public MaintenancePage() => InitializeComponent();
    protected override void OnNavigatedTo(NavigationEventArgs e) => Reload();

    private void Reload()
    {
        var data = WorkshopUi.Read(Feedback);
        if (data is null) { TaskList.ItemsSource = null; Empty.Visibility = Visibility.Collapsed; Summary.Text = "Workshop data unavailable"; return; }
        var id = Selected?.Task.Id;
        var hours = data.LoggedHours;
        var rows = data.Maintenance.Select(t => new MaintenanceRow(t, hours)).OrderBy(r => r.Remaining).ToList();
        TaskList.ItemsSource = rows;
        TaskList.SelectedItem = rows.FirstOrDefault(r => r.Task.Id == id);
        Summary.Text = $"{data.LoggedHours:0.##} h logged / {data.DueCount} due / {rows.Count} reminders";
        Empty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) =>
        ServiceButton.IsEnabled = EditButton.IsEnabled = DeleteButton.IsEnabled = Selected is not null;
    private void OnRefresh(object sender, RoutedEventArgs e) => Reload();
    private async void OnAdd(object sender, RoutedEventArgs e)
    {
        if (await MaintenanceDialog.ShowAsync()) Reload();
    }

    private async void OnEdit(object sender, RoutedEventArgs e)
    {
        if (Selected is { } row && await MaintenanceDialog.ShowAsync(row.Task)) Reload();
    }

    private async void OnService(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } row || !await Ui.ConfirmAsync("Mark this task serviced?",
                $"{row.Name}: confirm you have performed this task. Its interval restarts at the current logged hours.", "Mark serviced")) return;
        if (WorkshopUi.Write(Feedback, () => WorkshopUi.Store.Service(row.Task.Id))) Reload();
    }

    private async void OnDelete(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } row || !await Ui.ConfirmAsync("Delete reminder?", $"Remove the reminder for {row.Name}?", "Delete", true)) return;
        if (WorkshopUi.Write(Feedback, () => WorkshopUi.Store.DeleteMaintenance(row.Task.Id))) Reload();
    }
}
