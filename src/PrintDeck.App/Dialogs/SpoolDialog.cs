using PrintDeck.Core.Workshop;
using PrintDeck.Services;

namespace PrintDeck.Dialogs;

internal static class SpoolDialog
{
    public static Task<bool> ShowAsync(CostRates rates, FilamentSpool? spool = null)
    {
        var form = new WorkshopForm(spool is null ? "Add a filament spool" : "Edit filament spool", "Save spool");
        var name = form.Text("Spool name", spool?.Name ?? "", 120);
        name.PlaceholderText = "e.g. Bambu Basic Ocean Blue";
        var material = form.Text("Material", spool?.Material ?? "PLA", 40);
        var color = form.Text("Colour (hex)", spool?.ColorHex ?? "#2878D4", 7);
        var location = form.Text("Storage location", spool?.Location ?? "", 120);
        var capacity = form.Number("Original filament weight (g, excluding the empty spool)", spool?.CapacityGrams ?? 1000);
        var remaining = form.Number("Filament remaining (g)", spool?.RemainingGrams ?? 1000);
        var threshold = form.Number("Low-stock warning at (g)", spool?.LowStockGrams ?? 100);
        var price = form.Number($"Price for the original filament ({rates.Currency})", spool?.Price ?? 0);
        form.Note("Weights are manual. Recording a print result deducts its actual usage; adding a queued print only reserves it.");
        return form.ShowAsync(() => WorkshopUi.Store.SaveSpool(new(
            spool?.Id ?? Guid.NewGuid(), name.Text.Trim(), material.Text.Trim(), color.Text.Trim(), location.Text.Trim(),
            WorkshopForm.Value(capacity), WorkshopForm.Value(remaining), WorkshopForm.Value(price), WorkshopForm.Value(threshold)), spool));
    }
}
