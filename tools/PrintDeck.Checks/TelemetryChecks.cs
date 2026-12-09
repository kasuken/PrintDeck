using System.Text.Json.Nodes;
using PrintDeck.Core.State;

internal static class TelemetryChecks
{
    public static void Run(Action<bool, string> check)
    {
        var report = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "demo-printer.json"))) as JsonObject
            ?? throw new InvalidDataException("Missing demo report.");
        var store = new PrinterStateStore();
        store.Apply(report);
        var s = store.Current;
        var t = s.Telemetry;
        check(s.Job == JobState.Running && s.Percent == 30 && s.Layer == 14 && s.TotalLayers == 133 &&
            t.Plate == 2 && t.PreparationPercent == 100 && t.BedType == "textured_plate", "Report maps progress, layers, preparation and plate independently");
        check(s.Fans.Count == 4 && s.Fans.Single(f => f.Name == "Hotend").Percent == 67 &&
            s.Fans.Single(f => f.Name == "Part cooling").Percent == 100, "All four reported fan channels use the 0-15 scale");
        check(s.ActiveSpool?.Slot == "External spool" && s.ActiveSpool.Type == "PLA" &&
            s.ActiveSpool.RemainPercent is null && t.FilamentDetected == true,
            "External spool is active without treating its zero weight placeholder as empty");
        check(t.AmsUnitCount == 0 && t.AmsStatus == 768 && t.RfidStatus == 2,
            "AMS firmware choices are not mistaken for connected AMS units");
        check(t.CameraRecording == true && t.CameraTimelapse == false && t.RemoteCameraService == false &&
            t.SdCardPresent == true && t.UpgradeStatus == "IDLE" && t.UpgradePercent is null && t.UpgradeRequired == false,
            "Camera, storage and update states retain known and unreported values");
        check(t.Options.Single(o => o.Name == "Flow calibration").Enabled == true &&
            t.Options.Single(o => o.Name == "Vibration calibration").Enabled == false &&
            t.StageSequence.Contains(54) && StageNames.DescribeCode(54) == "Stage 54 (unmapped)",
            "Job settings and unmapped stages are not presented as completed checks");

        store.Apply(Message("""{"nozzle_temper":218.5,"ipcam":{"ipcam_record":"disable"}}"""));
        s = store.Current;
        check(s.Nozzle.Current == 218.5 && s.Nozzle.Target == 220 && s.CameraResolution == "1080p" &&
            s.Telemetry.CameraRecording == false && s.Telemetry.CameraTimelapse == false &&
            s.Telemetry.Plate == 2 && s.ActiveSpool?.Type == "PLA",
            "Partial reports preserve other job, thermal, camera and feeder data");

        store.Apply(Message("""
            {"ams":{"tray_now":"6","ams":[{"id":"1","tray":[{"id":"2","tray_type":"PETG","tray_color":"E87831FF","remain":0}]}]}}
            """));
        check(store.Current.ActiveSpool is { Type: "PETG", TrayId: 6, RemainPercent: 0 } &&
            store.Current.Telemetry.AmsUnitCount == 1, "The active AMS slot replaces the external profile in the dashboard");
        store.Apply(Message("""{"ams":{"tray_now":"255"},"hw_switch_state":0}"""));
        check(store.Current.ActiveSpool is null && store.Current.Telemetry.FilamentDetected == false,
            "No-tray sentinel does not fall back to the external spool");
        store.Apply(Message("""{"ams":{"tray_now":"0","ams":[{"tray":[{"tray_type":"PLA"}]}]}}"""));
        check(store.Current.ActiveSpool is null && store.Current.AmsSpools.Single().TrayId is null,
            "Missing AMS identifiers cannot invent an active first slot");
        store.Apply(Message("""{"ams":{"tray_now":"254","ams":[]}}"""));
        check(store.Current.AmsSpools.Count == 0 && store.Current.ActiveSpool?.Type == "PLA",
            "Explicit empty AMS reports clear removed slots");

        var minimal = new PrinterStateStore();
        minimal.Apply(Message("""{"gcode_state":"RUNNING"}"""));
        s = minimal.Current;
        check(!s.HasNozzleTemperature && !s.HasNozzleTarget && !s.HasProgress && !s.HasLayerCount && !s.HasRemainingTime && s.Fans.Count == 0 &&
            s.Telemetry.SdCardPresent is null && s.Telemetry.CameraRecording is null &&
            !s.Telemetry.HasHealthReport && s.Telemetry.Options.All(o => o.Enabled is null),
            "Missing telemetry is unknown rather than zero, off or healthy");
        minimal.Apply(Message("""{"nozzle_temper":"NaN","bed_temper":0,"big_fan1_speed":100,"sdcard":"unexpected","home_flag":12345,"lights_report":[{"node":"chamber_light","mode":"unknown"}]}"""));
        s = minimal.Current;
        check(!s.HasNozzleTemperature && s.HasBedTemperature && s.Bed.Current == 0 &&
            s.Fans.Count == 0 && s.Telemetry.SdCardPresent is null && !s.HasChamberLight,
            "Malformed readings are distinct from a legitimate zero temperature");
        check(JsonNode.Parse(minimal.RawJson())?["home_flag"]?.GetValue<int>() == 12345,
            "Undecoded fields remain available in the complete report");
        minimal.Reset();
        check(!minimal.Current.HasData && minimal.LastMessageAt is null && minimal.MessageCount == 0,
            "Disconnect clears report freshness and counters");
    }

    private static JsonObject Message(string print) => new() { ["print"] = JsonNode.Parse(print) };
}
