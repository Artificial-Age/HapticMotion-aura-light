# HapticMotion Aura Light

Designed to work with **[WLED](https://kno.wled.ge/)**: connect your light to the app over **Wi‑Fi**. The app mirrors the **screen region** you select onto the strip. It can also connect to **Steam CEF** and use the light as a **download progress bar**.

## Features

- Connect WLED lights over Wi‑Fi (UDP realtime)
- Mirror a selectable screen region to each light
- Steam CEF download progress bar on a chosen light
- Multiple lights; one dedicated progress light
- Ambient fallbacks when idle (timeout, effect, palette, preset)
- Runs quietly in the system tray
- Optional “Run on Startup”

## Requirements

- Windows 10/11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (to build) or .NET 8 Desktop Runtime (to run a framework-dependent publish)
- Steam installed
- One or more [WLED](https://kno.wled.ge/) controllers on your LAN with **UDP realtime** enabled  
  (WLED → Config → Sync Interfaces → Receive UDP realtime)

## Build & run

```powershell
cd src
dotnet restore
dotnet run -c Release
```

Publish a single folder you can copy elsewhere:

```powershell
cd src
dotnet publish -c Release -o ..\publish
```

Then run `publish\HapticMotionAuraLight.exe` (or the single-file publish under `publish\win-x64\`).

## Setup

1. Put your WLED controller on Wi‑Fi and note its IP (enable **Receive UDP realtime** in WLED Sync settings)
2. Open the tray icon → **Settings…** and add the light
3. Select the screen region to mirror
4. Optionally pick a light for Steam CEF download progress and start a download to test

Config is stored at:

`%APPDATA%\HapticMotionAuraLight\config.json`

(Legacy `%APPDATA%\SteamFill\config.json` is migrated automatically on first launch.)

## Project layout

```
HapticMotionAuraLight.sln
src/HapticMotionAuraLight.csproj   WinForms tray app (.NET 8)
docs/                              Architecture notes & ADRs
LICENSE                            MIT
```

## License

[MIT](LICENSE) © 2026 HapticMotion
