# ADR-0004: Multi-Light List with Exclusive Progress IP

**Status:** Accepted
**Date:** 2026-07-19
**Related Change Card:** 2026-07-19 Multi-light connect + per-light mirror zones
**Affected Systems:** STEAMFILLSYSTEM, SCREENSAMPLERSYSTEM

## Context

SteamFill previously assumed a single WLED IP. Users with multiple strips need all lights to follow one global ambient/mirror mode, while Steam download progress should appear on only one chosen strip. During downloads, non-progress lights should keep mirroring.

## Decision

We chose a `Lights[]` list in config (IP, LED count, per-light mirror zone) plus a single `ProgressLightIp` selected from that list. Ambient mode remains global: mirror applies to every connected light (one zone per light when count > 1). Download progress UDP is sent only to `ProgressLightIp`; other lights continue screen mirror when that mode is active.

## Alternatives Considered

- **Per-light mode toggles (progress / mirror / ambient independently)** — Rejected for v1; more UI complexity than needed.
- **Fan-out progress to all lights** — Rejected; user wants Steam fill on one designated strip only.
- **Shared single zone for all lights** — Rejected; multiple strips need independent sample regions (e.g. left vs right edge).

## Consequences

**Positive:**
- Existing single-IP configs migrate into a one-element `Lights` list automatically.
- Mirror scales: N lights → N editable zones once 2+ lights exist.
- Download and mirror can run concurrently on different strips.

**Negative:**
- Settings UI is heavier (light list, progress picker, zone-for-light selector).
- Capture cost grows linearly with light count (one GDI sample per light per frame).

**Neutral but worth noting:**
- Legacy `WledIp` / `LedCount` / zone fields remain synced from the progress/first light for backward compatibility.

## Verification

Add a second light IP, enable screen mirror, set two different zones, pick a Steam progress light, confirm: idle mirrors both; download fills only the progress IP while the other keeps mirroring. Reconsider if per-light ambient modes become a real requirement.
