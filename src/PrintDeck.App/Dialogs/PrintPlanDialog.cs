using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PrintDeck.Core.Workshop;
using PrintDeck.Services;

namespace PrintDeck.Dialogs;

internal static class PrintPlanDialog
{
    public static Task<bool> ShowAsync(WorkshopData data, PlannedPrint? print = null, bool isNew = false)
    {
        var form = new WorkshopForm(print is null || isNew ? "Plan a print" : "Print details", "Save to queue");
        form.Note("This is a local plan. Nothing is uploaded or started on the printer.");
        var name = form.Text("Print name", print?.Name ?? "");
        var choices = new List<SpoolChoice> { new(null, "Choose later") };
        choices.AddRange(data.Spools.Select(s => new SpoolChoice(s.Id, $"{s.Name} / {s.Material} / {s.RemainingGrams:0.#} g")));
        var spool = new ComboBox
        {
            Header = "Filament spool", ItemsSource = choices.Select(s => new ComboBoxItem { Content = s.Label, Tag = s.Id }).ToList(),
            SelectedIndex = Math.Max(0, choices.FindIndex(s => s.Id == print?.SpoolId)), HorizontalAlignment = HorizontalAlignment.Stretch
        };
        form.Fields.Children.Add(spool);
        Guid? SelectedId() => (spool.SelectedItem as ComboBoxItem)?.Tag is Guid id ? id : null;
        var material = form.Text("Required material (optional)", print?.Material ?? "", 40);
        var grams = form.Number("Estimated filament (g)", print?.Grams ?? 0);
        var hours = form.Number("Estimated print time (hours)", print?.Hours ?? 0);
        var estimate = new TextBlock { TextWrapping = TextWrapping.Wrap };
        form.Fields.Children.Add(estimate);
        void Preview()
        {
            var selected = data.Spools.FirstOrDefault(s => s.Id == SelectedId());
            if (selected is null) { estimate.Text = "Select a spool to estimate material and electricity cost."; return; }
            if (!double.IsFinite(grams.Value) || !double.IsFinite(hours.Value) ||
                grams.Value is <= 0 or > 100000 || hours.Value is <= 0 or > 100000)
            { estimate.Text = "Enter time and filament estimates above zero to see a cost."; return; }
            var cost = PrintEstimate.Calculate(selected, WorkshopForm.Value(grams), WorkshopForm.Value(hours), data.Rates);
            estimate.Text = $"Estimated cost: {cost.Total:0.00} {data.Rates.Currency} (material {cost.MaterialCost:0.00}, electricity {cost.EnergyCost:0.00}).";
        }
        spool.SelectionChanged += (_, _) => Preview();
        grams.ValueChanged += (_, _) => Preview();
        hours.ValueChanged += (_, _) => Preview();
        Preview();
        var notes = form.Text("Notes / slicer settings", print?.Notes ?? "", 2000, multiline: true);
        if (!string.IsNullOrEmpty(print?.Source)) form.Note($"Source: {print.Source}");
        form.Note("One spool per plan. For multi-material prints, split the usage into separate plans. Set currency and energy rates in the planner.");
        return form.ShowAsync(() => WorkshopUi.Store.SavePrint(new(
            print?.Id ?? Guid.NewGuid(), name.Text.Trim(), SelectedId(),
            material.Text.Trim(), WorkshopForm.Value(grams), WorkshopForm.Value(hours), notes.Text.Trim(), print?.Source ?? ""), isNew ? null : print));
    }

    private sealed record SpoolChoice(Guid? Id, string Label);
}
