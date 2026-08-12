using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace HapticMotionAuraLight
{
    /// <summary>
    /// Captures a rectangular screen zone via GDI and maps columns into LED RGB triples.
    /// Uses chroma-weighted averaging + saturation boost so colors stay vivid (plain mean looks muddy).
    /// Optional Sample-or-nothing filter: only palette colors pass; everything else drops to black.
    /// </summary>
    public sealed class ScreenSampler : IDisposable
    {
        private Bitmap? _capture;
        private int _captureW;
        private int _captureH;
        private byte[]? _pixelBuffer;

        public static Rectangle GetZonePixels(AppConfig config) =>
            GetZonePixels(
                config.ScreenMonitorIndex,
                config.ScreenZoneX,
                config.ScreenZoneY,
                config.ScreenZoneW,
                config.ScreenZoneH);

        public static Rectangle GetZonePixels(WledLight light) =>
            GetZonePixels(
                light.ScreenMonitorIndex,
                light.ScreenZoneX,
                light.ScreenZoneY,
                light.ScreenZoneW,
                light.ScreenZoneH);

        public static Rectangle GetZonePixels(
            int monitorIndex,
            double zoneX,
            double zoneY,
            double zoneW,
            double zoneH)
        {
            Screen screen = GetScreen(monitorIndex);
            Rectangle bounds = screen.Bounds;

            double x = Math.Clamp(zoneX, 0, 1);
            double y = Math.Clamp(zoneY, 0, 1);
            double w = Math.Clamp(zoneW, 0.004, 1 - x);
            double h = Math.Clamp(zoneH, 0.004, 1 - y);

            int left = bounds.Left + (int)Math.Round(x * bounds.Width);
            int top = bounds.Top + (int)Math.Round(y * bounds.Height);
            int width = Math.Max(1, (int)Math.Round(w * bounds.Width));
            int height = Math.Max(1, (int)Math.Round(h * bounds.Height));

            if (left + width > bounds.Right)
            {
                width = bounds.Right - left;
            }

            if (top + height > bounds.Bottom)
            {
                height = bounds.Bottom - top;
            }

            return new Rectangle(left, top, Math.Max(1, width), Math.Max(1, height));
        }

        public static Screen GetScreen(int monitorIndex)
        {
            Screen[] screens = Screen.AllScreens;
            if (screens.Length == 0)
            {
                return Screen.PrimaryScreen ?? Screen.FromPoint(Cursor.Position);
            }

            if (monitorIndex < 0 || monitorIndex >= screens.Length)
            {
                return Screen.PrimaryScreen ?? screens[0];
            }

            return screens[monitorIndex];
        }

        public bool TrySample(AppConfig config, int ledCount, byte[] rgbOut)
        {
            if (ledCount <= 0 || rgbOut == null || rgbOut.Length < ledCount * 3)
            {
                return false;
            }

            Rectangle zone = GetZonePixels(config);
            if (!TrySampleZone(
                    zone,
                    ledCount,
                    rgbOut,
                    config.ScreenMirrorSaturation,
                    config.ScreenMirrorGainR,
                    config.ScreenMirrorGainG,
                    config.ScreenMirrorGainB))
            {
                return false;
            }

            if (config.ScreenMirrorReverse)
            {
                ReverseLeds(rgbOut, ledCount);
            }

            ApplySampleOrNothing(config, rgbOut, ledCount);
            return true;
        }

        /// <summary>Sample a per-light mirror zone using shared saturation/gain from config.</summary>
        public bool TrySampleLight(WledLight light, AppConfig config, byte[] rgbOut)
        {
            if (light == null || config == null)
            {
                return false;
            }

            int ledCount = light.LedCount;
            if (ledCount <= 0 || rgbOut == null || rgbOut.Length < ledCount * 3)
            {
                return false;
            }

            Rectangle zone = GetZonePixels(light);
            if (!TrySampleZone(
                    zone,
                    ledCount,
                    rgbOut,
                    config.ScreenMirrorSaturation,
                    config.ScreenMirrorGainR,
                    config.ScreenMirrorGainG,
                    config.ScreenMirrorGainB))
            {
                return false;
            }

            if (light.ScreenMirrorReverse)
            {
                ReverseLeds(rgbOut, ledCount);
            }

            ApplySampleOrNothing(config, rgbOut, ledCount);
            return true;
        }

        /// <summary>
        /// Capture distinct colors from the current zone into a palette for Sample-or-nothing.
        /// Skips near-black so dark backgrounds don't flood the allow-list.
        /// </summary>
        public bool TryCaptureSamplePalette(Rectangle zone, List<SampleColor> paletteOut, int maxColors = 20)
        {
            paletteOut.Clear();
            if (zone.Width < 1 || zone.Height < 1 || maxColors < 1)
            {
                return false;
            }

            EnsureCaptureBuffer(zone.Width, zone.Height);

            try
            {
                using (Graphics g = Graphics.FromImage(_capture!))
                {
                    g.CopyFromScreen(zone.Location, Point.Empty, zone.Size, CopyPixelOperation.SourceCopy);
                }
            }
            catch
            {
                return false;
            }

            // key -> (sumR, sumG, sumB, count, weight)
            var buckets = new Dictionary<int, (long SumR, long SumG, long SumB, int Count, double Weight)>();
            var rect = new Rectangle(0, 0, _captureW, _captureH);
            BitmapData data = _capture!.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);

            try
            {
                int byteCount = Math.Abs(data.Stride) * _captureH;
                if (_pixelBuffer == null || _pixelBuffer.Length < byteCount)
                {
                    _pixelBuffer = new byte[byteCount];
                }

                Marshal.Copy(data.Scan0, _pixelBuffer, 0, byteCount);
                int stride = Math.Abs(data.Stride);
                int stepX = Math.Max(1, _captureW / 80);
                int stepY = Math.Max(1, _captureH / 40);

                for (int y = 0; y < _captureH; y += stepY)
                {
                    int row = y * stride;
                    for (int x = 0; x < _captureW; x += stepX)
                    {
                        int px = row + x * 4;
                        int b = _pixelBuffer[px];
                        int g = _pixelBuffer[px + 1];
                        int r = _pixelBuffer[px + 2];

                        int max = Math.Max(r, Math.Max(g, b));
                        if (max < 18)
                        {
                            continue;
                        }

                        int min = Math.Min(r, Math.Min(g, b));
                        float chroma = (max - min) / 255f;
                        float luma = (0.299f * r + 0.587f * g + 0.114f * b) / 255f;
                        double weight = 0.4 + luma + (chroma * 2.5);

                        int key = ((r >> 3) << 10) | ((g >> 3) << 5) | (b >> 3);
                        if (buckets.TryGetValue(key, out var agg))
                        {
                            buckets[key] = (agg.SumR + r, agg.SumG + g, agg.SumB + b, agg.Count + 1, agg.Weight + weight);
                        }
                        else
                        {
                            buckets[key] = (r, g, b, 1, weight);
                        }
                    }
                }
            }
            finally
            {
                _capture.UnlockBits(data);
            }

            if (buckets.Count == 0)
            {
                return false;
            }

            var ranked = buckets
                .Select(kv =>
                {
                    int count = Math.Max(1, kv.Value.Count);
                    byte r = (byte)Math.Clamp((int)(kv.Value.SumR / count), 0, 255);
                    byte g = (byte)Math.Clamp((int)(kv.Value.SumG / count), 0, 255);
                    byte b = (byte)Math.Clamp((int)(kv.Value.SumB / count), 0, 255);
                    return (Color: new SampleColor(r, g, b), Weight: kv.Value.Weight);
                })
                .OrderByDescending(x => x.Weight)
                .ToList();

            const int mergeDist = 28;
            var merged = new List<SampleColor>();
            foreach (var entry in ranked)
            {
                bool absorbed = false;
                foreach (SampleColor existing in merged)
                {
                    if (ColorDist(existing.R, existing.G, existing.B, entry.Color.R, entry.Color.G, entry.Color.B) <= mergeDist)
                    {
                        absorbed = true;
                        break;
                    }
                }

                if (!absorbed)
                {
                    merged.Add(entry.Color);
                    if (merged.Count >= maxColors)
                    {
                        break;
                    }
                }
            }

            paletteOut.AddRange(merged);
            return paletteOut.Count > 0;
        }

        public static void ApplySampleOrNothing(AppConfig config, byte[] rgbOut, int ledCount)
        {
            if (config == null
                || !config.SampleOrNothingEnabled
                || config.SamplePalette == null
                || config.SamplePalette.Count == 0
                || rgbOut == null
                || ledCount <= 0)
            {
                return;
            }

            int tolerance = Math.Clamp(config.SampleOrNothingTolerance, 1, 180);
            int tolSq = tolerance * tolerance;

            for (int led = 0; led < ledCount; led++)
            {
                int idx = led * 3;
                byte r = rgbOut[idx];
                byte g = rgbOut[idx + 1];
                byte b = rgbOut[idx + 2];

                int bestSq = int.MaxValue;
                SampleColor? best = null;
                foreach (SampleColor sample in config.SamplePalette)
                {
                    int d = ColorDistSq(r, g, b, sample.R, sample.G, sample.B);
                    if (d < bestSq)
                    {
                        bestSq = d;
                        best = sample;
                    }
                }

                if (best != null && bestSq <= tolSq)
                {
                    rgbOut[idx] = best.R;
                    rgbOut[idx + 1] = best.G;
                    rgbOut[idx + 2] = best.B;
                }
                else
                {
                    rgbOut[idx] = 0;
                    rgbOut[idx + 1] = 0;
                    rgbOut[idx + 2] = 0;
                }
            }
        }

        public static int ColorDist(int r1, int g1, int b1, int r2, int g2, int b2) =>
            (int)Math.Round(Math.Sqrt(ColorDistSq(r1, g1, b1, r2, g2, b2)));

        public static int ColorDistSq(int r1, int g1, int b1, int r2, int g2, int b2)
        {
            int dr = r1 - r2;
            int dg = g1 - g2;
            int db = b1 - b2;
            return dr * dr + dg * dg + db * db;
        }

        public bool TrySampleZone(
            Rectangle zone,
            int ledCount,
            byte[] rgbOut,
            double saturation = 1.5,
            double gainR = 1.0,
            double gainG = 1.0,
            double gainB = 1.0)
        {
            if (ledCount <= 0 || rgbOut == null || rgbOut.Length < ledCount * 3 || zone.Width < 1 || zone.Height < 1)
            {
                return false;
            }

            EnsureCaptureBuffer(zone.Width, zone.Height);

            try
            {
                using (Graphics g = Graphics.FromImage(_capture!))
                {
                    g.CopyFromScreen(zone.Location, Point.Empty, zone.Size, CopyPixelOperation.SourceCopy);
                }
            }
            catch
            {
                return false;
            }

            SampleColumns(_capture!, ledCount, rgbOut, saturation, gainR, gainG, gainB);
            return true;
        }

        private void EnsureCaptureBuffer(int width, int height)
        {
            if (_capture != null && _captureW == width && _captureH == height)
            {
                return;
            }

            _capture?.Dispose();
            _capture = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            _captureW = width;
            _captureH = height;
            _pixelBuffer = new byte[width * height * 4];
        }

        private void SampleColumns(
            Bitmap bmp,
            int ledCount,
            byte[] rgbOut,
            double saturation,
            double gainR,
            double gainG,
            double gainB)
        {
            int width = bmp.Width;
            int height = bmp.Height;
            var rect = new Rectangle(0, 0, width, height);
            BitmapData data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);

            try
            {
                int byteCount = Math.Abs(data.Stride) * height;
                if (_pixelBuffer == null || _pixelBuffer.Length < byteCount)
                {
                    _pixelBuffer = new byte[byteCount];
                }

                Marshal.Copy(data.Scan0, _pixelBuffer, 0, byteCount);
                int stride = Math.Abs(data.Stride);
                float sat = (float)Math.Clamp(saturation, 0.5, 3.0);
                float gR = (float)Math.Clamp(gainR, 0.2, 2.5);
                float gG = (float)Math.Clamp(gainG, 0.2, 2.5);
                float gB = (float)Math.Clamp(gainB, 0.2, 2.5);

                int yStart = height / 4;
                int yEnd = Math.Max(yStart + 1, (height * 3) / 4);
                int stepY = Math.Max(1, (yEnd - yStart) / 12);

                for (int led = 0; led < ledCount; led++)
                {
                    int x0 = (int)((long)led * width / ledCount);
                    int x1 = (int)((long)(led + 1) * width / ledCount);
                    if (x1 <= x0)
                    {
                        x1 = x0 + 1;
                    }

                    double sumR = 0, sumG = 0, sumB = 0;
                    double weightSum = 0;
                    int stepX = Math.Max(1, (x1 - x0) / 12);

                    for (int y = yStart; y < yEnd; y += stepY)
                    {
                        int row = y * stride;
                        for (int x = x0; x < x1; x += stepX)
                        {
                            int px = row + x * 4;
                            int b = _pixelBuffer[px];
                            int g = _pixelBuffer[px + 1];
                            int r = _pixelBuffer[px + 2];

                            int max = Math.Max(r, Math.Max(g, b));
                            if (max < 10)
                            {
                                continue;
                            }

                            int min = Math.Min(r, Math.Min(g, b));
                            float chroma = (max - min) / 255f;
                            float luma = (0.299f * r + 0.587f * g + 0.114f * b) / 255f;
                            double weight = 0.35 + luma + (chroma * 2.0);

                            sumR += r * weight;
                            sumG += g * weight;
                            sumB += b * weight;
                            weightSum += weight;
                        }
                    }

                    float outR, outG, outB;
                    if (weightSum < 0.001)
                    {
                        outR = outG = outB = 0;
                    }
                    else
                    {
                        outR = (float)(sumR / weightSum);
                        outG = (float)(sumG / weightSum);
                        outB = (float)(sumB / weightSum);
                        BoostSaturation(ref outR, ref outG, ref outB, sat);
                        outR *= gR;
                        outG *= gG;
                        outB *= gB;
                    }

                    int outIdx = led * 3;
                    rgbOut[outIdx] = (byte)Math.Clamp((int)Math.Round(outR), 0, 255);
                    rgbOut[outIdx + 1] = (byte)Math.Clamp((int)Math.Round(outG), 0, 255);
                    rgbOut[outIdx + 2] = (byte)Math.Clamp((int)Math.Round(outB), 0, 255);
                }
            }
            finally
            {
                bmp.UnlockBits(data);
            }
        }

        private static void BoostSaturation(ref float r, ref float g, ref float b, float amount)
        {
            if (Math.Abs(amount - 1f) < 0.01f)
            {
                return;
            }

            float gray = 0.299f * r + 0.587f * g + 0.114f * b;
            r = gray + (r - gray) * amount;
            g = gray + (g - gray) * amount;
            b = gray + (b - gray) * amount;

            float max = Math.Max(r, Math.Max(g, b));
            if (max > 255f)
            {
                float scale = 255f / max;
                r *= scale;
                g *= scale;
                b *= scale;
            }

            if (r < 0) r = 0;
            if (g < 0) g = 0;
            if (b < 0) b = 0;
        }

        private static void ReverseLeds(byte[] rgbOut, int ledCount)
        {
            for (int i = 0; i < ledCount / 2; i++)
            {
                int a = i * 3;
                int b = (ledCount - 1 - i) * 3;
                for (int c = 0; c < 3; c++)
                {
                    (rgbOut[a + c], rgbOut[b + c]) = (rgbOut[b + c], rgbOut[a + c]);
                }
            }
        }

        public void Dispose()
        {
            _capture?.Dispose();
            _capture = null;
            _pixelBuffer = null;
        }
    }
}
