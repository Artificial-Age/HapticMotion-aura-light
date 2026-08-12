using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace HapticMotionAuraLight
{
    public static class SteamMonitor
    {
        private static readonly Regex DlRegex = new Regex("\"BytesDownloaded\"\\s+\"(\\d+)\"", RegexOptions.Compiled);
        private static readonly Regex TotRegex = new Regex("\"BytesToDownload\"\\s+\"(\\d+)\"", RegexOptions.Compiled);
        private static readonly Regex StagedRegex = new Regex("\"BytesStaged\"\\s+\"(\\d+)\"", RegexOptions.Compiled);
        private static readonly Regex ToStageRegex = new Regex("\"BytesToStage\"\\s+\"(\\d+)\"", RegexOptions.Compiled);
        private static readonly Regex StateRegex = new Regex("\"StateFlags\"\\s+\"(\\d+)\"", RegexOptions.Compiled);
        private static readonly Regex AppIdRegex = new Regex(@"appmanifest_(\d+)\.acf$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public static HashSet<string> GetSteamAppsPaths()
        {
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            string? steamInstallPath = SteamPathResolver.GetSteamInstallPath();
            var defaultRoots = new List<string>();

            if (OperatingSystem.IsWindows())
            {
                if (!string.IsNullOrEmpty(steamInstallPath))
                {
                    defaultRoots.Add(Path.Combine(steamInstallPath, "steamapps"));
                }
                defaultRoots.Add(@"C:\Program Files (x86)\Steam\steamapps");
            }
            else
            {
                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                defaultRoots.Add(Path.Combine(home, ".steam/steam/steamapps"));
                defaultRoots.Add(Path.Combine(home, ".local/share/Steam/steamapps"));
            }

            foreach (var root in defaultRoots)
            {
                if (Directory.Exists(root))
                {
                    paths.Add(root);
                }
            }

            foreach (var defaultRoot in defaultRoots)
            {
                string libraryFoldersVdf = Path.Combine(defaultRoot, "libraryfolders.vdf");
                if (!File.Exists(libraryFoldersVdf)) continue;

                try
                {
                    string content = File.ReadAllText(libraryFoldersVdf);
                    var matches = Regex.Matches(content, "\"path\"\\s+\"([^\"]+)\"");
                    foreach (Match m in matches)
                    {
                        if (m.Groups.Count <= 1) continue;

                        string cleanPath = m.Groups[1].Value.Replace(@"\\", @"\");
                        string secondarySteamApps = Path.Combine(cleanPath, "steamapps");
                        if (Directory.Exists(secondarySteamApps))
                        {
                            paths.Add(secondarySteamApps);
                        }
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Failed to parse libraryfolders.vdf: {ex.Message}");
                }
            }

            return paths;
        }

        /// <summary>
        /// App IDs with an active download folder or registry Updating flag.
        /// </summary>
        public static HashSet<int> GetActiveDownloadAppIds(HashSet<string> steamAppsPaths)
        {
            var ids = new HashSet<int>();

            if (OperatingSystem.IsWindows())
            {
                try
                {
                    using var appsKey = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam\Apps");
                    if (appsKey != null)
                    {
                        foreach (string subName in appsKey.GetSubKeyNames())
                        {
                            using var appKey = appsKey.OpenSubKey(subName);
                            if (appKey?.GetValue("Updating") is int updating && updating == 1)
                            {
                                if (int.TryParse(subName, out int appId))
                                {
                                    ids.Add(appId);
                                }
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Registry scan failed: {ex.Message}");
                }
            }

            foreach (string root in steamAppsPaths)
            {
                string downloadingDir = Path.Combine(root, "downloading");
                if (!Directory.Exists(downloadingDir)) continue;

                try
                {
                    foreach (string dir in Directory.EnumerateDirectories(downloadingDir))
                    {
                        string name = Path.GetFileName(dir);
                        if (int.TryParse(name, out int appId))
                        {
                            ids.Add(appId);
                        }
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Downloading folder scan failed: {ex.Message}");
                }
            }

            return ids;
        }

        // Official EAppState bits (Open Steamworks / steamlocate)
        private const uint StateUpdateRunning = 0x100;      // 256
        private const uint StateUpdatePaused = 0x200;       // 512
        private const uint StateUpdateStarted = 0x400;      // 1024
        private const uint StateDownloading = 0x100000;     // 1048576
        private const uint StateStaging = 0x200000;         // 2097152

        /// <summary>
        /// Scans all ACF manifests for in-progress downloads. ACF is the sole source of truth
        /// for whether a download is active — registry and content_log are not used here.
        /// </summary>
        public static (double? Progress, long DoneBytes, long WorkBytes, int ActiveAppCount) GetActiveProgress(
            HashSet<string> steamAppsPaths)
        {
            long totalDone = 0;
            long totalWork = 0;
            int activeApps = 0;

            foreach (string root in steamAppsPaths)
            {
                if (!Directory.Exists(root)) continue;

                foreach (string manifestPath in Directory.EnumerateFiles(root, "appmanifest_*.acf"))
                {
                    try
                    {
                        string content;
                        using (var fs = new FileStream(manifestPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                        using (var reader = new StreamReader(fs))
                        {
                            content = reader.ReadToEnd();
                        }

                        if (!IsActivelyDownloading(content))
                        {
                            continue;
                        }

                        if (!TryParseManifest(content, out long done, out long work))
                        {
                            continue;
                        }

                        if (work <= 0 || done >= work) continue;

                        totalDone += done;
                        totalWork += work;
                        activeApps++;
                    }
                    catch (IOException)
                    {
                        // Steam is writing; skip this tick.
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"Error reading {manifestPath}: {ex.Message}");
                    }
                }
            }

            if (activeApps > 0 && totalWork > 0)
            {
                return ((double)totalDone / totalWork, totalDone, totalWork, activeApps);
            }

            return (null, 0, 0, 0);
        }

        private static bool IsActivelyDownloading(string content)
        {
            if (StateRegex.Match(content) is not { Success: true } match)
            {
                return true;
            }

            if (!uint.TryParse(match.Groups[1].Value, out uint flags))
            {
                return true;
            }

            if ((flags & StateUpdatePaused) != 0)
            {
                return false;
            }

            // Modern Steam often leaves only UpdateStarted set during live transfers
            // (UpdateRunning / Downloading bits are frequently missing from the ACF).
            return (flags & (StateUpdateRunning | StateDownloading | StateStaging | StateUpdateStarted)) != 0;
        }

        private static bool TryParseManifest(string content, out long done, out long work)
        {
            done = 0;
            work = 0;

            double bytesDownloaded = 0;
            double bytesToDownload = 0;
            double bytesStaged = 0;
            double bytesToStage = 0;

            if (DlRegex.Match(content) is { Success: true } md)
            {
                double.TryParse(md.Groups[1].Value, out bytesDownloaded);
            }

            if (TotRegex.Match(content) is { Success: true } mt)
            {
                double.TryParse(mt.Groups[1].Value, out bytesToDownload);
            }

            if (StagedRegex.Match(content) is { Success: true } ms)
            {
                double.TryParse(ms.Groups[1].Value, out bytesStaged);
            }

            if (ToStageRegex.Match(content) is { Success: true } mts)
            {
                double.TryParse(mts.Groups[1].Value, out bytesToStage);
            }

            if (bytesToStage > 0 && bytesToDownload > 0)
            {
                done = (long)(bytesDownloaded + bytesStaged);
                work = (long)(bytesToDownload + bytesToStage);
                return work > 0;
            }

            if (bytesToDownload > 0)
            {
                done = (long)bytesDownloaded;
                work = (long)bytesToDownload;
                return true;
            }

            if (bytesToStage > 0)
            {
                done = (long)bytesStaged;
                work = (long)bytesToStage;
                return true;
            }

            return false;
        }
    }
}
