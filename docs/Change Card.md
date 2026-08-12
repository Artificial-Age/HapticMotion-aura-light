# Change Card Ledger

═══════════════════════════════════════════
CHANGE: SteamFill Tray System Implementation
FILE: Whole workspace (new project in src/)
DATE: 2026-07-11 18:55:00
WHY: Creating a lightweight, zero-console background tray application that monitors active Steam game downloads across multiple libraries and maps progress to a WLED addressable RGB light strip.
ADR: ADR-0001
═══════════════════════════════════════════

WHAT ACTUALLY CHANGED:
 * NEW SYSTEM INTRODUCED: The STEAMFILLSYSTEM is created at docs/CHIPS SYSTEMS DETAIL/STEAMFILLSYSTEM.md.
 * Designed and implemented a background Windows Forms tray-only application in C# (.NET 8).
 * Built robust Steam library discovery parsing libraryfolders.vdf and aggregate manifest progress tracking with non-locking FileStream.
 * Implemented Settings UI with system tray, custom color pickers, WLED connectivity test (JSON API), strip visual tests, and startup automation.

DIRECT EFFECTS (things this change immediately touches):
 → Steam Client — Reads libraryfolders.vdf and appmanifest_*.acf on all discovered hard drives to compute progress.
 → WLED Controller — Commands strip colors dynamically via UDP port 21324 and verifies connection via HTTP on port 80.
 → Windows Registry — Registers startup link under HKCU\Software\Microsoft\Windows\CurrentVersion\Run on user request.

RIPPLE EFFECTS (things that depend on what was touched):
 ⚠ Network Bandwidth — Real-time UDP streaming at 1Hz consumes extremely minimal bandwidth but runs continuously during downloads.
 ⚠ WLED State Persistence — Continuous DRGB stream temporarily overrides WLED's local preset state during active downloads; once stopped, WLED relies on its timeout back-off.

NEEDS CHECKING:
 □ Test WLED API connection on physical WLED device using "Pair Test (Ping)" button in settings.
 □ Trigger "Test Strip Lights" button to physically confirm that color and LED boundaries light up as expected.
 □ Queue a Steam download and confirm that the strip lights begin to populate in real-time, and pause the download to ensure the progress bar freezes.

SAFE — NO IMPACT:
 ✓ Steam Download Speed — Unaffected because manifest reading is done locally on disk using lightweight, non-blocking I/O file sharing.
 ✓ WLED Core Hardware — Unaffected; the 1Hz update rate is extremely gentle and WLED is fully designed to handle high-frequency realtime UDP packages up to 100Hz.
═══════════════════════════════════════════

═══════════════════════════════════════════
CHANGE: Robust Config Persistence & Single Instance Execution Lock
FILE: Program.cs (Main), ConfigManager.cs (Load/Save)
DATE: 2026-07-11 19:00:00
WHY: Enforce single-instance application loading to prevent dual running background processes from overwriting configuration settings and implement case-insensitive JSON deserialization.
ADR: none
═══════════════════════════════════════════

WHAT ACTUALLY CHANGED:
 * Integrated a system-wide Mutex in Program.cs to prevent multiple concurrent instances of SteamFillTray from running.
 * Updated ConfigManager.Load to utilize case-insensitive JSON deserialization.
 * Configured GUI-based error message popups when saving or loading the JSON configuration fails on disk.

DIRECT EFFECTS (things this change immediately touches):
 → Program Lifecycle — Restricts starting multiple background tray processes, displaying an information modal if another instance exists.
 → Config File — Loads JSON keys case-insensitively, enhancing robustness of AppSettings serialization.

RIPPLE EFFECTS (things that depend on what was touched):
 ⚠ System Startup — The Windows boot/registry runner will abort cleanly if the application was already launched manually by the user, avoiding dual-tray-icon clutter.

NEEDS CHECKING:
 □ Try launching a second copy of SteamFillTray and verify that the "SteamFill ARGB is already running" popup shows and exits.
 □ Modify settings, click Save, restart the application, and verify that settings are successfully reloaded from AppData.

SAFE — NO IMPACT:
 ✓ WLED Control Loop — Unaffected; the background Thread and UDP transmissions continue to broadcast correctly.
═══════════════════════════════════════════

═══════════════════════════════════════════
CHANGE: Active-Only Queue Filter & Background Process Execution
FILE: SteamMonitor.cs (GetAggregateProgress)
DATE: 2026-07-11 19:10:00
WHY: Filter out games that are paused or simply have updates scheduled/available, so that they do not dilute the progress bar of games actively downloading. Ensure the background app is actively running.
ADR: none
═══════════════════════════════════════════

WHAT ACTUALLY CHANGED:
 * Implemented parsing of "StateFlags" inside appmanifest_*.acf files using custom regular expression matching.
 * Added bitwise validation on StateFlags so that only apps actively downloading or updating (StateUpdateStarted/StateUpdateRunning/StateDownloading) and NOT paused (StateUpdatePaused) are factored into progress calculations.
 * Verified and launched the background tray process to active running status in Windows.

DIRECT EFFECTS (things this change immediately touches):
 → Progress Calculation — Correctly identifies the actively downloading game queue, ignoring inactive/paused queue entries.

RIPPLE EFFECTS (things that depend on what was touched):
 ⚠ Visual Responsiveness — Progress calculations now reflect actual byte changes immediately on the physical strip.

NEEDS CHECKING:
 □ Start a fresh Steam download and verify that the progress bar updates smoothly on the physical WLED strip.

SAFE — NO IMPACT:
 ✓ Game Data Integrity — Unaffected; all operations are strictly read-only on Steam configuration manifest files.
═══════════════════════════════════════════

═══════════════════════════════════════════
CHANGE: Fix hidden Save button and auto-persist WLED IP
FILE: SettingsForm.cs (InitializeComponents, ApplyAndSaveSettings)
DATE: 2026-07-11 19:15:00
WHY: Users could pair-test WLED successfully but IP reverted on restart because Save/Cancel buttons were hidden behind the tab control and settings were never written to disk.
ADR: none
═══════════════════════════════════════════

WHAT ACTUALLY CHANGED:
 * Rebuilt settings window layout so Save/Cancel bar is always visible at the bottom.
 * Auto-save settings to config.json when Pair Test succeeds.
 * Prompt to save on close if there are unsaved changes.

DIRECT EFFECTS (things this change immediately touches):
 → Settings UI — Save/Cancel buttons are now visible; Enter key saves via AcceptButton.
 → Config File — WLED IP and strip settings persist to %APPDATA%\SteamFill\config.json after save or successful pair test.

RIPPLE EFFECTS (things that depend on what was touched):
 ⚠ App Restart — Settings now survive restarts because config is actually written before exit.

NEEDS CHECKING:
 □ Change IP, click Pair Test, restart app, confirm IP is still present in Settings.

SAFE — NO IMPACT:
 ✓ Steam monitoring loop — Unaffected; reads same config object after save.
═══════════════════════════════════════════

═══════════════════════════════════════════
CHANGE: Smooth progress interpolation between Steam ACF checkpoints
FILE: ProgressInterpolator.cs (new), TrayApplicationContext.cs (MonitorLoop)
DATE: 2026-07-11 19:25:00
WHY: Steam only flushes appmanifest byte counts periodically, so the LED bar appeared frozen until pause/flush; interpolate at measured download rate between checkpoints for smooth motion.
ADR: none
═══════════════════════════════════════════

