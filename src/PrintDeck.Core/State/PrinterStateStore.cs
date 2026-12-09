using System.Text.Json.Nodes;

namespace PrintDeck.Core.State;

/// <summary>
/// Keeps the printer's last known state. Most push_status messages are partial (a handful of keys),
/// and only "pushall" returns the full set, so every message is deep-merged into one document.
/// </summary>
public sealed class PrinterStateStore
{
    private readonly object _gate = new();
    private readonly JsonObject _print = new();
    private JsonArray? _modules;

    public event Action<PrinterSnapshot>? Changed;

    public PrinterSnapshot Current { get; private set; } = PrinterSnapshot.Empty;

    public DateTimeOffset? LastFullReportAt { get; private set; }

    public DateTimeOffset? LastMessageAt { get; private set; }

    public int MessageCount { get; private set; }

    public void Apply(JsonObject message)
    {
        PrinterSnapshot snapshot;
        lock (_gate)
        {
            MessageCount++;
            LastMessageAt = DateTimeOffset.Now;

            if (message["print"] is JsonObject print)
            {
                if (print.Count > 40) LastFullReportAt = DateTimeOffset.Now;
                Merge(_print, print);
            }

            if (message["info"] is JsonObject info && info["command"]?.ToString() == "get_version" && info["module"] is JsonArray modules)
            {
                _modules = (JsonArray)modules.DeepClone();
            }

            snapshot = PrinterSnapshot.From(_print, _modules, LastFullReportAt, LastMessageAt);
            Current = snapshot;
        }
        Changed?.Invoke(snapshot);
    }

    /// <summary>The merged raw state, for the "raw data" view.</summary>
    public string RawJson()
    {
        lock (_gate) return _print.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
    }

    public void Reset()
    {
        lock (_gate)
        {
            _print.Clear();
            _modules = null;
            LastFullReportAt = null;
            LastMessageAt = null;
            MessageCount = 0;
            Current = PrinterSnapshot.Empty;
        }
        Changed?.Invoke(PrinterSnapshot.Empty);
    }

    private static void Merge(JsonObject target, JsonObject source)
    {
        foreach (var (key, value) in source)
        {
            if (value is JsonObject sourceChild && target[key] is JsonObject targetChild)
                Merge(targetChild, sourceChild);
            else
                target[key] = value?.DeepClone();
        }
    }
}
