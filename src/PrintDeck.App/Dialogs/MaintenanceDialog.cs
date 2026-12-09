using PrintDeck.Core.Workshop;
using PrintDeck.Services;

namespace PrintDeck.Dialogs;

internal static class MaintenanceDialog
{
    public static Task<bool> ShowAsync(MaintenanceTask? task = null)
    {
        var form = new WorkshopForm(task is null ? "Add a service reminder" : "Edit service reminder", "Save reminder");
        var name = form.Text("Task", task?.Name ?? "", 120);
        name.PlaceholderText = "e.g. Inspect belts";
        var interval = form.Number("Repeat every logged print hours", task?.IntervalHours ?? 50);
        var notes = form.Text("Instructions / reference", task?.Notes ?? "", 2000, multiline: true);
        form.Note("Choose an interval from your printer manufacturer's guidance. The suggested 50 hours is editable, not a service recommendation.");
        form.Note("New reminders start counting now. Only hours you record in the planner count, including failed prints. No printer lifetime counter is read.");
        return form.ShowAsync(() => WorkshopUi.Store.SaveMaintenance(new(
            task?.Id ?? Guid.NewGuid(), name.Text.Trim(), WorkshopForm.Value(interval), 0, Notes: notes.Text.Trim()), task));
    }
}
