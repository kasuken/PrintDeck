namespace PrintDeck.Core;

/// <summary>How to reach one printer on the local network.</summary>
/// <param name="Host">IP address or host name of the printer.</param>
/// <param name="AccessCode">The LAN access code shown on the printer's network screen.</param>
/// <param name="Serial">The printer's serial number. It is also the CN of the printer's TLS certificate,
/// so it can be read with <see cref="Diagnostics.PrinterDiagnostics.ReadSerialFromCertificateAsync"/>.</param>
public sealed record PrinterConnection(string Host, string AccessCode, string Serial)
{
    public const string UserName = "bblp";
    public const int MqttPort = 8883;
    public const int FtpsPort = 990;
    public const int CameraPort = 6000;

    public string ReportTopic => $"device/{Serial}/report";
    public string RequestTopic => $"device/{Serial}/request";

    public bool IsComplete =>
        !string.IsNullOrWhiteSpace(Host) && !string.IsNullOrWhiteSpace(AccessCode) && !string.IsNullOrWhiteSpace(Serial);
}
