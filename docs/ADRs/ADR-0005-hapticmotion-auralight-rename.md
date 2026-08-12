# ADR-0005: Product Identity Rename to HapticMotionAuraLight

**Status:** Accepted
**Date:** 2026-08-12
**Related Change Card:** 2026-08-12 - Rename product identity to HapticMotionAuraLight
**Affected Systems:** STEAMFILLSYSTEM, SCREENSAMPLERSYSTEM

## Context

The project shipped publicly as **HapticMotion Aura Light** under MIT, but the solution, assembly, namespaces, tray strings, mutex, startup registry value, and AppData folder still used the internal **SteamFill / SteamFillTray** names. That split confused releases, docs, and support paths.

## Decision

We chose to unify the product identity on **HapticMotionAuraLight** for the solution, project, assembly/exe, C# namespace, mutex, Run-at-startup registry value, and `%APPDATA%` config/log directory. Legacy `%APPDATA%\SteamFill\config.json` and the old `SteamFillTray` startup value are migrated or cleaned up on use so existing installs keep settings.

## Alternatives Considered

- **Keep SteamFillTray internals, brand only in README/release** — Rejected; dual names make builds, support, and GitHub releases harder to reason about.
- **Shorten identity to AuraLight / HapticMotion only** — Rejected; the chosen public product name is HapticMotion Aura Light / HapticMotionAuraLight.
- **Status quo / do nothing** — Rejected; open-source release already used the new name on the exe and repo.

## Consequences

**Positive:**
- One name from source → exe → AppData → tray UI
- Self-contained releases match the GitHub product name

**Negative:**
- Existing docs/ADRs still mention “SteamFill” historically; system doc filename `STEAMFILLSYSTEM.md` remains until a later doc-only pass
- Users with both old and new builds briefly could run two instances until the old process exits (mutex name changed)

**Neutral but worth noting:**
- Class names like `SteamDownloadTracker` stay Steam-domain names because they describe Steam integration, not the product brand

## Verification

Build produces `HapticMotionAuraLight.exe`. Fresh launch writes config under `%APPDATA%\HapticMotionAuraLight\`. Launch with a legacy SteamFill config migrates it. Reconsider if a shorter tray tooltip brand is needed for the 63-character NotifyIcon limit under heavy download status text.
