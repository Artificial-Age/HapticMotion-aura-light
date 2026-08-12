using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace HapticMotionAuraLight
{
    /// <summary>Non-editable zone drawn alongside the active editable zone (other lights on this monitor).</summary>
    public sealed class ZoneOverlayInfo
    {
        public int LightIndex { get; init; }
        public string Label { get; init; } = "";
        public int MonitorIndex { get; init; }
        public double X { get; init; }
        public double Y { get; init; }
        public double W { get; init; }
        public double H { get; init; }
    }

    /// <summary>
    /// Interactive monitor diagram with a draggable/resizable sample zone (normalized 0..1).
    /// Shows a user-captured still screenshot (Sample screenshot button) with zoom/pan for precise placement.
    /// Other lights' zones on the same monitor are drawn as labeled overlays.
    /// </summary>
    public sealed class ScreenZonePanel : Panel
    {
        private enum HitZone
        {
            None,
            Move,
            Pan,
            ResizeNW,
            ResizeNE,
            ResizeSW,
            ResizeSE,
            ResizeN,
            ResizeS,
            ResizeW,
            ResizeE
        }

        private double _zoneX = 0;
        private double _zoneY = 0.85;
        private double _zoneW = 1;
        private double _zoneH = 0.15;
        private int _monitorIndex;
        private HitZone _dragHit = HitZone.None;
        private Point _dragStart;
        private double _dragStartX, _dragStartY, _dragStartW, _dragStartH;
        private double _dragStartViewX, _dragStartViewY;
        private RectangleF _screenRect;

        // View into the monitor (normalized). Zoom 1 = full screen.
        private float _zoom = 1f;
        private double _viewX;
        private double _viewY;

        private Bitmap? _preview;
        private int _previewMonitor = -1;
        private bool _capturing;
        private readonly List<ZoneOverlayInfo> _overlays = new();

        private static readonly Color[] OverlayPalette =
        {
            Color.FromArgb(255, 140, 60),
            Color.FromArgb(80, 200, 120),
            Color.FromArgb(220, 100, 200),
            Color.FromArgb(255, 210, 70),
            Color.FromArgb(140, 160, 255),
        };

        private const float HandleSize = 8f;
        private const double MinNorm = 0.004; // ~0.4% of monitor — thin edge bands
        private const float MinZoom = 1f;
        private const float MaxZoom = 12f;
        private const int PreviewMaxWidth = 1920;

        public event EventHandler? ZoneChanged;
        /// <summary>Raised when the user clicks another light's overlay zone (LightIndex).</summary>
        public event EventHandler<int>? OverlayZoneClicked;

        public ScreenZonePanel()
        {
            DoubleBuffered = true;
            BackColor = Color.FromArgb(32, 36, 42);
            Cursor = Cursors.Default;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }

        public double ZoneX => _zoneX;
        public double ZoneY => _zoneY;
        public double ZoneW => _zoneW;
        public double ZoneH => _zoneH;
        public int MonitorIndex => _monitorIndex;
        public float Zoom => _zoom;

        public void SetZone(double x, double y, double w, double h, int monitorIndex)
        {
            bool monitorChanged = monitorIndex != _monitorIndex;
            _monitorIndex = Math.Max(0, monitorIndex);
            ClampAndSet(x, y, w, h);
            if (monitorChanged)
            {
                ResetView();
                ClearHeldScreenshot();
            }

            Invalidate();
        }

        /// <summary>Other lights' zones to draw on the current monitor (active editable zone is separate).</summary>
        public void SetOverlays(IEnumerable<ZoneOverlayInfo> overlays)
        {
            _overlays.Clear();
            if (overlays != null)
            {
                foreach (ZoneOverlayInfo overlay in overlays)
                {
                    _overlays.Add(overlay);
                }
            }

            Invalidate();
        }

        public void SetMonitorIndex(int monitorIndex)
        {
            if (monitorIndex == _monitorIndex)
            {
                return;
            }

            _monitorIndex = Math.Max(0, monitorIndex);
            ResetView();
            ClearHeldScreenshot();
            Invalidate();
        }

        public void ResetView()
        {
            _zoom = 1f;
            _viewX = 0;
            _viewY = 0;
            Invalidate();
        }

        public void ClearHeldScreenshot()
        {
            _preview?.Dispose();
            _preview = null;
            _previewMonitor = -1;
            Invalidate();
        }

        /// <summary>One-shot capture of the selected monitor; held until the next sample button press.</summary>
        public void RefreshScreenshot()
        {
            if (_capturing || !IsHandleCreated || Width < 40 || Height < 40)
            {
                return;
            }

            _capturing = true;
            try
            {
                Screen screen = ScreenSampler.GetScreen(_monitorIndex);
                Rectangle bounds = screen.Bounds;
                if (bounds.Width < 1 || bounds.Height < 1)
                {
                    return;
                }

                int previewW = Math.Min(PreviewMaxWidth, bounds.Width);
                int previewH = Math.Max(1, (int)Math.Round(previewW * (bounds.Height / (double)bounds.Width)));

                using var full = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
                using (Graphics gCap = Graphics.FromImage(full))
                {
                    gCap.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size, CopyPixelOperation.SourceCopy);
                }

                var scaled = new Bitmap(previewW, previewH, PixelFormat.Format32bppArgb);
                using (Graphics gScale = Graphics.FromImage(scaled))
                {
                    gScale.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    gScale.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    gScale.DrawImage(full, 0, 0, previewW, previewH);
                }

                Bitmap? old = _preview;
                _preview = scaled;
                _previewMonitor = _monitorIndex;
                old?.Dispose();
                Invalidate();
            }
            catch
            {
                // Protected fullscreen / capture failure — keep previous preview or blank.
            }
            finally
            {
                _capturing = false;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.Clear(BackColor);

            ClampView();
            _screenRect = ComputeScreenRect();
            RectangleF bezel = RectangleF.Inflate(_screenRect, 8, 8);
            double viewW = ViewWidth;
            double viewH = ViewHeight;

            using (var bezelBrush = new SolidBrush(Color.FromArgb(55, 60, 68)))
            using (var screenBrush = new SolidBrush(Color.FromArgb(18, 22, 28)))
            using (var screenPen = new Pen(Color.FromArgb(90, 100, 115), 1.5f))
            using (var zoneBrush = new SolidBrush(Color.FromArgb(55, 0, 160, 230)))
            using (var zoneDimBrush = new SolidBrush(Color.FromArgb(100, 0, 0, 0)))
            using (var zonePen = new Pen(Color.FromArgb(0, 200, 255), 2.5f))
            using (var handleBrush = new SolidBrush(Color.FromArgb(220, 240, 255)))
            using (var labelFont = new Font("Segoe UI", 8.5f, FontStyle.Regular))
            using (var zoneLabelFont = new Font("Segoe UI", 8f, FontStyle.Bold))
            using (var labelBrush = new SolidBrush(Color.FromArgb(180, 190, 200)))
            {
                FillRoundRect(g, bezelBrush, bezel, 6);
                g.FillRectangle(screenBrush, _screenRect);

                if (_preview != null && _previewMonitor == _monitorIndex)
                {
                    RectangleF src = new(
                        (float)(_viewX * _preview.Width),
                        (float)(_viewY * _preview.Height),
                        (float)(viewW * _preview.Width),
                        (float)(viewH * _preview.Height));
                    src.Width = Math.Max(1f, src.Width);
                    src.Height = Math.Max(1f, src.Height);
                    g.DrawImage(_preview, _screenRect, src, GraphicsUnit.Pixel);
                }

                g.DrawRectangle(screenPen, _screenRect.X, _screenRect.Y, _screenRect.Width, _screenRect.Height);

                RectangleF zone = NormToScreen(_zoneX, _zoneY, _zoneW, _zoneH);
                RectangleF zoneClipped = RectangleF.Intersect(zone, _screenRect);
                List<ZoneOverlayInfo> visibleOverlays = GetOverlaysOnCurrentMonitor();

                Region? oldClip = g.Clip;
                using (var outside = new Region(Rectangle.Round(_screenRect)))
                {
                    if (zoneClipped.Width > 0 && zoneClipped.Height > 0)
                    {
                        outside.Exclude(Rectangle.Round(zoneClipped));
                    }

                    foreach (ZoneOverlayInfo overlay in visibleOverlays)
                    {
                        RectangleF other = RectangleF.Intersect(
                            NormToScreen(overlay.X, overlay.Y, overlay.W, overlay.H),
                            _screenRect);
                        if (other.Width > 0 && other.Height > 0)
                        {
                            outside.Exclude(Rectangle.Round(other));
                        }
                    }

                    g.Clip = outside;
                    g.FillRectangle(zoneDimBrush, _screenRect);
                    g.Clip = oldClip;
                }

                // Other lights first so the active zone paints on top with handles.
                foreach (ZoneOverlayInfo overlay in visibleOverlays)
                {
                    DrawOverlayZone(g, overlay, zoneLabelFont);
                }

                if (zoneClipped.Width > 0 && zoneClipped.Height > 0)
                {
                    g.FillRectangle(zoneBrush, zoneClipped);
                    g.DrawRectangle(zonePen, zoneClipped.X, zoneClipped.Y, zoneClipped.Width, zoneClipped.Height);

                    foreach (PointF handle in GetHandlePoints(zone))
                    {
                        if (!_screenRect.Contains(handle))
                        {
                            continue;
                        }

                        g.FillEllipse(handleBrush, handle.X - HandleSize / 2, handle.Y - HandleSize / 2, HandleSize, HandleSize);
                    }
                }

                bool multi = visibleOverlays.Count > 0;
                string hint = _preview != null
                    ? (_zoom > 1.01f
                        ? $"Zoom {_zoom:0.#}× · wheel zoom · middle/right-drag pan · double-click reset"
                        : multi
                            ? "Held screenshot · drag blue zone · click other zone to edit it"
                            : "Held screenshot · wheel to zoom · drag blue zone")
                    : "Press Sample screenshot to hold a still for precise zone placement";
                SizeF hintSize = g.MeasureString(hint, labelFont);
                g.DrawString(hint, labelFont, labelBrush,
                    (Width - hintSize.Width) / 2f,
                    Math.Min(Height - hintSize.Height - 4, bezel.Bottom + 6));
            }
        }

        private List<ZoneOverlayInfo> GetOverlaysOnCurrentMonitor()
        {
            var list = new List<ZoneOverlayInfo>();
            foreach (ZoneOverlayInfo overlay in _overlays)
            {
                if (overlay.MonitorIndex == _monitorIndex)
                {
                    list.Add(overlay);
                }
            }

            return list;
        }

        private void DrawOverlayZone(Graphics g, ZoneOverlayInfo overlay, Font labelFont)
        {
            RectangleF rect = NormToScreen(overlay.X, overlay.Y, overlay.W, overlay.H);
            RectangleF clipped = RectangleF.Intersect(rect, _screenRect);
            if (clipped.Width <= 0 || clipped.Height <= 0)
            {
                return;
            }

            Color accent = OverlayPalette[Math.Abs(overlay.LightIndex) % OverlayPalette.Length];
            using var fill = new SolidBrush(Color.FromArgb(45, accent));
            using var pen = new Pen(Color.FromArgb(220, accent), 2f) { DashStyle = DashStyle.Dash };
            using var labelBg = new SolidBrush(Color.FromArgb(200, accent));
            using var labelFg = new SolidBrush(Color.FromArgb(20, 22, 28));

            g.FillRectangle(fill, clipped);
            g.DrawRectangle(pen, clipped.X, clipped.Y, clipped.Width, clipped.Height);

            string label = string.IsNullOrWhiteSpace(overlay.Label)
                ? (overlay.LightIndex + 1).ToString()
                : overlay.Label;
            SizeF labelSize = g.MeasureString(label, labelFont);
            float pad = 3f;
            float lx = Math.Clamp(clipped.X + 3, _screenRect.Left, Math.Max(_screenRect.Left, _screenRect.Right - labelSize.Width - pad * 2));
            float ly = Math.Clamp(clipped.Y + 3, _screenRect.Top, Math.Max(_screenRect.Top, _screenRect.Bottom - labelSize.Height - pad * 2));
            var badge = new RectangleF(lx, ly, labelSize.Width + pad * 2, labelSize.Height + 1);
            g.FillRectangle(labelBg, badge);
            g.DrawString(label, labelFont, labelFg, lx + pad, ly);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (!_screenRect.Contains(e.Location) && _screenRect.Width > 0)
            {
                // Still allow zoom if cursor is near the diagram.
            }

            PointF before = PanelToMonitorNorm(e.Location);
            float factor = e.Delta > 0 ? 1.25f : 1f / 1.25f;
            float newZoom = Math.Clamp(_zoom * factor, MinZoom, MaxZoom);
            if (Math.Abs(newZoom - _zoom) < 0.001f)
            {
                return;
            }

            _zoom = newZoom;
            ClampView();

            // Keep the point under the cursor stable.
            PointF after = PanelToMonitorNorm(e.Location);
            _viewX += before.X - after.X;
            _viewY += before.Y - after.Y;
            ClampView();
            Invalidate();
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button == MouseButtons.Left)
            {
                ResetView();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);

            if (e.Button == MouseButtons.Middle || e.Button == MouseButtons.Right)
            {
                if (_zoom > 1.01f)
                {
                    _dragHit = HitZone.Pan;
                    _dragStart = e.Location;
                    _dragStartViewX = _viewX;
                    _dragStartViewY = _viewY;
                    Capture = true;
                    Cursor = Cursors.SizeAll;
                }

                return;
            }

            if (e.Button != MouseButtons.Left)
            {
                return;
            }

            _dragHit = HitTest(e.Location);
            if (_dragHit == HitZone.None)
            {
                int overlayLight = HitTestOverlay(e.Location);
                if (overlayLight >= 0)
                {
                    OverlayZoneClicked?.Invoke(this, overlayLight);
                    return;
                }

                // Empty area while zoomed: start pan.
                if (_zoom > 1.01f && _screenRect.Contains(e.Location))
                {
                    _dragHit = HitZone.Pan;
                    _dragStart = e.Location;
                    _dragStartViewX = _viewX;
                    _dragStartViewY = _viewY;
                    Capture = true;
                    Cursor = Cursors.SizeAll;
                }

                return;
            }

            _dragStart = e.Location;
            _dragStartX = _zoneX;
            _dragStartY = _zoneY;
            _dragStartW = _zoneW;
            _dragStartH = _zoneH;
            Capture = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);

            if (_dragHit == HitZone.None)
            {
                Cursor = CursorForHit(HitTest(e.Location));
                return;
            }

            if (_screenRect.Width < 1 || _screenRect.Height < 1)
            {
                return;
            }

            if (_dragHit == HitZone.Pan)
            {
                float dxPx = e.X - _dragStart.X;
                float dyPx = e.Y - _dragStart.Y;
                _viewX = _dragStartViewX - (dxPx / _screenRect.Width) * ViewWidth;
                _viewY = _dragStartViewY - (dyPx / _screenRect.Height) * ViewHeight;
                ClampView();
                Invalidate();
                return;
            }

            double dx = ((e.X - _dragStart.X) / _screenRect.Width) * ViewWidth;
            double dy = ((e.Y - _dragStart.Y) / _screenRect.Height) * ViewHeight;

            double x = _dragStartX;
            double y = _dragStartY;
            double w = _dragStartW;
            double h = _dragStartH;

            switch (_dragHit)
            {
                case HitZone.Move:
                    x = _dragStartX + dx;
                    y = _dragStartY + dy;
                    break;
                case HitZone.ResizeE:
                    w = _dragStartW + dx;
                    break;
                case HitZone.ResizeW:
                    x = _dragStartX + dx;
                    w = _dragStartW - dx;
                    break;
                case HitZone.ResizeS:
                    h = _dragStartH + dy;
                    break;
                case HitZone.ResizeN:
                    y = _dragStartY + dy;
                    h = _dragStartH - dy;
                    break;
                case HitZone.ResizeSE:
                    w = _dragStartW + dx;
                    h = _dragStartH + dy;
                    break;
                case HitZone.ResizeSW:
                    x = _dragStartX + dx;
                    w = _dragStartW - dx;
                    h = _dragStartH + dy;
                    break;
                case HitZone.ResizeNE:
                    w = _dragStartW + dx;
                    y = _dragStartY + dy;
                    h = _dragStartH - dy;
                    break;
                case HitZone.ResizeNW:
                    x = _dragStartX + dx;
                    y = _dragStartY + dy;
                    w = _dragStartW - dx;
                    h = _dragStartH - dy;
                    break;
            }

            ClampAndSet(x, y, w, h);
            Invalidate();
            ZoneChanged?.Invoke(this, EventArgs.Empty);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            _dragHit = HitZone.None;
            Capture = false;
            Cursor = CursorForHit(HitTest(e.Location));
        }

        protected override void OnResize(EventArgs eventargs)
        {
            base.OnResize(eventargs);
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _preview?.Dispose();
                _preview = null;
            }

            base.Dispose(disposing);
        }

        private double ViewWidth => 1.0 / _zoom;
        private double ViewHeight => 1.0 / _zoom;

        private void ClampView()
        {
            double viewW = ViewWidth;
            double viewH = ViewHeight;
            _viewX = Math.Clamp(_viewX, 0, Math.Max(0, 1 - viewW));
            _viewY = Math.Clamp(_viewY, 0, Math.Max(0, 1 - viewH));
        }

        private void ClampAndSet(double x, double y, double w, double h)
        {
            w = Math.Clamp(w, MinNorm, 1);
            h = Math.Clamp(h, MinNorm, 1);
            x = Math.Clamp(x, 0, 1 - w);
            y = Math.Clamp(y, 0, 1 - h);
            _zoneX = x;
            _zoneY = y;
            _zoneW = w;
            _zoneH = h;
        }

        private RectangleF ComputeScreenRect()
        {
            Screen screen = ScreenSampler.GetScreen(_monitorIndex);
            float aspect = screen.Bounds.Width / (float)Math.Max(1, screen.Bounds.Height);

            float pad = 28f;
            float availW = Math.Max(40, Width - pad * 2);
            float availH = Math.Max(40, Height - pad * 2 - 18);

            float drawW = availW;
            float drawH = drawW / aspect;
            if (drawH > availH)
            {
                drawH = availH;
                drawW = drawH * aspect;
            }

            float left = (Width - drawW) / 2f;
            float top = pad + (availH - drawH) / 2f;
            return new RectangleF(left, top, drawW, drawH);
        }

        private RectangleF NormToScreen(double x, double y, double w, double h)
        {
            double viewW = ViewWidth;
            double viewH = ViewHeight;
            float left = _screenRect.X + (float)(((x - _viewX) / viewW) * _screenRect.Width);
            float top = _screenRect.Y + (float)(((y - _viewY) / viewH) * _screenRect.Height);
            float width = (float)((w / viewW) * _screenRect.Width);
            float height = (float)((h / viewH) * _screenRect.Height);
            return new RectangleF(left, top, width, height);
        }

        private PointF PanelToMonitorNorm(Point p)
        {
            if (_screenRect.Width < 1 || _screenRect.Height < 1)
            {
                return new PointF((float)_viewX, (float)_viewY);
            }

            double lx = (p.X - _screenRect.X) / _screenRect.Width;
            double ly = (p.Y - _screenRect.Y) / _screenRect.Height;
            return new PointF(
                (float)(_viewX + lx * ViewWidth),
                (float)(_viewY + ly * ViewHeight));
        }

        private HitZone HitTest(Point p)
        {
            RectangleF zone = NormToScreen(_zoneX, _zoneY, _zoneW, _zoneH);
            float hs = HandleSize + 2;

            // Prefer handles that are visible in the current view.
            if (Near(p, zone.Left, zone.Top, hs) && _screenRect.Contains(zone.Left, zone.Top)) return HitZone.ResizeNW;
            if (Near(p, zone.Right, zone.Top, hs) && _screenRect.Contains(zone.Right, zone.Top)) return HitZone.ResizeNE;
            if (Near(p, zone.Left, zone.Bottom, hs) && _screenRect.Contains(zone.Left, zone.Bottom)) return HitZone.ResizeSW;
            if (Near(p, zone.Right, zone.Bottom, hs) && _screenRect.Contains(zone.Right, zone.Bottom)) return HitZone.ResizeSE;
            if (Near(p, zone.Left + zone.Width / 2, zone.Top, hs) && _screenRect.Contains(zone.Left + zone.Width / 2, zone.Top)) return HitZone.ResizeN;
            if (Near(p, zone.Left + zone.Width / 2, zone.Bottom, hs) && _screenRect.Contains(zone.Left + zone.Width / 2, zone.Bottom)) return HitZone.ResizeS;
            if (Near(p, zone.Left, zone.Top + zone.Height / 2, hs) && _screenRect.Contains(zone.Left, zone.Top + zone.Height / 2)) return HitZone.ResizeW;
            if (Near(p, zone.Right, zone.Top + zone.Height / 2, hs) && _screenRect.Contains(zone.Right, zone.Top + zone.Height / 2)) return HitZone.ResizeE;

            RectangleF visibleZone = RectangleF.Intersect(zone, _screenRect);
            if (visibleZone.Width > 0 && visibleZone.Height > 0 && visibleZone.Contains(p))
            {
                return HitZone.Move;
            }

            return HitZone.None;
        }

        /// <summary>Returns LightIndex of an overlay under the point, or -1.</summary>
        private int HitTestOverlay(Point p)
        {
            // Prefer the topmost-drawn overlay when they overlap (later in list).
            for (int i = _overlays.Count - 1; i >= 0; i--)
            {
                ZoneOverlayInfo overlay = _overlays[i];
                if (overlay.MonitorIndex != _monitorIndex)
                {
                    continue;
                }

                RectangleF visible = RectangleF.Intersect(
                    NormToScreen(overlay.X, overlay.Y, overlay.W, overlay.H),
                    _screenRect);
                if (visible.Width > 0 && visible.Height > 0 && visible.Contains(p))
                {
                    return overlay.LightIndex;
                }
            }

            return -1;
        }

        private static bool Near(Point p, float x, float y, float radius)
        {
            float dx = p.X - x;
            float dy = p.Y - y;
            return dx * dx + dy * dy <= radius * radius;
        }

        private static PointF[] GetHandlePoints(RectangleF zone)
        {
            return new[]
            {
                new PointF(zone.Left, zone.Top),
                new PointF(zone.Right, zone.Top),
                new PointF(zone.Left, zone.Bottom),
                new PointF(zone.Right, zone.Bottom),
                new PointF(zone.Left + zone.Width / 2, zone.Top),
                new PointF(zone.Left + zone.Width / 2, zone.Bottom),
                new PointF(zone.Left, zone.Top + zone.Height / 2),
                new PointF(zone.Right, zone.Top + zone.Height / 2),
            };
        }

        private static Cursor CursorForHit(HitZone hit) => hit switch
        {
            HitZone.Move or HitZone.Pan => Cursors.SizeAll,
            HitZone.ResizeN or HitZone.ResizeS => Cursors.SizeNS,
            HitZone.ResizeW or HitZone.ResizeE => Cursors.SizeWE,
            HitZone.ResizeNW or HitZone.ResizeSE => Cursors.SizeNWSE,
            HitZone.ResizeNE or HitZone.ResizeSW => Cursors.SizeNESW,
            _ => Cursors.Default
        };

        private static void FillRoundRect(Graphics g, Brush brush, RectangleF rect, float radius)
        {
            using var path = new GraphicsPath();
            float d = radius * 2;
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            g.FillPath(brush, path);
        }
    }
}
