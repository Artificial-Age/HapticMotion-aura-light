using System;
using System.IO;
using Microsoft.Win32;

namespace HapticMotionAuraLight
{
    public static class SteamPathResolver
    {
        public static string? GetSteamInstallPath()
        {
            try
            {
                if (OperatingSystem.IsWindows())
                {
                    using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
                    string? steamPath = key?.GetValue("SteamPath") as string;
                    if (!string.IsNullOrWhiteSpace(steamPath))
                    {
                        return steamPath.Replace('/', '\\');
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to read Steam path: {ex.Message}");
            }

            const string defaultPath = @"C:\Program Files (x86)\Steam";
            return Directory.Exists(defaultPath) ? defaultPath : null;
        }

        public static string? GetContentLogPath()
        {
            string? steamPath = GetSteamInstallPath();
            if (steamPath == null) return null;

            string logPath = Path.Combine(steamPath, "logs", "content_log.txt");
            return File.Exists(logPath) ? logPath : null;
        }
    }
}
