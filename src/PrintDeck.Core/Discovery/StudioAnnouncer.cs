using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace PrintDeck.Core.Discovery;

/// <summary>
/// The SSDP-style "NOTIFY" a Bambu Lab printer broadcasts on UDP 2021 every few seconds.
/// Bambu Studio lists a LAN printer only after it hears one of these.
/// </summary>
public static partial class PrinterAnnouncement
{
    public const int StudioPort = 2021;

    // Bambu's model codes, as they appear in DevModel.bambu.com.
    private static readonly (string Name, string Code)[] ModelCodes =
    [
        ("A1 mini", "N1"), ("A1", "N2S"), ("P1P", "C11"), ("P1S", "C12"),
        ("X1E", "C13"), ("X1 Carbon", "BL-P001"), ("X1C", "BL-P001"), ("X1", "BL-P002"),
    ];

    /// <summary>The model code for a product name such as "Bambu Lab A1 mini", or null when unknown.</summary>
    public static string? ModelCodeFor(string? productName)
    {
        if (string.IsNullOrWhiteSpace(productName)) return null;
        var name = productName.Replace("Bambu Lab", "", StringComparison.OrdinalIgnoreCase).Trim();
        return ModelCodes.FirstOrDefault(m => name.Equals(m.Name, StringComparison.OrdinalIgnoreCase)).Code;
    }

    /// <summary>Builds an announcement from what the printer reports over MQTT. Used until a real one has been captured.</summary>
    public static string Build(PrinterConnection c, string modelCode, string name, string firmware, string? signalDbm) =>
        "NOTIFY * HTTP/1.1\r\n" +
        "HOST: 239.255.255.250:1900\r\n" +
        "Server: UPnP/1.0\r\n" +
        $"Location: {c.Host}\r\n" +
        "NT: urn:bambulab-com:device:3dprinter:1\r\n" +
        $"USN: {c.Serial}\r\n" +
        "Cache-Control: max-age=1800\r\n" +
        $"DevModel.bambu.com: {modelCode}\r\n" +
        $"DevName.bambu.com: {name}\r\n" +
        $"DevSignal.bambu.com: {signalDbm ?? "-50"}\r\n" +
        "DevConnect.bambu.com: lan\r\n" +
        "DevBind.bambu.com: free\r\n" +
        "Devseclink.bambu.com: secure\r\n" +
        $"DevVersion.bambu.com: {firmware}\r\n" +
        "DevCap.bambu.com: 1\r\n\r\n";

    /// <summary>A header value from an announcement, e.g. "USN" or "DevModel.bambu.com".</summary>
    public static string? Header(string packet, string name)
    {
        var m = Regex.Match(packet, $@"^{Regex.Escape(name)}:\s*(.*?)\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value : null;
    }

    /// <summary>True when a captured announcement belongs to this printer at this address.</summary>
    public static bool Matches(string packet, PrinterConnection c) =>
        string.Equals(Header(packet, "USN"), c.Serial, StringComparison.OrdinalIgnoreCase)
        && Header(packet, "Location") == c.Host;

    /// <summary>Replaces the Wi-Fi signal in a captured announcement with the current one.</summary>
    public static string WithSignal(string packet, string? signalDbm) =>
        signalDbm is null ? packet : SignalHeader().Replace(packet, $"${{1}}{signalDbm}");

    [GeneratedRegex(@"(?im)^(DevSignal\.bambu\.com:\s*)\S+")]
    private static partial Regex SignalHeader();
}

/// <summary>
/// Repeats the printer's announcement to Bambu Studio on this PC, so Studio finds the printer
/// even when the router drops the printer's own broadcasts. Packets go only to this PC's own
/// addresses (loopback and the address on the printer's subnet); nothing is sent onto the network.
/// </summary>
public sealed class StudioAnnouncer : IAsyncDisposable
{
    private readonly Func<string?> _packet;
    private readonly TimeSpan _interval;
    private readonly CancellationTokenSource _stop = new();
    private Task? _loop;

    /// <param name="packet">Returns the announcement to send, or null to skip this round (printer offline or unknown).</param>
    public StudioAnnouncer(Func<string?> packet, TimeSpan? interval = null)
    {
        _packet = packet;
        _interval = interval ?? TimeSpan.FromSeconds(5);
    }

    public DateTimeOffset? LastSentAt { get; private set; }

    public int SentCount { get; private set; }

    public string? LastError { get; private set; }

    public bool IsRunning => _loop is { IsCompleted: false };

    public void Start(string printerHost) => _loop ??= RunAsync(printerHost, _stop.Token);

    private async Task RunAsync(string printerHost, CancellationToken ct)
    {
        using var udp = new UdpClient(AddressFamily.InterNetwork);
        while (!ct.IsCancellationRequested)
        {
            var packet = _packet();
            if (packet is not null)
            {
                var bytes = Encoding.UTF8.GetBytes(packet);
                var sent = false;
                foreach (var target in Targets(printerHost))
                {
                    try
                    {
                        await udp.SendAsync(bytes, new IPEndPoint(target, PrinterAnnouncement.StudioPort), ct).ConfigureAwait(false);
                        sent = true;
                    }
                    catch (SocketException ex)
                    {
                        LastError = ex.Message;
                    }
                }
                if (sent)
                {
                    LastSentAt = DateTimeOffset.Now;
                    SentCount++;
                    LastError = null;
                }
            }

            try { await Task.Delay(_interval, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
    }

    /// <summary>Loopback, plus this PC's own address on the printer's subnet (Studio listens on both).</summary>
    public static IEnumerable<IPAddress> Targets(string printerHost)
    {
        yield return IPAddress.Loopback;
        if (!IPAddress.TryParse(printerHost, out var printer)) yield break;
        var p = printer.GetAddressBytes();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up) continue;
            foreach (var u in nic.GetIPProperties().UnicastAddresses)
            {
                if (u.Address.AddressFamily != AddressFamily.InterNetwork || u.IPv4Mask is null) continue;
                var a = u.Address.GetAddressBytes();
                var m = u.IPv4Mask.GetAddressBytes();
                if (Enumerable.Range(0, 4).All(i => (a[i] & m[i]) == (p[i] & m[i])))
                    yield return u.Address;
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        if (_loop is not null)
        {
            try { await _loop.ConfigureAwait(false); } catch { /* stopping */ }
        }
        _stop.Dispose();
    }
}