WHAT ACTUALLY CHANGED:
 * Added ProgressInterpolator that treats each ACF read as ground truth, estimates bytes/sec from consecutive checkpoints, and animates forward capped at +5% beyond last known value.
 * LED strip now receives interpolated progress at 4 Hz during downloads (250ms loop); idle remains 1 Hz.

DIRECT EFFECTS (things this change immediately touches):
 → WLED UDP stream — Sends smoothly advancing fill instead of stair-stepped checkpoint values.
 → Tray tooltip — Shows animated % and checkpoint % (e.g. "42.3% (ckpt 40.1%)").

RIPPLE EFFECTS (things that depend on what was touched):
 ⚠ Paused downloads — Bar may glide up to 5% past last checkpoint then hold until Steam flushes again (intentional organic feel).

NEEDS CHECKING:
 □ Start a large download and confirm LEDs crawl smoothly between Steam manifest flushes.

SAFE — NO IMPACT:
 ✓ Config persistence and pair test — Unaffected.
═══════════════════════════════════════════

═══════════════════════════════════════════
CHANGE: Switch progress source to tailing Steam content_log.txt
FILE: SteamContentLogMonitor.cs (new), SteamPathResolver.cs (new), TrayApplicationContext.cs, SteamMonitor.cs
DATE: 2026-07-11 19:30:00
WHY: ACF manifests and interpolation still only updated on Steam's slow flush cycle; content_log.txt receives download/stage byte counters continuously during active updates.
ADR: none
═══════════════════════════════════════════

WHAT ACTUALLY CHANGED:
 * Added SteamContentLogMonitor that tails logs/content_log.txt and parses "update started : download X/Y ... stage A/B" lines in near-realtime.
 * Watches content_log.txt via FileSystemWatcher for immediate wake on new log lines.
 * Removed ProgressInterpolator and downloading-folder size estimation (preallocated sizes lie).
 * ACF manifest parsing kept only as fallback when content_log is unavailable.

DIRECT EFFECTS (things this change immediately touches):
 → Progress accuracy — LED bar now tracks Steam's own logged byte counters instead of stale manifest files.
 → Tray tooltip — Shows per-app debug status from content log parser.

RIPPLE EFFECTS (things that depend on what was touched):
 ⚠ Steam updates — Log line format could change in future Steam versions; parser may need adjustment.

NEEDS CHECKING:
 □ Start a download and confirm tray shows app ID + % updating without pausing Steam.
 □ Pause download and confirm bar freezes at last logged position.

SAFE — NO IMPACT:
 ✓ WLED UDP protocol and settings persistence — Unaffected.
═══════════════════════════════════════════

═══════════════════════════════════════════
CHANGE: Hybrid ACF polling + Mbps interpolation (fix stale content_log priority)
FILE: SteamDownloadTracker.cs (new), SteamMonitor.cs, SteamContentLogMonitor.cs, ProgressInterpolator.cs, TrayApplicationContext.cs
DATE: 2026-07-11 19:35:00
WHY: content_log only writes byte progress on start/resume, not during active downloads; using it as primary source froze the bar until pause/resume. ACF manifests update more often and downloading-folder detection scopes to the real active queue.
ADR: none
═══════════════════════════════════════════

WHAT ACTUALLY CHANGED:
 * Primary progress now comes from polling ACF manifests every 250ms for apps in steamapps/downloading/ or registry Updating=1.
 * content_log used only for Mbps rate lines and suspend detection, feeding the interpolator between ACF flushes.
 * Removed stale content_log progress from blocking ACF reads.

DIRECT EFFECTS (things this change immediately touches):
 → LED bar — Should animate during downloads via ACF updates + Mbps extrapolation, not only on pause/resume.
 → Tray debug — Shows active app IDs and current Mbps from content_log.

RIPPLE EFFECTS (things that depend on what was touched):
 ⚠ Queued-but-paused games — No longer dilute progress; only apps with an active downloading folder are tracked.

NEEDS CHECKING:
 □ Start download, confirm bar moves without pausing; tray should show "acf @ XXXMbps".

SAFE — NO IMPACT:
 ✓ Settings and WLED pair test — Unaffected.
═══════════════════════════════════════════

═══════════════════════════════════════════
CHANGE: Activity pulse animation during downloads
FILE: WledUdpController.cs (SendProgress), TrayApplicationContext.cs (MonitorLoop)
DATE: 2026-07-11 19:40:00
WHY: User wanted a visible light-blue heartbeat traveling up the strip every 5 seconds so it's obvious a download is active even when progress bar moves slowly.
ADR: none
═══════════════════════════════════════════

WHAT ACTUALLY CHANGED:
 * During downloads, a 2-LED-wide light blue pulse (Head color) travels bottom-to-top on a 5-second loop, layered on top of the progress fill.
 * Pulse animates smoothly at 4 Hz alongside the fill bar.

DIRECT EFFECTS (things this change immediately touches):
 → WLED strip — Shows traveling activity indicator during all active download states.

NEEDS CHECKING:
 □ Start download and watch for a light blue dot crawling up the strip every 5 seconds.

SAFE — NO IMPACT:
 ✓ Idle/ambient behavior — Pulse only renders when download progress is active.
═══════════════════════════════════════════

═══════════════════════════════════════════
CHANGE: Pulse confined to progress tip only
FILE: WledUdpController.cs (SendProgress), TrayApplicationContext.cs (MonitorLoop)
DATE: 2026-07-11 19:45:00
WHY: User requested the activity pulse travel only to the current fill tip (not the full strip) and render as a smooth tip-only animation rather than additive glow across the entire length.
ADR: none
═══════════════════════════════════════════

WHAT ACTUALLY CHANGED:
 * Pulse travel range capped at current progress tip (pct * ledCount) instead of full strip length.
 * Pulse renders only at its current position with sub-pixel smooth falloff — no additive overlay across all LEDs.
 * Smoothstep easing on pulse phase; continuous cycle timer resets when download ends.

DIRECT EFFECTS (things this change immediately touches):
 → WLED strip — Light blue pulse climbs only within the filled progress zone, stopping at the tip.

NEEDS CHECKING:
 □ During download, pulse should stop at the blue fill edge, not continue into empty LEDs.
 □ Pulse should look smooth (no jumpy steps) at 4 Hz update rate.

SAFE — NO IMPACT:
 ✓ Progress fill calculation and Steam monitoring — Unaffected.
═══════════════════════════════════════════

═══════════════════════════════════════════
CHANGE: Mbps-based progress estimation between ACF updates
FILE: ProgressInterpolator.cs, SteamDownloadTracker.cs, SteamMonitor.cs, SteamContentLogMonitor.cs
DATE: 2026-07-11 19:50:00
WHY: Steam flushes manifest byte counts infrequently during active downloads; user wanted smooth LED movement between updates using known download rate and total size.
ADR: none
═══════════════════════════════════════════

WHAT ACTUALLY CHANGED:
 * ProgressInterpolator now extrapolates done bytes using Mbps × elapsed time instead of capping 5% ahead of last checkpoint.
 * ACF manifest bytes remain ground truth — estimate snaps up when Steam writes a higher checkpoint.
 * Paused apps excluded from aggregate (content_log Suspended + StateFlags paused bit).
 * Tray debug shows acf vs estimated byte counts when they diverge.

DIRECT EFFECTS (things this change immediately touches):
 → LED strip — Should advance smoothly at ~Mbps rate between manifest flushes.
 → Tray tooltip — Shows acf:XXX est:YYY when interpolating.

NEEDS CHECKING:
 □ During active download, LEDs move continuously without pausing between ACF writes.
 □ Paused game (e.g. 784080) no longer dilutes active download progress.

