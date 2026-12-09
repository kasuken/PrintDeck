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
    public int Percent => (int)Math.Round(Math.Clamp(Raw, 0, 15) / 15.0 * 100);
}

public sealed record Spool(string Slot, string Type, string ColorHex, int? NozzleMin, int? NozzleMax, int? RemainPercent, string? Name)
{
    public bool IsEmpty => string.IsNullOrEmpty(Type);
    public int? TrayId { get; init; }
    public double? FlowK { get; init; }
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
    public DateTimeOffset? LastMessageAt { get; init; }

    public string RawState { get; init; } = "";
    public JobState Job { get; init; }
    public string JobName { get; init; } = "";
    public string GcodeFile { get; init; } = "";
    public int Percent { get; init; }
    public bool HasProgress { get; init; }
    public int RemainingMinutes { get; init; }
    public bool HasRemainingTime { get; init; }
    public int Layer { get; init; }
    public int TotalLayers { get; init; }
    public bool HasLayerCount { get; init; }
    public int StageCode { get; init; } = -1;
    public string Stage => StageNames.Describe(StageCode, Job);
    public int SpeedLevel { get; init; }
    public int SpeedPercent { get; init; }
    public string PrintErrorCode { get; init; } = "";

    public Temperature Nozzle { get; init; } = new(0, 0);
    public Temperature Bed { get; init; } = new(0, 0);
    public bool HasNozzleTemperature { get; init; }
    public bool HasNozzleTarget { get; init; }
    public bool HasBedTemperature { get; init; }
    public bool HasBedTarget { get; init; }
    public double? Chamber { get; init; }
    public PrinterTelemetry Telemetry { get; init; } = new();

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
    public Spool? ActiveSpool => Telemetry.ActiveTray == 254 ? ExternalSpool
        : Telemetry.ActiveTray is { } id && id != 255 ? AmsSpools.FirstOrDefault(s => s.TrayId == id) : null;

    public string FirmwareVersion => Firmware.FirstOrDefault(m => m.Name == "ota")?.Software ?? "";
    public string Model => Firmware.FirstOrDefault(m => m.Name == "ota")?.Product ?? "";

    public DateTimeOffset? EstimatedFinish =>
        Job is JobState.Running or JobState.Paused or JobState.Preparing && HasRemainingTime && RemainingMinutes > 0
            ? DateTimeOffset.Now.AddMinutes(RemainingMinutes) : null;

    public bool IsBusy => Job is JobState.Running or JobState.Paused or JobState.Preparing;

