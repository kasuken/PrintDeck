using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PrintDeck.Core.Workshop;
using PrintDeck.Services;

namespace PrintDeck.Dialogs;

internal static class PrintResultDialog
{
    public static Task<bool> ShowAsync(PlannedPrint print)
    {
        var form = new WorkshopForm("Record print result", "Record result");
        form.Note($"Record the actual result for {print.Name}. This does not stop or change the printer.");
        var outcome = new ComboBox
        {
            Header = "Result", ItemsSource = new[] { "Completed", "Failed / cancelled" },
            SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch
        };
        form.Fields.Children.Add(outcome);
        var grams = form.Number("Actual filament used, including waste (g)", print.Grams);
        var hours = form.Number("Actual print time (hours)", print.Hours);
        var notes = form.Text("Notes / what worked", print.Notes, 2000, multiline: true);
        form.Note(print.SpoolId is null
            ? "No spool assigned: usage and time are recorded, but no inventory is deducted and cost stays unknown."
            : "This deducts the actual weight from the assigned spool once, saves the cost, and advances maintenance counters. Failed prints consume filament too.");
        form.Note("Review actual usage before saving. Recorded results cannot be edited.");
        return form.ShowAsync(() => WorkshopUi.Store.RecordResult(print.Id,
            outcome.SelectedIndex == 0 ? PrintOutcome.Completed : PrintOutcome.Failed,
            WorkshopForm.Value(grams), WorkshopForm.Value(hours), notes.Text.Trim(), print));
    }
}