SAFE — NO IMPACT:
 ✓ WLED pulse animation and settings — Unaffected.
═══════════════════════════════════════════

═══════════════════════════════════════════
CHANGE: Early download-start detection via content_log
FILE: SteamDownloadTracker.cs, SteamContentLogMonitor.cs, SteamMonitor.cs, TrayApplicationContext.cs
DATE: 2026-07-11 19:55:00
WHY: Download start was missed because detection relied only on registry/downloading folder + ACF manifests, which lag behind content_log "update started" lines.
ADR: none
═══════════════════════════════════════════

WHAT ACTUALLY CHANGED:
 * content_log active apps now union into download detection and supply byte totals when ACF is not ready yet.
 * FileSystemWatchers on steamapps/downloading and appmanifest_*.acf wake the monitor loop immediately on Steam filesystem changes.
 * Progress merges ACF + content_log, using whichever has valid in-progress byte counts.

DIRECT EFFECTS (things this change immediately touches):
 → Tray/LED — Should enter downloading state as soon as Steam logs "update started", not seconds later.

NEEDS CHECKING:
 □ Start a fresh download and confirm LEDs activate within ~1 second of clicking download.
 □ Resume a paused download and confirm detection still works.

SAFE — NO IMPACT:
 ✓ Mbps interpolation math — Unaffected once download is detected.
═══════════════════════════════════════════

═══════════════════════════════════════════
CHANGE: Fix tray tooltip crash over 128 char limit
FILE: TrayApplicationContext.cs, SteamDownloadTracker.cs, SteamContentLogMonitor.cs
DATE: 2026-07-11 20:00:00
WHY: NotifyIcon.Text throws ArgumentOutOfRangeException when debug string exceeds Windows' 127-character tooltip limit.
ADR: none
═══════════════════════════════════════════

WHAT ACTUALLY CHANGED:
 * Tray tooltip uses compact format: SteamFill - 4.3%~ @ 369Mbps (3 active).
 * All tray text passed through TruncateTrayText safety helper.
 * content_log debug skips completed (100%) apps.

DIRECT EFFECTS (things this change immediately touches):
 → Tray icon — No longer crashes on multi-app download debug strings.

SAFE — NO IMPACT:
 ✓ LED progress and download detection — Unaffected.
═══════════════════════════════════════════

═══════════════════════════════════════════
CHANGE: Fix astronomical progress % on pause/finish
FILE: ProgressInterpolator.cs, SteamDownloadTracker.cs, SteamContentLogMonitor.cs, TrayApplicationContext.cs
DATE: 2026-07-11 20:05:00
WHY: Estimated bytes were not clamped when total work shrank after pause/finish, and ACF+log merge used Math.Max on mismatched totals producing done > work.
ADR: none
═══════════════════════════════════════════

WHAT ACTUALLY CHANGED:
 * Interpolator clamps/resets estimate when work bytes change; freezes at ACF checkpoint when not actively downloading.
 * Removed flawed Math.Max merge of ACF and content_log totals — ACF preferred, log as fallback only.
 * Extrapolation only when unsuspended active download AND Mbps > 0; pause clears stale rate.
 * Display percent clamped to 0–100%.

DIRECT EFFECTS (things this change immediately touches):
 → Tray/LED — Pause and finish show sane percentages, not 62519%.

NEEDS CHECKING:
 □ Pause mid-download: bar freezes at current %.
 □ Finish download: returns to idle.
 □ Small queued updates at 0% don't inflate progress.

SAFE — NO IMPACT:
 ✓ Download start detection — Unaffected.
═══════════════════════════════════════════

═══════════════════════════════════════════
CHANGE: ACF-only download state detection
FILE: SteamMonitor.cs, SteamDownloadTracker.cs
DATE: 2026-07-11 20:10:00
WHY: App showed 0% bar with stale content_log "2 active" when nothing was downloading; user wants status changes driven only by ACF manifest signals.
ADR: none
═══════════════════════════════════════════

WHAT ACTUALLY CHANGED:
 * Scans all appmanifest_*.acf files directly — no registry Updating, downloading folder, or content_log fallback for state.
 * Requires StateUpdateRunning/StateUpdateStarted and not StateUpdatePaused; ignores queued scheduled updates.
 * content_log Mbps used only to smooth between ACF flushes when a real ACF download is active.
 * Idle when no ACF in-progress signal — WLED ambient timeout takes over.

DIRECT EFFECTS (things this change immediately touches):
 → Tray/LED — Shows idle when no manifest reports active download in progress.

NEEDS CHECKING:
 □ No downloads queued: tray shows Idle, LEDs revert to ambient.
 □ Start real download: bar appears when ACF manifest updates with running state.

SAFE — NO IMPACT:
 ✓ Mbps interpolation — Still works during active ACF-confirmed downloads.
═══════════════════════════════════════════

═══════════════════════════════════════════
CHANGE: Faster live download progress tracking
FILE: SteamMonitor.cs, TrayApplicationContext.cs
DATE: 2026-07-11 19:20:00
WHY: Steam only flushes manifest byte counts periodically during active downloads, so the LED bar appeared frozen until pause; needed live estimates and faster reaction when manifests change.
ADR: none
═══════════════════════════════════════════

WHAT ACTUALLY CHANGED:
 * Poll every 250ms while downloading (was 1s always).
 * FileSystemWatcher on appmanifest_*.acf for immediate re-read when Steam writes.
 * Registry Updating=1 and downloading/ folder detection to track only active jobs.
 * Live progress estimate from downloading folder size when manifest bytes lag.
 * Include staging bytes (BytesStaged/BytesToStage) for game updates.

DIRECT EFFECTS (things this change immediately touches):
 → LED strip — Should advance during active downloads, not only on pause.
 → Tray status — Updates up to 4x per second while downloading.

RIPPLE EFFECTS (things that depend on what was touched):
 ⚠ Progress smoothness — Still limited by Steam's own manifest flush cadence, but folder-size estimate fills gaps.

NEEDS CHECKING:
 □ Start a download and watch LEDs move without pausing.
 □ Pause download and confirm bar freezes at current progress.

SAFE — NO IMPACT:
 ✓ WLED pair test and settings persistence — Unaffected.
═══════════════════════════════════════════

═══════════════════════════════════════════
CHANGE: CEF WebSocket Progress Tracking Integration
FILE: SteamDownloadTracker.cs
DATE: 2026-07-11 20:15:00
WHY: Enable ultra-smooth, real-time download progress updates directly from the Steam UI DOM, completely bypassing disk-caching lag of ACF files, while maintaining a robust fallback.
ADR: ADR-0002
═══════════════════════════════════════════

WHAT ACTUALLY CHANGED:
 * Integrated stateful ClientWebSocket connection to Steam's CEF debugging port (localhost:8080) to query download progress in real-time.
 * Implemented a hybrid architecture that uses CEF as primary and falls back to ACF manifest polling + Mbps interpolation on failure.
 * Added a 10-second cooldown after CEF connection failures to prevent localhost polling overhead when debugging is disabled.

DIRECT EFFECTS (things this change immediately touches):
 → SteamDownloadTracker — Queries CEF WebSocket first for progress, falling back to ACF/Interpolator if unavailable.
 → Tray Tooltip & Debug Status — Displays "(CEF)" or "CEF active" to indicate the active real-time progress source.

RIPPLE EFFECTS (things that depend on what was touched):
 ⚠ Steam UI DOM Changes — Future Steam client updates that modify progress bar class names or DOM structure could cause the CEF parser to return -1.0, triggering a fallback to ACF.

