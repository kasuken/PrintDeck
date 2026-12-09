using Microsoft.UI.Xaml.Controls;
using PrintDeck.Core.State;

namespace PrintDeck.Services;

[Microsoft.UI.Xaml.Data.Bindable]
public sealed record TelemetryFact
{
    public TelemetryFact(string label, string value) => (Label, Value) = (label, value);
    public string Label { get; }
    public string Value { get; }
}

internal static class TelemetryPresentation
{
    public const string Unknown = "Not reported";
    public static string OnOff(bool? value) => value switch { true => "On", false => "Off", _ => Unknown };
    public static string Value(string? value) => string.IsNullOrWhiteSpace(value) ? Unknown : value;
    public static string Humanize(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return Unknown;
        var text = value.Replace('_', ' ').ToLowerInvariant();
        return char.ToUpperInvariant(text[0]) + text[1..];
    }

    public static string Wifi(PrinterSnapshot s) => s.WifiDbm is { } dbm
        ? $"{dbm} dBm / {(dbm >= -55 ? "Strong" : dbm >= -67 ? "Good" : dbm >= -75 ? "Fair" : "Weak")}"
        : Unknown;

    public static string Feed(PrinterSnapshot s) => s.Telemetry.ActiveTray switch
    {
        254 => "External spool",
        255 => "No active tray",
        { } id => s.ActiveSpool?.Slot ?? $"Tray {id} (unmapped)",
        _ => Unknown,
    };

    public static void SetFacts(ItemsControl control, IReadOnlyList<TelemetryFact> facts)
    {
        if (control.ItemsSource is not IReadOnlyList<TelemetryFact> previous || !previous.SequenceEqual(facts))
            control.ItemsSource = facts;
    }
}
