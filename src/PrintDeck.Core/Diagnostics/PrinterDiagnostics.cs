using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using PrintDeck.Core.Camera;
using PrintDeck.Core.Files;
using PrintDeck.Core.Mqtt;

namespace PrintDeck.Core.Diagnostics;

public enum CheckOutcome { Pass, Warning, Fail, Skipped }

public sealed record DiagnosticResult(string Title, CheckOutcome Outcome, string Detail, string? Hint = null, TimeSpan? Duration = null);

/// <summary>
/// The connection checks that are otherwise done by hand when Bambu Studio says
/// "Connecting…" or "Synchronizing device information". Everything here is read-only.
/// </summary>
public static class PrinterDiagnostics
{
    /// <summary>The last real announcement heard from the printer during a discovery check, and when.</summary>
    public static (string Packet, DateTimeOffset At)? LastAnnouncement { get; private set; }

    public static async IAsyncEnumerable<DiagnosticResult> RunAllAsync(PrinterConnection c,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        yield return await PingAsync(c.Host).ConfigureAwait(false);
        yield return LocalNetwork(c.Host);
        yield return await PortAsync(c.Host, PrinterConnection.MqttPort, "MQTT: status and commands", ct).ConfigureAwait(false);
        yield return await PortAsync(c.Host, PrinterConnection.FtpsPort, "FTPS: SD card", ct).ConfigureAwait(false);
        yield return await PortAsync(c.Host, PrinterConnection.CameraPort, "Camera", ct).ConfigureAwait(false);
        yield return await CertificateAsync(c, ct).ConfigureAwait(false);
        yield return await MqttAsync(c, ct).ConfigureAwait(false);
        yield return await FtpsAsync(c, ct).ConfigureAwait(false);
        yield return await CameraAsync(c, ct).ConfigureAwait(false);
        yield return await DiscoveryAsync(c.Host, TimeSpan.FromSeconds(12), ct).ConfigureAwait(false);
        foreach (var r in BambuStudioChecks(c)) yield return r;
    }

    public static async Task<DiagnosticResult> PingAsync(string host)
    {
        try
        {
            using var ping = new Ping();
            var replies = new List<long>();
            for (var i = 0; i < 3; i++)
            {
                var r = await ping.SendPingAsync(host, 1500).ConfigureAwait(false);
                if (r.Status == IPStatus.Success) replies.Add(r.RoundtripTime);
            }
            return replies.Count == 0
                ? new("Printer answers ping", CheckOutcome.Fail, $"No reply from {host}.",
                    "Check the printer's IP on its network screen; it may have a new address from the router.")
                : new("Printer answers ping", CheckOutcome.Pass, $"{replies.Count}/3 replies, average {replies.Average():0} ms");
        }
        catch (Exception ex)
        {
            return new("Printer answers ping", CheckOutcome.Fail, ex.Message);
        }
    }