NEEDS CHECKING:
 □ Start Steam with -cef-enable-debugging, run a download, and confirm the tray tooltip shows "(CEF)" and the progress bar updates smoothly.
 □ Start Steam without -cef-enable-debugging, run a download, and confirm the progress bar falls back to ACF/Interpolator smoothly.
 □ Verify that pausing/resuming a download correctly transitions WLED between active progress and ambient mode.

SAFE — NO IMPACT:
 ✓ WLED UDP Controller — Unaffected; continues to receive and stream the correct progress percentage to WLED.
═══════════════════════════════════════════

═══════════════════════════════════════════
CHANGE: CEF WebSocket Target Selection Bug Fix
FILE: SteamDownloadTracker.cs (QueryCefProgressAsync)
DATE: 2026-07-11 20:20:00
WHY: Bug fix — The CEF target selector was binding to the headless SharedJSContext background page (which lacks a visual DOM), returning null and failing to register progress.
ADR: none
═══════════════════════════════════════════

WHAT ACTUALLY CHANGED:
 * Updated the CEF JSON target parser to skip headless background contexts (`SharedJSContext` or URLs containing `shared_js_context`).
 * Added validation to only target contexts where `type == "page"`, ensuring the application binds to a real, rendered visual window containing the Steam UI DOM.
 * Added robust null/empty checks on target properties (`title`, `type`, `webSocketDebuggerUrl`, and `url`).

DIRECT EFFECTS (things this change immediately touches):
 → CEF Connection — Now successfully targets and connects to the active visual Steam UI window instead of headless background helpers.
 → Progress Query — The DOM-based progress selector query now runs against a visual page, successfully returning the live download percentage.

RIPPLE EFFECTS (things that depend on what was touched):
 ⚠ None — The change only improves the accuracy of target selection during the initial connection phase.

NEEDS CHECKING:
 □ Verify that when Steam is running with -cef-enable-debugging, the application successfully pairs with a visual target and displays progress with the "(CEF)" tag.
 □ Verify that the application continues to fall back to ACF manifests if no visual page target is found.

SAFE — NO IMPACT:
 ✓ Fallback Logic — Unaffected; the 10-second cooldown and ACF/Interpolator fallback remain fully operational.
═══════════════════════════════════════════

═══════════════════════════════════════════
CHANGE: Fix wrong ACF StateFlags constants (Idle forever)
FILE: SteamMonitor.cs (IsActivelyDownloading), SteamDownloadTracker.cs
DATE: 2026-07-11 20:20:00
WHY: Bug fix — StateFlags used incorrect bit masks (Paused=0x400, Running=0x2000). Real Steam values are UpdateRunning=256, UpdatePaused=512, UpdateStarted=1024, so every download was treated as inactive/Idle.
ADR: none
═══════════════════════════════════════════

WHAT ACTUALLY CHANGED:
 * Corrected StateFlags to Open Steamworks values: UpdateRunning=0x100, UpdatePaused=0x200, UpdateStarted=0x400, plus Downloading/Staging bits.
 * Active download now requires Running/Downloading/Staging; UpdateStarted alone (queued/suspended) stays Idle.
 * CEF uses 127.0.0.1 and prefers Downloads/Steam page targets over about:blank supernavs.

DIRECT EFFECTS (things this change immediately touches):
 → SteamMonitor — Detects real in-progress downloads instead of always returning idle.
 → Tray/LED — Shows progress when Steam is actually downloading.

RIPPLE EFFECTS (things that depend on what was touched):
 ⚠ Queued/suspended updates with only UpdateStarted — Remain Idle (intentional ambient fallback).

NEEDS CHECKING:
 □ Resume AppID 391220 download and confirm tray leaves Idle within ~1s.
 □ Pause download and confirm Idle/ambient returns.

SAFE — NO IMPACT:
 ✓ WLED UDP protocol — Unaffected.
═══════════════════════════════════════════

═══════════════════════════════════════════
CHANGE: Detect downloads when StateFlags stays at UpdateStarted; CEF reads GB UI
FILE: SteamMonitor.cs, SteamDownloadTracker.cs
DATE: 2026-07-11 20:22:00
WHY: Bug fix — During live 380Mbps downloads Steam keeps StateFlags=1042 (UpdateStarted only), so requiring UpdateRunning left the tray Idle. CEF was also gated behind that failed ACF check.
ADR: none
═══════════════════════════════════════════

WHAT ACTUALLY CHANGED:
 * ACF treats UpdateStarted + incomplete bytes as active (not only UpdateRunning/Downloading).
 * CEF is queried first, independent of ACF, and parses "4.9 GB / 23.6 GB" / Installing % from the Steam Downloads UI.
 * CEF pause only forces Idle when content_log Mbps is also quiet, avoiding false Idle during transfer.

DIRECT EFFECTS (things this change immediately touches):
 → Tray/LED — Should leave Idle while AppID 391220 (or any incomplete UpdateStarted job) is transferring.
 → CEF tooltip — Shows (CEF) when UI scrape succeeds.

NEEDS CHECKING:
 □ With download running, tray shows percent not Idle within 1s of restart.
 □ Pause in Steam → Idle/ambient within a few seconds.

SAFE — NO IMPACT:
 ✓ WLED UDP packet format — Unaffected.
═══════════════════════════════════════════

═══════════════════════════════════════════
CHANGE: Smooth 30 Hz traveling pulse animation capped at tip - 3 LEDs
FILE: WledUdpController.cs (SendProgress), TrayApplicationContext.cs (MonitorLoop)
DATE: 2026-07-11 20:35:00
WHY: User requested the download activity pulse to travel smoothly at a speed of 30 LEDs per second (requiring a 30 Hz update rate) and only reach up to 3 LEDs below the progress tip.
ADR: none
═══════════════════════════════════════════

WHAT ACTUALLY CHANGED:
 * Increased the LED update rate during active downloads to 30 Hz (~33ms sleep) for ultra-smooth animation.
 * Rate-limited actual Steam polling (CEF and ACF) to at most once every 250ms to prevent disk/network overhead.
 * Calculated the pulse cycle duration dynamically based on progress, moving at exactly 30 LEDs per second.
 * Capped the maximum pulse position at 3 LEDs below the current progress tip.

DIRECT EFFECTS (things this change immediately touches):
 → WLED strip — Receives real-time UDP progress packets at 30 Hz during active downloads.
 → Traveling Pulse — Moves smoothly up the strip at a constant speed of 30 LEDs per second and stops exactly 3 LEDs before the progress tip.

RIPPLE EFFECTS (things that depend on what was touched):
 ⚠ Network Bandwidth — Real-time UDP streaming at 30 Hz consumes slightly more bandwidth (~5.4 KB/s for 60 LEDs) but remains extremely lightweight.

NEEDS CHECKING:
 □ Start a download and verify that the light-blue pulse moves smoothly (no choppy steps) up the strip.
 □ Verify that the pulse stops exactly 3 LEDs before the progress tip.
 □ Confirm that the application remains extremely responsive when pausing and resuming downloads.

SAFE — NO IMPACT:
 ✓ Steam Polling Overhead — Unaffected; CEF and ACF polling remain rate-limited to 250ms, avoiding high CPU/disk usage.
═══════════════════════════════════════════

