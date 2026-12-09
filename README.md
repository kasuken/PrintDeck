# PrintDeck

A Windows dashboard for Bambu Lab printers on your local network. PrintDeck talks to the printer directly. It doesn't use the cloud and doesn't need Bambu Studio open.

Built and tested against an **A1 mini on firmware 01.09.00.00**. Other A1 and P1 models use the same LAN protocol and should work.

## What it does

| Page | What you get |
|---|---|
| **Dashboard** | The live camera, the job with a layer column that fills in your filament's colour, the plate thumbnail, progress, layers, time left and finish time. Also nozzle and bed temperatures with 10-minute charts, fans, print speed, the chamber light, Wi-Fi and the loaded spool. |
| **Files** | Browse the SD card, including the timelapse and cache folders. Upload by dropping files onto the list or with the Upload button. Download, rename, delete and create folders. Selecting a sliced file shows each plate's thumbnail, print time, filament weight and the printer it was sliced for, and lets you start a plate. |
| **Health** | HMS alerts and print errors with copyable codes, firmware modules, device details, and the raw JSON the printer reports. |
| **Diagnostics** | The checks you'd otherwise run by hand when Bambu Studio says *Connecting…* or *Synchronizing device information*. See below. |
| **Settings** | IP address and access code. The serial number is read from the printer's certificate automatically. |

### Diagnostics

The checks only read, so nothing on the printer changes:

1. Ping, and whether this PC shares the printer's subnet. VPN and virtual adapters are flagged.
2. Ports 8883 (MQTT), 990 (FTPS) and 6000 (camera). A refused connection is reported separately from a timeout, because a refusal means the printer's service is off.
3. The printer's identity from its TLS certificate. This catches a changed IP address.
4. The MQTT login, a full status report and the firmware-version reply. Bambu Studio's sync waits for these last two.
5. The SD card login, and a camera frame.
6. The printer's discovery broadcast on UDP 2021, which Bambu Studio uses to find printers.
7. Bambu Studio on this PC: whether it's running, whether it's connected, and whether its saved access code still matches.

**Copy report** puts the results and the connection log on the clipboard. The report never includes the access code.

## Setup

1. On the printer: **Settings → Network (WLAN)**. Note the **IP address** and **access code**. Turn on **LAN Only Mode**. If your firmware has **Developer Mode**, turn that on as well if you want PrintDeck to send commands (see below).
2. Build and run:

   ```powershell
   dotnet build PrintDeck.slnx -p:Platform=x64
   ```
   ```powershell
   .\src\PrintDeck.App\bin\Debug\net10.0-windows10.0.19041.0\win-x64\PrintDeck.exe
   ```

3. Enter the IP address and access code in **Settings**, then choose **Connect and save**.

Requirements: Windows 10 1809 or later and the .NET 10 SDK. The app is unpackaged and bundles the Windows App SDK, so nothing else needs installing.

## Commands and Developer Mode

Status, files and the camera work in LAN mode. Pause, resume, stop, speed, light, target temperatures and start print are sent over MQTT, and PrintDeck shows the printer's reply to each one. On recent firmware the printer may ignore commands from apps other than Bambu's unless **Developer Mode** is on. If a command gets no reply, that is the likely reason.

Every command that affects a running print asks for confirmation first. **These commands haven't been tested against a printer yet**, because the printer was busy with a print while PrintDeck was built.

## How it talks to the printer

| What | How |
|---|---|
| Status and commands | MQTT over TLS on 8883, user `bblp`, password = access code. PrintDeck subscribes to `device/<serial>/report` only, because the printer drops clients that subscribe to its request topic. Most reports are partial, so they are deep-merged into one state, with `pushall` requested once on connect. |
| SD card | Implicit FTPS on 990 ([FluentFTP](https://github.com/robinrodricks/FluentFTP)) |
| Camera | TLS on 6000: an 80-byte login, then length-prefixed JPEG frames (about one frame every 2 s on the A1 mini) |
| Discovery | SSDP-style announcements on UDP 2021 |

## Project layout

```
src/PrintDeck.Core    protocol, state, files, camera, diagnostics (no UI; net10.0)
src/PrintDeck.App     WinUI 3 app
tools/PrintDeck.Probe read-only console checks against a live printer
```

The probe is handy when changing the core:

```powershell
$env:BAMBU_IP = "192.168.1.42"; $env:BAMBU_ACCESS_CODE = "<code>"
```
```powershell
dotnet run --project tools/PrintDeck.Probe -- all
```

It runs `status`, `files`, `camera` and `diag`, and saves the merged state, a camera frame and a downloaded file to `probe-output/`.

`PrintDeck.exe --snapshot <folder>` renders every page to PNG and exits. Set `PRINTDECK_SNAPSHOT_THEME=Dark` for dark mode. It's used to review the UI without clicking through it.

## Privacy

The access code is stored encrypted with Windows DPAPI for your account, in `%LOCALAPPDATA%\PrintDeck\settings.json`. File previews are cached in `%LOCALAPPDATA%\PrintDeck\cache`. PrintDeck connects only to your printer.

PrintDeck is an independent project and is not affiliated with Bambu Lab.
