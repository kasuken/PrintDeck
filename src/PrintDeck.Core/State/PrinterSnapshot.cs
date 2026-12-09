using System.Globalization;
using System.Text.Json.Nodes;

namespace PrintDeck.Core.State;

public enum JobState { Unknown, Idle, Preparing, Running, Paused, Finished, Failed }

public sealed record Temperature(double Current, double Target)
{
    public bool IsHeating => Target > 0;
}

/// <summary>One fan. Bambu reports fan speed as 0–15; <see cref="Percent"/> converts it.</summary>
public sealed record Fan(string Name, int Raw)
{
    public int Percent => (int)Math.Round(Raw / 15.0 * 100 / 10) * 10;
}

public sealed record Spool(string Slot, string Type, string ColorHex, int? NozzleMin, int? NozzleMax, int? RemainPercent, string? Name)
{
    public bool IsEmpty => string.IsNullOrEmpty(Type);
}

public sealed record HmsAlert(long Attr, long Code)
{
    /// <summary>Formatted like the printer screen and Bambu Studio: AAAA_BBBB_CCCC_DDDD.</summary>
    public string FullCode => $"{(Attr >> 16) & 0xFFFF:X4}_{Attr & 0xFFFF:X4}_{(Code >> 16) & 0xFFFF:X4}_{Code & 0xFFFF:X4}";

    public string Module => ((Attr >> 24) & 0xFF) switch
    {
        0x03 => "Motion controller",
        0x05 => "Mainboard",
        0x07 => "AMS",
        0x08 => "Toolhead",
        0x0C => "Camera / AI",
        _ => "Printer",
    };

    public string Severity => ((Code >> 16) & 0xFFFF) switch
    {
        1 => "Fatal",
        2 => "Serious",
        3 => "Common",
        4 => "Info",
        _ => "Notice",
    };
}

public sealed record FirmwareModule(string Name, string Software, string Hardware, string? Product);

/// <summary>A typed, immutable view of the merged printer state.</summary>
public sealed record PrinterSnapshot
{
    public static readonly PrinterSnapshot Empty = new();

    public bool HasData { get; init; }
    public DateTimeOffset? LastFullReportAt { get; init; }

    public string RawState { get; init; } = "";
    public JobState Job { get; init; }
    public string JobName { get; init; } = "";
    public string GcodeFile { get; init; } = "";
    public int Percent { get; init; }
    public int RemainingMinutes { get; init; }
    public int Layer { get; init; }
    public int TotalLayers { get; init; }
    public int StageCode { get; init; } = -1;
    public string Stage => StageNames.Describe(StageCode, Job);
    public int SpeedLevel { get; init; }
    public int SpeedPercent { get; init; }
    public string PrintErrorCode { get; init; } = "";

    public Temperature Nozzle { get; init; } = new(0, 0);
    public Temperature Bed { get; init; } = new(0, 0);
    public double? Chamber { get; init; }

    public IReadOnlyList<Fan> Fans { get; init; } = [];
    public bool ChamberLightOn { get; init; }
    public bool HasChamberLight { get; init; }

    public string WifiSignal { get; init; } = "";
    public int? WifiDbm { get; init; }
    public string NozzleDiameter { get; init; } = "";
    public string NozzleType { get; init; } = "";
    public bool SdCardPresent { get; init; }
    public bool TimelapseEnabled { get; init; }
    public string CameraResolution { get; init; } = "";

    public Spool? ExternalSpool { get; init; }
    public IReadOnlyList<Spool> AmsSpools { get; init; } = [];
    public IReadOnlyList<HmsAlert> Alerts { get; init; } = [];
    public IReadOnlyList<FirmwareModule> Firmware { get; init; } = [];

    public string FirmwareVersion => Firmware.FirstOrDefault(m => m.Name == "ota")?.Software ?? "";
    public string Model => Firmware.FirstOrDefault(m => m.Name == "ota")?.Product ?? "";

    public DateTimeOffset? EstimatedFinish =>
        Job is JobState.Running or JobState.Paused or JobState.Preparing && RemainingMinutes > 0
            ? DateTimeOffset.Now.AddMinutes(RemainingMinutes) : null;

    public bool IsBusy => Job is JobState.Running or JobState.Paused or JobState.Preparing;

