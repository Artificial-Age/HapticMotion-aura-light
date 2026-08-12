using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace HapticMotionAuraLight
{
    public class SampleColor
    {
        public byte R { get; set; }
        public byte G { get; set; }
        public byte B { get; set; }

        public SampleColor()
        {
        }

        public SampleColor(byte r, byte g, byte b)
        {
            R = r;
            G = g;
            B = b;
        }
    }

    public class WledLight
    {
        public string Ip { get; set; } = "";
        public int LedCount { get; set; } = 35;
        /// <summary>Optional display label (defaults to IP in UI).</summary>
        public string Name { get; set; } = "";

        public int ScreenMonitorIndex { get; set; } = 0;
        public double ScreenZoneX { get; set; } = 0.0;
        public double ScreenZoneY { get; set; } = 0.85;
        public double ScreenZoneW { get; set; } = 1.0;
        public double ScreenZoneH { get; set; } = 0.15;
        public bool ScreenMirrorReverse { get; set; } = false;

        public string DisplayName =>
            string.IsNullOrWhiteSpace(Name) ? Ip : $"{Name} ({Ip})";
    }

    public class AppConfig
    {
        /// <summary>Connected WLED lights. Prefer this over legacy WledIp.</summary>
        public List<WledLight> Lights { get; set; } = new();

        /// <summary>IP of the single light that shows Steam download progress.</summary>
        public string ProgressLightIp { get; set; } = "";

        /// <summary>Legacy single-IP field — migrated into Lights on load; kept in sync for older tooling.</summary>
        public string WledIp { get; set; } = "192.168.1.50";
        public int LedCount { get; set; } = 35;
        public byte TimeoutS { get; set; } = 3;
        public byte FillR { get; set; } = 20;
        public byte FillG { get; set; } = 120;
        public byte FillB { get; set; } = 255;
        public byte HeadR { get; set; } = 180;
        public byte HeadG { get; set; } = 220;
        public byte HeadB { get; set; } = 255;
        public byte MaxBrightness { get; set; } = 255;
        /// <summary>0 = timeout, 1 = effect, 2 = palette, 3 = saved preset, 4 = screen mirror.</summary>
        public int AmbientMode { get; set; } = 0;
        /// <summary>Effect, palette, or preset ID depending on AmbientMode.</summary>
        public int AmbientStyleId { get; set; } = 0;
        /// <summary>Deprecated — palette is now its own AmbientMode.</summary>
        public int AmbientPaletteId { get; set; } = 0;
        /// <summary>Legacy field — migrated to AmbientMode/AmbientStyleId on load.</summary>
        public int AmbientPresetId { get; set; } = -1;
        public bool RunOnStartup { get; set; } = false;

        /// <summary>Legacy zone fields — migrated into first light; kept in sync with progress/first light.</summary>
        public int ScreenMonitorIndex { get; set; } = 0;
        public double ScreenZoneX { get; set; } = 0.0;
        public double ScreenZoneY { get; set; } = 0.85;
        public double ScreenZoneW { get; set; } = 1.0;
        public double ScreenZoneH { get; set; } = 0.15;
        /// <summary>Screen-mirror update rate while idle (5–30). Shared by all lights.</summary>
        public int ScreenMirrorHz { get; set; } = 20;
        /// <summary>Saturation multiplier for mirrored colors (shared).</summary>
        public double ScreenMirrorSaturation { get; set; } = 1.6;
        public double ScreenMirrorGainR { get; set; } = 1.05;
        public double ScreenMirrorGainG { get; set; } = 1.0;
        public double ScreenMirrorGainB { get; set; } = 0.75;
        /// <summary>Legacy reverse flag — migrated into first light.</summary>
        public bool ScreenMirrorReverse { get; set; } = false;

        /// <summary>When true, LEDs only show colors close to SamplePalette; others go black.</summary>
        public bool SampleOrNothingEnabled { get; set; } = false;
        /// <summary>Max RGB Euclidean distance to accept a live color as matching the sample palette.</summary>
        public int SampleOrNothingTolerance { get; set; } = 48;
        /// <summary>Allowed colors captured from the mirror zone (Sample or nothing).</summary>
        public List<SampleColor> SamplePalette { get; set; } = new();

        public IEnumerable<WledLight> ConnectedLights() =>
            Lights.Where(l => !string.IsNullOrWhiteSpace(l.Ip));

        public WledLight? FindLightByIp(string? ip)
        {
            if (string.IsNullOrWhiteSpace(ip))
            {
                return null;
            }

            string target = ip.Trim();
            return Lights.FirstOrDefault(l =>
                string.Equals(l.Ip?.Trim(), target, StringComparison.OrdinalIgnoreCase));
        }

        public WledLight? GetProgressLight()
        {
            var connected = ConnectedLights().ToList();
            if (connected.Count == 0)
            {
                return null;
            }

            WledLight? match = FindLightByIp(ProgressLightIp);
            return match ?? connected[0];
        }

        /// <summary>Apply sensible default zone for a newly added mirror light (index among lights).</summary>
        public static void ApplyDefaultMirrorZone(WledLight light, int lightIndex)
        {
            if (lightIndex <= 0)
            {
                light.ScreenMonitorIndex = 0;
                light.ScreenZoneX = 0.0;
                light.ScreenZoneY = 0.85;
                light.ScreenZoneW = 1.0;
                light.ScreenZoneH = 0.15;
                light.ScreenMirrorReverse = false;
                return;
            }

            // Alternate left / right edge bands for additional lights.
            bool leftEdge = lightIndex % 2 == 1;
            light.ScreenMonitorIndex = 0;
            light.ScreenZoneX = leftEdge ? 0.0 : 0.92;
            light.ScreenZoneY = 0.0;
            light.ScreenZoneW = 0.08;
            light.ScreenZoneH = 1.0;
            light.ScreenMirrorReverse = !leftEdge;
        }

        public void SyncLegacyFieldsFromLights()
        {
            WledLight? primary = GetProgressLight() ?? ConnectedLights().FirstOrDefault();
            if (primary == null)
            {
                return;
            }

            WledIp = primary.Ip.Trim();
            LedCount = primary.LedCount;
            ScreenMonitorIndex = primary.ScreenMonitorIndex;
            ScreenZoneX = primary.ScreenZoneX;
            ScreenZoneY = primary.ScreenZoneY;
            ScreenZoneW = primary.ScreenZoneW;
            ScreenZoneH = primary.ScreenZoneH;
            ScreenMirrorReverse = primary.ScreenMirrorReverse;

            if (string.IsNullOrWhiteSpace(ProgressLightIp))
            {
                ProgressLightIp = primary.Ip.Trim();
            }
        }
    }

    public static class ConfigManager
    {
        private static readonly string ConfigDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "HapticMotionAuraLight"
        );
        private static readonly string ConfigPath = Path.Combine(ConfigDir, "config.json");
        private static readonly string LegacyConfigPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "SteamFill",
            "config.json"
        );

        public static AppConfig Load()
        {
            try
            {
                string? pathToLoad = File.Exists(ConfigPath)
                    ? ConfigPath
                    : (File.Exists(LegacyConfigPath) ? LegacyConfigPath : null);

                if (pathToLoad != null)
                {
                    string json = File.ReadAllText(pathToLoad);
                    var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                    var config = JsonSerializer.Deserialize<AppConfig>(json, options);
                    if (config != null)
                    {
                        MigrateAmbientConfig(config);
                        MigrateLightsConfig(config);
                        if (pathToLoad == LegacyConfigPath)
                            Save(config);
                        return config;
                    }
                }
            }
            catch (Exception ex)
            {
                System.Windows.Forms.MessageBox.Show(
                    $"Failed to load configuration from {ConfigPath}.\nError: {ex.Message}\nReverting to defaults.",
                    "Configuration Error",
                    System.Windows.Forms.MessageBoxButtons.OK,
                    System.Windows.Forms.MessageBoxIcon.Warning
                );
            }

            var defaults = new AppConfig();
            MigrateLightsConfig(defaults);
            return defaults;
        }

        private static void MigrateAmbientConfig(AppConfig config)
        {
            if (config.AmbientPresetId >= 1 && config.AmbientMode == 0 && config.AmbientStyleId == 0)
            {
                config.AmbientMode = AmbientModes.Preset;
                config.AmbientStyleId = config.AmbientPresetId;
            }
            else if (config.AmbientMode == 2 && config.AmbientStyleId >= 1)
            {
                // Old builds used mode 2 for saved presets before palette mode existed.
                config.AmbientMode = AmbientModes.Preset;
            }
            else if (config.AmbientMode == 2 && config.AmbientPaletteId > 0 && config.AmbientStyleId == 0)
            {
                config.AmbientMode = AmbientModes.Palette;
                config.AmbientStyleId = config.AmbientPaletteId;
            }
        }

        private static void MigrateLightsConfig(AppConfig config)
        {
            config.Lights ??= new List<WledLight>();

            if (config.Lights.Count == 0 && !string.IsNullOrWhiteSpace(config.WledIp))
            {
                config.Lights.Add(new WledLight
                {
                    Ip = config.WledIp.Trim(),
                    LedCount = config.LedCount > 0 ? config.LedCount : 35,
                    ScreenMonitorIndex = config.ScreenMonitorIndex,
                    ScreenZoneX = config.ScreenZoneX,
                    ScreenZoneY = config.ScreenZoneY,
                    ScreenZoneW = config.ScreenZoneW,
                    ScreenZoneH = config.ScreenZoneH,
                    ScreenMirrorReverse = config.ScreenMirrorReverse
                });
            }

            foreach (WledLight light in config.Lights)
            {
                if (light.LedCount < 1)
                {
                    light.LedCount = 35;
                }

                if (!string.IsNullOrWhiteSpace(light.Ip))
                {
                    light.Ip = light.Ip.Trim();
                }
            }

            if (string.IsNullOrWhiteSpace(config.ProgressLightIp))
            {
                WledLight? first = config.ConnectedLights().FirstOrDefault();
                if (first != null)
                {
                    config.ProgressLightIp = first.Ip;
                }
            }
            else if (config.FindLightByIp(config.ProgressLightIp) == null)
            {
                WledLight? first = config.ConnectedLights().FirstOrDefault();
                config.ProgressLightIp = first?.Ip ?? "";
            }

            config.SamplePalette ??= new List<SampleColor>();
            config.SampleOrNothingTolerance = Math.Clamp(config.SampleOrNothingTolerance, 1, 180);

            config.SyncLegacyFieldsFromLights();
        }

        public static void Save(AppConfig config)
        {
            try
            {
                if (!Directory.Exists(ConfigDir))
                {
                    Directory.CreateDirectory(ConfigDir);
                }

                config.SyncLegacyFieldsFromLights();

                var options = new JsonSerializerOptions { WriteIndented = true };
                string json = JsonSerializer.Serialize(config, options);
                File.WriteAllText(ConfigPath, json);
            }
            catch (Exception ex)
            {
                System.Windows.Forms.MessageBox.Show(
                    $"Failed to save configuration to {ConfigPath}.\nError: {ex.Message}",
                    "Configuration Save Error",
                    System.Windows.Forms.MessageBoxButtons.OK,
                    System.Windows.Forms.MessageBoxIcon.Error
                );
            }
        }
    }
}
