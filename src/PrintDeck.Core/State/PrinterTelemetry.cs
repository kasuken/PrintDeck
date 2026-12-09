namespace PrintDeck.Core.State;

public sealed record PrintOption(string Name, bool? Enabled);

/// <summary>Optional report fields. Null means unreported or unrecognised, never "off".</summary>
public sealed record PrinterTelemetry
{
    public string PrintType { get; init; } = "";
    public string BedType { get; init; } = "";
    public int? Plate { get; init; }
    public int? PreparationPercent { get; init; }
    public IReadOnlyList<int> StageSequence { get; init; } = [];
    public IReadOnlyList<PrintOption> Options { get; init; } = [];
    public int? ActiveTray { get; init; }
    public int? TargetTray { get; init; }
    public int? AmsUnitCount { get; init; }
    public int? AmsStatus { get; init; }
    public int? RfidStatus { get; init; }
    public bool? FilamentDetected { get; init; }
    public bool? UseAms { get; init; }
    public double? FlowK { get; init; }
    public bool? SdCardPresent { get; init; }
    public bool? CameraRecording { get; init; }
    public bool? CameraTimelapse { get; init; }
    public bool? RemoteCameraService { get; init; }
    public string UploadStatus { get; init; } = "";
    public int? UploadPercent { get; init; }
    public string UploadMessage { get; init; } = "";
    public string UpgradeStatus { get; init; } = "";
    public int? UpgradePercent { get; init; }
    public bool? UpgradeRequired { get; init; }
    public string UpgradeMessage { get; init; } = "";
    public int? PrinterQueueTotal { get; init; }
    public long? PrinterTimeCounter { get; init; }
    public bool HasHealthReport { get; init; }
}
