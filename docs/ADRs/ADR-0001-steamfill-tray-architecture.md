# ADR-0001: SteamFill Tray Architecture

**Status:** Proposed
**Date:** 2026-07-11
**Related Change Card:** 2026-07-11 - SteamFill Tray System Implementation
**Affected Systems:** STEAMFILLSYSTEM

## Context

We need an application to control an addressable RGB (ARGB) light strip running WLED on an ESP32. The strip acts as a download progress bar for Steam games.

The system must run on a Steam Machine (running Windows in this case) and fulfill several user requirements:
1. It should run quietly in the background without stealing focus or displaying distracting console windows.
2. It should have a system tray presence with a right-click context menu.
3. It must allow visual configuration (WLED IP, LED count, timeout, and color customizers) via a settings window.
4. It must provide a way to "pair-test" the connection to verify both the WLED network IP and LED count.
5. It should provide step-by-step assistance for connecting a new WLED controller to the local Wi-Fi.
6. It should support multiple hard drives (Steam Libraries) dynamically rather than hardcoding a single path.

## Decision

We chose to build a C# `.NET 8.0-windows` Windows Forms application that starts as a custom `ApplicationContext`. By running an `ApplicationContext` without instantiating or showing a default `Form` on startup, the application remains fully silent in the Windows System Tray from the moment it boots. 

We will use:
- `System.Windows.Forms.NotifyIcon` for the tray icon and context menu.
- `System.Net.Http.HttpClient` to query WLED's HTTP JSON API (`/json/info`) to implement the "Pair Test" feature.
- `System.Net.Sockets.UdpClient` to stream real-time DRGB protocol packets on port `21324` at 1Hz when downloads are active.
- Regular expression parsing of `libraryfolders.vdf` and `appmanifest_*.acf` to aggregate the download progress across multiple Steam libraries.
- A background `System.Threading.Thread` (or `Task`) to perform non-blocking I/O polls and UDP transmissions without blocking the UI main message loop.

## Alternatives Considered

- **Python script + Task Scheduler**: Simple to write but difficult to package as a zero-console-popup background service with an elegant native system tray menu and color pickers. It would require large runtimes (PyInstaller) and lacks a clean, lightweight native UI story on Windows out of the box.
- **Node.js/Electron App**: Extremely resource-heavy (100MB+ RAM) for a simple background utility that only polls text files and sends UDP packets once per second.
- **Windows Service**: A Windows Service runs as `LocalSystem` / `NetworkService` under session 0. This makes it impossible to show a System Tray icon or a settings GUI directly to the logged-in user without complex IPC (Inter-Process Communication) between a GUI helper app and the service.

## Consequences

**Positive:**
- Low resource usage: The application typically consumes < 15-20MB of RAM and 0% CPU when idle.
- Perfect UX: Starts silently, runs in the tray, has a responsive context menu, and pops up forms on demand.
- Portable: Compiles to a single-file executable that requires only the .NET 8 runtime (or can be compiled as self-contained).
- Robustness: Dynamically scans libraries across all hard drives.

**Negative:**
- Windows-specific: WinForms is a Windows-only desktop framework. (While .NET 8 is cross-platform, our system tray GUI elements are tied to Windows in this layout. However, the background logic itself can be isolated for future Linux/SteamOS support if needed).

**Neutral but worth noting:**
- The application stores its configuration in `%APPDATA%\SteamFill\config.json`, isolating config from the installation directory.

## Verification

We will verify this decision by:
1. Compiling and running the application, ensuring it runs silently in the system tray.
2. Clicking "Test Connection" in the Settings dialog to verify mDNS / HTTP communication with WLED.
3. Starting a Steam download and verifying the UDP progress bar renders smoothly.
