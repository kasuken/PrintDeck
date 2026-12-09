// Read-only live checks for PrintDeck.Core against a real printer. Sends no commands that change the printer.
// Usage: set BAMBU_IP and BAMBU_ACCESS_CODE (BAMBU_SERIAL is optional), then:
//   dotnet run --project tools/PrintDeck.Probe -- status|files|camera|diag|all
using PrintDeck.Core;
using PrintDeck.Core.Camera;
using PrintDeck.Core.Diagnostics;
using PrintDeck.Core.Files;
using PrintDeck.Core.Mqtt;
using PrintDeck.Core.State;

var ip = Environment.GetEnvironmentVariable("BAMBU_IP");
var code = Environment.GetEnvironmentVariable("BAMBU_ACCESS_CODE");
if (string.IsNullOrEmpty(ip) || string.IsNullOrEmpty(code))
{
    Console.Error.WriteLine("Set BAMBU_IP and BAMBU_ACCESS_CODE.");
    return 2;
}

var serial = Environment.GetEnvironmentVariable("BAMBU_SERIAL");
if (string.IsNullOrEmpty(serial))
{
    serial = await PrinterDiagnostics.ReadSerialFromCertificateAsync(ip) ?? "";
    Console.WriteLine($"Serial from certificate: {serial}");
}

var conn = new PrinterConnection(ip, code, serial);
var mode = args.FirstOrDefault() ?? "all";
var outDir = Path.Combine(AppContext.BaseDirectory, "probe-output");
Directory.CreateDirectory(outDir);

if (mode is "status" or "all") await StatusAsync();
if (mode is "files" or "all") await FilesAsync();
if (mode is "camera" or "all") await CameraAsync();
if (mode is "diag" or "all") await DiagAsync();
return 0;

async Task StatusAsync()
{
    Console.WriteLine("\n== Live status (20 s) ==");
    var store = new PrinterStateStore();
    await using var mqtt = new BambuMqttClient(conn);
    mqtt.StatusChanged += s => Console.WriteLine($"  [link] {s.State}: {s.Message}");
    mqtt.MessageReceived += store.Apply;
    await mqtt.StartAsync();
    var version = await mqtt.RequestVersionAsync();
    Console.WriteLine($"  get_version: {version.Describe()}");

    for (var i = 0; i < 4; i++)
    {
        await Task.Delay(5000);
        var s = store.Current;
        Console.WriteLine($"  {DateTime.Now:HH:mm:ss} msgs={store.MessageCount} state={s.RawState}/{s.Job} stage='{s.Stage}' job='{s.JobName}' " +
                          $"{s.Percent}% layer {s.Layer}/{s.TotalLayers} remain={s.RemainingMinutes}min " +
                          $"nozzle {s.Nozzle.Current:0.0}/{s.Nozzle.Target:0} bed {s.Bed.Current:0.0}/{s.Bed.Target:0} " +
                          $"speed L{s.SpeedLevel} {s.SpeedPercent}% fans {string.Join(",", s.Fans.Select(f => $"{f.Name}={f.Percent}%"))} " +
                          $"light={(s.ChamberLightOn ? "on" : "off")} wifi={s.WifiDbm}");
    }

    var snap = store.Current;
    Console.WriteLine($"  firmware {snap.FirmwareVersion} model '{snap.Model}' modules: {string.Join(", ", snap.Firmware.Select(m => $"{m.Name}={m.Software}"))}");
    Console.WriteLine($"  spool: {snap.ExternalSpool?.Type} {snap.ExternalSpool?.ColorHex}  ams spools: {snap.AmsSpools.Count}  alerts: {snap.Alerts.Count} {string.Join(" ", snap.Alerts.Select(a => a.FullCode))}");
    Console.WriteLine($"  error: '{snap.PrintErrorCode}' sd={snap.SdCardPresent} timelapse={snap.TimelapseEnabled} nozzle {snap.NozzleDiameter} {snap.NozzleType} eta={snap.EstimatedFinish:HH:mm}");
    await File.WriteAllTextAsync(Path.Combine(outDir, "state.json"), store.RawJson());
}

async Task FilesAsync()
{
    Console.WriteLine("\n== SD card ==");
    await using var files = new BambuFileClient(conn);
    var root = await files.ListAsync("/");
    foreach (var e in root) Console.WriteLine($"  {(e.IsDirectory ? "[dir] " : "      ")}{e.Name,-45} {e.Size,10:N0}  {e.Modified:yyyy-MM-dd HH:mm}");

    foreach (var folder in new[] { "/cache", "/timelapse" })
    {
        try
        {
            var list = await files.ListAsync(folder);
            Console.WriteLine($"  {folder}: {list.Count} entries; first: {string.Join(", ", list.Take(3).Select(x => $"{x.Name} ({x.Size:N0})"))}");
        }
        catch (Exception ex) { Console.WriteLine($"  {folder}: {ex.Message}"); }
    }

    var sliced = root.FirstOrDefault(e => e.IsSlicedFile);
    if (sliced is not null)
    {
        var local = Path.Combine(outDir, sliced.Name);
        var progress = new Progress<double>(_ => { });
        await files.DownloadAsync(sliced.FullPath, local, progress);
        var info = SlicedFileInfo.Read(local);
        Console.WriteLine($"  downloaded {sliced.Name} ({new FileInfo(local).Length:N0} bytes, remote {sliced.Size:N0})");
        foreach (var p in info.Plates)
            Console.WriteLine($"    plate {p.Index}: gcode={p.HasGcode} time={p.PrintTime} weight={p.WeightGrams}g thumb={p.Thumbnail?.Length ?? 0}B " +
                              $"model={SlicedFileInfo.DescribeModel(p.PrinterModelId)} filament={string.Join(",", p.Filaments.Select(f => $"{f.Type} {f.ColorHex} {f.Grams}g"))}");
    }
}

async Task CameraAsync()
{
    Console.WriteLine("\n== Camera ==");
    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
    var cam = new BambuCameraClient(conn);
    var n = 0;
    var started = DateTime.Now;
    try
    {
        await foreach (var frame in cam.StreamAsync(cts.Token))
        {
            n++;
            if (n == 1) await File.WriteAllBytesAsync(Path.Combine(outDir, "camera.jpg"), frame);
            Console.WriteLine($"  frame {n}: {frame.Length:N0} bytes after {(DateTime.Now - started).TotalSeconds:0.0} s");
            if (n >= 3) break;
        }
    }
    catch (Exception ex) { Console.WriteLine($"  camera error: {ex.GetType().Name}: {ex.Message}"); }
}

async Task DiagAsync()
{
    Console.WriteLine("\n== Diagnostics ==");
    await foreach (var r in PrinterDiagnostics.RunAllAsync(conn))
        Console.WriteLine($"  [{r.Outcome,-7}] {r.Title}: {r.Detail}{(r.Hint is null ? "" : $"  → {r.Hint}")}");
}
