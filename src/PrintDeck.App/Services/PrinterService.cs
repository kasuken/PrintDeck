using System.Collections.ObjectModel;
using System.Text.Json.Nodes;
using PrintDeck.Core;
using PrintDeck.Core.Camera;
using PrintDeck.Core.Diagnostics;
using PrintDeck.Core.Discovery;
using PrintDeck.Core.Files;
using PrintDeck.Core.Mqtt;
using PrintDeck.Core.State;

namespace PrintDeck.Services;

public sealed record LogEntry(DateTimeOffset At, string Kind, string Message)
{
    public string Time => At.ToString("HH:mm:ss");
}

public sealed record TemperatureSample(DateTimeOffset At, double Nozzle, double NozzleTarget, double Bed, double BedTarget);

/// <summary>One printer, one connection: owns the MQTT link, the merged state, the SD card client and history.</summary>
public sealed class PrinterService
{
    public static PrinterService Instance { get; } = new();

    private const int MaxSamples = 900;
    private const int MaxLog = 400;
    private readonly object _gate = new();
    private readonly List<TemperatureSample> _samples = [];
    private readonly List<LogEntry> _log = [];
    private BambuMqttClient? _mqtt;
    private JobState _lastJob = JobState.Unknown;
    private readonly FilePreviewCache _previewCache = new(CacheFolder);

    private PrinterService()
    {
        State.Changed += OnStateChanged;
    }

    public PrinterConnection? Connection { get; private set; }

    public PrinterStateStore State { get; } = new();

    public BambuFileClient? Files { get; private set; }

    public MqttLinkStatus Link => _mqtt?.Status ?? new MqttLinkStatus(MqttLinkState.Disconnected, "Not set up", DateTimeOffset.Now);

    public event Action<MqttLinkStatus>? LinkChanged;
    public event Action<LogEntry>? LogAdded;
    public event Action? HistoryChanged;

    public IReadOnlyList<TemperatureSample> Samples
    {
        get { lock (_gate) return _samples.ToList(); }
    }

    public IReadOnlyList<LogEntry> Log
    {
        get { lock (_gate) return _log.ToList(); }
    }

    internal void LoadDemo(JsonObject report)
    {
        if (!App.IsDemo) throw new InvalidOperationException("Sample telemetry is only available in demo mode.");
        State.Apply(report);
        var s = State.Current;
        var now = DateTimeOffset.Now;
        lock (_gate)
        {
            _samples.Clear();
            for (var i = 0; i <= 120; i++)
                _samples.Add(new TemperatureSample(now.AddSeconds((i - 120) * 5),
                    s.Nozzle.Current - Math.Max(0, 20 - i) * 1.6 + Math.Sin(i * 0.6) * 0.4, s.Nozzle.Target,
                    s.Bed.Current + Math.Sin(i * 0.3) * 0.15, s.Bed.Target));
        }
    }

    public async Task ConnectAsync(PrinterConnection connection)
    {
        if (App.IsDemo) throw new InvalidOperationException("Printer connections are disabled in demo mode.");
        await DisconnectAsync().ConfigureAwait(false);

        if (string.IsNullOrEmpty(connection.Serial))
        {
            AddLog("info", "Reading the printer's serial number from its certificate…");
            var serial = await PrinterDiagnostics.ReadSerialFromCertificateAsync(connection.Host).ConfigureAwait(false);
            if (serial is null) throw new InvalidOperationException("Could not read the serial number from the printer.");
            connection = connection with { Serial = serial };
        }

        Connection = connection;
        Files = new BambuFileClient(connection);
        _mqtt = new BambuMqttClient(connection);
        _mqtt.StatusChanged += s =>
        {
            AddLog(s.State is MqttLinkState.Connected ? "ok" : s.State is MqttLinkState.Connecting ? "info" : "warn", s.Message);
            LinkChanged?.Invoke(s);
        };
        _mqtt.MessageReceived += State.Apply;
        AddLog("info", $"Using printer {connection.Serial} at {connection.Host}");
        _savedAnnouncement = SettingsStore.LoadAnnouncement();
        _announcer = new StudioAnnouncer(BuildAnnouncement);
        _announcer.Start(connection.Host);
        await _mqtt.StartAsync().ConfigureAwait(false);
    }

