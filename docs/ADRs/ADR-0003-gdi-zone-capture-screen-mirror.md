# ADR-0003: GDI Zone Capture for Screen Mirror

**Status:** Accepted
**Date:** 2026-07-19
**Related Change Card:** 2026-07-19 Screen mirror zone sampling + Settings diagram
**Affected Systems:** SCREENSAMPLERSYSTEM, STEAMFILLSYSTEM

## Context
SteamFill needed an idle mode that mirrors a configurable horizontal bar of the desktop onto the WLED strip, with a Settings UI diagram for customizing the sample zone. Capture options ranged from full-desktop DXGI Desktop Duplication to simple GDI copies of a small rectangle. The product already targets ~30 Hz DRGB during downloads and must stay dependency-light (WinForms + BCL only).

## Decision
We chose GDI `Graphics.CopyFromScreen` of only the configured zone, then CPU column-averaging into `LedCount` RGB values, sent via existing DRGB UDP. Zone geometry is stored as normalized 0..1 coordinates. Screen mirror is ambient mode 4 and yields to Steam download progress.

## Alternatives Considered

- **DXGI Desktop Duplication** — Lower overhead for full-frame / multi-edge Ambilight; rejected for now due to COM/interop weight and unnecessary cost for a thin bar zone.
- **Full-screen BitBlt every frame** — Simple but wastes bandwidth and CPU copying pixels outside the zone.
- **Status quo / do nothing** — Leaves idle limited to WLED HTTP effects/presets; does not meet the mirror requirement.

## Consequences

**Positive:**
- No new native dependencies; fits current project shape.
- Thin zones stay cheap at 15–30 Hz.
- Normalized zone + diagram UI is easy to understand and resolution-stable.

**Negative:**
- Protected / exclusive fullscreen content may fail to capture.
- Not ideal for full-perimeter Ambilight later without revisiting DXGI.

**Neutral but worth noting:**
- Steam downloads still own the strip; mirror is idle-only by design.

## Verification
Confirm Settings → Screen Mirror shows the diagram, zone drag/resize updates the live LED preview, selecting Ambient → Screen mirror streams colors to WLED when idle, and a Steam download overrides mirror. Reconsider with a superseding ADR if multi-edge or 60 Hz full-frame sampling is required.
