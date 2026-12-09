using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using MQTTnet;
using MQTTnet.Formatter;

namespace PrintDeck.Core.Mqtt;

public enum MqttLinkState { Disconnected, Connecting, Connected, Refused, AuthFailed, Error }

public sealed record MqttLinkStatus(MqttLinkState State, string Message, DateTimeOffset At);

/// <summary>The printer's answer to a command, matched by sequence_id.</summary>
public sealed record CommandReply(bool Answered, string? Result, string? Reason, JsonObject? Raw)
{
    public bool Succeeded => Answered && string.Equals(Result, "success", StringComparison.OrdinalIgnoreCase);

    public string? ErrorCode => Raw?["err_code"]?.ToString() is { Length: > 0 } e && e != "0" ? e : null;

    public string Describe() => !Answered
        ? "The printer did not reply. On recent firmware, commands from other apps may need Developer Mode."
        : Succeeded ? "The printer accepted the command."
        : Result is null ? "The printer replied without saying whether it accepted the command. Check the printer."
        : $"The printer refused the command: {Result}{(string.IsNullOrEmpty(Reason) ? "" : $" ({Reason})")}{(ErrorCode is null ? "" : $", error {ErrorCode}")}";
}

/// <summary>
/// MQTT link to a Bambu Lab printer in LAN mode: TLS on port 8883, user "bblp", password = access code.
/// Subscribes only to the report topic: the printer drops clients that subscribe to its request topic.
/// </summary>
public sealed class BambuMqttClient : IAsyncDisposable
{
    private readonly PrinterConnection _connection;
    private readonly IMqttClient _client;
    private readonly ConcurrentDictionary<string, TaskCompletionSource<JsonObject>> _pending = new();
    private readonly CancellationTokenSource _lifetime = new();
    private int _sequence = Random.Shared.Next(1_000_000_000, 1_500_000_000);
    private bool _stopping;

    public BambuMqttClient(PrinterConnection connection)
    {
        _connection = connection;
        _client = new MqttClientFactory().CreateMqttClient();
        _client.ApplicationMessageReceivedAsync += OnMessageAsync;
        _client.DisconnectedAsync += OnDisconnectedAsync;
    }

    /// <summary>Raised for every JSON message on the report topic (full or partial).</summary>
    public event Action<JsonObject>? MessageReceived;

    public event Action<MqttLinkStatus>? StatusChanged;

    public MqttLinkStatus Status { get; private set; } = new(MqttLinkState.Disconnected, "Not connected", DateTimeOffset.Now);

    public bool IsConnected => _client.IsConnected;

    /// <summary>Connects, subscribes and asks for a full report. Keeps reconnecting in the background until disposed.</summary>
    public async Task StartAsync()
    {
        _stopping = false;
        await ConnectOnceAsync().ConfigureAwait(false);
        if (!_client.IsConnected) _ = ReconnectLoopAsync();
    }

    public async Task StopAsync()
    {
        _stopping = true;
        if (_client.IsConnected)
        {
            try { await _client.DisconnectAsync().ConfigureAwait(false); } catch { /* already gone */ }
        }
        SetStatus(MqttLinkState.Disconnected, "Disconnected");
    }

    /// <summary>Requests a full status report ("pushall"). Read-only.</summary>
    public Task RequestFullReportAsync() =>
        PublishAsync(new JsonObject { ["pushing"] = new JsonObject { ["command"] = "pushall" } }, waitForReply: false);

    /// <summary>Requests firmware module versions ("get_version"). Read-only.</summary>
    public Task<CommandReply> RequestVersionAsync() =>
        PublishAsync(new JsonObject { ["info"] = new JsonObject { ["command"] = "get_version" } }, waitForReply: true);

    /// <summary>
    /// Publishes a command such as <c>{"print":{"command":"pause"}}</c>. A sequence_id is added and,
    /// when <paramref name="waitForReply"/> is set, the matching reply from the report topic is returned.
    /// </summary>
    public async Task<CommandReply> PublishAsync(JsonObject command, bool waitForReply = true, TimeSpan? timeout = null)
    {
        if (!_client.IsConnected) return new CommandReply(false, "offline", "Not connected to the printer", null);

        var (section, body) = command.Select(kv => (kv.Key, kv.Value as JsonObject)).First();
        if (body is null) throw new ArgumentException("Command must be { \"section\": { ... } }", nameof(command));

        var seq = Interlocked.Increment(ref _sequence).ToString();
        body["sequence_id"] = seq;

        TaskCompletionSource<JsonObject>? waiter = null;
        if (waitForReply)
        {
            waiter = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pending[Key(section, body["command"]?.ToString(), seq)] = waiter;
        }

        var message = new MqttApplicationMessageBuilder()
            .WithTopic(_connection.RequestTopic)
            .WithPayload(Encoding.UTF8.GetBytes(command.ToJsonString()))
            .Build();
        await _client.PublishAsync(message, _lifetime.Token).ConfigureAwait(false);

        if (waiter is null) return new CommandReply(true, null, null, null);

        var finished = await Task.WhenAny(waiter.Task, Task.Delay(timeout ?? TimeSpan.FromSeconds(8))).ConfigureAwait(false);
        _pending.TryRemove(Key(section, body["command"]?.ToString(), seq), out _);
        if (finished != waiter.Task) return new CommandReply(false, null, null, null);

        var reply = waiter.Task.Result;
        return new CommandReply(true, reply["result"]?.ToString(), reply["reason"]?.ToString(), reply);
    }

