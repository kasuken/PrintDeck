using System.Text.Json.Nodes;

namespace PrintDeck.Core.Commands;

/// <summary>Options for starting a print of a sliced file that is already on the SD card.</summary>
public sealed record StartPrintOptions(
    string RemotePath,
    int Plate = 1,
    bool BedLeveling = true,
    bool FlowCalibration = true,
    bool VibrationCalibration = true,
    bool Timelapse = false);

/// <summary>
/// Builders for the printer's MQTT commands. These change the printer's state, so the app always
/// asks before sending the ones that affect a print. They were not sent during development.
/// </summary>
public static class PrinterCommands
{
    public static JsonObject Pause() => Print("pause");

    public static JsonObject Resume() => Print("resume");

    public static JsonObject Stop() => Print("stop");

    /// <summary>1 = Silent, 2 = Standard, 3 = Sport, 4 = Ludicrous.</summary>
    public static JsonObject Speed(int level) => Print("print_speed", new() { ["param"] = Math.Clamp(level, 1, 4).ToString() });

    public static JsonObject ChamberLight(bool on) => new()
    {
        ["system"] = new JsonObject
        {
            ["command"] = "ledctrl",
            ["led_node"] = "chamber_light",
            ["led_mode"] = on ? "on" : "off",
            ["led_on_time"] = 500,
            ["led_off_time"] = 500,
            ["loop_times"] = 0,
            ["interval_time"] = 0,
        },
    };

    public static JsonObject Gcode(string gcode) =>
        Print("gcode_line", new() { ["param"] = gcode.EndsWith('\n') ? gcode : gcode + "\n" });

    public static JsonObject NozzleTarget(int celsius) => Gcode($"M104 S{Math.Clamp(celsius, 0, 300)}");

    public static JsonObject BedTarget(int celsius) => Gcode($"M140 S{Math.Clamp(celsius, 0, 110)}");

    /// <summary>Part cooling fan, 0–100 %.</summary>
    public static JsonObject PartFan(int percent) => Gcode($"M106 P1 S{(int)Math.Round(Math.Clamp(percent, 0, 100) * 2.55)}");

    public static JsonObject Home() => Gcode("G28");

    /// <summary>
    /// Starts a sliced .gcode.3mf from the SD card. The URL format is the one used for SD-card prints
    /// on the A1/P1 series; it was not tested against a live printer during development.
    /// </summary>
    public static JsonObject StartPrint(StartPrintOptions o)
    {
        var path = o.RemotePath.TrimStart('/');
        return Print("project_file", new()
        {
            ["param"] = $"Metadata/plate_{o.Plate}.gcode",
            ["project_id"] = "0",
            ["profile_id"] = "0",
            ["task_id"] = "0",
            ["subtask_id"] = "0",
            ["subtask_name"] = Path.GetFileName(path).Replace(".gcode.3mf", "", StringComparison.OrdinalIgnoreCase),
            ["url"] = $"file:///sdcard/{path}",
            ["md5"] = "",
            ["timelapse"] = o.Timelapse,
            ["bed_type"] = "auto",
            ["bed_levelling"] = o.BedLeveling,
            ["flow_cali"] = o.FlowCalibration,
            ["vibration_cali"] = o.VibrationCalibration,
            ["layer_inspect"] = false,
            ["use_ams"] = false,
            ["ams_mapping"] = new JsonArray(),
        });
    }

    private static JsonObject Print(string command, JsonObject? extra = null)
    {
        var body = new JsonObject { ["command"] = command };
        if (extra is not null)
            foreach (var (k, v) in extra) body[k] = v?.DeepClone();
        return new JsonObject { ["print"] = body };
    }
}
