# Working on PrintDeck

PrintDeck is a native, unpackaged WinUI 3 Windows application for one Bambu Lab
printer and one local workshop. It is not a web or Blazor application.

## Map

- `src\PrintDeck.Core`: .NET 10 protocol clients, merged printer state, diagnostics,
  sliced-file metadata, preview caching and the UI-independent workshop domain.
- `src\PrintDeck.App`: WinUI XAML pages, code-behind, dialogs and services.
  `PrinterService` owns the live connection; `WorkshopUi` owns the local store.
- `tools\PrintDeck.Checks`: dependency-free, offline regression executable.
- `tools\PrintDeck.Probe`: opt-in, read-only checks against a real printer.
- `tools\Publish-Release.ps1`: self-contained Windows x64 ZIP and SHA-256 checksum.
- `tools\Upload-PrinterFile.ps1`: command-line upload, list and delete for the SD card over FTPS.
  It changes files on the printer, so it is not a harmless test.

## Build and check

Use Windows and the .NET 10 SDK. From the repository root:

```powershell
dotnet build PrintDeck.slnx -p:Platform=x64
dotnet run --project tools\PrintDeck.Checks --no-launch-profile
```

For queue performance changes:

```powershell
dotnet run --project tools\PrintDeck.Checks -c Release --no-launch-profile -- --benchmark
```

The checks use their own temporary directory and never connect to a printer.
Keep focused regression cases in the existing harness. A build passing is not
evidence that a printer command works.

## Invariants

- Workshop planning is manual and offline. Never dispatch a print from the queue.
- Queued jobs reserve filament cumulatively without consuming stock. Saving a
  completed **or failed** result deducts actual usage exactly once.
- Results are immutable and keep the recorded price, currency and spool name.
  Repeating one creates a new plan and clears all actuals.
- Unknown estimates or missing spools must not appear ready or free. The planner
  supports one spool per plan, not automatic multi-material accounting.
- Maintenance hours come from recorded results, not lifetime telemetry.
- Workshop data is shared by the local workspace, not partitioned by printer.
  Changing connection settings must not silently reset it.
- Mutations go through `WorkshopStore`: acquire the exclusive writer lock,
  reload and validate, then flush a temporary file and atomically replace the
  destination. Retain `FileShare.Delete` on readers for Windows replacement.
- Preserve expected-record/revision guards. Invalid, corrupt and future-schema
  files must remain untouched; restoring keeps the original bytes as a recovery
  copy. Schema changes require explicit compatibility decisions and tests.
- MQTT reports are partial. Merge them into existing state rather than replacing
  it. Subscribe to the report topic, never the request topic.
- Missing telemetry is unknown, not zero, off or healthy. Keep overall progress
  separate from layer progress, and job options separate from passed checks.
  Leave undocumented flags and model-dependent fields explicitly labeled.
- Preview cache identity includes printer, full remote path, size and timestamp.
  Never expose a partially downloaded file as a complete preview.

## UI and errors

Follow the existing XAML/code-behind patterns and shared dialogs. Use
`ThemeResource` for theme-dependent brushes; resolving them from application
resources can return light colours on a dark root. Check light and dark layouts,
keyboard labels, empty states, selections and error feedback.

Use `WorkshopUi` for visible local-data errors. Do not swallow failures or replace
unreadable data with an empty success state. Avoid recomputing queue reservations
and costs on every search keystroke; project rows when data reloads.

## Safe verification

Normal startup can reconnect to saved credentials. Use `--demo` for UI work:

```powershell
.\src\PrintDeck.App\bin\Debug\net10.0-windows10.0.19041.0\win-x64\PrintDeck.exe --demo
```

Demo mode uses a unique temporary directory, ignores saved/environment printer
credentials, disables connections and removes sample data on normal exit.
Keep that isolation intact. `Assets\demo-workshop.json` and
`Assets\demo-printer.json` are synthetic public data; demo temperature history is
simulated, and there is no camera footage.

For captures, add `--snapshot "<absolute-folder>" --snapshot-theme light` or
`dark` to **demo** startup. The app writes each page and exits after about a minute.
Publish sample-only screenshots; never expose a real camera feed, serial, host,
access code, logs or customer filenames.

Do not run live probes or send hardware-changing commands without explicit
permission for the printer and operation. Pause/stop, temperatures, speed, lights,
file uploads/deletes and start-print actions are not harmless tests. Keep command
confirmations and the documented experimental status.

## Data and releases

Normal data lives in `%LOCALAPPDATA%\PrintDeck`, overridable with
`PRINTDECK_DATA_DIR`. `settings.json` protects the access code with current-user
DPAPI; workshop JSON and cached files are unencrypted. Never commit settings,
credentials, probe output or private workshop backups.

Keep the version in the app project authoritative. Run
`.\tools\Publish-Release.ps1` after the checks, extract the ZIP and smoke-test its
executable in demo mode. The script refuses to overwrite existing artifacts.
Review the staged diff and archive contents, then publish only when requested.
Unsigned releases must be described as unsigned; do not recommend bypassing OS
warnings. Update README screenshots and limitations when behaviour changes.