    private StudioAnnouncer? _announcer;
    private string? _savedAnnouncement;

    /// <summary>When PrintDeck last passed the printer's announcement to Bambu Studio, or null if it hasn't.</summary>
    public DateTimeOffset? AnnouncedToStudioAt => _announcer?.LastSentAt;

    /// <summary>
    /// The announcement to pass to Bambu Studio: the printer's own one when Diagnostics has captured it,
    /// otherwise one built from the printer's status. Nothing is sent while the printer is offline,
    /// so Studio never lists a printer that isn't there.
    /// </summary>
    private string? BuildAnnouncement()
    {
        if (Connection is not { } c || !SettingsStore.HelpStudioFindPrinter) return null;
        if (_mqtt?.Status.State != MqttLinkState.Connected) return null;
        var s = State.Current;
        if (!s.HasData) return null;

        if (PrinterDiagnostics.LastAnnouncement is { } heard && PrinterAnnouncement.Matches(heard.Packet, c)
            && heard.Packet != _savedAnnouncement)
        {
            _savedAnnouncement = heard.Packet;
            try { SettingsStore.SaveAnnouncement(heard.Packet); } catch { /* keep it in memory */ }
        }

        var signal = s.WifiSignal.Replace("dBm", "", StringComparison.OrdinalIgnoreCase).Trim();
        var dbm = signal.Length > 0 ? signal : null;
        if (_savedAnnouncement is { } saved && PrinterAnnouncement.Matches(saved, c))
            return PrinterAnnouncement.WithSignal(saved, dbm);

        var code = PrinterAnnouncement.ModelCodeFor(s.Model);
        if (code is null || string.IsNullOrEmpty(s.FirmwareVersion)) return null;
        var name = s.Model.Replace("Bambu Lab", "", StringComparison.OrdinalIgnoreCase).Trim();
        return PrinterAnnouncement.Build(c, code, name, s.FirmwareVersion, dbm);
    }

    /// <summary>A Diagnostics row saying whether PrintDeck is helping Bambu Studio find the printer.</summary>
    public DiagnosticResult DescribeStudioHelper()
    {
        const string title = "Helping Bambu Studio find the printer";
        if (!SettingsStore.HelpStudioFindPrinter)
            return new(title, CheckOutcome.Skipped, "Off.",
                "If Studio can't find the printer, turn on \"Help Bambu Studio find the printer\" in Settings.");

        // The discovery check that just ran may have captured the printer's own announcement; use it straight away.
        _ = BuildAnnouncement();
        var source = _savedAnnouncement is { } saved && Connection is { } c && PrinterAnnouncement.Matches(saved, c)
            ? "the printer's own announcement"
            : "an announcement built from the printer's status";
        return _announcer?.LastSentAt is { } at
            ? new(title, CheckOutcome.Pass, $"Passing {source} to Studio on this PC every 5 seconds; last sent at {at:HH:mm:ss}.")
            : new(title, CheckOutcome.Warning, "Nothing sent yet: PrintDeck needs a working connection and the printer's model and firmware first.",
                "Run the checks again after PrintDeck shows Connected.");
    }

    public async Task DisconnectAsync()
    {
        if (_announcer is not null)
        {
            await _announcer.DisposeAsync().ConfigureAwait(false);
            _announcer = null;
        }
        if (_mqtt is not null)
        {
            await _mqtt.DisposeAsync().ConfigureAwait(false);
            _mqtt = null;
        }
        if (Files is not null)
        {
            await Files.DisposeAsync().ConfigureAwait(false);
            Files = null;
        }
        State.Reset();
        Connection = null;
        _lastJob = JobState.Unknown;
        lock (_gate) _samples.Clear();
        LinkChanged?.Invoke(Link);
    }

    public BambuCameraClient? CreateCamera() => Connection is null ? null : new BambuCameraClient(Connection);

    public static string CacheFolder => Path.Combine(SettingsStore.Folder, "cache");