    public static DiagnosticResult LocalNetwork(string host)
    {
        if (!IPAddress.TryParse(host, out var printerIp) || printerIp.AddressFamily != AddressFamily.InterNetwork)
            return new("This PC is on the printer's network", CheckOutcome.Skipped, "Printer address is not an IPv4 address.");

        var sameSubnet = new List<string>();
        var virtualAdapters = new List<string>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up
                     && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
                     && n.GetIPProperties().UnicastAddresses.Any(a => a.Address.AddressFamily == AddressFamily.InterNetwork)))
        {
            var desc = $"{nic.Name} {nic.Description}";
            if (Regex.IsMatch(desc, "Hyper-V|vEthernet|WSL|Tailscale|ZeroTier|VPN|VirtualBox|VMware|WireGuard|TAP", RegexOptions.IgnoreCase))
                virtualAdapters.Add(nic.Name);

            foreach (var addr in nic.GetIPProperties().UnicastAddresses.Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork))
            {
                var mask = addr.IPv4Mask.GetAddressBytes();
                var a = addr.Address.GetAddressBytes();
                var p = printerIp.GetAddressBytes();
                if (Enumerable.Range(0, 4).All(i => (a[i] & mask[i]) == (p[i] & mask[i])))
                    sameSubnet.Add($"{nic.Name} ({addr.Address}/{addr.PrefixLength})");
            }
        }

        if (sameSubnet.Count == 0)
            return new("This PC is on the printer's network", CheckOutcome.Warning,
                "No network adapter on this PC is in the printer's subnet.",
                "Bambu Studio finds printers with broadcasts, which do not cross subnets. Add the printer by IP in Studio.");

        var detail = $"Same subnet via {string.Join(", ", sameSubnet)}.";
        return virtualAdapters.Count > 0
            ? new("This PC is on the printer's network", CheckOutcome.Warning,
                detail + $" Also active: {string.Join(", ", virtualAdapters)}.",
                "VPN and virtual adapters can confuse printer discovery. If Studio shows \"Connecting…\", add the printer by IP or disable them.")
            : new("This PC is on the printer's network", CheckOutcome.Pass, detail);
    }

    public static async Task<DiagnosticResult> PortAsync(string host, int port, string label, CancellationToken ct)
    {
        var title = $"Port {port} open ({label})";
        var sw = Stopwatch.StartNew();
        using var tcp = new TcpClient();
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(4));
            await tcp.ConnectAsync(host, port, timeout.Token).ConfigureAwait(false);
            return new(title, CheckOutcome.Pass, $"Open ({sw.ElapsedMilliseconds} ms)", Duration: sw.Elapsed);
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionRefused)
        {
            return new(title, CheckOutcome.Fail, "Refused: the printer is reachable, but nothing is listening on this port.",
                port == PrinterConnection.MqttPort
                    ? "The printer's MQTT service is off. Turn on LAN Only Mode (and Developer Mode if your firmware has it), or power-cycle the printer."
                    : "Power-cycle the printer.", sw.Elapsed);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new(title, CheckOutcome.Fail, "No answer within 4 s (filtered or unreachable).",
                "A firewall or Wi-Fi isolation may block it.", sw.Elapsed);
        }
        catch (Exception ex)
        {
            return new(title, CheckOutcome.Fail, ex.Message, Duration: sw.Elapsed);
        }
    }

    /// <summary>Reads the printer's serial number, which is the CN of its MQTT certificate.</summary>
    public static async Task<string?> ReadSerialFromCertificateAsync(string host, CancellationToken ct = default)
    {
        var cert = await GetCertificateAsync(host, ct).ConfigureAwait(false);
        return cert?.GetNameInfo(X509NameType.SimpleName, false);
    }

    private static async Task<X509Certificate2?> GetCertificateAsync(string host, CancellationToken ct)
    {
        using var tcp = new TcpClient();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(6));
        await tcp.ConnectAsync(host, PrinterConnection.MqttPort, timeout.Token).ConfigureAwait(false);
        X509Certificate2? captured = null;
        await using var ssl = new SslStream(tcp.GetStream(), false, (_, cert, _, _) =>
        {
            if (cert is not null) captured = new X509Certificate2(cert);
            return true;
        });
        await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = host }, timeout.Token).ConfigureAwait(false);
        return captured;
    }

    private static async Task<DiagnosticResult> CertificateAsync(PrinterConnection c, CancellationToken ct)
    {
        const string title = "Printer identity (TLS certificate)";
        try
        {
            var cert = await GetCertificateAsync(c.Host, ct).ConfigureAwait(false);
            if (cert is null) return new(title, CheckOutcome.Fail, "The printer sent no certificate.");
            var cn = cert.GetNameInfo(X509NameType.SimpleName, false);
            var issuer = cert.GetNameInfo(X509NameType.SimpleName, true);
            if (!string.IsNullOrEmpty(c.Serial) && !string.Equals(cn, c.Serial, StringComparison.OrdinalIgnoreCase))
                return new(title, CheckOutcome.Fail, $"Serial {cn} does not match the saved serial {c.Serial}.",
                    "Another device may now use this IP address. Check the IP on the printer's screen.");
            return new(title, CheckOutcome.Pass, $"Serial {cn}, issued by {issuer}, valid until {cert.NotAfter:yyyy-MM-dd}");
        }
        catch (Exception ex)
        {
            return new(title, CheckOutcome.Fail, ex.Message);
        }
    }

    /// <summary>Logs in, waits for a full report and for the firmware version reply: exactly what Bambu Studio's sync waits for.</summary>
    public static async Task<DiagnosticResult> MqttAsync(PrinterConnection c, CancellationToken ct)
    {
        const string title = "MQTT login, full report and version reply";
        var sw = Stopwatch.StartNew();
        await using var client = new BambuMqttClient(c);
        var fullReport = new TaskCompletionSource<TimeSpan>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.MessageReceived += m =>
        {
            if (m["print"] is System.Text.Json.Nodes.JsonObject p && p.Count > 40) fullReport.TrySetResult(sw.Elapsed);
        };
        await client.StartAsync().ConfigureAwait(false);
        if (!client.IsConnected)
        {
            await client.StopAsync().ConfigureAwait(false);
            return new(title, CheckOutcome.Fail, client.Status.Message,
                client.Status.State == MqttLinkState.AuthFailed ? "Re-enter the access code shown on the printer's network screen." : null, sw.Elapsed);
        }

        var version = await client.RequestVersionAsync().ConfigureAwait(false);
        var versionAt = sw.Elapsed;
        var full = await Task.WhenAny(fullReport.Task, Task.Delay(TimeSpan.FromSeconds(8), ct)).ConfigureAwait(false) == fullReport.Task
            ? fullReport.Task.Result : (TimeSpan?)null;
        await client.StopAsync().ConfigureAwait(false);

        if (!version.Answered || full is null)
            return new(title, CheckOutcome.Fail,
                $"Logged in, but {(full is null ? "no full report" : "")}{(full is null && !version.Answered ? " and " : "")}{(!version.Answered ? "no version reply" : "")} arrived within 8 s.",
                "Bambu Studio needs both. Power-cycle the printer.", sw.Elapsed);

        return new(title, CheckOutcome.Pass,
            $"Full report after {full.Value.TotalSeconds:0.0} s, version reply after {versionAt.TotalSeconds:0.0} s. " +
            "If Studio still says \"Synchronizing\", the problem is on Studio's side: restart it or re-add the printer by IP.",
            Duration: sw.Elapsed);
    }

    private static async Task<DiagnosticResult> FtpsAsync(PrinterConnection c, CancellationToken ct)
    {
        const string title = "SD card over FTPS";
        var sw = Stopwatch.StartNew();
        try
        {
            await using var files = new BambuFileClient(c);
            var list = await files.ListAsync("/", ct).ConfigureAwait(false);
            return new(title, CheckOutcome.Pass, $"Logged in and listed {list.Count} entries ({sw.ElapsedMilliseconds} ms)", Duration: sw.Elapsed);
        }
        catch (Exception ex)
        {
            return new(title, CheckOutcome.Fail, ex.Message, "Check the access code and that an SD card is inserted.", sw.Elapsed);
        }
    }

    private static async Task<DiagnosticResult> CameraAsync(PrinterConnection c, CancellationToken ct)
    {
        const string title = "Camera stream";
        var sw = Stopwatch.StartNew();
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(12));
            var frame = await new BambuCameraClient(c).CaptureAsync(timeout.Token).ConfigureAwait(false);
            return new(title, CheckOutcome.Pass, $"Got a {frame.Length / 1024} KB frame after {sw.Elapsed.TotalSeconds:0.0} s", Duration: sw.Elapsed);
        }
        catch (Exception ex)
        {
            return new(title, CheckOutcome.Warning, ex.Message,
                "Only one app can watch the camera at a time. Close the Device tab in Bambu Studio and try again.", sw.Elapsed);
        }
    }

    /// <summary>Listens for the printer's SSDP announcements on UDP 2021, which Bambu Studio uses to find printers.</summary>
    public static async Task<DiagnosticResult> DiscoveryAsync(string host, TimeSpan duration, CancellationToken ct)
    {
        const string title = "Printer discovery broadcast (UDP 2021)";
        try
        {
            using var udp = new UdpClient();
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, 2021));
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(duration);
            var seen = 0;
            string? model = null;
            try
            {
                while (true)
                {
                    var r = await udp.ReceiveAsync(timeout.Token).ConfigureAwait(false);
                    if (r.RemoteEndPoint.Address.ToString() != host) continue;
                    seen++;
                    var text = Encoding.UTF8.GetString(r.Buffer);
                    LastAnnouncement = (text, DateTimeOffset.Now);
                    model ??= Regex.Match(text, @"DevModel\.bambu\.com:\s*(\S+)").Groups[1].Value;
                    if (seen >= 2) break;
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }

            return seen > 0
                ? new(title, CheckOutcome.Pass, $"Received {seen} announcement(s){(string.IsNullOrEmpty(model) ? "" : $" from model {model}")}.")
                : new(title, CheckOutcome.Warning, $"No announcement from {host} in {duration.TotalSeconds:0} s.",
                    "Bambu Studio may not find the printer by itself. Keep \"Help Bambu Studio find the printer\" on in Settings, " +
                    "or check your router's Wi-Fi multicast settings and that Windows Firewall allows PrintDeck on private networks.");
        }
        catch (SocketException ex)
        {
            return new(title, CheckOutcome.Skipped, $"Could not listen on UDP 2021: {ex.Message}");
        }
    }

    /// <summary>Checks Bambu Studio on this PC: running, connected, and whether its saved access code matches.</summary>
    public static IEnumerable<DiagnosticResult> BambuStudioChecks(PrinterConnection c)
    {
        var studio = Process.GetProcessesByName("bambu-studio").FirstOrDefault();
        var exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Bambu Studio", "bambu-studio.exe");
        var version = File.Exists(exe) ? FileVersionInfo.GetVersionInfo(exe).FileVersion : null;

        if (studio is null)
        {
            yield return new("Bambu Studio", CheckOutcome.Skipped,
                version is null ? "Not installed in the default folder." : $"Version {version} is installed but not running.");
        }
        else
        {
            var connected = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpConnections()
                .Any(t => t.RemoteEndPoint.Address.ToString() == c.Host && t.RemoteEndPoint.Port == PrinterConnection.MqttPort
                          && t.State == TcpState.Established);
            yield return connected
                ? new("Bambu Studio", CheckOutcome.Pass, $"Running (version {version ?? "?"}) and connected to the printer.")
                : new("Bambu Studio", CheckOutcome.Warning, $"Running (version {version ?? "?"}) but has no connection to the printer.",
                    "Studio may not have found the printer. In Studio, add it by IP and access code, then restart Studio.");
        }

        var conf = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BambuStudio", "BambuStudio.conf");
        if (!File.Exists(conf) || string.IsNullOrEmpty(c.Serial)) yield break;

        string text;
        try { text = File.ReadAllText(conf); } catch { yield break; }
        var saved = Regex.Match(text, $"\"{Regex.Escape(c.Serial)}\"\\s*:\\s*\"([^\"]*)\"");
        if (!saved.Success)
            yield return new("Access code saved in Bambu Studio", CheckOutcome.Warning, "Studio has no access code saved for this printer.",
                "Add the printer in Studio with its IP and access code.");
        else if (saved.Groups[1].Value != c.AccessCode)
            yield return new("Access code saved in Bambu Studio", CheckOutcome.Fail, "Studio's saved access code differs from the printer's current one.",
                "Remove the printer in Studio and add it again with the current access code.");
        else
            yield return new("Access code saved in Bambu Studio", CheckOutcome.Pass, "Matches the printer's current access code.");
    }
}
