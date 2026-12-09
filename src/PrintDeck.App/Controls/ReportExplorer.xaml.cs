using System.Text.Json.Nodes;
using Microsoft.UI.Xaml.Controls;
using PrintDeck.Services;

namespace PrintDeck.Controls;

public sealed partial class ReportExplorer : UserControl
{
    private string _raw = "";
    private JsonObject? _report;
    private readonly Dictionary<TreeViewNode, string> _paths = [];

    public ReportExplorer() => InitializeComponent();

    public void Update(string raw)
    {
        if (_raw == raw) return;
        _report = JsonNode.Parse(raw) as JsonObject
            ?? throw new InvalidDataException("The merged printer report must be a JSON object.");
        _raw = raw;
        Rebuild();
    }

    private void OnSearch(object sender, TextChangedEventArgs e)
    {
        if (_report is not null) Rebuild();
    }

    private void Rebuild()
    {
        if (_report is null) return;
        var expanded = _paths.Where(p => p.Key.IsExpanded).Select(p => p.Value).ToHashSet(StringComparer.Ordinal);
        _paths.Clear();
        Fields.RootNodes.Clear();
        var term = Search.Text.Trim();
        foreach (var (key, value) in _report.OrderBy(p => p.Key, StringComparer.Ordinal))
            if (Build(key, key, value, term, expanded) is { } node) Fields.RootNodes.Add(node);
        Summary.Text = _report.Count == 0 ? "Waiting for a printer report."
            : Fields.RootNodes.Count == 0 ? "No fields match your search."
            : $"{Fields.RootNodes.Count} top-level fields / expand groups for nested values. Codes and flags are shown as reported, not decoded guesses.";
    }

    private TreeViewNode? Build(string key, string path, JsonNode? value, string term, HashSet<string> expanded)
    {
        var label = TelemetryPresentation.Humanize(key);
        var displayValue = value is JsonObject obj ? $"{obj.Count} fields" : value is JsonArray array
            ? $"{array.Count} items" : value?.ToString() is { Length: > 0 } text ? text : value is null ? "null" : "(empty)";
        var matches = term.Length == 0 || path.Contains(term, StringComparison.OrdinalIgnoreCase) ||
            label.Contains(term, StringComparison.OrdinalIgnoreCase) || displayValue.Contains(term, StringComparison.OrdinalIgnoreCase);
        var node = new TreeViewNode { Content = $"{label} ({key}): {displayValue}" };
        var childTerm = matches ? "" : term;
        if (value is JsonObject group)
        {
            foreach (var (childKey, child) in group)
                if (Build(childKey, $"{path}.{childKey}", child, childTerm, expanded) is { } item) node.Children.Add(item);
        }
        else if (value is JsonArray items)
        {
            for (var i = 0; i < items.Count; i++)
                if (Build($"[{i}]", $"{path}[{i}]", items[i], childTerm, expanded) is { } item) node.Children.Add(item);
        }
        if (!matches && node.Children.Count == 0) return null;
        node.IsExpanded = expanded.Contains(path) || term.Length > 0 && node.Children.Count > 0;
        _paths[node] = path;
        return node;
    }
}
