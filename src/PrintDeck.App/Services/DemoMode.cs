using PrintDeck.Core.Workshop;

namespace PrintDeck.Services;

internal static class DemoMode
{
    public static string Folder { get; } = Path.Combine(Path.GetTempPath(), "PrintDeck-demo-" + Guid.NewGuid().ToString("N"));

    public static void Initialize()
    {
        var source = Path.Combine(AppContext.BaseDirectory, "Assets", "demo-workshop.json");
        new WorkshopStore(Folder).RestoreBackup(File.ReadAllText(source), expectedRevision: "");
    }

    public static void Cleanup()
    {
        if (!App.IsDemo || !Directory.Exists(Folder)) return;
        try { Directory.Delete(Folder, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            PrinterService.Instance.AddLog("warn", $"Could not remove temporary demo data: {ex.Message}");
        }
    }
}
