using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PrintDeck.Core.Workshop;
using PrintDeck.Services;

namespace PrintDeck.Controls;

public sealed partial class WorkshopStrip : UserControl
{
    public WorkshopStrip()
    {
        InitializeComponent();
        Loaded += (_, _) => Refresh();
        SizeChanged += (_, e) =>
        {
            var narrow = e.NewSize.Width < 620;
            Grid.SetRow(StockButton, narrow ? 1 : 0);
            Grid.SetRow(ServiceButton, narrow ? 2 : 0);
            Grid.SetColumn(StockButton, narrow ? 0 : 1);
            Grid.SetColumn(ServiceButton, narrow ? 0 : 2);
            Grid.SetColumnSpan(QueueButton, narrow ? 3 : 1);
            Grid.SetColumnSpan(StockButton, narrow ? 3 : 1);
            Grid.SetColumnSpan(ServiceButton, narrow ? 3 : 1);
        };
    }

    private void Refresh()
    {
        if (WorkshopUi.Read(Feedback) is not { } data) return;
        var queue = QueueEntry.Build(data);
        QueueText.Text = queue.Count == 0 ? "Print planner" : $"{queue.Count} prints planned";
        QueueHint.Text = queue.Count == 0 ? "Plan your next print" : $"Next: {queue[0].Print.Name}";
        StockText.Text = data.Spools.Count == 0 ? "Filament library" : $"{data.Spools.Sum(s => s.RemainingGrams) / 1000:0.##} kg on the shelf";
        StockHint.Text = data.Spools.Count == 0 ? "Add your first spool" : $"{data.Spools.Count} spools / {data.Spools.Count(s => s.IsLow)} low";
        ServiceText.Text = data.DueCount > 0 ? $"{data.DueCount} service reminder{(data.DueCount == 1 ? "" : "s")} due" : "Maintenance";
        ServiceHint.Text = data.Maintenance.Count == 0 ? "Set a service reminder" : $"{data.LoggedHours:0.##} h logged / {data.Maintenance.Count} reminders";
    }

    private void OnNavigate(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && Ui.MainWindow is MainWindow window) window.Navigate(tag);
    }
}