    internal static PrinterSnapshot From(JsonObject p, JsonArray? modules, DateTimeOffset? lastFull)
    {
        var rawState = Str(p, "gcode_state");
        var lights = p["lights_report"] as JsonArray;
        var chamberLight = lights?.OfType<JsonObject>().FirstOrDefault(l => Str(l, "node") == "chamber_light");
        var wifi = Str(p, "wifi_signal");

        return new PrinterSnapshot
        {
            HasData = p.Count > 0,
            LastFullReportAt = lastFull,
            RawState = rawState,
            Job = rawState.ToUpperInvariant() switch
            {
                "IDLE" => JobState.Idle,
                "PREPARE" or "SLICING" or "INIT" => JobState.Preparing,
                "RUNNING" => JobState.Running,
                "PAUSE" => JobState.Paused,
                "FINISH" => JobState.Finished,
                "FAILED" => JobState.Failed,
                _ => JobState.Unknown,
            },
            JobName = Str(p, "subtask_name"),
            GcodeFile = Str(p, "gcode_file"),
            Percent = Int(p, "mc_percent"),
            RemainingMinutes = Int(p, "mc_remaining_time"),
            Layer = Int(p, "layer_num"),
            TotalLayers = Int(p, "total_layer_num"),
            StageCode = p.ContainsKey("stg_cur") ? Int(p, "stg_cur") : -1,
            SpeedLevel = Int(p, "spd_lvl"),
            SpeedPercent = Int(p, "spd_mag"),
            PrintErrorCode = Int(p, "print_error") is var err and not 0 ? $"{(err >> 16) & 0xFFFF:X4}_{err & 0xFFFF:X4}" : "",
            Nozzle = new Temperature(Dbl(p, "nozzle_temper"), Dbl(p, "nozzle_target_temper")),
            Bed = new Temperature(Dbl(p, "bed_temper"), Dbl(p, "bed_target_temper")),
            Chamber = p.ContainsKey("chamber_temper") && Dbl(p, "chamber_temper") > 1 ? Dbl(p, "chamber_temper") : null,
            Fans =
            [
                new Fan("Part cooling", Int(p, "cooling_fan_speed")),
                new Fan("Hotend", Int(p, "heatbreak_fan_speed")),
            ],
            HasChamberLight = chamberLight is not null,
            ChamberLightOn = chamberLight is not null && Str(chamberLight, "mode") == "on",
            WifiSignal = wifi,
            WifiDbm = int.TryParse(wifi.Replace("dBm", "", StringComparison.OrdinalIgnoreCase), out var dbm) ? dbm : null,
            NozzleDiameter = Str(p, "nozzle_diameter"),
            NozzleType = Str(p, "nozzle_type").Replace('_', ' '),
            SdCardPresent = p["sdcard"]?.GetValueKind() == System.Text.Json.JsonValueKind.True,
            TimelapseEnabled = Str(p["ipcam"] as JsonObject, "timelapse") == "enable",
            CameraResolution = Str(p["ipcam"] as JsonObject, "resolution"),
            ExternalSpool = p["vt_tray"] is JsonObject vt ? ParseSpool("External", vt) : null,
            AmsSpools = ParseAms(p["ams"] as JsonObject),
            Alerts = (p["hms"] as JsonArray)?.OfType<JsonObject>()
                .Select(h => new HmsAlert(Long(h, "attr"), Long(h, "code"))).ToList() ?? [],
            Firmware = modules?.OfType<JsonObject>()
                .Select(m => new FirmwareModule(Str(m, "name"), Str(m, "sw_ver"), Str(m, "hw_ver"), NullIfEmpty(Str(m, "product_name"))))
                .ToList() ?? [],
        };
    }

    private static List<Spool> ParseAms(JsonObject? ams)
    {
        var list = new List<Spool>();
        if (ams?["ams"] is not JsonArray units) return list;
        foreach (var unit in units.OfType<JsonObject>())
        {
            var unitId = Int(unit, "id");
            foreach (var tray in (unit["tray"] as JsonArray)?.OfType<JsonObject>() ?? [])
            {
                list.Add(ParseSpool($"AMS {unitId + 1}, slot {Int(tray, "id") + 1}", tray));
            }
        }
        return list;
    }

    private static Spool ParseSpool(string slot, JsonObject tray)
    {
        var color = Str(tray, "tray_color");
        return new Spool(
            slot,
            Str(tray, "tray_type"),
            color.Length >= 6 ? "#" + color[..6] : "",
            Int(tray, "nozzle_temp_min") is var min and > 0 ? min : null,
            Int(tray, "nozzle_temp_max") is var max and > 0 ? max : null,
            tray.ContainsKey("remain") && Int(tray, "remain") >= 0 ? Int(tray, "remain") : null,
            NullIfEmpty(Str(tray, "tray_sub_brands")));
    }

    private static string? NullIfEmpty(string s) => string.IsNullOrWhiteSpace(s) ? null : s;

    private static string Str(JsonObject? o, string key) => o?[key] switch
    {
        null => "",
        JsonValue v when v.TryGetValue<string>(out var s) => s,
        var n => n.ToString(),
    };

    private static double Dbl(JsonObject o, string key) =>
        double.TryParse(Str(o, key), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0;

    private static int Int(JsonObject o, string key) => (int)Math.Round(Dbl(o, key));

    private static long Long(JsonObject o, string key) =>
        long.TryParse(Str(o, key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var l) ? l : 0;
}
