using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace HapticMotionAuraLight
{
    public sealed class WledPreset
    {
        public int Id { get; init; }
        public string Name { get; init; } = "";
        public string Display => Id < 0 ? Name : $"{Name} (#{Id})";
        public override string ToString() => Display;
    }

    public static class AmbientModes
    {
        public const int Timeout = 0;
        public const int Effect = 1;
        public const int Palette = 2;
        public const int Preset = 3;
        public const int ScreenMirror = 4;
    }

    public class WledUdpController : IDisposable
    {
        private UdpClient? _udpClient;
        private readonly HttpClient _httpClient;

        public WledUdpController()
        {
            _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        }

        private static byte ScaleChannel(byte value, byte maxBrightness)
        {
            return (byte)Math.Clamp((int)Math.Round(value * maxBrightness / 255.0), 0, 255);
        }

        /// <summary>
        /// Sends progress fill with an optional activity pulse that travels smoothly
        /// from the base up to the current progress tip (pulseExact 0..maxPulseLed).
        /// </summary>
        public void SendProgress(string ip, int ledCount, byte timeoutS, double pct, AppConfig config, double pulseExact = -1, double prevPulseExact = -1)
        {
            try
            {
                if (_udpClient == null)
                {
                    _udpClient = new UdpClient();
                }

                int pktSize = 2 + ledCount * 3;
                byte[] pkt = new byte[pktSize];
                pkt[0] = 2; // DRGB protocol
                pkt[1] = timeoutS;

                double exact = pct * ledCount;
                int full = (int)exact;
                double frac = exact - full;
                double tip = Math.Max(exact, 0.001);
                double maxPulseLed = Math.Max(0.0, tip - 3.0);

                if (pulseExact >= 0)
                {
                    pulseExact = Math.Min(pulseExact, maxPulseLed);
                }

                int sweepFrom = -1;
                int sweepTo = -1;
                int leadFloor = -1;
                int leadCeil = -1;
                double leadFrac = 0;
                if (pulseExact >= 0)
                {
                    sweepFrom = prevPulseExact >= 0
                        ? (int)Math.Floor(Math.Min(prevPulseExact, pulseExact))
                        : (int)Math.Floor(pulseExact);
                    sweepTo = (int)Math.Floor(pulseExact);
                    leadFloor = (int)Math.Floor(pulseExact);
                    leadCeil = leadFloor + 1;
                    leadFrac = pulseExact - leadFloor;
                }

                for (int i = 0; i < ledCount; i++)
                {
                    byte r = 0, g = 0, b = 0;

                    if (i < full)
                    {
                        r = config.FillR;
                        g = config.FillG;
                        b = config.FillB;
                    }

                    if (pulseExact >= 0)
                    {
                        double headWeight = 0;

                        if (i >= sweepFrom && i <= sweepTo && i <= maxPulseLed + 0.001)
                        {
                            headWeight = 1.0;
                        }

                        if (i == leadFloor && i <= maxPulseLed + 0.001)
                        {
                            headWeight = Math.Max(headWeight, 1.0 - leadFrac);
                        }

                        if (i == leadCeil && leadCeil <= maxPulseLed + 0.001)
                        {
                            headWeight = Math.Max(headWeight, leadFrac);
                        }

                        if (headWeight > 0)
                        {
                            r = (byte)Math.Max(r, (byte)(config.HeadR * headWeight));
                            g = (byte)Math.Max(g, (byte)(config.HeadG * headWeight));
                            b = (byte)Math.Max(b, (byte)(config.HeadB * headWeight));
                        }
                    }
                    else if (i == full && frac > 0)
                    {
                        r = (byte)(config.HeadR * frac);
                        g = (byte)(config.HeadG * frac);
                        b = (byte)(config.HeadB * frac);
                    }

                    pkt[2 + i * 3] = ScaleChannel(r, config.MaxBrightness);
                    pkt[3 + i * 3] = ScaleChannel(g, config.MaxBrightness);
                    pkt[4 + i * 3] = ScaleChannel(b, config.MaxBrightness);
                }

                _udpClient.Send(pkt, pkt.Length, ip, 21324);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to send UDP packet: {ex.Message}");
            }
        }

        /// <summary>
        /// Sends a full RGB frame (ledCount * 3 bytes, RGB order) via DRGB realtime UDP.
        /// </summary>
        public void SendRgbFrame(string ip, int ledCount, byte timeoutS, byte[] rgb, byte maxBrightness = 255)
        {
            if (rgb == null || rgb.Length < ledCount * 3)
            {
                return;
            }

            try
            {
                if (_udpClient == null)
                {
                    _udpClient = new UdpClient();
                }

                int pktSize = 2 + ledCount * 3;
                byte[] pkt = new byte[pktSize];
                pkt[0] = 2; // DRGB
                pkt[1] = timeoutS;

                for (int i = 0; i < ledCount; i++)
                {
                    int src = i * 3;
                    pkt[2 + src] = ScaleChannel(rgb[src], maxBrightness);
                    pkt[3 + src] = ScaleChannel(rgb[src + 1], maxBrightness);
                    pkt[4 + src] = ScaleChannel(rgb[src + 2], maxBrightness);
                }

                _udpClient.Send(pkt, pkt.Length, ip, 21324);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to send UDP RGB frame: {ex.Message}");
            }
        }

        /// <summary>
        /// Sends a specific test pattern (e.g., solid color) to the strip.
        /// </summary>
        public void SendSolidColor(string ip, int ledCount, byte timeoutS, byte r, byte g, byte b, byte maxBrightness = 255)
        {
            try
            {
                if (_udpClient == null)
                {
                    _udpClient = new UdpClient();
                }

                int pktSize = 2 + ledCount * 3;
                byte[] pkt = new byte[pktSize];
                pkt[0] = 2; // DRGB
                pkt[1] = timeoutS;

                byte scaledR = ScaleChannel(r, maxBrightness);
                byte scaledG = ScaleChannel(g, maxBrightness);
                byte scaledB = ScaleChannel(b, maxBrightness);

                for (int i = 0; i < ledCount; i++)
                {
                    pkt[2 + i * 3] = scaledR;
                    pkt[3 + i * 3] = scaledG;
                    pkt[4 + i * 3] = scaledB;
                }

                _udpClient.Send(pkt, pkt.Length, ip, 21324);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to send UDP solid color: {ex.Message}");
            }
        }

        /// <summary>
        /// Queries the WLED JSON API to test connection and verify device parameters.
        /// Returns a tuple containing: (success, message/device-name, actual-leds-reported)
        /// </summary>
        public async Task<(bool Success, string Message, int LedsCount)> TestConnectionAsync(string ip)
        {
            string url = $"http://{ip}/json/info";
            try
            {
                HttpResponseMessage response = await _httpClient.GetAsync(url);
                if (!response.IsSuccessStatusCode)
                {
                    return (false, $"HTTP Error: {response.StatusCode}", 0);
                }

                string content = await response.Content.ReadAsStringAsync();
                using (JsonDocument doc = JsonDocument.Parse(content))
                {
                    JsonElement root = doc.RootElement;
                    string name = "WLED Strip";
                    int ledsReported = 0;

                    if (root.TryGetProperty("info", out JsonElement infoEl))
                    {
                        if (infoEl.TryGetProperty("name", out JsonElement nameEl))
                        {
                            name = nameEl.GetString() ?? name;
                        }

                        if (infoEl.TryGetProperty("leds", out JsonElement ledsEl))
                        {
                            if (ledsEl.TryGetProperty("count", out JsonElement countEl))
                            {
                                ledsReported = countEl.GetInt32();
                            }
                        }
                    }
                    else if (root.TryGetProperty("name", out JsonElement nameEl))
                    {
                        name = nameEl.GetString() ?? name;
                    }

                    return (true, name, ledsReported);
                }
            }
            catch (Exception ex)
            {
                return (false, ex.Message, 0);
            }
        }

        /// <summary>
        /// Fetches saved presets from WLED's presets.json (ID + name).
        /// </summary>
        public async Task<(bool Success, string Message, List<WledPreset> Presets)> GetPresetsAsync(string ip)
        {
            var presets = new List<WledPreset>();
            try
            {
                HttpResponseMessage response = await _httpClient.GetAsync($"http://{ip}/presets.json");
                if (!response.IsSuccessStatusCode)
                {
                    return (false, $"HTTP Error: {response.StatusCode}", presets);
                }

                string content = await response.Content.ReadAsStringAsync();
                using JsonDocument doc = JsonDocument.Parse(content);

                foreach (JsonProperty prop in doc.RootElement.EnumerateObject())
                {
                    if (!int.TryParse(prop.Name, out int id) || id < 1)
                    {
                        continue;
                    }

                    if (prop.Value.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    if (!prop.Value.EnumerateObject().Any())
                    {
                        continue;
                    }

                    string name = $"Preset {id}";
                    if (prop.Value.TryGetProperty("n", out JsonElement nameEl) && nameEl.ValueKind == JsonValueKind.String)
                    {
                        string? parsed = nameEl.GetString();
                        if (!string.IsNullOrWhiteSpace(parsed))
                        {
                            name = parsed.Trim();
                        }
                    }

                    presets.Add(new WledPreset { Id = id, Name = name });
                }

                presets.Sort((a, b) => a.Id.CompareTo(b.Id));
                return (true, "", presets);
            }
            catch (Exception ex)
            {
                return (false, ex.Message, presets);
            }
        }

        public async Task<(bool Success, string Message, List<WledPreset> Items)> GetEffectsAsync(string ip)
        {
            return await GetNamedListAsync(ip, "/json/eff", "Effect");
        }

        public async Task<(bool Success, string Message, List<WledPreset> Items)> GetPalettesAsync(string ip)
        {
            return await GetNamedListAsync(ip, "/json/pal", "Palette");
        }

        private async Task<(bool Success, string Message, List<WledPreset> Items)> GetNamedListAsync(string ip, string path, string fallbackPrefix)
        {
            var items = new List<WledPreset>();
            try
            {
                HttpResponseMessage response = await _httpClient.GetAsync($"http://{ip}{path}");
                if (!response.IsSuccessStatusCode)
                {
                    return (false, $"HTTP Error: {response.StatusCode}", items);
                }

                string content = await response.Content.ReadAsStringAsync();
                using JsonDocument doc = JsonDocument.Parse(content);
                if (doc.RootElement.ValueKind != JsonValueKind.Array)
                {
                    return (false, "Unexpected response format", items);
                }

                int index = 0;
                foreach (JsonElement entry in doc.RootElement.EnumerateArray())
                {
                    string name = entry.ValueKind == JsonValueKind.String
                        ? (entry.GetString() ?? $"{fallbackPrefix} {index}")
                        : $"{fallbackPrefix} {index}";
                    name = name.Trim();
                    if (name.StartsWith('*'))
                    {
                        name = name.TrimStart('*').Trim();
                    }

                    items.Add(new WledPreset { Id = index, Name = name });
                    index++;
                }

                return (true, "", items);
            }
            catch (Exception ex)
            {
                return (false, ex.Message, items);
            }
        }

        /// <summary>
        /// Applies a WLED preset via the JSON API (used when returning to ambient).
        /// </summary>
        public async Task<bool> ApplyPresetAsync(string ip, int presetId, byte maxBrightness = 255)
        {
            if (presetId < 1)
            {
                return false;
            }

            try
            {
                var payload = new { ps = presetId, bri = maxBrightness };
                string json = JsonSerializer.Serialize(payload);
                using var content = new StringContent(json, Encoding.UTF8, "application/json");
                HttpResponseMessage response = await _httpClient.PostAsync($"http://{ip}/json/state", content);
                return response.IsSuccessStatusCode;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to apply WLED preset {presetId}: {ex.Message}");
                return false;
            }
        }

        public async Task<bool> ApplyEffectAsync(string ip, int effectId, byte maxBrightness = 255)
        {
            try
            {
                var payload = new
                {
                    on = true,
                    bri = maxBrightness,
                    seg = new[]
                    {
                        new { id = 0, fx = effectId, bri = maxBrightness }
                    }
                };
                string json = JsonSerializer.Serialize(payload);
                using var content = new StringContent(json, Encoding.UTF8, "application/json");
                HttpResponseMessage response = await _httpClient.PostAsync($"http://{ip}/json/state", content);
                return response.IsSuccessStatusCode;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to apply WLED effect {effectId}: {ex.Message}");
                return false;
            }
        }

        public async Task<bool> ApplyPaletteAsync(string ip, int paletteId, byte maxBrightness = 255)
        {
            try
            {
                var payload = new
                {
                    on = true,
                    bri = maxBrightness,
                    seg = new[]
                    {
                        new { id = 0, pal = paletteId, bri = maxBrightness }
                    }
                };
                string json = JsonSerializer.Serialize(payload);
                using var content = new StringContent(json, Encoding.UTF8, "application/json");
                HttpResponseMessage response = await _httpClient.PostAsync($"http://{ip}/json/state", content);
                return response.IsSuccessStatusCode;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to apply WLED palette {paletteId}: {ex.Message}");
                return false;
            }
        }

        public async Task<bool> SetWledBrightnessAsync(string ip, byte maxBrightness)
        {
            try
            {
                var payload = new
                {
                    bri = maxBrightness,
                    seg = new[]
                    {
                        new { id = 0, bri = maxBrightness }
                    }
                };
                string json = JsonSerializer.Serialize(payload);
                using var content = new StringContent(json, Encoding.UTF8, "application/json");
                HttpResponseMessage response = await _httpClient.PostAsync($"http://{ip}/json/state", content);
                return response.IsSuccessStatusCode;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to set WLED brightness: {ex.Message}");
                return false;
            }
        }

        public async Task<bool> ApplyAmbientAsync(string ip, int ambientMode, int styleId, byte maxBrightness = 255)
        {
            return ambientMode switch
            {
                AmbientModes.Effect => await ApplyEffectAsync(ip, styleId, maxBrightness),
                AmbientModes.Palette => await ApplyPaletteAsync(ip, styleId, maxBrightness),
                AmbientModes.Preset => await ApplyPresetAsync(ip, styleId, maxBrightness),
                _ => false
            };
        }

        public void Dispose()
        {
            _udpClient?.Dispose();
            _httpClient.Dispose();
        }
    }
}
