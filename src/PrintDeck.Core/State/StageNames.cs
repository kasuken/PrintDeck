namespace PrintDeck.Core.State;

/// <summary>Human-readable names for the printer's current stage (stg_cur).</summary>
public static class StageNames
{
    private static readonly Dictionary<int, string> Names = new()
    {
        [0] = "Printing",
        [1] = "Auto bed leveling",
        [2] = "Heating the bed",
        [3] = "Vibration compensation",
        [4] = "Changing filament",
        [5] = "Paused (M400)",
        [6] = "Paused: filament ran out",
        [7] = "Heating the nozzle",
        [8] = "Calibrating extrusion",
        [9] = "Scanning bed surface",
        [10] = "Inspecting first layer",
        [11] = "Identifying build plate",
        [12] = "Calibrating micro lidar",
        [13] = "Homing toolhead",
        [14] = "Cleaning nozzle tip",
        [15] = "Checking extruder temperature",
        [16] = "Paused by user",
        [17] = "Paused: front cover fell",
        [18] = "Calibrating micro lidar",
        [19] = "Calibrating extrusion flow",
        [20] = "Paused: nozzle temperature fault",
        [21] = "Paused: bed temperature fault",
        [22] = "Unloading filament",
        [23] = "Paused: skipped step",
        [24] = "Loading filament",
        [25] = "Calibrating motor noise",
        [26] = "Paused: AMS lost",
        [27] = "Paused: hotend fan too slow",
        [28] = "Paused: chamber temperature fault",
        [29] = "Cooling chamber",
        [30] = "Paused by G-code",
        [31] = "Motor noise showoff",
        [32] = "Paused: nozzle covered with filament",
        [33] = "Paused: cutter error",
        [34] = "Paused: first layer error",
        [35] = "Paused: nozzle clog",
    };

    public static string DescribeCode(int code) => Names.TryGetValue(code, out var name) ? name : $"Stage {code} (unmapped)";

    public static string Describe(int code, JobState job)
    {
        if (Names.TryGetValue(code, out var name) && !(code == 0 && job is not JobState.Running)) return name;
        return job switch
        {
            JobState.Idle => "Ready",
            JobState.Preparing => "Preparing",
            JobState.Running => "Printing",
            JobState.Paused => "Paused",
            JobState.Finished => "Finished",
            JobState.Failed => "Failed",
            _ => "Unknown",
        };
    }
}
