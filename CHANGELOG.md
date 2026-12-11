# Changelog

## [0.2.0] - 2026-12-11

### Added

- **Help Bambu Studio find the printer** - while PrintDeck is connected, it passes
  the printer's LAN announcement to Bambu Studio on this PC every 5 seconds, so
  Studio finds the printer even when the router drops the printer's own broadcasts.
  Packets go only to this PC's own addresses and stop while the printer is offline.
  Turn it off in Settings.
- **Expanded telemetry** - the dashboard is printer-first, with active filament,
  cooling, job and device details, and Health has a searchable report explorer.

### Changed

- **Diagnostics** saves the printer's real announcement for the Studio helper and
  shows whether the helper is running and when it last sent.
- **Missing telemetry** is shown as unknown instead of zero or off.

> [!WARNING]
> The Windows package is unsigned. Printer-control commands are experimental and
> have not been validated against hardware. The Studio helper was verified to send;
> whether Studio recovers from dropped broadcasts with it has not yet been observed.

## [0.1.0] - 2026-12-09

Initial public prerelease: a local Windows dashboard and workshop for Bambu Lab printers.

### Added

- **LAN dashboard and tools** - view camera frames, live status, temperatures,
  sliced-file previews, printer health and read-only connection diagnostics.
- **Filament library** - track materials, colours, storage locations, remaining
  weight, spool prices and configurable low-stock warnings.
- **Print planner** - prioritise single-spool plans, estimate costs, flag cumulative
  shortages and keep immutable completed/failed results with actual usage.
- **Plan again** - turn a previous result into a new plan without reusing actual
  usage or deducting filament.
- **Maintenance reminders** - track recurring service against manually logged
  print hours, including failed attempts.
- **Workshop backups** - export and validate JSON restores, retain a recovery copy
  of replaced data, and reject conflicting edits.
- **Safe demo mode** - explore synthetic sample data without connecting to a printer
  or reading saved credentials.
- **Native branding and documentation** - new application logo/icon, light and dark
  screenshots, contributor guidance and a self-contained Windows x64 package.

### Changed

- **Faster workshop views** - index spool lookups during queue calculations and
  reuse prepared rows and summaries while searching.
- **Clearer navigation** - separate workshop pages from printer tools and surface
  plans, stock and due maintenance directly on the dashboard.

### Fixed

- **Preview cache correctness** - distinguish files by printer, full remote path,
  size and modification time instead of colliding on name and size; incomplete
  or cancelled downloads are never published as complete previews.

> [!WARNING]
> The Windows package is unsigned. Printer-control commands are experimental and
> have not been validated against hardware. The queue never starts a print
> automatically. Read-only integration was checked on an A1 mini; other models
> have not been verified.

[0.2.0]: https://github.com/kasuken/PrintDeck/releases/tag/v0.2.0
[0.1.0]: https://github.com/kasuken/PrintDeck/releases/tag/v0.1.0
