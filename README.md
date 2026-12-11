<p align="center">
  <img src="docs/images/printdeck-logo.png" width="112" alt="PrintDeck stacked-layer logo">
</p>

<h1 align="center">PrintDeck</h1>

<p align="center">Your printer, filament and next idea. One local Windows workspace.</p>

<p align="center">
  <a href="https://github.com/kasuken/PrintDeck/releases/tag/v0.2.0">Download Windows x64 prerelease</a>
  &nbsp;&middot;&nbsp;
  <a href="#build-from-source">Build from source</a>
  &nbsp;&middot;&nbsp;
  <a href="#try-it-without-a-printer">Try the demo</a>
</p>

PrintDeck is a native Windows dashboard and workshop for Bambu Lab printers.
It talks directly to your printer over the LAN, without a cloud account or
Bambu Studio running. Planning, filament inventory and maintenance also work offline.

![Printer-first dashboard with simulated progress, temperature traces, four fan channels and active filament](docs/images/dashboard-dark.png)

*Real app screenshots using synthetic printer and workshop data. No live camera feed.*

## What you can do

- **See the print, not just a percentage.** Separate job and layer progress,
  camera, plate thumbnail, thermal traces and targets, all four reported fan
  channels, active filament feed and printer health.
- **Plan the next job.** Prioritise single-spool plans, estimate material and
  electricity costs, spot cumulative filament shortages, and plan again from history.
- **Know what's on the shelf.** Track spool colours, materials, storage locations,
  price, remaining weight and your own low-stock thresholds.
- **Learn from every attempt.** Record successful and failed prints with actual
  usage, time and notes. Historical costs stay fixed when prices change.
- **Keep the printer cared for.** Set recurring maintenance reminders from logged
  print hours; export and restore the whole workshop with recovery copies.
- **Manage files and diagnose LAN problems.** Browse and transfer SD-card files,
  preview sliced plates, inspect HMS alerts, and check MQTT, FTPS and camera connectivity.

![The print planner with sample projects, cost estimates and filament-shortage warnings](docs/images/planner-dark.png)

| Filament inventory | Maintenance |
|---|---|
| ![Light-theme filament library showing colour, location and remaining weight](docs/images/filament-light.png) | ![Dark-theme maintenance reminders showing due and upcoming service](docs/images/maintenance-dark.png) |

## Get started

