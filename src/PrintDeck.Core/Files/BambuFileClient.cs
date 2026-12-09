using FluentFTP;
using FluentFTP.Exceptions;

namespace PrintDeck.Core.Files;

public sealed record RemoteEntry(string Name, string FullPath, bool IsDirectory, long Size, DateTime? Modified)
{
    public bool IsSlicedFile => Name.EndsWith(".gcode.3mf", StringComparison.OrdinalIgnoreCase);
    public bool IsGcode => Name.EndsWith(".gcode", StringComparison.OrdinalIgnoreCase);
    public bool IsPrintable => IsSlicedFile || IsGcode;
    public bool IsVideo => Name.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) || Name.EndsWith(".avi", StringComparison.OrdinalIgnoreCase);
    public bool IsImage => Name.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || Name.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// SD card access over implicit FTPS (port 990, user "bblp"). The printer serves one session well,
/// so all operations share one connection and run one at a time.
/// </summary>
public sealed class BambuFileClient : IAsyncDisposable
{
    private readonly PrinterConnection _connection;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private AsyncFtpClient? _client;

    public BambuFileClient(PrinterConnection connection) => _connection = connection;

    public async Task<IReadOnlyList<RemoteEntry>> ListAsync(string path = "/", CancellationToken ct = default) =>
        await RunAsync(async c =>
        {
            var items = await c.GetListing(path, FtpListOption.Auto, ct).ConfigureAwait(false);
            return (IReadOnlyList<RemoteEntry>)items
                .Where(i => i.Type is FtpObjectType.File or FtpObjectType.Directory && i.Name is not "." and not "..")
                .Select(i => new RemoteEntry(i.Name, i.FullName, i.Type == FtpObjectType.Directory, i.Size,
                    i.Modified == DateTime.MinValue ? null : i.Modified))
                .OrderByDescending(e => e.IsDirectory)
                .ThenByDescending(e => e.Modified ?? DateTime.MinValue)
                .ToList();
        }, ct).ConfigureAwait(false);

    public Task UploadAsync(string localPath, string remotePath, IProgress<double>? progress = null, CancellationToken ct = default) =>
        RunAsync(async c =>
        {
            var status = await c.UploadFile(localPath, remotePath, FtpRemoteExists.Overwrite, createRemoteDir: true,
                FtpVerify.None, Wrap(progress), ct).ConfigureAwait(false);
            if (status == FtpStatus.Failed) throw new IOException($"Upload of {Path.GetFileName(localPath)} failed.");
            return true;
        }, ct);

    public Task DownloadAsync(string remotePath, string localPath, IProgress<double>? progress = null, CancellationToken ct = default) =>
        RunAsync(async c =>
        {
            var status = await c.DownloadFile(localPath, remotePath, FtpLocalExists.Overwrite, FtpVerify.None,
                Wrap(progress), ct).ConfigureAwait(false);
            if (status == FtpStatus.Failed) throw new IOException($"Download of {remotePath} failed.");
            return true;
        }, ct);

    public Task DeleteAsync(RemoteEntry entry, CancellationToken ct = default) =>
        RunAsync(async c =>
        {
            if (entry.IsDirectory) await c.DeleteDirectory(entry.FullPath, ct).ConfigureAwait(false);
            else await c.DeleteFile(entry.FullPath, ct).ConfigureAwait(false);
            return true;
        }, ct);

    public Task RenameAsync(string remotePath, string newName, CancellationToken ct = default) =>
        RunAsync(async c =>
        {
            var dir = remotePath[..(remotePath.LastIndexOf('/') + 1)];
            await c.Rename(remotePath, dir + newName, ct).ConfigureAwait(false);
            return true;
        }, ct);

    public Task CreateFolderAsync(string remotePath, CancellationToken ct = default) =>
        RunAsync(c => c.CreateDirectory(remotePath, ct), ct);

    public Task<long> GetSizeAsync(string remotePath, CancellationToken ct = default) =>
        RunAsync(c => c.GetFileSize(remotePath, -1, ct), ct);

    private async Task<T> RunAsync<T>(Func<AsyncFtpClient, Task<T>> action, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    var client = await EnsureConnectedAsync(ct).ConfigureAwait(false);
                    return await action(client).ConfigureAwait(false);
                }
                catch (Exception ex) when (attempt == 0 && ex is not OperationCanceledException && IsConnectionProblem(ex))
                {
                    // The printer closes idle sessions; reconnect once and retry.
                    await ResetAsync().ConfigureAwait(false);
                }
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<AsyncFtpClient> EnsureConnectedAsync(CancellationToken ct)
    {
        if (_client is { IsConnected: true }) return _client;
        await ResetAsync().ConfigureAwait(false);

        var client = new AsyncFtpClient(_connection.Host, PrinterConnection.UserName, _connection.AccessCode, PrinterConnection.FtpsPort);
        client.Config.EncryptionMode = FtpEncryptionMode.Implicit;
        client.Config.DataConnectionEncryption = true;
        client.Config.ValidateAnyCertificate = true; // printer certificate comes from Bambu Lab's private CA
        client.Config.DataConnectionType = FtpDataConnectionType.PASV;
        client.Config.ConnectTimeout = 10_000;
        client.Config.ReadTimeout = 30_000;
        client.Config.DataConnectionConnectTimeout = 15_000;
        client.Config.DataConnectionReadTimeout = 30_000;
        await client.Connect(ct).ConfigureAwait(false);
        _client = client;
        return client;
    }

    private async Task ResetAsync()
    {
        if (_client is null) return;
        try { await _client.Disconnect().ConfigureAwait(false); } catch { }
        _client.Dispose();
        _client = null;
    }

    private static bool IsConnectionProblem(Exception ex) =>
        ex is IOException or TimeoutException or System.Net.Sockets.SocketException or FtpException
        || ex.InnerException is IOException or System.Net.Sockets.SocketException;

    private static IProgress<FtpProgress>? Wrap(IProgress<double>? progress) =>
        progress is null ? null : new Progress<FtpProgress>(p => progress.Report(Math.Max(0, p.Progress)));

    public async ValueTask DisposeAsync()
    {
        await ResetAsync().ConfigureAwait(false);
        _gate.Dispose();
    }
}