    internal static PrinterSnapshot From(JsonObject p, JsonArray? modules, DateTimeOffset? lastFull, DateTimeOffset? lastMessage)
    {
        var rawState = Str(p, "gcode_state");
        var lights = p["lights_report"] as JsonArray;
        var chamberLight = lights?.OfType<JsonObject>().FirstOrDefault(l => Str(l, "node") == "chamber_light");
        var wifi = Str(p, "wifi_signal");
        var ams = p["ams"] as JsonObject;
        var camera = p["ipcam"] as JsonObject;
        var upload = p["upload"] as JsonObject;
        var upgrade = p["upgrade_state"] as JsonObject;
        var plate = System.Text.RegularExpressions.Regex.Match(Str(p, "param"), @"(?:^|[/\\])plate_(\d+)\.gcode$");

        return new PrinterSnapshot
        {
            HasData = p.Count > 0,
            LastFullReportAt = lastFull,
            LastMessageAt = lastMessage,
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
            Percent = Percentage(p, "mc_percent") ?? 0,
            HasProgress = Percentage(p, "mc_percent") is not null,
            RemainingMinutes = Int(p, "mc_remaining_time"),
            HasRemainingTime = OptionalInt(p, "mc_remaining_time") is >= 0,
            Layer = Int(p, "layer_num"),
            TotalLayers = Int(p, "total_layer_num"),
            HasLayerCount = OptionalInt(p, "layer_num") is >= 0 && OptionalInt(p, "total_layer_num") is > 0,
            StageCode = OptionalInt(p, "stg_cur") ?? -1,
            SpeedLevel = Int(p, "spd_lvl"),
            SpeedPercent = Int(p, "spd_mag"),
            PrintErrorCode = Int(p, "print_error") is var err and not 0 ? $"{(err >> 16) & 0xFFFF:X4}_{err & 0xFFFF:X4}" : "",
            Nozzle = new Temperature(Dbl(p, "nozzle_temper"), Dbl(p, "nozzle_target_temper")),
            Bed = new Temperature(Dbl(p, "bed_temper"), Dbl(p, "bed_target_temper")),
            HasNozzleTemperature = Number(p, "nozzle_temper") is not null,
            HasNozzleTarget = Number(p, "nozzle_target_temper") is not null,
            HasBedTemperature = Number(p, "bed_temper") is not null,
            HasBedTarget = Number(p, "bed_target_temper") is not null,
            Chamber = Number(p, "chamber_temper"),
            Fans = ParseFans(p),
            Telemetry = new PrinterTelemetry
            {
                PrintType = Str(p, "print_type"),
                BedType = Str(p, "bed_type"),
                Plate = plate.Success && int.TryParse(plate.Groups[1].Value, out var plateIndex) && plateIndex > 0 ? plateIndex : null,
                PreparationPercent = Percentage(p, "gcode_file_prepare_percent"),
                StageSequence = (p["stg"] as JsonArray)?.Select(n => int.TryParse(n?.ToString(), out var stage) ? (int?)stage : null)
                    .OfType<int>().ToArray() ?? [],
                Options =
                [
                    new("Bed leveling", Bool(p, "bed_leveling") ?? Bool(p, "auto_bed_leveling")),
                    new("Flow calibration", Bool(p, "flow_cali")),
                    new("Vibration calibration", Bool(p, "vibration_cali")),
                    new("Layer inspection", Bool(p, "layer_inspect")),
                    new("Plate detection", Bool(p["xcam"] as JsonObject, "buildplate_marker_detector")),
                    new("Timelapse", Bool(p, "timelapse") ?? Bool(camera, "timelapse")),
                ],
                ActiveTray = OptionalInt(ams, "tray_now"),
                TargetTray = OptionalInt(ams, "tray_tar"),
                AmsUnitCount = (ams?["ams"] as JsonArray)?.OfType<JsonObject>().Count(),
                AmsStatus = OptionalInt(p, "ams_status"),
                RfidStatus = OptionalInt(p, "ams_rfid_status"),
                FilamentDetected = Bool(p, "hw_switch_state"),
                UseAms = Bool(p, "use_ams"),
                FlowK = Number(p, "k"),
                SdCardPresent = Bool(p, "sdcard"),
                CameraRecording = Bool(camera, "ipcam_record"),
                CameraTimelapse = Bool(camera, "timelapse"),
                RemoteCameraService = Bool(camera, "tutk_server"),
                UploadStatus = Str(upload, "status"),
                UploadPercent = Percentage(upload, "progress"),
                UploadMessage = Str(upload, "message"),
                UpgradeStatus = Str(upgrade, "status"),
                UpgradePercent = Percentage(upgrade, "progress"),
                UpgradeRequired = Bool(upgrade, "force_upgrade") ?? Bool(p, "force_upgrade"),
                UpgradeMessage = Str(upgrade, "message"),
                PrinterQueueTotal = OptionalInt(p, "queue_total"),
                PrinterTimeCounter = long.TryParse(Str(p["printer"] as JsonObject, "print_time"), out var counter) ? counter : null,
                HasHealthReport = p["hms"] is JsonArray && OptionalInt(p, "print_error") is not null,
            },
            HasChamberLight = Bool(chamberLight, "mode") is not null,
            ChamberLightOn = Bool(chamberLight, "mode") == true,
            WifiSignal = wifi,
            WifiDbm = int.TryParse(wifi.Replace("dBm", "", StringComparison.OrdinalIgnoreCase), out var dbm) ? dbm : null,
            NozzleDiameter = Str(p, "nozzle_diameter"),
            NozzleType = Str(p, "nozzle_type").Replace('_', ' '),
            SdCardPresent = p["sdcard"]?.GetValueKind() == System.Text.Json.JsonValueKind.True,
            TimelapseEnabled = Str(p["ipcam"] as JsonObject, "timelapse") == "enable",
            CameraResolution = Str(p["ipcam"] as JsonObject, "resolution"),
            ExternalSpool = p["vt_tray"] is JsonObject vt ? ParseSpool("External spool", vt, 254, external: true) : null,
            AmsSpools = ParseAms(ams),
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
            var unitId = OptionalInt(unit, "id");
            foreach (var tray in (unit["tray"] as JsonArray)?.OfType<JsonObject>() ?? [])
            {
                var trayId = OptionalInt(tray, "id");
                var legacyId = unitId is >= 0 and < 4 && trayId is >= 0 and < 4 ? unitId * 4 + trayId : null;
                list.Add(ParseSpool($"AMS {(unitId is { } unitNumber ? (unitNumber + 1).ToString() : "?")}, slot {(trayId is { } slotNumber ? (slotNumber + 1).ToString() : "?")}", tray, legacyId));
            }
        }
        return list;
    }

