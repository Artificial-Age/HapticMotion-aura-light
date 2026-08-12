ACTIVE CONCERNS (as of 2026-08-02):
 1. Multi-light GDI capture cost — STATUS: watching (2+ lights sample separate zones each frame; watch CPU if Hz is high)
 2. Ambient style IDs across devices — STATUS: watching (same AmbientStyleId applied to all lights; presets may differ per controller)
 3. WLED UDP Packet Flooding — STATUS: watching (Verify that update rate is gentle on the ESP32 and doesn't cause lag)
 4. Locked ACF Files — STATUS: watching (Ensure that when Steam writes/locks an ACF file, our parser catches the IOException and retries gracefully)
 5. Steam UI DOM Changes — STATUS: watching (If Valve updates Steam's UI, the progress bar selector could break, falling back to ACF)

RESOLVED THIS SESSION:
 ✓ Initial planning — resolved by drafting architecture and documentation
 ✓ Config Persistence and Ghost Processes — resolved by implementing case-insensitive deserialization and enforcing a system-wide Mutex execution lock in Program.cs.
 ✓ CEF WebSocket Progress Tracking — resolved by implementing robust hybrid tracking with automatic ACF/Interpolator fallback and cooldown.
 ✓ Single-device limit — resolved by ADR-0004 multi-light list + exclusive progress IP
 ✓ Per-light zone overwrite on Zone for light switch — resolved by persisting to previous light index before load
