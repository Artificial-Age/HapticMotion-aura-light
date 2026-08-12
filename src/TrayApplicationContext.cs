using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace HapticMotionAuraLight
{
    public class TrayApplicationContext : ApplicationContext
    {
        private readonly NotifyIcon _trayIcon;
        private readonly ToolStripMenuItem _menuStatus;
        private readonly ToolStripMenuItem _menuRunOnStartup;
        private readonly AppConfig _config;
        private readonly WledUdpController _udpController;
        private readonly SteamDownloadTracker _downloadTracker = new();
        private readonly SynchronizationContext _syncContext;

        private HashSet<string> _steamAppsPaths;
        private FileSystemWatcher? _contentLogWatcher;
        private readonly List<FileSystemWatcher> _steamWatchers = new();
        private Thread? _monitorThread;
        private bool _isRunning = true;
        private bool _isTestingPattern = false;
        private volatile bool _logChanged;
        private DateTime _pulseCycleStart = DateTime.Now;
        private bool _ambientAppliedForIdle;
        private bool _downloadBrightnessSynced;
        private double _prevPulseExact = -1;
        private readonly ScreenSampler _screenSampler = new();
        private readonly Dictionary<string, byte[]> _screenRgbByIp = new(StringComparer.OrdinalIgnoreCase);

        private const string StartupRegistryKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string StartupValueName = "HapticMotionAuraLight";
        private const string LegacyStartupValueName = "SteamFillTray";

        public TrayApplicationContext()
        {
            _syncContext = SynchronizationContext.Current ?? new SynchronizationContext();
            _config = ConfigManager.Load();
            _udpController = new WledUdpController();
            _steamAppsPaths = SteamMonitor.GetSteamAppsPaths();

            var contextMenu = new ContextMenuStrip();

            _menuStatus = new ToolStripMenuItem("Status: Idle") { Enabled = false };
            var menuSettings = new ToolStripMenuItem("Settings...", null, MenuSettings_Click);
            _menuRunOnStartup = new ToolStripMenuItem("Run on Startup", null, MenuRunOnStartup_Click)
            {
                Checked = IsRegisteredForStartup()
            };
            var menuExit = new ToolStripMenuItem("Exit", null, MenuExit_Click);

            contextMenu.Items.Add(_menuStatus);
            contextMenu.Items.Add(new ToolStripSeparator());
            contextMenu.Items.Add(menuSettings);
            contextMenu.Items.Add(_menuRunOnStartup);
            contextMenu.Items.Add(new ToolStripSeparator());
            contextMenu.Items.Add(menuExit);

            _trayIcon = new NotifyIcon
            {
                Icon = CreateTrayIcon(),
                ContextMenuStrip = contextMenu,
                Text = "HapticMotionAuraLight - Idle",
                Visible = true
            };

            _trayIcon.DoubleClick += MenuSettings_Click;

            SetupContentLogWatcher();
            SetupSteamWatchers();
            StartMonitoring();
        }

        private void SetupContentLogWatcher()
        {
            _contentLogWatcher?.Dispose();
            _contentLogWatcher = null;

            string? logPath = SteamPathResolver.GetContentLogPath();
            if (logPath == null) return;

            try
            {
                string? directory = Path.GetDirectoryName(logPath);
                string fileName = Path.GetFileName(logPath);
                if (directory == null) return;

                _contentLogWatcher = new FileSystemWatcher(directory, fileName)
                {
                    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size,
                    EnableRaisingEvents = true
                };
                _contentLogWatcher.Changed += (_, _) => _logChanged = true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to watch content_log.txt: {ex.Message}");
            }
        }

        private const int MaxTrayTextLength = 127;

        private static string TruncateTrayText(string text)
        {
            if (text.Length <= MaxTrayTextLength)
            {
                return text;
            }

            return text.Substring(0, MaxTrayTextLength - 1) + "…";
        }

        private Icon CreateTrayIcon()
        {
            try
            {
                using (Bitmap bmp = new Bitmap(16, 16))
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Transparent);
                    g.FillRectangle(new SolidBrush(Color.FromArgb(40, 45, 55)), 1, 3, 14, 10);
                    g.DrawRectangle(new Pen(Color.FromArgb(80, 85, 95), 1), 1, 3, 14, 10);
                    g.FillRectangle(new SolidBrush(Color.FromArgb(20, 120, 255)), 3, 5, 8, 7);
                    g.FillRectangle(new SolidBrush(Color.FromArgb(180, 220, 255)), 11, 5, 2, 7);
                    return Icon.FromHandle(bmp.GetHicon());
                }
            }
            catch
            {
                return SystemIcons.Application;
            }
        }

        private void SetupSteamWatchers()
        {
            foreach (var watcher in _steamWatchers)
            {
                watcher.Dispose();
            }
            _steamWatchers.Clear();

            foreach (string root in _steamAppsPaths)
            {
                try
                {
                    string downloadingDir = Path.Combine(root, "downloading");
                    if (Directory.Exists(downloadingDir))
                    {
                        var dlWatcher = new FileSystemWatcher(downloadingDir)
                        {
                            IncludeSubdirectories = true,
                            NotifyFilter = NotifyFilters.DirectoryName | NotifyFilters.FileName | NotifyFilters.LastWrite,
                            EnableRaisingEvents = true
                        };
                        dlWatcher.Created += (_, _) => _logChanged = true;
                        dlWatcher.Deleted += (_, _) => _logChanged = true;
                        dlWatcher.Changed += (_, _) => _logChanged = true;
                        _steamWatchers.Add(dlWatcher);
                    }

                    if (Directory.Exists(root))
                    {
                        var manifestWatcher = new FileSystemWatcher(root, "appmanifest_*.acf")
                        {
                            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size,
                            EnableRaisingEvents = true
                        };
                        manifestWatcher.Changed += (_, _) => _logChanged = true;
                        _steamWatchers.Add(manifestWatcher);
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Failed to watch Steam folder {root}: {ex.Message}");
                }
            }
        }

        private void StartMonitoring()
        {
            _monitorThread = new Thread(MonitorLoop)
            {
                IsBackground = true,
                Name = "SteamDownloadMonitor"
            };
            _monitorThread.Start();
        }

        private void MonitorLoop()
        {
            DateTime lastConfigRefresh = DateTime.MinValue;
            DateTime lastSteamPollTime = DateTime.Now.AddSeconds(-5);
            DateTime lastLoopTime = DateTime.Now;
            double? currentProgress = null;

            while (_isRunning)
            {
                DateTime now = DateTime.Now;
                double deltaSeconds = (now - lastLoopTime).TotalSeconds;
                lastLoopTime = now;

                int sleepMs = 1000;

                try
                {
                    if ((now - lastConfigRefresh).TotalSeconds >= 60)
                    {
                        _steamAppsPaths = SteamMonitor.GetSteamAppsPaths();
                        SetupContentLogWatcher();
                        SetupSteamWatchers();
                        lastConfigRefresh = now;
                    }

                    if (!_isTestingPattern)
                    {
                        if ((now - lastSteamPollTime).TotalMilliseconds >= 250 || _logChanged)
                        {
                            _downloadTracker.Poll(_steamAppsPaths);
                            currentProgress = _downloadTracker.GetDisplayProgress(_steamAppsPaths, (now - lastSteamPollTime).TotalSeconds);
                            lastSteamPollTime = now;
                            _logChanged = false;
                        }

                        if (currentProgress is double pct)
                        {
                            pct = Math.Clamp(pct, 0, 1);
                            sleepMs = 33; // ~30 Hz update rate for smooth animation

                            WledLight? progressLight = _config.GetProgressLight();
                            if (progressLight != null)
                            {
                                if (!_downloadBrightnessSynced)
                                {
                                    TrySyncDownloadBrightness(progressLight.Ip);
                                    _downloadBrightnessSynced = true;
                                }

                                int ledCount = Math.Max(1, progressLight.LedCount);
                                double maxPulseLed = Math.Max(0.0, (pct * ledCount) - 3.0);
                                double speedLedsPerSecond = 18.0;
                                double travelDuration = maxPulseLed > 0 ? (maxPulseLed / speedLedsPerSecond) : 0.0;
                                double totalPeriod = Math.Max(5.0, travelDuration);

                                double elapsed = (DateTime.Now - _pulseCycleStart).TotalSeconds;
                                if (elapsed >= totalPeriod)
                                {
                                    _pulseCycleStart = DateTime.Now;
                                    _prevPulseExact = -1;
                                    elapsed = 0;
                                }

                                double pulseExact = -1;
                                double prevPulse = -1;
                                if (travelDuration > 0 && elapsed < travelDuration)
                                {
                                    double pulsePhase = elapsed / travelDuration;
                                    double eased = pulsePhase * pulsePhase * (3.0 - 2.0 * pulsePhase);
                                    pulseExact = eased * maxPulseLed;
                                    prevPulse = _prevPulseExact;
                                    _prevPulseExact = pulseExact;
                                }
                                else
                                {
                                    _prevPulseExact = -1;
                                }

                                _udpController.SendProgress(
                                    progressLight.Ip, ledCount, _config.TimeoutS, pct, _config,
                                    pulseExact, prevPulse);
                            }

                            // Non-progress lights keep mirroring while download owns the Steam strip.
                            if (_config.AmbientMode == AmbientModes.ScreenMirror)
                            {
                                TrySendScreenMirrorFrames(excludeIp: progressLight?.Ip);
                            }

                            string trayText = _downloadTracker.GetTrayTooltip(pct);
                            _syncContext.Post(_ =>
                            {
                                _menuStatus.Text = $"Status: Downloading ({pct:P1})";
                                _trayIcon.Text = TruncateTrayText(trayText);
                            }, null);
                            _ambientAppliedForIdle = false;
                        }
                        else
                        {
                            _pulseCycleStart = DateTime.Now;
                            _prevPulseExact = -1;
                            _downloadBrightnessSynced = false;

                            if (_config.AmbientMode == AmbientModes.ScreenMirror)
                            {
                                int hz = Math.Clamp(_config.ScreenMirrorHz, 5, 30);
                                sleepMs = Math.Max(33, 1000 / hz);
                                TrySendScreenMirrorFrames(excludeIp: null);
                                _ambientAppliedForIdle = false;

                                _syncContext.Post(_ =>
                                {
                                    _menuStatus.Text = "Status: Screen Mirror";
                                    _trayIcon.Text = TruncateTrayText("HapticMotionAuraLight - Screen Mirror");
                                }, null);
                            }
                            else
                            {
                                if (!_ambientAppliedForIdle)
                                {
                                    TryApplyAmbient();
                                    _ambientAppliedForIdle = true;
                                }

                                _syncContext.Post(_ =>
                                {
                                    _menuStatus.Text = "Status: Idle";
                                    _trayIcon.Text = TruncateTrayText("HapticMotionAuraLight - Idle");
                                }, null);
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Error in monitor loop: {ex.Message}");
                }

                int waited = 0;
                while (waited < sleepMs && _isRunning && !_logChanged)
                {
                    Thread.Sleep(10);
                    waited += 10;
                }

                if (_logChanged)
                {
                    _logChanged = false;
                    lastSteamPollTime = DateTime.Now.AddSeconds(-5); // Force immediate poll on next iteration
                }
            }
        }

        private void TrySendScreenMirrorFrames(string? excludeIp)
        {
            foreach (WledLight light in _config.ConnectedLights())
            {
                if (!string.IsNullOrWhiteSpace(excludeIp)
                    && string.Equals(light.Ip.Trim(), excludeIp.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                TrySendScreenMirrorFrame(light);
            }
        }

        private void TrySendScreenMirrorFrame(WledLight light)
        {
            if (string.IsNullOrWhiteSpace(light.Ip) || light.LedCount <= 0)
            {
                return;
            }

            string ipKey = light.Ip.Trim();
            int leds = light.LedCount;
            if (!_screenRgbByIp.TryGetValue(ipKey, out byte[]? rgb) || rgb.Length != leds * 3)
            {
                rgb = new byte[leds * 3];
                _screenRgbByIp[ipKey] = rgb;
            }

            if (_screenSampler.TrySampleLight(light, _config, rgb))
            {
                _udpController.SendRgbFrame(
                    ipKey,
                    leds,
                    _config.TimeoutS,
                    rgb,
                    _config.MaxBrightness);
            }
        }

        private void TryApplyAmbient()
        {
            if (_config.AmbientMode == AmbientModes.Timeout
                || _config.AmbientMode == AmbientModes.ScreenMirror)
            {
                return;
            }

            foreach (WledLight light in _config.ConnectedLights())
            {
                try
                {
                    _udpController.ApplyAmbientAsync(
                        light.Ip,
                        _config.AmbientMode,
                        _config.AmbientStyleId,
                        _config.MaxBrightness).GetAwaiter().GetResult();
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Failed to apply ambient to {light.Ip}: {ex.Message}");
                }
            }
        }

        private void TrySyncDownloadBrightness(string ip)
        {
            if (string.IsNullOrWhiteSpace(ip))
            {
                return;
            }

            try
            {
                _udpController.SetWledBrightnessAsync(ip, _config.MaxBrightness).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to sync download brightness: {ex.Message}");
            }
        }

        private void MenuSettings_Click(object? sender, EventArgs e)
        {
            _isTestingPattern = true;

            using (var form = new SettingsForm(_config, _udpController))
            {
                form.ShowDialog();
            }

            _isTestingPattern = false;
            _ambientAppliedForIdle = false;
            _downloadBrightnessSynced = false;
            _prevPulseExact = -1;
        }

        private void MenuRunOnStartup_Click(object? sender, EventArgs e)
        {
            bool isChecked = !_menuRunOnStartup.Checked;
            SetStartup(isChecked);
            _menuRunOnStartup.Checked = isChecked;
            _config.RunOnStartup = isChecked;
            ConfigManager.Save(_config);
        }

        private bool IsRegisteredForStartup()
        {
            try
            {
                using (RegistryKey? key = Registry.CurrentUser.OpenSubKey(StartupRegistryKey))
                {
                    if (key != null)
                    {
                        return key.GetValue(StartupValueName) != null
                            || key.GetValue(LegacyStartupValueName) != null;
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to read registry: {ex.Message}");
            }
            return false;
        }

        private void SetStartup(bool runOnStartup)
        {
            try
            {
                using (RegistryKey? key = Registry.CurrentUser.OpenSubKey(StartupRegistryKey, true))
                {
                    if (key != null)
                    {
                        if (runOnStartup)
                        {
                            string executablePath = Application.ExecutablePath;
                            key.SetValue(StartupValueName, $"\"{executablePath}\"");
                            key.DeleteValue(LegacyStartupValueName, false);
                        }
                        else
                        {
                            key.DeleteValue(StartupValueName, false);
                            key.DeleteValue(LegacyStartupValueName, false);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to configure startup registry: {ex.Message}", "Registry Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void MenuExit_Click(object? sender, EventArgs e)
        {
            _isRunning = false;
            _contentLogWatcher?.Dispose();
            foreach (var watcher in _steamWatchers)
            {
                watcher.Dispose();
            }
            _steamWatchers.Clear();
            _screenSampler.Dispose();
            _trayIcon.Visible = false;
            _udpController.Dispose();
            Application.Exit();
        }
    }
}
