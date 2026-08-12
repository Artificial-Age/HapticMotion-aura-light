using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace HapticMotionAuraLight
{
    /// <summary>
    /// Tails content_log.txt for checkpoint lines (start/resume) and download rate (Mbps).
    /// Note: Steam only writes "update started" progress on start/resume, not continuously.
    /// </summary>
    public sealed class SteamContentLogMonitor
    {
        private static readonly Regex UpdateStartedRegex = new(
            @"AppID\s+(\d+)\s+update started\s*:\s*download\s+(\d+)/(\d+).*?stage\s+(\d+)/(\d+)",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex SuspendedRegex = new(
            @"AppID\s+(\d+)\s+(?:update canceled\s*:[^(\n]*\(Suspended\)|state changed\s*:.*\(Suspended\))",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex FinishedRegex = new(
            @"AppID\s+(\d+)\s+finished update",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex CanceledRegex = new(
            @"AppID\s+(\d+)\s+update canceled",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex DownloadRateRegex = new(
            @"Current download rate:\s+([\d.]+)\s+Mbps",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private readonly object _lock = new();
        private readonly Dictionary<int, AppDownloadState> _apps = new();

        private string? _logPath;
        private long _filePosition;
        private bool _bootstrapped;
        private double _lastDownloadRateMbps;

        private sealed class AppDownloadState
        {
            public long DownloadDone;
            public long DownloadTotal;
            public long StageDone;
            public long StageTotal;
            public bool Active;
            public bool Suspended;
        }

        public bool IsAvailable
        {
            get
            {
                EnsureLogPath();
                return _logPath != null;
            }
        }

        public void Poll()
        {
            EnsureLogPath();
            if (_logPath == null) return;

            lock (_lock)
            {
                if (!_bootstrapped)
                {
                    BootstrapFromTail();
                }

                TailNewLines();
            }
        }

        public double GetLastDownloadRateMbps()
        {
            lock (_lock)
            {
                return _lastDownloadRateMbps;
            }
        }

        public HashSet<int> GetActiveUnsuspendedAppIds()
        {
            lock (_lock)
            {
                var ids = new HashSet<int>();
                foreach (var (appId, state) in _apps)
                {
                    if (!state.Active || state.Suspended) continue;
                    long work = state.DownloadTotal + state.StageTotal;
                    long done = state.DownloadDone + state.StageDone;
                    if (work > 0 && done < work)
                    {
                        ids.Add(appId);
                    }
                }
                return ids;
            }
        }

        public (long DoneBytes, long WorkBytes) GetActiveUnsuspendedProgress()
        {
            lock (_lock)
            {
                long totalDone = 0;
                long totalWork = 0;

                foreach (var state in _apps.Values)
                {
                    if (!state.Active || state.Suspended) continue;

                    long work = state.DownloadTotal + state.StageTotal;
                    long done = state.DownloadDone + state.StageDone;
                    if (work <= 0 || done >= work) continue;

                    totalDone += done;
                    totalWork += work;
                }

                return (totalDone, totalWork);
            }
        }

        public HashSet<int> GetSuspendedAppIds()
        {
            lock (_lock)
            {
                var ids = new HashSet<int>();
                foreach (var (appId, state) in _apps)
                {
                    if (state.Active && state.Suspended)
                    {
                        ids.Add(appId);
                    }
                }
                return ids;
            }
        }

        public bool HasActiveUnsuspendedDownload()
        {
            lock (_lock)
            {
                foreach (var state in _apps.Values)
                {
                    if (state.Active && !state.Suspended)
                    {
                        double work = state.DownloadTotal + state.StageTotal;
                        double done = state.DownloadDone + state.StageDone;
                        if (work > 0 && done < work)
                        {
                            return true;
                        }
                    }
                }
                return false;
            }
        }

        public string GetDebugStatus()
        {
            lock (_lock)
            {
                if (_apps.Count == 0) return $"rate {_lastDownloadRateMbps:F0}Mbps";

                var parts = new List<string>();
                foreach (var (appId, state) in _apps)
                {
                    if (!state.Active) continue;
                    double work = state.DownloadTotal + state.StageTotal;
                    if (work <= 0) continue;
                    double done = state.DownloadDone + state.StageDone;
                    if (done >= work) continue;
                    string tag = state.Suspended ? "paused" : "active";
                    parts.Add($"{appId}:{done / work:P0} ({tag})");
                }

                string apps = parts.Count > 0 ? string.Join(", ", parts) : "acf";
                return $"{apps} @ {_lastDownloadRateMbps:F0}Mbps";
            }
        }

        private void EnsureLogPath()
        {
            _logPath = SteamPathResolver.GetContentLogPath();
        }

        private void BootstrapFromTail()
        {
            if (_logPath == null) return;

            try
            {
                var info = new FileInfo(_logPath);
                const int tailBytes = 1024 * 1024;
                long start = Math.Max(0, info.Length - tailBytes);

                using var fs = new FileStream(_logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                fs.Seek(start, SeekOrigin.Begin);
                using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);

                string? line;
                while ((line = reader.ReadLine()) != null)
                {
                    ProcessLine(line);
                }

                _filePosition = fs.Position;
                _bootstrapped = true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"content_log bootstrap failed: {ex.Message}");
            }
        }

        private void TailNewLines()
        {
            if (_logPath == null) return;

            try
            {
                var info = new FileInfo(_logPath);

                if (info.Length < _filePosition)
                {
                    _apps.Clear();
                    _filePosition = 0;
                    _bootstrapped = false;
                    BootstrapFromTail();
                    return;
                }

                if (info.Length == _filePosition) return;

                using var fs = new FileStream(_logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                fs.Seek(_filePosition, SeekOrigin.Begin);
                using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);

                string? line;
                while ((line = reader.ReadLine()) != null)
                {
                    ProcessLine(line);
                }

                _filePosition = fs.Position;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"content_log tail failed: {ex.Message}");
            }
        }

        private void ProcessLine(string line)
        {
            Match rateMatch = DownloadRateRegex.Match(line);
            if (rateMatch.Success && double.TryParse(rateMatch.Groups[1].Value, out double mbps))
            {
                _lastDownloadRateMbps = mbps;
            }

            Match suspended = SuspendedRegex.Match(line);
            if (suspended.Success && int.TryParse(suspended.Groups[1].Value, out int suspendedAppId))
            {
                if (_apps.TryGetValue(suspendedAppId, out AppDownloadState? suspendedState))
                {
                    suspendedState.Suspended = true;
                }
                else
                {
                    _apps[suspendedAppId] = new AppDownloadState { Active = true, Suspended = true };
                }

                _lastDownloadRateMbps = 0;
                return;
            }

            Match finished = FinishedRegex.Match(line);
            if (finished.Success && int.TryParse(finished.Groups[1].Value, out int finishedAppId))
            {
                _apps.Remove(finishedAppId);
                return;
            }

            Match canceled = CanceledRegex.Match(line);
            if (canceled.Success && int.TryParse(canceled.Groups[1].Value, out int canceledAppId))
            {
                if (line.Contains("(Suspended)", StringComparison.Ordinal)) return;
                _apps.Remove(canceledAppId);
                return;
            }

            Match update = UpdateStartedRegex.Match(line);
            if (!update.Success) return;

            if (!int.TryParse(update.Groups[1].Value, out int appId)) return;

            long dlDone = long.Parse(update.Groups[2].Value);
            long dlTotal = long.Parse(update.Groups[3].Value);
            long stDone = long.Parse(update.Groups[4].Value);
            long stTotal = long.Parse(update.Groups[5].Value);

            if (!_apps.TryGetValue(appId, out AppDownloadState? state))
            {
                state = new AppDownloadState();
                _apps[appId] = state;
            }

            state.DownloadDone = dlDone;
            state.DownloadTotal = dlTotal;
            state.StageDone = stDone;
            state.StageTotal = stTotal;
            state.Active = true;
            state.Suspended = false;
        }
    }
}