    /// <summary>Reuses previews by printer, full remote path, size and modification time.</summary>
    public Task<string> GetCachedCopyAsync(RemoteEntry entry, CancellationToken ct = default)
    {
        if (Files is not { } files || Connection is not { } connection) throw new InvalidOperationException("Not connected");
        return _previewCache.GetAsync(connection, entry, (local, token) => files.DownloadAsync(entry.FullPath, local, null, token), ct);
    }

    /// <summary>
    /// The thumbnail of the plate that is printing, read from the sliced file on the SD card.
    /// Bambu Studio uploads jobs as "&lt;job name&gt;.gcode.3mf" in the root folder.
    /// </summary>
    public async Task<byte[]?> GetJobThumbnailAsync(PrinterSnapshot s, CancellationToken ct = default)
    {
        if (Files is not { } files || string.IsNullOrEmpty(s.JobName)) return null;
        var fileName = s.JobName.EndsWith(".3mf", StringComparison.OrdinalIgnoreCase) ? s.JobName : s.JobName + ".gcode.3mf";
        try
        {
            var entry = (await files.ListAsync("/", ct).ConfigureAwait(false))
                .FirstOrDefault(e => string.Equals(e.Name, fileName, StringComparison.OrdinalIgnoreCase));
            if (entry is null || entry.Size > 80L * 1024 * 1024) return null;
            var info = SlicedFileInfo.Read(await GetCachedCopyAsync(entry, ct).ConfigureAwait(false));
            var plateMatch = System.Text.RegularExpressions.Regex.Match(s.GcodeFile, @"plate_(\d+)");
            var plate = plateMatch.Success
                ? info.Plates.FirstOrDefault(p => p.Index == int.Parse(plateMatch.Groups[1].Value))
                : info.Plates.FirstOrDefault(p => p.HasGcode);
            return (plate ?? info.Plates.FirstOrDefault(p => p.HasGcode))?.Thumbnail;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            AddLog("info", $"No thumbnail for {fileName}: {ex.Message}");
            return null;
        }
    }

    public Task RefreshAsync() => _mqtt?.RequestFullReportAsync() ?? Task.CompletedTask;

    /// <summary>Sends a command and logs both the request and the printer's reply.</summary>
    public async Task<CommandReply> SendAsync(JsonObject command, string description)
    {
        if (_mqtt is null) return new CommandReply(false, "offline", "Not connected", null);
        AddLog("cmd", description);
        var reply = await _mqtt.PublishAsync(command).ConfigureAwait(false);
        AddLog(reply.Succeeded ? "ok" : "warn", $"{description}: {reply.Describe()}");
        if (reply.Raw is not null) AddLog("info", $"Printer reply: {reply.Raw.ToJsonString()}");
        return reply;
    }

    public void AddLog(string kind, string message)
    {
        var entry = new LogEntry(DateTimeOffset.Now, kind, message);
        lock (_gate)
        {
            _log.Add(entry);
            if (_log.Count > MaxLog) _log.RemoveRange(0, _log.Count - MaxLog);
        }
        LogAdded?.Invoke(entry);
    }

    private void OnStateChanged(PrinterSnapshot s)
    {
        if (!s.HasNozzleTemperature || !s.HasNozzleTarget || !s.HasBedTemperature || !s.HasBedTarget) return;
        lock (_gate)
        {
            var last = _samples.Count > 0 ? _samples[^1] : null;
            if (last is null || (DateTimeOffset.Now - last.At).TotalSeconds >= 2)
            {
                _samples.Add(new TemperatureSample(DateTimeOffset.Now, s.Nozzle.Current, s.Nozzle.Target, s.Bed.Current, s.Bed.Target));
                if (_samples.Count > MaxSamples) _samples.RemoveRange(0, _samples.Count - MaxSamples);
            }
        }
        HistoryChanged?.Invoke();

        if (s.Job != _lastJob && _lastJob != JobState.Unknown && s.Job != JobState.Unknown)
            AddLog("info", $"Printer state changed: {_lastJob} → {s.Job}{(string.IsNullOrEmpty(s.JobName) ? "" : $" ({s.JobName})")}");
        _lastJob = s.Job;
    }
}