═══════════════════════════════════════════
CHANGE: Precise CEF target selection and overall percentage parsing
FILE: SteamDownloadTracker.cs (ResolveVisualTargetWsUrlAsync, BuildProgressExpression)
DATE: 2026-07-11 20:40:00
WHY: Bug fix — CEF was selecting the headless downloads tracking target (which has no DOM text) instead of the main "Steam" visual window. This caused CEF queries to return -1 and fall back to ACF estimation. Additionally, the JS expression did not prioritize the overall "Complete" percentage.
ADR: none
═══════════════════════════════════════════

WHAT ACTUALLY CHANGED:
 * Modified ResolveVisualTargetWsUrlAsync to ignore tracking targets starting with "data:" and prefer the main "Steam" visual window target.
 * Updated BuildProgressExpression to prioritize the overall "Complete" percentage (e.g. "65% Complete") over individual download fractions.
 * Removed unused private field `_cefWebSocket` from SteamDownloadTracker.

DIRECT EFFECTS (things this change immediately touches):
 → CEF Connection — Correctly targets and connects to the visual "Steam" window containing the real-time downloads UI.
 → Progress Parsing — Returns the exact overall progress percentage displayed in the Steam UI (e.g., "65% Complete") or falls back to the download fraction/install percentage.

RIPPLE EFFECTS (things that depend on what was touched):
 ⚠ None — This only improves the accuracy of target selection and text parsing.

NEEDS CHECKING:
 □ Start a download and verify that the tray tooltip displays "(CEF)" and matches the exact progress percentage shown in the Steam UI.
 □ Verify that the CEF log file (`cef_log.txt`) logs positive, real-time percentages during active downloads.

SAFE — NO IMPACT:
 ✓ Fallback Logic — ACF manifest + Mbps interpolation remains fully operational if CEF is unavailable.
═══════════════════════════════════════════

═══════════════════════════════════════════
CHANGE: Periodic 5-second pulse interval
FILE: WledUdpController.cs (SendProgress), TrayApplicationContext.cs (MonitorLoop)
DATE: 2026-07-11 20:45:00
WHY: User requested that the traveling activity pulse only start once every 5 seconds (becoming a periodic heartbeat rather than an endless continuous loop).
ADR: none
═══════════════════════════════════════════

WHAT ACTUALLY CHANGED:
 * Modified TrayApplicationContext.cs to enforce a total period of at least 5.0 seconds (or travelDuration, whichever is larger) for the pulse cycle.
 * Updated WledUdpController.cs to only draw the pulse when pulsePhase is within the valid travel range [0.0, 1.0].
 * If the pulse reaches the tip before the 5.0-second period is up, it disappears and waits, starting again exactly at the 5.0-second mark.

DIRECT EFFECTS (things this change immediately touches):
 → WLED strip — The traveling pulse now starts once every 5 seconds, travels to the tip - 3 LEDs at 30 LEDs/sec, and then pauses until the next 5-second mark.

NEEDS CHECKING:
 □ Start a download and verify that the pulse travels up and then pauses, starting again exactly 5 seconds after the previous pulse started.

SAFE — NO IMPACT:
 ✓ Progress fill and update rate — Remains at 30 Hz for smooth animation.
═══════════════════════════════════════════

═══════════════════════════════════════════
CHANGE: Max brightness control in settings window
FILE: ConfigManager.cs (AppConfig), SettingsForm.cs, WledUdpController.cs
DATE: 2026-07-11 20:50:00
WHY: User requested the ability to cap strip brightness from the settings window so download visuals can be dimmed without changing WLED presets or color picks.
ADR: none
═══════════════════════════════════════════

WHAT ACTUALLY CHANGED:
 * Added MaxBrightness (0–255, default 255) to AppConfig and persisted it in config.json.
 * Added a Max Brightness (%) control to the Strip Configuration tab (0–100%).
 * All progress fill, pulse, head pixel, and test-pattern colors are scaled by max brightness before UDP send.

DIRECT EFFECTS (things this change immediately touches):
 → Settings UI — New Max Brightness (%) field between timeout and color pickers.
 → WLED strip — Download visuals respect the configured brightness cap immediately after save.

NEEDS CHECKING:
 □ Set max brightness to 25% and run Test Strip Lights — strip should be visibly dimmer than 100%.
 □ During download, confirm fill and pulse both respect the same brightness cap.

SAFE — NO IMPACT:
 ✓ WLED ambient preset — Unaffected when app is idle; brightness cap only applies to SteamFill UDP output.
═══════════════════════════════════════════

═══════════════════════════════════════════
CHANGE: Ambient preset picker from WLED presets.json
FILE: ConfigManager.cs, WledUdpController.cs, SettingsForm.cs, TrayApplicationContext.cs
DATE: 2026-07-11 20:55:00
WHY: User requested choosing ambient style from WLED saved presets instead of relying only on boot preset / UDP timeout fallback.
ADR: none
═══════════════════════════════════════════

WHAT ACTUALLY CHANGED:
 * Added AmbientPresetId to config (-1 = WLED default via UDP timeout, 1+ = named preset slot).
 * WledUdpController now fetches /presets.json and applies presets via POST /json/state.
 * Settings window shows an Ambient Preset dropdown, populated on pair-test and when settings opens with a saved IP.
 * When idle, SteamFill applies the selected preset once per idle session (and again after each download ends).

DIRECT EFFECTS (things this change immediately touches):
 → Settings UI — New "Ambient Preset (idle)" dropdown with WLED preset names.
 → WLED strip — Returns to chosen preset when downloads finish instead of only waiting for UDP timeout.

NEEDS CHECKING:
 □ Pair-test WLED and confirm preset names appear in dropdown.
 □ Select a preset, save, finish/pause a download — strip should switch to that preset.
 □ Leave on "WLED default (UDP timeout)" — behavior should match previous ambient fallback.

SAFE — NO IMPACT:
 ✓ Download progress UDP animation — Unaffected while actively downloading.
═══════════════════════════════════════════

═══════════════════════════════════════════
CHANGE: Ambient effect/palette picker when WLED has no saved presets
FILE: ConfigManager.cs, WledUdpController.cs, SettingsForm.cs, TrayApplicationContext.cs
DATE: 2026-07-11 21:05:00
WHY: Bug fix / enhancement — User's WLED presets.json was empty ({"0":{}}); ambient was a live effect (fx 89), so preset-only dropdown showed nothing after successful pair test.
ADR: none
═══════════════════════════════════════════

WHAT ACTUALLY CHANGED:
 * Ambient settings split into mode (default / effect / saved preset), style, and palette dropdowns.
 * Pair-test now loads WLED effects from /json/eff and palettes from /json/pal (always available).
 * Idle apply supports POSTing effect+palette or preset via ApplyAmbientAsync.
 * Status text clarifies when no saved presets exist on the device.

DIRECT EFFECTS (things this change immediately touches):
 → Settings UI — Effect styles populate even when presets.json is empty.
 → WLED strip — Can return to a chosen effect/palette combo when idle.

NEEDS CHECKING:
 □ Pair-test and confirm effect list populates (80+ effects expected).
 □ Set Ambient when idle = Effect style, pick effect + palette, save, end download — strip switches to that look.

SAFE — NO IMPACT:
 ✓ Saved-preset ambient path — Still works when presets exist on WLED.
═══════════════════════════════════════════

═══════════════════════════════════════════
CHANGE: Apply max brightness to ambient HTTP and download start
FILE: WledUdpController.cs, TrayApplicationContext.cs
DATE: 2026-07-11 21:10:00
WHY: Bug fix — Max brightness only scaled UDP download colors; ambient effect/preset apply via HTTP ignored MaxBrightness (WLED ran at segment bri 255 / global bri 128).
ADR: none
═══════════════════════════════════════════

