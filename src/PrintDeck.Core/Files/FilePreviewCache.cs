using System.Security.Cryptography;
using System.Text;

namespace PrintDeck.Core.Files;

public sealed class FilePreviewCache(string folder)
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<string> GetAsync(PrinterConnection connection, RemoteEntry entry,
        Func<string, CancellationToken, Task> download, CancellationToken ct = default)
    {
        if (entry.IsDirectory || entry.Size < 0) throw new ArgumentException("A preview requires a file with a known size.");
        var identity = $"{connection.Host}\n{connection.Serial}\n{entry.FullPath}\n{entry.Size}\n{entry.Modified?.Ticks}";
        var name = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity))) + ".cache";
        var path = Path.Combine(folder, name);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(folder);
            if (File.Exists(path) && new FileInfo(path).Length == entry.Size) return path;
            var partial = path + "." + Guid.NewGuid().ToString("N") + ".partial";
            try
            {
                await download(partial, ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                if (new FileInfo(partial).Length != entry.Size)
                    throw new IOException("The preview download is incomplete. Refresh the file list and try again.");
                if (File.Exists(path)) File.Replace(partial, path, destinationBackupFileName: null);
                else File.Move(partial, path);
                return path;
            }
            finally
            {
                if (File.Exists(partial)) File.Delete(partial);
            }
        }
        finally { _gate.Release(); }
    }
}