    // The command name is part of the key: push_status messages carry their own, unrelated sequence_id.
    private static string Key(string section, string? command, string seq) => $"{section}:{command}:{seq}";

    private async Task ConnectOnceAsync()
    {
        SetStatus(MqttLinkState.Connecting, $"Connecting to {_connection.Host}:{PrinterConnection.MqttPort}…");
        var options = new MqttClientOptionsBuilder()
            .WithTcpServer(_connection.Host, PrinterConnection.MqttPort)
            .WithCredentials(PrinterConnection.UserName, _connection.AccessCode)
            .WithClientId($"printdeck-{Guid.NewGuid():N}"[..20])
            .WithProtocolVersion(MqttProtocolVersion.V311)
            .WithKeepAlivePeriod(TimeSpan.FromSeconds(30))
            .WithTimeout(TimeSpan.FromSeconds(10))
            .WithCleanSession()
            // The printer's certificate is signed by Bambu Lab's private CA, not a public one.
            .WithTlsOptions(tls => tls.UseTls().WithCertificateValidationHandler(_ => true))
            .Build();

        try
        {
            var result = await _client.ConnectAsync(options, _lifetime.Token).ConfigureAwait(false);
            if (result.ResultCode != MqttClientConnectResultCode.Success)
            {
                var auth = result.ResultCode is MqttClientConnectResultCode.BadUserNameOrPassword or MqttClientConnectResultCode.NotAuthorized;
                SetStatus(auth ? MqttLinkState.AuthFailed : MqttLinkState.Error,
                    auth ? "The printer rejected the access code." : $"Connection rejected: {result.ResultCode}");
                return;
            }

            await _client.SubscribeAsync(new MqttClientSubscribeOptionsBuilder().WithTopicFilter(_connection.ReportTopic).Build(),
                _lifetime.Token).ConfigureAwait(false);
            SetStatus(MqttLinkState.Connected, "Connected");
            await RequestFullReportAsync().ConfigureAwait(false);
            _ = RequestVersionAsync();
        }
        catch (Exception ex) when (FindSocketError(ex) == SocketError.ConnectionRefused)
        {
            SetStatus(MqttLinkState.Refused,
                "The printer refused the MQTT connection (port 8883). Check that LAN Only Mode is on, or restart the printer.");
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or TimeoutException || ex.GetType().Name.Contains("Mqtt"))
        {
            var auth = ex.Message.Contains("BadUserNameOrPassword", StringComparison.OrdinalIgnoreCase)
                    || ex.Message.Contains("NotAuthorized", StringComparison.OrdinalIgnoreCase);
            SetStatus(auth ? MqttLinkState.AuthFailed : MqttLinkState.Error,
                auth ? "The printer rejected the access code." : $"Could not connect: {Flatten(ex)}");
        }
        catch (Exception ex)
        {
            SetStatus(MqttLinkState.Error, $"Could not connect: {Flatten(ex)}");
        }
    }

    private async Task ReconnectLoopAsync()
    {
        var delay = TimeSpan.FromSeconds(3);
        while (!_stopping && !_lifetime.IsCancellationRequested && !_client.IsConnected)
        {
            try { await Task.Delay(delay, _lifetime.Token).ConfigureAwait(false); } catch (OperationCanceledException) { return; }
            if (_stopping) return;
            await ConnectOnceAsync().ConfigureAwait(false);
            delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 30));
        }
    }

    private Task OnDisconnectedAsync(MqttClientDisconnectedEventArgs e)
    {
        foreach (var waiter in _pending.Values) waiter.TrySetCanceled();
        _pending.Clear();
        if (_stopping || _lifetime.IsCancellationRequested) return Task.CompletedTask;
        if (e.ClientWasConnected)
        {
            SetStatus(MqttLinkState.Connecting, $"Connection lost ({e.Reason}). Reconnecting…");
            _ = ReconnectLoopAsync();
        }
        return Task.CompletedTask;
    }

    private Task OnMessageAsync(MqttApplicationMessageReceivedEventArgs e)
    {
        JsonObject? json;
        try
        {
            json = JsonNode.Parse(e.ApplicationMessage.ConvertPayloadToString() ?? "") as JsonObject;
        }
        catch
        {
            return Task.CompletedTask;
        }
        if (json is null) return Task.CompletedTask;

        foreach (var (section, node) in json)
        {
            if (node is JsonObject body && body["sequence_id"]?.ToString() is { } seq
                && _pending.TryRemove(Key(section, body["command"]?.ToString(), seq), out var waiter))
            {
                waiter.TrySetResult(body);
            }
        }

        MessageReceived?.Invoke(json);
        return Task.CompletedTask;
    }

    private void SetStatus(MqttLinkState state, string message)
    {
        Status = new MqttLinkStatus(state, message, DateTimeOffset.Now);
        StatusChanged?.Invoke(Status);
    }

    private static SocketError? FindSocketError(Exception ex)
    {
        for (var e = ex; e is not null; e = e.InnerException)
            if (e is SocketException se) return se.SocketErrorCode;
        return null;
    }

    private static string Flatten(Exception ex)
    {
        var inner = ex;
        while (inner.InnerException is not null) inner = inner.InnerException;
        return inner.Message;
    }

    public async ValueTask DisposeAsync()
    {
        _stopping = true;
        _lifetime.Cancel();
        try { if (_client.IsConnected) await _client.DisconnectAsync().ConfigureAwait(false); } catch { }
        _client.Dispose();
        _lifetime.Dispose();
    }
}
