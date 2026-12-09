using PrintDeck.Core.Workshop;
using System.Text.Json.Nodes;

namespace PrintDeck.Services;

internal static class DemoMode
{
    public static string Folder { get; } = Path.Combine(Path.GetTempPath(), "PrintDeck-demo-" + Guid.NewGuid().ToString("N"));

    public static void Initialize()
    {
        var source = Path.Combine(AppContext.BaseDirectory, "Assets", "demo-workshop.json");
        new WorkshopStore(Folder).RestoreBackup(File.ReadAllText(source), expectedRevision: "");
        var report = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Assets", "demo-printer.json"))) as JsonObject
            ?? throw new InvalidDataException("The bundled demo printer report is invalid.");
        PrinterService.Instance.LoadDemo(report);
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