WHAT ACTUALLY CHANGED:
 * ApplyEffectAsync / ApplyPresetAsync now set WLED global bri and segment bri to MaxBrightness.
 * ApplyAmbientAsync and TryApplyAmbient pass config MaxBrightness through.
 * Download start syncs WLED master brightness once per session via SetWledBrightnessAsync (UDP colors still scaled per-LED).

DIRECT EFFECTS (things this change immediately touches):
 → Ambient idle look — Respects Max Brightness % from settings.
 → Download bar — Re-syncs WLED bri cap when each download session starts.

NEEDS CHECKING:
 □ Set max brightness to 20%, save, go idle with effect ambient — strip should be visibly dimmer.
 □ Start download at 20% — progress bar should stay capped (not full-intensity red/blue).

SAFE — NO IMPACT:
 ✓ Effect/palette lists — Unaffected.
═══════════════════════════════════════════

═══════════════════════════════════════════
CHANGE: Separate ambient effect vs palette modes (not combined)
FILE: ConfigManager.cs, WledUdpController.cs, SettingsForm.cs, TrayApplicationContext.cs
DATE: 2026-07-11 21:15:00
WHY: User requested effect style and palette as separate ambient choices — apply one or the other, not both together on idle.
ADR: none
═══════════════════════════════════════════

WHAT ACTUALLY CHANGED:
 * Ambient modes are now: default, Effect style, Palette, or Saved preset (mutually exclusive).
 * Removed second palette dropdown; one selection list changes based on mode.
 * ApplyEffectAsync sets only fx; new ApplyPaletteAsync sets only pal.

DIRECT EFFECTS (things this change immediately touches):
 → Settings UI — Pick Effect OR Palette OR Preset for idle ambient, not effect+palette combo.
 → WLED idle apply — Changes only the chosen property on the segment.

NEEDS CHECKING:
 □ Effect mode idle: only animation changes, palette stays as WLED had it.
 □ Palette mode idle: only colors change, effect stays as WLED had it.

SAFE — NO IMPACT:
 ✓ Download progress UDP — Unaffected.
═══════════════════════════════════════════

═══════════════════════════════════════════
CHANGE: Pulse travel speed reduced to 18 LEDs per second
FILE: TrayApplicationContext.cs (MonitorLoop)
DATE: 2026-07-12 01:37:00
WHY: User requested a slower traveling pulse animation (18 LEDs/sec instead of 30).
ADR: none
═══════════════════════════════════════════

WHAT ACTUALLY CHANGED:
 * Pulse travel speed constant changed from 30.0 to 18.0 LEDs per second.

DIRECT EFFECTS (things this change immediately touches):
 → WLED strip — Activity pulse climbs more slowly up the filled zone during downloads.

SAFE — NO IMPACT:
 ✓ 30 Hz render rate and 5-second pulse interval — Unaffected.
═══════════════════════════════════════════

═══════════════════════════════════════════
CHANGE: Pulse sweep fills every LED on path to tip (no skips)
FILE: WledUdpController.cs (SendProgress), TrayApplicationContext.cs (MonitorLoop)
DATE: 2026-07-12 11:38:00
WHY: Bug fix — Narrow single-LED pulse kernel could skip LEDs when frame timing jumped; user saw missing LEDs along the travel path.
ADR: none
═══════════════════════════════════════════

WHAT ACTUALLY CHANGED:
 * Pulse now sweeps all integer LEDs between previous and current position each frame, plus fractional blend on the leading edge.
 * Tracks prevPulseExact across frames; resets on each 5-second pulse cycle and when idle.
 * Fixed download brightness sync flag being reset every frame during download.

DIRECT EFFECTS (things this change immediately touches):
 → WLED strip — Traveling pulse lights every LED on the way to tip - 3, even if a frame is delayed.

NEEDS CHECKING:
 □ During download, watch pulse climb — no LEDs should be visibly skipped.

SAFE — NO IMPACT:
 ✓ 18 LEDs/sec speed and smoothstep easing — Unaffected.
═══════════════════════════════════════════

═══════════════════════════════════════════
CHANGE: Fix pulse bouncing back after reaching tip
FILE: TrayApplicationContext.cs (MonitorLoop)
DATE: 2026-07-12 11:46:00
WHY: Bug fix — After travel finished, pulsePhase exceeded 1.0 while waiting for the 5s cycle, causing smoothstep to run backwards and sweep the pulse back down the strip.
ADR: none
═══════════════════════════════════════════

WHAT ACTUALLY CHANGED:
 * Pulse only animates while elapsed is less than travelDuration; after reaching tip it hides until the next 5-second cycle.
 * Resets prevPulseExact when pulse is inactive so the next pulse starts clean from the base.

DIRECT EFFECTS (things this change immediately touches):
 → WLED strip — Pulse climbs to tip, disappears, then restarts from base on the next cycle (no bounce-back).

SAFE — NO IMPACT:
 ✓ LED sweep (no skipped LEDs) and 18 LEDs/sec speed — Unaffected during active travel.
═══════════════════════════════════════════
-------------------------------------------
CHANGE: Screen mirror zone sampling + Settings diagram
FILE: ScreenSampler.cs, ScreenZonePanel.cs, SettingsForm.cs, TrayApplicationContext.cs, WledUdpController.cs, ConfigManager.cs
DATE: 2026-07-19 10:15:00
WHY: New capability � idle ambient can mirror a user-configurable screen bar zone onto the ARGB strip; Settings needed a visible diagram to customize that zone (previously only designed, not built).
ADR: ADR-0003
-------------------------------------------

WHAT ACTUALLY CHANGED:
 * NEW SYSTEM INTRODUCED: SCREENSAMPLERSYSTEM at docs/CHIPS SYSTEMS DETAIL/SCREENSAMPLERSYSTEM.md.
 * Added Screen Mirror Settings tab with monitor picker, Hz control, interactive zone diagram (drag/resize), and live LED preview.
 * Added AmbientMode ScreenMirror (4); idle MonitorLoop captures zone via GDI and streams column-averaged RGB via SendRgbFrame; downloads still override.

DIRECT EFFECTS (things this change immediately touches):
 ? SettingsForm � New Screen Mirror tab; ambient dropdown includes Screen mirror.
 ? TrayApplicationContext � Idle path samples screen when AmbientMode is ScreenMirror.
 ? WledUdpController � New SendRgbFrame DRGB sender.
 ? AppConfig � Persists ScreenZone*/ScreenMonitorIndex/ScreenMirrorHz.

RIPPLE EFFECTS (things that depend on what was touched):
 ? WLED timeout � Screen mirror sends continuous UDP; TimeoutS must stay high enough to avoid flicker if capture stalls.
 ? Protected fullscreen � Some DRM/exclusive apps may yield black/failed captures for the zone.

NEEDS CHECKING:
 ? Open Settings ? Screen Mirror, drag/resize the blue zone, confirm live LED preview updates.
 ? Set Ambient when idle ? Screen mirror, Save, confirm tray shows Screen Mirror and strip matches the zone.
 ? Start a Steam download and confirm progress bar takes over, then idle returns to mirror.

SAFE � NO IMPACT:
 ? Download progress rendering � Unaffected; screen mirror only runs when currentProgress is null.
 ? WLED HTTP effect/palette/preset ambient � Unaffected when AmbientMode is 0�3.
-------------------------------------------

