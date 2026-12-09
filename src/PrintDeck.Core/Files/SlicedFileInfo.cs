using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;

namespace PrintDeck.Core.Files;

public sealed record FilamentUse(string Type, string ColorHex, double Grams, double Meters);

public sealed record PlateInfo(
    int Index,
    TimeSpan? PrintTime,
    double? WeightGrams,
    bool HasGcode,
    byte[]? Thumbnail,
    IReadOnlyList<FilamentUse> Filaments,
    string? PrinterModelId,
    string? NozzleDiameter);

/// <summary>What is inside a Bambu .3mf / .gcode.3mf: plates, print time, filament and thumbnails.</summary>
public sealed record SlicedFileInfo(string FileName, IReadOnlyList<PlateInfo> Plates)
{
    public bool IsSliced => Plates.Any(p => p.HasGcode);

    /// <summary>Bambu printer model ids as they appear in slice_info.config.</summary>
    public static string DescribeModel(string? id) => id switch
    {
        "N1" => "A1 mini",
        "N2S" => "A1",
        "C11" => "P1P",
        "C12" => "P1S",
        "BL-P001" => "X1 Carbon",
        "BL-P002" => "X1",
        "C13" => "X1E",
        null or "" => "Unknown printer",
        _ => id,
    };

    public static SlicedFileInfo Read(string path)
    {
        using var stream = File.OpenRead(path);
        return Read(stream, Path.GetFileName(path));
    }

    public static SlicedFileInfo Read(Stream stream, string fileName)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        var entries = zip.Entries.ToDictionary(e => e.FullName, StringComparer.OrdinalIgnoreCase);

        var plates = new Dictionary<int, PlateInfo>();
        if (entries.TryGetValue("Metadata/slice_info.config", out var sliceInfo))
        {
            using var s = sliceInfo.Open();
            var doc = XDocument.Load(s);
            foreach (var plate in doc.Descendants("plate"))
            {
                string? Meta(string key) => plate.Elements("metadata").FirstOrDefault(m => (string?)m.Attribute("key") == key)?.Attribute("value")?.Value;
                if (!int.TryParse(Meta("index"), out var index)) continue;

                var filaments = plate.Elements("filament").Select(f => new FilamentUse(
                    (string?)f.Attribute("type") ?? "",
                    (string?)f.Attribute("color") ?? "",
                    ParseDouble((string?)f.Attribute("used_g")) ?? 0,
                    ParseDouble((string?)f.Attribute("used_m")) ?? 0)).ToList();

                var seconds = ParseDouble(Meta("prediction"));
                plates[index] = new PlateInfo(index,
                    seconds is > 0 ? TimeSpan.FromSeconds(seconds.Value) : null,
                    ParseDouble(Meta("weight")),
                    entries.ContainsKey($"Metadata/plate_{index}.gcode"),
                    ReadBytes(entries, $"Metadata/plate_{index}.png"),
                    filaments,
                    Meta("printer_model_id"),
                    Meta("nozzle_diameters"));
            }
        }

        // Projects that were never sliced still carry plate thumbnails.
        foreach (var name in entries.Keys)
        {
            var match = System.Text.RegularExpressions.Regex.Match(name, @"^Metadata/plate_(\d+)\.(png|gcode)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (!match.Success) continue;
            var index = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            if (!plates.ContainsKey(index))
            {
                plates[index] = new PlateInfo(index, null, null, entries.ContainsKey($"Metadata/plate_{index}.gcode"),
                    ReadBytes(entries, $"Metadata/plate_{index}.png"), [], null, null);
            }
        }

        return new SlicedFileInfo(fileName, plates.Values.OrderBy(p => p.Index).ToList());
    }

    private static byte[]? ReadBytes(Dictionary<string, ZipArchiveEntry> entries, string name)
    {
        if (!entries.TryGetValue(name, out var entry)) return null;
        using var s = entry.Open();
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    private static double? ParseDouble(string? s) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
}
