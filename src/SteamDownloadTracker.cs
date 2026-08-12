using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace HapticMotionAuraLight
{
    /// <summary>
    /// Progress sources (priority):
    /// 1. Steam CEF UI (live % / GB progress when -cef-enable-debugging is on)
    /// 2. ACF byte counters + content_log Mbps interpolation
    ///
    /// Steam often leaves StateFlags at UpdateStarted (1024) during active transfers
    /// without setting UpdateRunning — ACF detection must accept that.
    /// </summary>
    public sealed class SteamDownloadTracker
    {
        private const string CefJsonUrl = "http://127.0.0.1:8080/json";

        private readonly SteamContentLogMonitor _contentLog = new();
        private readonly ProgressInterpolator _interpolator = new();
        private int _activeAppCount;

        private readonly HttpClient _cefHttpClient = new() { Timeout = TimeSpan.FromMilliseconds(400) };
        private string? _cachedWsUrl;
        private bool _isCefActive;
        private DateTime _nextCefQueryTime = DateTime.MinValue;

        public void Poll(HashSet<string> steamAppsPaths)
        {
            _contentLog.Poll();
        }

        public double? GetDisplayProgress(HashSet<string> steamAppsPaths, double deltaSeconds)
        {
            // CEF first — do not gate on ACF (Steam often omits UpdateRunning in manifests).
            if (DateTime.Now >= _nextCefQueryTime)
            {
                try
                {
                    var (cefHandled, cefProgress) = QueryCefProgressAsync(CancellationToken.None).GetAwaiter().GetResult();
                    if (cefHandled)
                    {
                        if (cefProgress is double cefPct)
                        {
                            _interpolator.Reset();
                            _activeAppCount = Math.Max(_activeAppCount, 1);
                            return cefPct;
                        }

                        // CEF says paused — only force idle when download rate is also quiet.
                        // Steam UI can briefly say Paused while transfers continue.
                        if (_contentLog.GetLastDownloadRateMbps() < 1.0)
                        {
                            _interpolator.Reset();
                            _isCefActive = false;
                            _activeAppCount = 0;
                            return null;
                        }
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Error querying CEF progress: {ex.Message}");
                    _isCefActive = false;
                    _nextCefQueryTime = DateTime.Now.AddSeconds(5);
                }
            }

            var (_, acfDone, acfWork, activeApps) = SteamMonitor.GetActiveProgress(steamAppsPaths);
            _activeAppCount = activeApps;

            if (acfWork <= 0 || acfDone >= acfWork || activeApps <= 0)
            {
                _interpolator.Reset();
                _isCefActive = false;
                return null;
            }

            _isCefActive = false;
            bool extrapolate = _contentLog.GetLastDownloadRateMbps() > 0;
            _interpolator.SetDownloadRateMbps(extrapolate ? _contentLog.GetLastDownloadRateMbps() : 0);
            return _interpolator.TickWithBytes(acfDone, acfWork, deltaSeconds, extrapolate);
        }

        /// <summary>
        /// handled=true means CEF answered (progress or paused/idle).
        /// handled=false means CEF unavailable — caller should use ACF.
        /// </summary>
        private async Task<(bool Handled, double? Progress)> QueryCefProgressAsync(CancellationToken cancellationToken)
        {
            try
            {
                if (string.IsNullOrEmpty(_cachedWsUrl))
                {
                    _cachedWsUrl = await ResolveVisualTargetWsUrlAsync(cancellationToken);
                }

                if (string.IsNullOrEmpty(_cachedWsUrl))
                {
                    _nextCefQueryTime = DateTime.Now.AddSeconds(5);
                    return (false, null);
                }

                using var ws = new ClientWebSocket();
                using var ctsConnect = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                ctsConnect.CancelAfter(400);
                await ws.ConnectAsync(new Uri(_cachedWsUrl), ctsConnect.Token);

                var payload = new
                {
                    id = 1,
                    method = "Runtime.evaluate",
                    @params = new
                    {
                        expression = BuildProgressExpression(),
                        returnByValue = true
                    }
                };

                string requestJson = JsonSerializer.Serialize(payload);
                byte[] bytesToSend = Encoding.UTF8.GetBytes(requestJson);

                using var ctsSend = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                ctsSend.CancelAfter(300);
                await ws.SendAsync(new ArraySegment<byte>(bytesToSend), WebSocketMessageType.Text, true, ctsSend.Token);

                byte[] buffer = new byte[16384];
                using var ctsReceive = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                ctsReceive.CancelAfter(300);
                
                var result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ctsReceive.Token);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    throw new WebSocketException("WebSocket closed by host");
                }

                string responseJson = Encoding.UTF8.GetString(buffer, 0, result.Count);
                using var responseDoc = JsonDocument.Parse(responseJson);

                if (responseDoc.RootElement.TryGetProperty("result", out var resultObj) &&
                    resultObj.TryGetProperty("result", out var innerResult) &&
                    innerResult.TryGetProperty("value", out var valueProp))
                {
                    double val = valueProp.ValueKind == JsonValueKind.Number ? valueProp.GetDouble() : -1.0;
                    
                    try
                    {
                        string logDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HapticMotionAuraLight");
                        Directory.CreateDirectory(logDir);
                        File.AppendAllText(Path.Combine(logDir, "cef_log.txt"), $"[{DateTime.Now:HH:mm:ss}] CEF query returned: {val} (isCefActive={_isCefActive})\n");
                    }
                    catch { }

                    if (val >= 0.0)
                    {
                        _isCefActive = true;
                        return (true, Math.Clamp(val / 100.0, 0.0, 1.0));
                    }

                    if (val < -1.5)
                    {
                        // Explicitly paused in Steam UI
                        _isCefActive = false;
                        return (true, null);
                    }

                    // Connected but no download UI visible (-1)
                    _isCefActive = false;
                    return (false, null);
                }
            }
            catch (Exception ex)
            {
                string logDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HapticMotionAuraLight");
                try
                {
                    Directory.CreateDirectory(logDir);
                    File.AppendAllText(Path.Combine(logDir, "cef_log.txt"), $"[{DateTime.Now:HH:mm:ss}] CEF query failed: {ex.Message}\n{ex.StackTrace}\n\n");
                }
                catch { }

                System.Diagnostics.Debug.WriteLine($"CEF query failed: {ex.Message}");
                _isCefActive = false;
                _cachedWsUrl = null;
                _nextCefQueryTime = DateTime.Now.AddSeconds(5);
            }

            return (false, null);
        }

        private static string BuildProgressExpression()
        {
            // Returns percent 0-100, -1 if no download UI, -2 if paused.
            // Check ACTIVE download signals before pause — queued items can still say "Paused".
            return @"(() => {
                const text = document.body ? document.body.innerText : '';
                if (!text) return -1.0;

                const unit = (u) => {
                    u = (u || '').toUpperCase();
                    if (u === 'TB') return 1099511627776;
                    if (u === 'GB') return 1073741824;
                    if (u === 'MB') return 1048576;
                    if (u === 'KB') return 1024;
                    return 1;
                };

                const netMatch = text.match(/NETWORK[\s\S]{0,48}?([\d.]+)\s*(Mbps|bps)/i);
                let netMbps = 0;
                if (netMatch) {
                    netMbps = parseFloat(netMatch[1]);
                    if (/bps/i.test(netMatch[2]) && !/Mbps/i.test(netMatch[2])) netMbps = 0;
                }

                const hasDownloading = /Downloading data/i.test(text);
                const hasInstalling = /Installing files/i.test(text) || /Updating files/i.test(text);
                const activelyTransferring = hasDownloading || hasInstalling || netMbps > 0;

                if (activelyTransferring) {
                    // 1. Prefer overall Complete percentage (e.g., ""65% Complete"")
                    const completeMatch = text.match(/(\d+(?:\.\d+)?)%\s*Complete/i);
                    if (completeMatch) {
                        return parseFloat(completeMatch[1]);
                    }

                    // 2. Fallback to download byte fraction: ""16.5 GB / 23.6 GB""
                    const frac = text.match(/([\d.]+)\s*(KB|MB|GB|TB)\s*\/\s*([\d.]+)\s*(KB|MB|GB|TB)/i);
                    if (frac) {
                        const done = parseFloat(frac[1]) * unit(frac[2]);
                        const total = parseFloat(frac[3]) * unit(frac[4]);
                        if (total > 0) return Math.min(100, (done / total) * 100);
                    }

                    const bars = document.querySelectorAll('[class*=""ProgressBar""]');
                    for (const bar of bars) {
                        if (bar.style && bar.style.width) {
                            const w = parseFloat(bar.style.width);
                            if (!isNaN(w) && w >= 0) return w;
                        }
                    }

                    const install = text.match(/(?:Installing|Updating) files[\s\S]{0,80}?(\d+(?:\.\d+)?)%/i);
                    if (install) return parseFloat(install[1]);

                    const pct = text.match(/(\d+(?:\.\d+)?)%/);
                    if (pct) return parseFloat(pct[1]);
                    return 0.0;
                }

                if (/Downloads Paused/i.test(text) || /Resume download/i.test(text)) {
                    return -2.0;
                }

                return -1.0;
            })()";
        }

        private async Task<string?> ResolveVisualTargetWsUrlAsync(CancellationToken cancellationToken)
        {
            using var ctsJson = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            ctsJson.CancelAfter(400);

            string jsonResponse = await _cefHttpClient.GetStringAsync(CefJsonUrl, ctsJson.Token);
            using var doc = JsonDocument.Parse(jsonResponse);

            string? preferred = null;
            string? steamMain = null;
            string? anyPage = null;

            foreach (var target in doc.RootElement.EnumerateArray())
            {
                if (!target.TryGetProperty("title", out var titleProp) ||
                    !target.TryGetProperty("type", out var typeProp) ||
                    !target.TryGetProperty("webSocketDebuggerUrl", out var wsProp))
                {
                    continue;
                }

                string title = titleProp.GetString() ?? "";
                string type = typeProp.GetString() ?? "";
                string wsUrl = wsProp.GetString() ?? "";
                string url = target.TryGetProperty("url", out var urlProp) ? (urlProp.GetString() ?? "") : "";

                if (string.IsNullOrEmpty(wsUrl))
                    continue;

                if (title == "SharedJSContext" || url.Contains("shared_js_context", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (url.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (type != "page")
                    continue;

                if (title.Equals("Steam", StringComparison.OrdinalIgnoreCase))
                {
                    steamMain = wsUrl;
                    break; // "Steam" is the absolute best target containing the main window UI
                }

                if (url.Contains("/library/downloads", StringComparison.OrdinalIgnoreCase) ||
                    title.Contains("download", StringComparison.OrdinalIgnoreCase))
                {
                    preferred = wsUrl;
                    continue;
                }

                if (url.StartsWith("about:blank", StringComparison.OrdinalIgnoreCase) &&
                    title.Contains("Supernav", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                anyPage ??= wsUrl;
            }

            return steamMain ?? preferred ?? anyPage;
        }

        public string GetTrayTooltip(double pct)
        {
            pct = Math.Clamp(pct, 0, 1);
            double mbps = _contentLog.GetLastDownloadRateMbps();
            long acf = _interpolator.CheckpointDoneBytes;
            long est = _interpolator.EstimatedDoneBytes;
            string estTag = _isCefActive ? " (CEF)" : (acf != est ? "~" : "");

            if (_activeAppCount > 0)
            {
                return string.Create(CultureInfo.InvariantCulture,
                    $"HapticMotionAuraLight - {pct:P1}{estTag} @ {mbps:F0}Mbps ({_activeAppCount} active)");
            }

            return string.Create(CultureInfo.InvariantCulture,
                $"HapticMotionAuraLight - {pct:P1}{estTag} @ {mbps:F0}Mbps");
        }

        public string GetDebugStatus()
        {
            if (_isCefActive)
            {
                return $"CEF active | acf:{_activeAppCount} apps @ {_contentLog.GetLastDownloadRateMbps():F0}Mbps";
            }
            long acf = _interpolator.CheckpointDoneBytes;
            long est = _interpolator.EstimatedDoneBytes;
            string bytes = acf != est ? $"acf:{acf:N0} est:{est:N0}" : $"bytes:{acf:N0}";
            return $"{bytes} | acf:{_activeAppCount} apps @ {_contentLog.GetLastDownloadRateMbps():F0}Mbps";
        }
    }
}