Download the **Windows x64 ZIP** from [v0.2.0](https://github.com/kasuken/PrintDeck/releases/tag/v0.2.0),
extract the entire archive, then run `PrintDeck.exe` inside its folder. Keep the
adjacent files and `Assets` directory. The package includes .NET and Windows App SDK
runtimes; you do not need the SDK to run it.

Windows 11 x64 is recommended. The project declares Windows 10 build 17763 as its
minimum, but older Windows installations have not been release-tested.

> [!WARNING]
> This is an **unsigned prerelease**, not a signed installer. Do not bypass
> operating-system security warnings. Printer-control commands are experimental:
> they have not been validated against hardware.

### Try it without a printer

From the extracted application folder:

```powershell
.\PrintDeck.exe --demo
```

Explore four sample spools, a queue, print history and maintenance reminders.
Demo mode ignores saved printer credentials and environment settings, prevents
connections and stores edits in a separate temporary directory removed on exit.
Close the demo and launch normally to use your own workshop.
The current source build also includes a simulated running print and temperature
history, clearly labeled as synthetic. Printer controls are disabled in demo mode.

### Connect your printer

1. On the printer, open **Settings > Network (WLAN)**. Enable **LAN Only Mode**
   and note its IP address and access code.
2. In PrintDeck **Settings**, enter those values and choose **Connect and save**.
   The serial number is read from the printer's TLS certificate.
3. If your firmware provides **Developer Mode**, it may be required for third-party
   commands. Status, files and camera support still depend on model and firmware.

Read-only integration was checked against an **A1 mini on firmware 01.09.00.00**.
Other models have not been verified; shared LAN protocols are not a compatibility guarantee.

## Your local workshop

1. **Add spools** with filament-only weights, excluding the empty spool.
2. In **Print planner > Cost settings**, choose a currency, electricity price per
   kWh and average printer watts. Material cost uses the spool's original weight
   and purchase price. Energy is excluded until both energy settings are nonzero.
3. **Plan a print** manually or add a single-material sliced plate from **Files**.
   Reorder the queue to prioritise work. Earlier plans reserve filament for later
   ones; missing estimates, material mismatches and shortages are flagged.
4. **Print separately**, checking the bed, material and sliced settings yourself.
   The planner never uploads, starts or automatically dispatches a print.
5. **Record result** after the attempt. Review actual grams and elapsed hours
   before saving: both completed and failed attempts consume stock, once only.
   Results are immutable. Use **History > Plan again** to prepare a fresh attempt.
6. **Add maintenance reminders** with intervals from your manufacturer's guidance.
   They count recorded hours, including failed attempts, not lifetime telemetry.
   **Mark serviced** restarts only that reminder's interval.

> [!NOTE]
> This is one workshop for one printer, not a fleet manager. Switching connection
> settings does not partition the inventory or history. Plans use one spool each.
> Multi-material plates cannot be imported automatically; separate manual entries
> must divide elapsed time to avoid counting the same hours twice.

Costs exclude labour and machine wear. Changing the currency label does not
convert existing spool prices; saved result costs retain their original currency.
Unknown material costs are shown as unknown, not free.

### Back up and restore

**Print planner > Export workshop** saves spools, plans, results, reminders and rates
to JSON, without printer credentials. **Restore backup** validates the file and
asks before replacing the current workshop. It also preserves the original bytes
in a `workshop-before-restore-*.json` recovery copy in the data folder.

Writes are atomic, concurrent edits are guarded, and corrupt or unsupported files
are reported rather than silently replaced. Keep exports somewhere safe; there
is no cloud sync.

## Printer tools

**Dashboard** puts the current print first: job progress and layer progress are
independent, with time remaining, measured and target temperatures, reported fan
channels and the active external/AMS feed. Expand **Job setup & device details**
for plate and calibration options, speed multiplier, Wi-Fi, camera configuration,
SD card, firmware/update status and transfers.

Missing readings remain **Not reported**, not zero, off or healthy. Selected
calibration options do not mean checks passed. Chamber/fan fields can be
model-dependent placeholders, external-spool remaining weight is not inferred
from zero values, and telemetry never deducts local workshop stock.

**Files** supports SD-card browsing, uploads (including drag-and-drop), downloads,
rename, delete and folders. Sliced-file previews include plate thumbnails, time,
filament weight and the target printer. Preview caching distinguishes printers,
folders and file revisions, and never serves a partial download.

**Health** shows HMS alerts, print errors, firmware modules and a searchable,
grouped explorer of every merged print-report field. Search by label, original
key, path or value; expand objects and arrays without reading a wall of JSON.
Raw JSON remains available for diagnostics. Undocumented flags and counters stay
visible without speculative decoding or assumed units.

| Light-theme dashboard | Health and report explorer |
|---|---|
| ![Light dashboard showing synthetic temperatures, layer progress, cooling channels and external PLA](docs/images/dashboard-light.png) | ![Dark Health page showing sample device details and expandable printer-report fields](docs/images/health-dark.png) |

**Diagnostics** checks subnet/VPN adapters, ports 8883/990/6000, certificate identity,
MQTT status/version responses, FTPS, a camera frame, UDP discovery and local
Bambu Studio connectivity. These checks do not change the print.

**When Bambu Studio can't find the printer.** Studio lists a LAN printer only after
it hears the printer's announcement on UDP 2021, which many routers sometimes drop.
While PrintDeck is connected, it passes that announcement to Studio on this PC every
5 seconds. It sends only to this PC's own addresses, never onto the network, and stops
while the printer is offline. Once Diagnostics has heard the printer's real announcement,
PrintDeck repeats it exactly. Turn it off in **Settings** with
**Help Bambu Studio find the printer**.

Pause, resume, stop, speed, light, target temperatures and start-print operations
use MQTT. PrintDeck displays replies and confirms actions affecting a running print.
Recent firmware may ignore third-party commands without Developer Mode. No reply
is not proof that a command succeeded.

## Data and privacy

| Data | Default location |
|---|---|
| Printer settings | `%LOCALAPPDATA%\PrintDeck\settings.json` |
| Workshop records | `%LOCALAPPDATA%\PrintDeck\workshop.json` |
| File previews | `%LOCALAPPDATA%\PrintDeck\cache` |

The access code is encrypted with Windows DPAPI for your account. Workshop JSON
and cached files are **not encrypted**. Connection logs and diagnostic reports can
include IP addresses, serial numbers and filenames; review them before sharing.
The copied diagnostic report omits the access code.

`PRINTDECK_DATA_DIR` overrides the normal data folder. When no valid settings are
saved, developers can provide `BAMBU_IP`, `BAMBU_ACCESS_CODE` and optional
`BAMBU_SERIAL` environment variables. Never commit real values. Demo mode ignores
these overrides and credentials.

## Build from source

Use Windows, the **.NET 10 SDK** and Git:

```powershell
git clone https://github.com/kasuken/PrintDeck.git
Set-Location PrintDeck
dotnet build PrintDeck.slnx -p:Platform=x64
.\src\PrintDeck.App\bin\Debug\net10.0-windows10.0.19041.0\win-x64\PrintDeck.exe --demo
```

Remove `--demo` to connect your printer. The app is unpackaged WinUI 3, not a browser app.

### Development

```powershell
# Offline regression checks; no printer or credentials required.
dotnet run --project tools\PrintDeck.Checks --no-launch-profile

# Focused partial-report, fan, feeder and unknown-state checks.
dotnet run --project tools\PrintDeck.Checks --no-launch-profile -- --telemetry

# Reproducible large-workshop queue benchmark.
dotnet run --project tools\PrintDeck.Checks -c Release --no-launch-profile -- --benchmark

# Self-contained x64 package and SHA-256 checksum in publish\.
.\tools\Publish-Release.ps1
```

The packaging script refuses to overwrite existing release artifacts.
Before publishing, extract the ZIP and run its executable with `--demo`.
Checksums detect a changed download; they do not replace publisher signing.

To reproduce screenshots, pass an absolute output folder:

```powershell
.\src\PrintDeck.App\bin\Debug\net10.0-windows10.0.19041.0\win-x64\PrintDeck.exe --demo --snapshot "C:\Temp\PrintDeck-shots" --snapshot-theme dark
```

Use `light` for the other theme. Capture takes about a minute and the app exits.
Always use demo mode for public screenshots.

| Project | Responsibility |
|---|---|
| `src\PrintDeck.Core` | MQTT state merging, FTPS, camera, diagnostics, file metadata and workshop domain |
| `src\PrintDeck.App` | Native WinUI pages, dialogs, themes and local settings |
| `tools\PrintDeck.Checks` | Offline telemetry, accounting, restore, concurrency and preview-cache regression checks |
| `tools\PrintDeck.Probe` | Opt-in read-only live checks (`status`, `files`, `camera`, `diag`, `all`) |
| `tools\Upload-PrinterFile.ps1` | Upload, list or delete SD-card files from the command line with curl's FTPS (PowerShell 7) |

The probe requires your own `BAMBU_IP` and `BAMBU_ACCESS_CODE` environment variables;
it saves potentially private output beneath its executable's `probe-output` folder.
It is not part of the offline check command.

Protocol connections use MQTT/TLS on **8883**, implicit FTPS on **990**, camera TLS
on **6000**, and discovery on **UDP 2021**. MQTT reports are partial and merged into
existing state. PrintDeck subscribes only to `device/<serial>/report`.

Contributor guidance is in [AGENTS.md](AGENTS.md). Workflow inspiration and Reddit
research limitations are documented in [feature research](docs/feature-research.md).
See [CHANGELOG.md](CHANGELOG.md) for release history.

PrintDeck is an independent project and is not affiliated with Bambu Lab.
