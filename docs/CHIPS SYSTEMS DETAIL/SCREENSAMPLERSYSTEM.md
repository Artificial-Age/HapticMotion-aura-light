# SCREENSAMPLERSYSTEM

## Overview
The `SCREENSAMPLERSYSTEM` captures a configurable rectangular zone per connected WLED light and maps each zone onto that strip as column-averaged LED colors. It runs as the global idle ambient mode when Steam is not downloading on a given light; non-progress lights keep mirroring during downloads.

## System Responsibilities
- **Zone Capture**: Copies only the configured screen rectangle via GDI (`Graphics.CopyFromScreen`), not the full desktop — once per light per frame.
- **Column Averaging**: Divides the zone width into that light's `LedCount` buckets and averages RGB into one color per LED.
- **Realtime Output**: Feeds averaged RGB frames into `WledUdpController.SendRgbFrame` (DRGB UDP) at a configurable 5–30 Hz (shared).
- **Per-Light Zones**: Each `WledLight` stores its own monitor index, normalized zone, and reverse flag. Shared saturation and white-balance gains live on `AppConfig`.
- **Settings Diagram**: Provides an interactive monitor diagram (`ScreenZonePanel`); with 2+ lights, all zones on the current monitor are drawn together (blue = editable; others dashed/labeled). "Zone for light" or clicking an overlay selects which zone to edit.

## Configuration & State
Stored in `%APPDATA%\HapticMotionAuraLight\config.json` (via `AppConfig` / `WledLight`):
- `AmbientMode = 4` (`ScreenMirror`) enables this system globally for all lights.
- Per light: `ScreenMonitorIndex`, `ScreenZoneX/Y/W/H`, `ScreenMirrorReverse`.
- Shared: `ScreenMirrorHz` (5–30), `ScreenMirrorSaturation`, `ScreenMirrorGainR/G/B`.

Defaults for the first light: full-width bottom band (`Y=0.85`, `H=0.15`, `W=1`). Additional lights default to alternating left/right edge bands.

## Interactions
- **STEAMFILLSYSTEM / MonitorLoop**: Idle path mirrors all lights. During download, progress light shows Steam fill; other lights keep receiving mirror frames (ADR-0004).
- **WledUdpController**: Consumes averaged frames via `SendRgbFrame`; brightness scaled by `MaxBrightness`.
- **SettingsForm**: Screen Mirror tab edits shared quality + per-light zone; Strip Configuration adds lights.
- **Windows Display**: Reads `Screen.AllScreens` bounds; capture fails silently on protected fullscreen content (e.g. some DRM).

## Lifecycle
1. User adds lights and enables Screen Mirror, then configures each light's zone (picker appears with 2+ lights).
2. When idle, `MonitorLoop` samples each light's zone and streams DRGB.
3. When a download starts, the progress light switches to fill; other lights continue mirroring.
4. Opening Settings pauses the monitor loop (`_isTestingPattern`); preview streams all lights' zones live.

## Changelog
- **2026-08-02**: Zone diagram shows all same-monitor light zones at once; click overlay to edit that light.
- **2026-08-02**: Fixed Zone for light switch overwriting the newly selected light's zone with the previous light's panel state.- **2026-07-21**: Zone diagram screenshot is one-shot hold via Sample screenshot button (no continuous preview capture).
- **2026-07-21**: Sample or nothing — capture palette from current zone; non-matching LED colors drop to black (tolerance + snap to sample).
- **2026-07-21**: Zone diagram zoom/pan (wheel up to 12×, middle/right/empty drag pan, double-click reset); min zone size lowered to ~0.4%; sharper preview (≤1920px).
- **2026-07-21**: Zone diagram shows a live downscaled screenshot of the selected monitor (auto-refresh + Refresh button) with outside-zone dimming for precise placement.
- **2026-07-19**: Per-light zones + fan-out while download owns the progress strip (ADR-0004).
- **2026-07-19**: Initial Screen Sampler system — GDI zone capture, column average, interactive zone UI, idle ScreenMirror ambient mode (ADR-0003).