-------------------------------------------
CHANGE: Screen mirror enable checkbox + live strip preview
FILE: SettingsForm.cs (BuildScreenMirrorTab, RefreshLedPreview)
DATE: 2026-07-19 10:20:00
WHY: Bug fix / UX � Zone was saved but AmbientMode stayed on Effect (1), so mirroring never ran; Settings also paused strip updates so users saw no feedback while configuring.
ADR: none
-------------------------------------------

WHAT ACTUALLY CHANGED:
 * Added Enable screen mirror when idle checkbox that sets AmbientMode to ScreenMirror.
 * While Screen Mirror tab is open, live-sampled colors are pushed to the physical strip (not just the UI preview bar).

DIRECT EFFECTS (things this change immediately touches):
 ? SettingsForm � Enabling mirror is explicit on the Screen Mirror tab; zone edits light the bar immediately.
 ? AppConfig.AmbientMode � Checkbox sets mode 4 on save path via ambient combo sync.

NEEDS CHECKING:
 ? Check Enable, Save, close Settings � tray should show Screen Mirror and strip should track the zone.
 ? With tab open, drag zone and confirm strip colors change live.

SAFE � NO IMPACT:
 ? Download progress path � Unaffected.
-------------------------------------------

-------------------------------------------
CHANGE: Screen mirror color fidelity (saturation + chroma weighting)
FILE: ScreenSampler.cs, SettingsForm.cs, Program.cs, ConfigManager.cs
DATE: 2026-07-19 10:30:00
WHY: Bug fix � Plain pixel averaging washed colors toward gray; users saw mirroring but incorrect/muddy hues vs the screen.
ADR: none
-------------------------------------------

WHAT ACTUALLY CHANGED:
 * Sampler now chroma/luma-weights pixels, skips near-black, samples zone mid-band, and applies configurable saturation boost (default 1.6).
 * Added Sat / Reverse LEDs controls; enabled PerMonitorV2 DPI for more accurate capture coords.

DIRECT EFFECTS (things this change immediately touches):
 ? ScreenSampler � Output colors are more vivid and closer to on-screen content.
 ? SettingsForm � Live preview respects Sat and Reverse.

NEEDS CHECKING:
 ? Open a bright colored image in the zone, tweak Sat until strip matches, Save.
 ? If left/right are swapped, enable Reverse LEDs.

SAFE � NO IMPACT:
 ? Steam download progress colors � Unaffected.
-------------------------------------------

-------------------------------------------
CHANGE: Multi-light connect + per-light mirror zones
FILE: ConfigManager.cs, SettingsForm.cs, TrayApplicationContext.cs, ScreenSampler.cs
DATE: 2026-07-19 20:45:00
WHY: New capability — connect multiple WLED lights by IP; global mode for all; Steam progress on one selected IP; mirror applies to all with one zone per light when count > 1; non-progress lights keep mirroring during downloads.
ADR: ADR-0004
-------------------------------------------

WHAT ACTUALLY CHANGED:
 * Added Lights[] + ProgressLightIp to config with legacy single-IP migration.
 * Settings: Add light / Remove, Steam progress light dropdown, Zone for light picker when 2+ lights.
 * MonitorLoop sends progress only to ProgressLightIp; mirrors all other lights during download; idle mirror/ambient fan-out to all.

DIRECT EFFECTS (things this change immediately touches):
 → SettingsForm — Light list and multi-zone editing replace single IP field.
 → TrayApplicationContext — Dual-path during download (progress + mirror).
 → ScreenSampler — TrySampleLight for per-light zones.
 → AppConfig — Lights list is source of truth; legacy WledIp synced.

RIPPLE EFFECTS (things that depend on what was touched):
 ⚠ Capture CPU — N lights ≈ N GDI zone captures per mirror frame.
 ⚠ Ambient HTTP — Effect/palette/preset now applied to every connected light (same style ID).

NEEDS CHECKING:
 □ Add second light IP, Save, confirm both appear and progress dropdown lists both.
 □ Enable mirror, set different zones per light, confirm idle mirrors both independently.
 □ Start Steam download: progress light shows fill; other light keeps mirroring.
 □ Existing single-IP config.json still loads as one light after upgrade.

SAFE — NO IMPACT:
 ✓ CEF / ACF download tracking — Unaffected; only the LED target IP changed.
 ✓ WLED Wi-Fi setup tab — Still one board at a time.
-------------------------------------------

-------------------------------------------
CHANGE: Live screenshot behind zone picker
FILE: ScreenZonePanel.cs, SettingsForm.cs
DATE: 2026-07-21 19:57:00
WHY: UX — blank monitor diagram made precise zone placement hard; users need to see actual screen content while dragging the sample region.
ADR: none
-------------------------------------------

WHAT ACTUALLY CHANGED:
 * Zone diagram now captures a downscaled screenshot of the selected monitor and redraws it as the background.
 * Auto-refreshes about once per second while the panel is visible; Refresh screenshot button forces an immediate capture.
 * Area outside the blue zone is dimmed so the sample region stays obvious on the photo.

DIRECT EFFECTS (things this change immediately touches):
 → ScreenZonePanel — Paints live monitor preview under the zone overlay.
 → SettingsForm Screen Mirror tab — Refresh screenshot control + updated help text.

RIPPLE EFFECTS (things that depend on what was touched):
 ⚠ Capture cost — Full-monitor GDI copy once/sec while Settings Mirror tab is open (scaled to ≤720px wide).
 ⚠ Self-inclusion — If Settings covers the target area, the screenshot includes this window; move it aside for clean framing.

NEEDS CHECKING:
 □ Open Screen Mirror tab and confirm the diagram shows the real monitor image.
 □ Drag the blue zone onto a known UI element and confirm strip colors match.
 □ Switch monitors and confirm the preview updates; click Refresh screenshot.

SAFE — NO IMPACT:
 ✓ Idle mirror sampling path — Unaffected; this is Settings preview UI only.
 ✓ Multi-light progress routing — Unaffected.
-------------------------------------------

-------------------------------------------
CHANGE: Zone picker zoom/pan + smaller min zone
FILE: ScreenZonePanel.cs, ScreenSampler.cs, SettingsForm.cs
DATE: 2026-07-21 20:06:00
WHY: UX — users need to zoom the screenshot and shrink the sample box further for precise edge/band placement.
ADR: none
-------------------------------------------

WHAT ACTUALLY CHANGED:
 * Mouse-wheel zoom (1–12×) centered on cursor; middle/right-drag or empty-area drag to pan; double-click resets view.
 * Minimum zone size lowered from 2% to ~0.4% (UI + sampler clamp).
 * Screenshot preview max width raised to 1920 so zoom stays sharper.

DIRECT EFFECTS (things this change immediately touches):
 → ScreenZonePanel — Zoomed viewport maps zone hit-testing and drawing.
 → ScreenSampler — Accepts thinner normalized zones (0.004 floor).

NEEDS CHECKING:
 □ Wheel zoom on the diagram, pan while zoomed, double-click to reset.
 □ Shrink a zone to a thin edge band and confirm strip still updates.

SAFE — NO IMPACT:
 ✓ Multi-light routing / Steam progress — Unaffected.
-------------------------------------------

-------------------------------------------
CHANGE: Sample or nothing UI color filter
FILE: ScreenSampler.cs, ConfigManager.cs, SettingsForm.cs
DATE: 2026-07-21 20:52:00
WHY: New capability — for UI-focused mirroring, only allow colors from a captured zone snapshot; unmatched colors drop to black so unrelated screen content does not light the strip.
ADR: none
-------------------------------------------

