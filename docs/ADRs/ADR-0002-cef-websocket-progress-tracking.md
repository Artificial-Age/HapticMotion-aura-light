# ADR-0002: CEF WebSocket Progress Tracking

**Status:** Accepted
**Date:** 2026-07-11
**Related Change Card:** 2026-07-11 - CEF WebSocket Progress Tracking Integration
**Affected Systems:** STEAMFILLSYSTEM

## Context

Steam's local ACF manifest files are written to disk on a slow, periodic flush cycle. This disk-caching lag causes the WLED progress bar to appear stair-stepped or frozen for several seconds between updates. Tailing `content_log.txt` is also insufficient because Steam only logs byte progress upon download start/resume, not continuously. 

To achieve perfectly smooth, real-time download progress updates, we need a way to fetch the live download percentage directly from Steam's user interface. Steam's UI runs on Chromium Embedded Framework (CEF), which can expose a Chrome DevTools Protocol (CDP) debugging port when started with the `-cef-enable-debugging` flag. However, we cannot assume that all users will have this flag enabled, and we must ensure the application remains robust and functional even if CEF debugging is unavailable or if Steam is closed.

## Decision

We chose to implement a hybrid progress tracking architecture that uses CEF WebSocket debugging as the primary progress source and falls back to the existing ACF manifest polling + Mbps interpolation logic when CEF is unavailable.

We will:
1. Use `SteamMonitor.GetActiveProgress` (ACF polling) to reliably detect if there is an active, non-paused download. If no active download is detected, the system immediately goes idle.
2. If a download is active, attempt to connect to Steam's CEF debugging port (`http://localhost:8080/json`) and find the `steamui` target.
3. Establish a persistent `ClientWebSocket` connection to the target's `webSocketDebuggerUrl`.
4. Send a CDP `Runtime.evaluate` payload to query the Steam UI DOM for the progress bar width or percentage text in real-time.
5. If the CEF WebSocket query succeeds, use the returned percentage as the display progress.
6. If any CEF/WebSocket operation fails or times out (using a strict 150-200ms timeout), or if CEF debugging is disabled, immediately fall back to the ACF manifest + Mbps interpolation logic.
7. Implement a 10-second cooldown after any CEF failure to avoid flooding localhost with failing HTTP/WebSocket requests when CEF debugging is disabled.

## Alternatives Considered

- **Pure CEF WebSocket Tracking** — Completely replacing the ACF parsing code with CEF WebSocket tracking. This was rejected because it would break the application for any user who does not run Steam with `-cef-enable-debugging`, or if Steam is closed/running in a state where the UI targets are not exposed.
- **Status Quo (ACF + Mbps Interpolation only)** — Keeping only the ACF and Mbps interpolation. While functional, the interpolation is an estimate and cannot match the 100% accuracy and responsiveness of querying the UI directly.

## Consequences

**Positive:**
- **Ultra-Smooth Progress**: Provides real-time, sub-second progress updates directly from the Steam UI, completely bypassing disk-caching lag.
- **High Robustness**: The hybrid fallback ensures the app remains fully functional under all configurations, even if CEF debugging is disabled.
- **Zero Overhead when Offline**: The 10-second cooldown prevents CPU/network overhead from failing connection attempts when CEF debugging is disabled or Steam is closed.
- **Stateful Connection**: Reuses the WebSocket connection across ticks rather than reconnecting every 250ms, minimizing local socket overhead.

**Negative:**
- **Dependency on Steam UI DOM**: If Valve changes the class names or DOM structure of the Steam UI's progress bar in a future update, the CEF query may fail to find the progress bar and return `-1.0`, triggering a fallback to ACF. (This is mitigated by having the robust ACF fallback).

**Neutral but worth noting:**
- Requires the user to start Steam with the `-cef-enable-debugging` launch option to benefit from the ultra-smooth updates.

## Verification

We will verify this decision by:
1. Running Steam with `-cef-enable-debugging` and starting a download, then verifying that the tray tooltip shows `(CEF)` and the WLED strip updates smoothly in real-time.
2. Running Steam without `-cef-enable-debugging` and starting a download, then verifying that the tray tooltip shows `~` and the progress bar falls back to the ACF + Interpolator logic without lagging or blocking the monitor thread.
3. Pausing the download and verifying that the progress bar freezes and reverts to ambient within 3 seconds under both modes.
