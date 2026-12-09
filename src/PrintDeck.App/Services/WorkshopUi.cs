using Microsoft.UI.Xaml.Controls;
using PrintDeck.Core.Workshop;
using System.Text.Json;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace PrintDeck.Services;

public static class WorkshopUi
{
    public static WorkshopStore Store { get; } = new(SettingsStore.Folder);

    public static bool IsDataError(Exception ex) =>
        ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidOperationException or OverflowException;

    public static WorkshopData? Read(InfoBar feedback)
    {
        try { return Store.Read(); }
        catch (Exception ex) when (IsDataError(ex))
        {
            Error(feedback, ex);
            return null;
        }
    }

    public static bool Write(InfoBar feedback, Action action)
    {
        try
        {
            action();
            feedback.IsOpen = false;
            return true;
        }
        catch (Exception ex) when (IsDataError(ex))
        {
            Error(feedback, ex);
            return false;
        }
    }

    public static void Error(InfoBar feedback, Exception ex)
    {
        feedback.Title = "Workshop data could not be saved or loaded";
        feedback.Message = $"{ex.Message} Your last saved data is unchanged. Data folder: {SettingsStore.Folder}";
        feedback.Severity = InfoBarSeverity.Error;
        feedback.IsOpen = true;
        PrinterService.Instance.AddLog("warn", $"Workshop: {ex.Message}");
    }

    public static async Task ExportAsync(InfoBar feedback)
    {
        var picker = new FileSavePicker { SuggestedFileName = $"PrintDeck-workshop-{DateTime.Now:yyyy-MM-dd}" };
        picker.FileTypeChoices.Add("Workshop backup", [".json"]);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(Ui.MainWindow));
        var file = await picker.PickSaveFileAsync();
        if (file is null) return;
        try
        {
            await FileIO.WriteTextAsync(file, Store.ExportJson());
            feedback.Title = "Workshop exported";
            feedback.Message = "Spools, queue, results and reminders saved. Printer credentials are not included.";
            feedback.Severity = InfoBarSeverity.Success;
            feedback.IsOpen = true;
        }
        catch (Exception ex) when (IsDataError(ex)) { Error(feedback, ex); }
    }

    public static async Task<bool> RestoreAsync(InfoBar feedback)
    {
        try
        {
            var picker = new FileOpenPicker();
            picker.FileTypeFilter.Add(".json");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(Ui.MainWindow));
            var file = await picker.PickSingleFileAsync();
            if (file is null) return false;
            var json = await FileIO.ReadTextAsync(file);
            var preview = await Task.Run(() => WorkshopStore.ValidateBackup(json));
            var revision = await Task.Run(Store.GetRevision);
            if (!await Ui.ConfirmAsync("Restore this workshop backup?",
                $"{file.Name}\n\n{preview.Spools.Count} spools, {preview.Prints.Count} plans/results and {preview.Maintenance.Count} reminders.\n\n" +
                "This replaces the current workshop, not printer settings. A recovery copy of your current data will be kept in the data folder.",
                "Restore backup", destructive: true)) return false;
            var recovery = await Task.Run(() => Store.RestoreBackup(json, revision));
            feedback.Title = "Workshop restored";
            feedback.Message = recovery is null ? "The backup is now your local workshop." : $"Previous data saved to {recovery}";
            feedback.Severity = InfoBarSeverity.Success;
            feedback.IsOpen = true;
            return true;
        }
        catch (Exception ex) when (IsDataError(ex))
        {
            Error(feedback, ex);
            return false;
        }
    }
}
