# STEAMFILLSYSTEM

## Overview
The `STEAMFILLSYSTEM` is a lightweight, background-running Windows utility that monitors active Steam game downloads and controls one or more addressable RGB (ARGB) light strips running WLED. Steam download progress is rendered on a single designated strip; idle ambient (including screen mirror) applies to all connected lights.

## System Responsibilities
- **Steam Queue Parsing**: Automatically locates the Steam installation path and reads `libraryfolders.vdf` to discover all configured library drives. Scans active `appmanifest_*.acf` files on all drives to sum up aggregate progress.
- **CEF WebSocket Progress Tracking**: Connects to Steam's Chromium Embedded Framework (CEF) debugger port (WebSocket) to query real-time download progress directly from the Steam UI DOM, falling back to ACF/Mbps interpolation when CEF debugging is disabled or unavailable.
- **WLED UDP Streaming**: Renders the progress bar using a custom fill color, a bright "head" pixel, and a sub-pixel fractional intensity edge. Transmits real-time DRGB UDP packets on port `21324` to the progress light only.
- **Multi-Light Registry**: Maintains a list of WLED IPs (`Lights`), each with its own LED count and mirror zone. Global ambient mode applies to all lights.
- **WLED Connection Pairing**: Uses WLED's HTTP JSON API (`/json/info`) to query device status, verify IP connectivity, and validate the LED count per selected light.
- **Wi-Fi Provisioning Guide**: Provides step-by-step assistance and integrated automation to help users connect new WLED ESP32 modules to their home network.
- **Silent Lifecycle Management**: Resides in the Windows System Tray with a right-click context menu, supporting run-on-startup registry integration.

## Configuration & State
The system maintains the following state in `%APPDATA%\HapticMotionAuraLight\config.json`:
- `Lights` (array): Connected WLED devices (`Ip`, `LedCount`, per-light mirror zone fields).
- `ProgressLightIp` (string): Which light shows Steam download progress (chosen from `Lights`).
- `WledIp` / `LedCount` (legacy): Kept in sync with the progress/first light after migration.
- `TimeoutS` (byte): Timeout in seconds before WLED reverts to its ambient boot preset when UDP data ceases.
- `FillColor` (RGB): Color representing the downloaded progress (Default: Steam Blue, `20, 120, 255`).
- `HeadColor` (RGB): Color representing the leading-edge pixel (Default: Light Blue, `180, 220, 255`).
- `RunOnStartup` (bool): Whether the app is registered to run at Windows startup.

## Interactions
- **Steam Client**: Reads `libraryfolders.vdf` and `appmanifest_*.acf` files. Connects to Steam's CEF debugger port (HTTP/WebSocket on `localhost:8080`) to query real-time download progress. No write operations.
- **WLED Controller**:
  - Sends DRGB UDP packets to UDP Port `21324` (Real-time UDP control protocol), including progress frames (progress light only) and screen-mirror RGB frames (all lights).
  - Sends HTTP GET requests to `http://<Ip>/json/info` for connection verification.
  - Sends HTTP POST requests to `http://4.3.2.1/settings/wifi` (when connected to WLED-AP) to configure local Wi-Fi credentials.
- **SCREENSAMPLERSYSTEM**: When idle ambient mode is Screen Mirror, samples each light's zone; during download, non-progress lights keep mirroring.
- **Windows OS**: Writes to the registry key `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` to manage startup.

## Lifecycle
1. **Startup**: Initiated by Windows Boot or user execution. Initializes config and system tray icon. No window is shown.
2. **Monitoring**: Starts a background thread that loops every 1 second (faster while downloading or mirroring).
   - If an active download is detected, sends progress to `ProgressLightIp` and continues mirror on other lights when Screen Mirror is enabled.
   - If idle in Screen Mirror, streams each light's zone; otherwise applies shared ambient once.
3. **Configuration**: Opens the `SettingsForm` GUI when requested from the tray. Add/remove lights, pick progress IP, edit per-light zones.
4. **Shutdown**: Cleans up the tray icon, terminates the background thread, and stops UDP transmission.

## Changelog
- **2026-07-19**: Multi-light list + exclusive Steam progress IP; mirror fan-out with per-light zones (ADR-0004).
- **2026-07-19**: Idle ambient mode `ScreenMirror` integrates SCREENSAMPLERSYSTEM; download progress still overrides mirror on the progress light (ADR-0003).
- **2026-08-12**: Product identity unified to HapticMotionAuraLight (assembly, AppData, mutex, startup, UI) under ADR-0005; legacy SteamFill config migrated on load.
- **2026-07-11**: Fixed Idle-during-download: accept ACF `UpdateStarted` as active (Steam omits Running bits), query CEF before ACF, parse GB/GB download UI text.
- **2026-07-11**: Fixed ACF StateFlags bit masks (UpdateRunning=256, UpdatePaused=512, UpdateStarted=1024) — previous wrong constants caused all downloads to be ignored as Idle.
- **2026-07-11**: Fixed CEF target selection to prefer Downloads/Steam pages, use 127.0.0.1, and skip SharedJSContext / about:blank supernavs.
- **2026-07-11**: Fixed CEF WebSocket target selection to skip headless `SharedJSContext` background targets and bind only to active visual `page` targets.
- **2026-07-11**: Integrated CEF WebSocket progress tracking as the primary real-time download progress source, with robust ACF/Mbps interpolation fallback under ADR-0002.
- **2026-07-11**: Initial design and implementation of SteamFill System tray utility under ADR-0001.
