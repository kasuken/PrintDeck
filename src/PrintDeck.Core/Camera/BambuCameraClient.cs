using System.Buffers.Binary;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;

namespace PrintDeck.Core.Camera;

/// <summary>
/// Still-image camera stream used by the A1 and P1 series: TLS on port 6000, an 80-byte login packet,
/// then a stream of frames, each a 16-byte header (payload length first) followed by one JPEG.
/// </summary>
public sealed class BambuCameraClient
{
    private readonly PrinterConnection _connection;

    public BambuCameraClient(PrinterConnection connection) => _connection = connection;

    /// <summary>Yields JPEG frames until cancelled. The A1 series sends roughly one frame per second.</summary>
    public async IAsyncEnumerable<byte[]> StreamAsync([EnumeratorCancellation] CancellationToken ct = default)
    {
        using var tcp = new TcpClient { NoDelay = true, ReceiveTimeout = 15_000 };
        using (var connectTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            connectTimeout.CancelAfter(TimeSpan.FromSeconds(8));
            await tcp.ConnectAsync(_connection.Host, PrinterConnection.CameraPort, connectTimeout.Token).ConfigureAwait(false);
        }

        await using var ssl = new SslStream(tcp.GetStream(), false, (_, _, _, _) => true);
        await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = _connection.Host }, ct).ConfigureAwait(false);
        await ssl.WriteAsync(BuildLoginPacket(_connection.AccessCode), ct).ConfigureAwait(false);
        await ssl.FlushAsync(ct).ConfigureAwait(false);

        var header = new byte[16];
        while (!ct.IsCancellationRequested)
        {
            using var frameTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            frameTimeout.CancelAfter(TimeSpan.FromSeconds(20));

            await ssl.ReadExactlyAsync(header, frameTimeout.Token).ConfigureAwait(false);
            var length = BinaryPrimitives.ReadInt32LittleEndian(header);
            if (length <= 0 || length > 8 * 1024 * 1024)
                throw new InvalidDataException($"Unexpected camera frame size {length}. The access code may be wrong.");

            var frame = new byte[length];
            await ssl.ReadExactlyAsync(frame, frameTimeout.Token).ConfigureAwait(false);
            if (IsJpeg(frame)) yield return frame;
        }
    }

    /// <summary>Connects, takes one frame and disconnects.</summary>
    public async Task<byte[]> CaptureAsync(CancellationToken ct = default)
    {
        await foreach (var frame in StreamAsync(ct).ConfigureAwait(false)) return frame;
        throw new OperationCanceledException(ct);
    }

    public static bool IsJpeg(ReadOnlySpan<byte> data) =>
        data.Length > 4 && data[0] == 0xFF && data[1] == 0xD8 && data[^2] == 0xFF && data[^1] == 0xD9;

    private static byte[] BuildLoginPacket(string accessCode)
    {
        var packet = new byte[80];
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(0), 0x40);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(4), 0x3000);
        Encoding.ASCII.GetBytes(PrinterConnection.UserName).CopyTo(packet, 16);
        Encoding.ASCII.GetBytes(accessCode).AsSpan(0, Math.Min(accessCode.Length, 32)).CopyTo(packet.AsSpan(48));
        return packet;
    }
}