WHAT ACTUALLY CHANGED:
 * Added Sample or nothing mode: Capture sample from current zone builds a palette; live mirror snaps LEDs to nearest sample color within tolerance or drops them to black.
 * Settings: enable checkbox, Capture/Clear, match tolerance, palette swatches. Preview uses the working palette live.

DIRECT EFFECTS (things this change immediately touches):
 → ScreenSampler — TryCaptureSamplePalette + ApplySampleOrNothing on every sample path.
 → AppConfig — SampleOrNothingEnabled, SampleOrNothingTolerance, SamplePalette.
 → SettingsForm Screen Mirror tab — capture UX for the filter.

NEEDS CHECKING:
 □ Frame a UI element in the zone, Capture sample, enable Sample or nothing, Save.
 □ Confirm only those UI colors light the strip; other content goes black.
 □ Raise/lower tolerance and confirm match looseness changes.

SAFE — NO IMPACT:
 ✓ Steam download progress colors — Unaffected (UDP progress path does not use the sample filter).
 ✓ Mirror with Sample or nothing off — Behaves as before when disabled or palette empty.
-------------------------------------------

-------------------------------------------
CHANGE: One-shot held zone screenshot (no auto refresh)
FILE: ScreenZonePanel.cs, SettingsForm.cs
DATE: 2026-07-21 23:09:00
WHY: UX / performance — continuous screen preview captures were unnecessary; users only need a still when they choose to sample for precise zone placement.
ADR: none
-------------------------------------------

WHAT ACTUALLY CHANGED:
 * Removed the 1Hz auto screenshot timer. Diagram only captures when Sample screenshot is pressed and holds that image.
 * Changing monitors clears the held still until the user samples again.

DIRECT EFFECTS (things this change immediately touches):
 → ScreenZonePanel — No background GDI capture loop while Settings is open.
 → SettingsForm — Button renamed to Sample screenshot; help text updated.

SAFE — NO IMPACT:
 ✓ Idle LED screen-mirror sampling — Unaffected; only the Settings diagram preview changed.
 ✓ Sample or nothing palette capture — Separate button; unchanged.
-------------------------------------------

-------------------------------------------
CHANGE: Fix per-light zone overwrite when switching Zone for light
FILE: SettingsForm.cs (OnZoneLightChanged, PersistZoneToLight)
DATE: 2026-08-02 01:55:00
WHY: Bug fix — switching the Zone for light dropdown persisted the still-displayed zone onto the newly selected light, so both strips could not keep independent zones.
ADR: none
-------------------------------------------

WHAT ACTUALLY CHANGED:
 * On zone-light switch, the panel is saved to the previously selected light (_zoneLightIndex) before loading the next light's zone.
 * Light-UI sync uses a nestable depth counter so nested refresh helpers no longer clear the outer "syncing" guard early.
 * Zone picker labels show "1. … / 2. …" and clarify each light keeps its own zone.

DIRECT EFFECTS (things this change immediately touches):
 → SettingsForm Screen Mirror tab — Switching lights no longer copies zone A onto light B.
 → Saved config Lights[].ScreenZone* — Can diverge per IP and survive Save/reload.

RIPPLE EFFECTS (things that depend on what was touched):
 ⚠ Existing configs where both lights already share the same zone — User must re-set light 2's zone once after updating.

NEEDS CHECKING:
 □ With 2 lights, set different zones on each via Zone for light, Save, reopen Settings — both zones still distinct.
 □ Idle mirror: each strip samples its own region.
 □ Switch Zone for light back and forth without Save — zones do not collapse to one.

SAFE — NO IMPACT:
 ✓ TrayApplicationContext / ScreenSampler — Unaffected; they already sample per WledLight zone.
 ✓ Steam progress light routing — Unaffected.
-------------------------------------------

-------------------------------------------
CHANGE: Show all light zones together on the zone diagram
FILE: ScreenZonePanel.cs, SettingsForm.cs
DATE: 2026-08-02 01:57:00
WHY: UX — with 2+ lights, users need to see every sample region on the monitor at once so zones can be placed relative to each other without flipping the picker.
ADR: none
-------------------------------------------

WHAT ACTUALLY CHANGED:
 * Zone diagram draws other lights on the same monitor as dashed labeled overlays; blue remains the editable active zone.
 * Outside-dim excludes the union of all visible zones so every sample area stays clear.
 * Clicking an overlay selects that light for editing (same as Zone for light).

DIRECT EFFECTS (things this change immediately touches):
 → ScreenZonePanel — Multi-zone paint + OverlayZoneClicked.
 → SettingsForm — Pushes non-active light zones into overlays whenever the edit selection or zone data changes.

RIPPLE EFFECTS (things that depend on what was touched):
 ⚠ Lights on a different monitor than the active edit — Their zones are not drawn until you select that light (monitor switches).

NEEDS CHECKING:
 □ Two lights on same monitor: both zones visible; blue has handles; other is dashed/labeled.
 □ Click dashed zone → Zone for light switches and that zone becomes blue.
 □ Drag blue zone; other overlay stays put; Save persists both.

SAFE — NO IMPACT:
 ✓ Idle per-light sampling — Unaffected; display-only for Settings diagram.
 ✓ Single-light setups — No overlays; prior UI unchanged.
-------------------------------------------

═══════════════════════════════════════════
CHANGE: Rename product identity to HapticMotionAuraLight
FILE: Solution/csproj, all src namespaces, Program/Tray/Settings/ConfigManager/SteamDownloadTracker
DATE: 2026-08-12 00:26:26
WHY: Align solution, assembly, exe, namespace, AppData, mutex, startup registry, and UI strings with the public HapticMotion Aura Light product name so open-source builds and support paths match. ADR-0005.
ADR: ADR-0005
═══════════════════════════════════════════

WHAT ACTUALLY CHANGED:
 * Renamed SteamFillTray.csproj / ARGB Steam.sln to HapticMotionAuraLight.*; namespace SteamFillTray → HapticMotionAuraLight.
 * AppData config/logs now live under %APPDATA%\HapticMotionAuraLight (legacy SteamFill config migrated on load).
 * Tray/settings titles, single-instance mutex, and Run-on-Startup registry value updated; old SteamFillTray startup value cleared when configuring startup.

DIRECT EFFECTS (things this change immediately touches):
 → HapticMotionAuraLight.exe — Default build/publish output name without extra AssemblyName overrides.
 → ConfigManager — Reads/writes new AppData folder; copies legacy SteamFill config into it once.
 → Windows Registry Run key — Uses HapticMotionAuraLight and removes SteamFillTray when startup is toggled.

RIPPLE EFFECTS (things that depend on what was touched):
 ⚠ Existing SteamFillTray.exe processes — Different mutex name, so old and new builds can both run until the old one is exited.
 ⚠ GitHub release v0.1.0 — Source identity now matches the released exe name; a follow-up release should ship this rename.

NEEDS CHECKING:
 □ Launch once with an existing %APPDATA%\SteamFill\config.json and confirm settings appear and a new HapticMotionAuraLight config is written.
 □ Enable Run on Startup and confirm HKCU\...\Run\HapticMotionAuraLight points at the new exe and SteamFillTray is gone.
 □ Confirm tray tooltip and Settings window title show HapticMotion Aura Light / HapticMotionAuraLight.

SAFE — NO IMPACT:
 ✓ Steam CEF / download tracking logic — Unaffected; only branding and storage paths changed.
 ✓ WLED UDP protocol — Unaffected; packet format and ports unchanged.
═══════════════════════════════════════════
