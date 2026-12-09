using PrintDeck.Core.Workshop;
using PrintDeck.Services;

namespace PrintDeck.Dialogs;

internal static class CostRatesDialog
{
    public static Task<bool> ShowAsync(CostRates rates)
    {
        var form = new WorkshopForm("Cost settings", "Save rates");
        var currency = form.Text("Currency code (e.g. EUR, USD, GBP)", rates.Currency, 12);
        var rate = form.Number("Electricity price per kWh", rates.ElectricityPerKwh);
        var watts = form.Number("Average printer power (watts)", rates.PrinterWatts);
        form.Note("Use measured average power, not the power supply rating. Set either energy value to zero to exclude electricity.");
        form.Note("Estimates include filament and electricity only, not labour or machine wear. All spool prices use this currency; changing the label does not convert amounts. Recorded history keeps its original cost and currency.");
        return form.ShowAsync(() => WorkshopUi.Store.SaveRates(new(
            currency.Text.Trim().ToUpperInvariant(), WorkshopForm.Value(rate), WorkshopForm.Value(watts)), rates));
    }
}