    private static Spool ParseSpool(string slot, JsonObject tray, int? id, bool external = false)
    {
        var color = Str(tray, "tray_color");
        return new Spool(
            slot,
            Str(tray, "tray_type"),
            color.Length >= 6 ? "#" + color[..6] : "",
            Int(tray, "nozzle_temp_min") is var min and > 0 ? min : null,
            Int(tray, "nozzle_temp_max") is var max and > 0 ? max : null,
            external ? null : Percentage(tray, "remain"),
            NullIfEmpty(Str(tray, "tray_sub_brands")))
        {
            TrayId = id,
            FlowK = Number(tray, "k"),
        };
    }

    private static IReadOnlyList<Fan> ParseFans(JsonObject p) =>
        new[] { ("Part cooling", "cooling_fan_speed"), ("Hotend", "heatbreak_fan_speed"),
            ("Auxiliary", "big_fan1_speed"), ("Chamber", "big_fan2_speed") }
        .Select(pair => OptionalInt(p, pair.Item2) is { } value and >= 0 and <= 15 ? new Fan(pair.Item1, value) : null)
        .OfType<Fan>().ToArray();

    private static bool? Bool(JsonObject? o, string key) => Str(o, key).ToLowerInvariant() switch
    {
        "true" or "1" or "enable" or "enabled" or "on" => true,
        "false" or "0" or "disable" or "disabled" or "off" => false,
        _ => null,
    };

    private static double? Number(JsonObject? o, string key) =>
        double.TryParse(Str(o, key), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) ? value : null;

    private static int? OptionalInt(JsonObject? o, string key) =>
        int.TryParse(Str(o, key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static int? Percentage(JsonObject? o, string key) =>
        OptionalInt(o, key) is { } value and >= 0 and <= 100 ? value : null;

    private static string? NullIfEmpty(string s) => string.IsNullOrWhiteSpace(s) ? null : s;

    private static string Str(JsonObject? o, string key) => o?[key] switch
    {
        null => "",
        JsonValue v when v.TryGetValue<string>(out var s) => s,
        var n => n.ToString(),
    };

    private static double Dbl(JsonObject o, string key) =>
        Number(o, key) ?? 0;

    private static int Int(JsonObject o, string key) => (int)Math.Round(Dbl(o, key));

    private static long Long(JsonObject o, string key) =>
        long.TryParse(Str(o, key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var l) ? l : 0;
}
