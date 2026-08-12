using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace HapticMotionAuraLight
{
    public class SettingsForm : Form
    {
        private readonly AppConfig _config;
        private readonly WledUdpController _udpController;
        private readonly List<WledLight> _workingLights;
        private string _workingProgressIp;

        private ListBox _lstLights = null!;
        private TextBox _txtIp = null!;
        private NumericUpDown _numLedCount = null!;
        private ComboBox _cmbProgressLight = null!;
        private NumericUpDown _numTimeout = null!;
        private NumericUpDown _numMaxBrightness = null!;
        private ComboBox _cmbAmbientMode = null!;
        private ComboBox _cmbAmbientStyle = null!;
        private Label _lblAmbientSelection = null!;
        private Panel _pnlFillColor = null!;
        private Panel _pnlHeadColor = null!;
        private Label _lblStatus = null!;
        private ScreenZonePanel _zonePanel = null!;
        private ComboBox _cmbMonitor = null!;
        private ComboBox _cmbZoneLight = null!;
        private Label _lblZoneLight = null!;
        private NumericUpDown _numMirrorHz = null!;
        private NumericUpDown _numSaturation = null!;
        private NumericUpDown _numGainR = null!;
        private NumericUpDown _numGainG = null!;
        private NumericUpDown _numGainB = null!;
        private CheckBox _chkReverseMirror = null!;
        private CheckBox _chkSampleOrNothing = null!;
        private NumericUpDown _numSampleTolerance = null!;
        private FlowLayoutPanel _pnlSampleSwatches = null!;
        private Label _lblSampleStatus = null!;
        private Panel _pnlLedPreview = null!;
        private Label _lblZoneInfo = null!;
        private CheckBox _chkEnableMirror = null!;
        private System.Windows.Forms.Timer? _previewTimer;
        private readonly ScreenSampler _previewSampler = new();
        private byte[] _previewRgb = Array.Empty<byte>();
        private int _ambientBeforeMirror = AmbientModes.Timeout;
        private bool _syncingAmbientUi;
        private int _syncingLightUiDepth;
        private bool SyncingLightUi => _syncingLightUiDepth > 0;
        private int _zoneLightIndex;
        private readonly List<SampleColor> _workingSamplePalette;

        private void BeginLightUiSync() => _syncingLightUiDepth++;

        private void EndLightUiSync()
        {
            if (_syncingLightUiDepth > 0)
            {
                _syncingLightUiDepth--;
            }
        }

        private Color _fillColor;
        private Color _headColor;
        private List<WledPreset> _ambientEffects = new();
        private List<WledPreset> _ambientPresets = new();
        private List<WledPreset> _ambientPalettes = new();

        public bool IsSaved { get; private set; }

        public SettingsForm(AppConfig config, WledUdpController udpController)
        {
            _config = config;
            _udpController = udpController;
            _fillColor = Color.FromArgb(config.FillR, config.FillG, config.FillB);
            _headColor = Color.FromArgb(config.HeadR, config.HeadG, config.HeadB);

            _workingLights = CloneLights(config.Lights);
            if (_workingLights.Count == 0 && !string.IsNullOrWhiteSpace(config.WledIp))
            {
                _workingLights.Add(new WledLight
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

            _workingProgressIp = config.ProgressLightIp;
            if (string.IsNullOrWhiteSpace(_workingProgressIp))
            {
                _workingProgressIp = _workingLights.FirstOrDefault(l => !string.IsNullOrWhiteSpace(l.Ip))?.Ip ?? "";
            }

            _workingSamplePalette = (config.SamplePalette ?? new List<SampleColor>())
                .Select(c => new SampleColor(c.R, c.G, c.B))
                .ToList();

            InitializeComponents();
            Shown += async (_, _) => await TryLoadPresetsAsync();
        }

        private static List<WledLight> CloneLights(IEnumerable<WledLight> source) =>
            source.Select(l => new WledLight
            {
                Ip = l.Ip,
                LedCount = l.LedCount,
                Name = l.Name,
                ScreenMonitorIndex = l.ScreenMonitorIndex,
                ScreenZoneX = l.ScreenZoneX,
                ScreenZoneY = l.ScreenZoneY,
                ScreenZoneW = l.ScreenZoneW,
                ScreenZoneH = l.ScreenZoneH,
                ScreenMirrorReverse = l.ScreenMirrorReverse
            }).ToList();

        private IEnumerable<WledLight> WorkingConnectedLights() =>
            _workingLights.Where(l => !string.IsNullOrWhiteSpace(l.Ip));

        private WledLight? FindWorkingLightByIp(string? ip)
        {
            if (string.IsNullOrWhiteSpace(ip))
            {
                return null;
            }

            string target = ip.Trim();
            return _workingLights.FirstOrDefault(l =>
                string.Equals(l.Ip?.Trim(), target, StringComparison.OrdinalIgnoreCase));
        }

        private void InitializeComponents()
        {
            Text = "HapticMotion Aura Light Settings";
            ClientSize = new Size(780, 820);
            MinimumSize = new Size(700, 680);
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = true;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            BackColor = Color.FromArgb(240, 242, 245);

            var pnlBottom = new TableLayoutPanel
            {
                Dock = DockStyle.Bottom,
                Height = 64,
                ColumnCount = 3,
                RowCount = 1,
                BackColor = Color.FromArgb(230, 233, 237),
                Padding = new Padding(16, 14, 16, 14)
            };
            pnlBottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            pnlBottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            pnlBottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var lblSaveHint = new Label
            {
                Text = "Click Save to keep settings after restart.",
                AutoSize = true,
                ForeColor = Color.DimGray,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 8, 16, 0)
            };

            var btnSave = new Button
            {
                Text = "Save",
                DialogResult = DialogResult.OK,
                Size = new Size(104, 36),
                BackColor = Color.FromArgb(0, 120, 215),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Margin = new Padding(0, 0, 10, 0),
                Anchor = AnchorStyles.Right
            };
            btnSave.FlatAppearance.BorderSize = 0;
            btnSave.Click += BtnSave_Click;

            var btnCancel = new Button
            {
                Text = "Cancel",
                DialogResult = DialogResult.Cancel,
                Size = new Size(104, 36),
                BackColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Margin = new Padding(0),
                Anchor = AnchorStyles.Right
            };
            btnCancel.FlatAppearance.BorderColor = Color.LightGray;

            pnlBottom.Controls.Add(lblSaveHint, 0, 0);
            pnlBottom.Controls.Add(btnSave, 1, 0);
            pnlBottom.Controls.Add(btnCancel, 2, 0);
            Controls.Add(pnlBottom);

            var tabControl = new TabControl
            {
                Dock = DockStyle.Fill,
                Padding = new Point(12, 6)
            };

            var tabSettings = new TabPage("Strip Configuration")
            {
                Padding = new Padding(16),
                BackColor = Color.White,
                UseVisualStyleBackColor = false
            };
            BuildSettingsTab(tabSettings);
            tabControl.TabPages.Add(tabSettings);

            var tabScreen = new TabPage("Screen Mirror")
            {
                Padding = new Padding(16),
                BackColor = Color.White,
                UseVisualStyleBackColor = false
            };
            BuildScreenMirrorTab(tabScreen);
            tabControl.TabPages.Add(tabScreen);

            var tabWifi = new TabPage("WLED Wi-Fi Setup")
            {
                Padding = new Padding(16),
                BackColor = Color.White,
                UseVisualStyleBackColor = false
            };
            BuildWifiTab(tabWifi);
            tabControl.TabPages.Add(tabWifi);

            tabControl.SelectedIndexChanged += (_, _) =>
            {
                if (tabControl.SelectedTab == tabScreen)
                {
                    RefreshZoneLightPicker();
                    StartPreviewTimer();
                }
                else
                {
                    StopPreviewTimer();
                }
            };

            Controls.Add(tabControl);
            tabControl.BringToFront();

            AcceptButton = btnSave;
            CancelButton = btnCancel;
            FormClosing += SettingsForm_FormClosing;
            FormClosed += (_, _) =>
            {
                StopPreviewTimer();
                _previewSampler.Dispose();
            };
        }

        private static Label FieldLabel(string text) => new()
        {
            Text = text,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 10, 12, 10)
        };

        private void BuildSettingsTab(TabPage page)
        {
            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 12,
                Padding = new Padding(4)
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 180F));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            for (int i = 0; i < 11; i++)
            {
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            }
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            layout.Controls.Add(FieldLabel("Lights"), 0, 0);
            var lightsBlock = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                AutoSize = true,
                Margin = new Padding(0, 6, 0, 6)
            };
            lightsBlock.RowStyles.Add(new RowStyle(SizeType.Absolute, 96F));
            lightsBlock.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            _lstLights = new ListBox
            {
                Dock = DockStyle.Fill,
                IntegralHeight = false
            };
            _lstLights.SelectedIndexChanged += (_, _) => OnSelectedLightChanged();
            lightsBlock.Controls.Add(_lstLights, 0, 0);

            var lightButtons = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                AutoSize = true,
                WrapContents = false,
                Margin = new Padding(0, 6, 0, 0)
            };
            var btnAddLight = new Button
            {
                Text = "Add light",
                AutoSize = true,
                MinimumSize = new Size(100, 30),
                FlatStyle = FlatStyle.System,
                Margin = new Padding(0, 0, 10, 0)
            };
            btnAddLight.Click += (_, _) => AddLight();
            var btnRemoveLight = new Button
            {
                Text = "Remove",
                AutoSize = true,
                MinimumSize = new Size(90, 30),
                FlatStyle = FlatStyle.System
            };
            btnRemoveLight.Click += (_, _) => RemoveSelectedLight();
            lightButtons.Controls.Add(btnAddLight);
            lightButtons.Controls.Add(btnRemoveLight);
            lightsBlock.Controls.Add(lightButtons, 0, 1);
            layout.Controls.Add(lightsBlock, 1, 0);

            layout.Controls.Add(FieldLabel("Selected IP / Hostname"), 0, 1);
            _txtIp = new TextBox
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 6, 0, 6)
            };
            _txtIp.Leave += (_, _) => PersistSelectedLightFields();
            layout.Controls.Add(_txtIp, 1, 1);

            layout.Controls.Add(FieldLabel("LED Count (selected)"), 0, 2);
            _numLedCount = new NumericUpDown
            {
                Minimum = 1,
                Maximum = 1000,
                Value = 35,
                Width = 120,
                Margin = new Padding(0, 6, 0, 6),
                Anchor = AnchorStyles.Left
            };
            _numLedCount.ValueChanged += (_, _) =>
            {
                if (!SyncingLightUi)
                {
                    PersistSelectedLightFields();
                }
            };
            layout.Controls.Add(_numLedCount, 1, 2);

            layout.Controls.Add(FieldLabel("Steam progress light"), 0, 3);
            _cmbProgressLight = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 6, 0, 6)
            };
            layout.Controls.Add(_cmbProgressLight, 1, 3);

            layout.Controls.Add(FieldLabel("WLED Timeout (sec)"), 0, 4);
            _numTimeout = new NumericUpDown
            {
                Minimum = 1,
                Maximum = 60,
                Value = _config.TimeoutS,
                Width = 120,
                Margin = new Padding(0, 6, 0, 6),
                Anchor = AnchorStyles.Left
            };
            layout.Controls.Add(_numTimeout, 1, 4);

            layout.Controls.Add(FieldLabel("Max Brightness (%)"), 0, 5);
            _numMaxBrightness = new NumericUpDown
            {
                Minimum = 0,
                Maximum = 100,
                Value = Math.Clamp((int)Math.Round(_config.MaxBrightness / 255.0 * 100), 0, 100),
                Width = 120,
                Margin = new Padding(0, 6, 0, 6),
                Anchor = AnchorStyles.Left
            };
            layout.Controls.Add(_numMaxBrightness, 1, 5);

            layout.Controls.Add(FieldLabel("Ambient when idle"), 0, 6);
            _cmbAmbientMode = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 6, 0, 6)
            };
            _cmbAmbientMode.Items.Add("WLED default (UDP timeout)");
            _cmbAmbientMode.Items.Add("Effect style");
            _cmbAmbientMode.Items.Add("Palette");
            _cmbAmbientMode.Items.Add("Saved preset");
            _cmbAmbientMode.Items.Add("Screen mirror (sample zone)");
            _cmbAmbientMode.SelectedIndex = Math.Clamp(_config.AmbientMode, 0, 4);
            if (_config.AmbientMode != AmbientModes.ScreenMirror)
            {
                _ambientBeforeMirror = _config.AmbientMode;
            }
            _cmbAmbientMode.SelectedIndexChanged += (_, _) =>
            {
                if (_syncingAmbientUi)
                {
                    return;
                }

                int mode = GetSelectedAmbientMode();
                if (mode != AmbientModes.ScreenMirror)
                {
                    _ambientBeforeMirror = mode;
                }

                UpdateAmbientStyleControls();
                SyncEnableMirrorCheckbox();
            };
            layout.Controls.Add(_cmbAmbientMode, 1, 6);

            _lblAmbientSelection = FieldLabel("Effect");
            layout.Controls.Add(_lblAmbientSelection, 0, 7);
            _cmbAmbientStyle = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 6, 0, 6)
            };
            layout.Controls.Add(_cmbAmbientStyle, 1, 7);

            layout.Controls.Add(FieldLabel("Progress Fill Color"), 0, 8);
            layout.Controls.Add(BuildColorRow(ref _pnlFillColor, _fillColor, c =>
            {
                _fillColor = c;
                _pnlFillColor.BackColor = c;
            }), 1, 8);

            layout.Controls.Add(FieldLabel("Leading Head Color"), 0, 9);
            layout.Controls.Add(BuildColorRow(ref _pnlHeadColor, _headColor, c =>
            {
                _headColor = c;
                _pnlHeadColor.BackColor = c;
            }), 1, 9);

            var pnlTestButtons = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                AutoSize = true,
                Margin = new Padding(0, 10, 0, 6)
            };
            var btnTestConn = new Button
            {
                Text = "Pair Test (Ping)",
                AutoSize = true,
                MinimumSize = new Size(140, 34),
                FlatStyle = FlatStyle.System,
                Margin = new Padding(0, 0, 12, 0)
            };
            btnTestConn.Click += async (_, _) => await TestWledConnection();
            var btnTestLights = new Button
            {
                Text = "Test Strip Lights",
                AutoSize = true,
                MinimumSize = new Size(140, 34),
                FlatStyle = FlatStyle.System
            };
            btnTestLights.Click += async (_, _) => await TriggerTestPattern();
            pnlTestButtons.Controls.Add(btnTestConn);
            pnlTestButtons.Controls.Add(btnTestLights);
            layout.Controls.Add(new Label { AutoSize = true }, 0, 10);
            layout.Controls.Add(pnlTestButtons, 1, 10);

            layout.Controls.Add(FieldLabel("Status"), 0, 11);
            _lblStatus = new Label
            {
                Text = "Add a light by IP, then pair-test.",
                ForeColor = Color.Gray,
                Dock = DockStyle.Fill,
                AutoSize = false,
                MinimumSize = new Size(0, 56),
                Margin = new Padding(0, 6, 0, 6)
            };
            layout.Controls.Add(_lblStatus, 1, 11);

            page.Controls.Add(layout);
            RefreshLightsList(selectIp: _workingProgressIp);
            UpdateAmbientStyleControls();
        }

        private static Control BuildColorRow(ref Panel swatch, Color initial, Action<Color> onChosen)
        {
            var row = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                AutoSize = true,
                Margin = new Padding(0, 6, 0, 6)
            };
            swatch = new Panel
            {
                Width = 56,
                Height = 28,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = initial,
                Margin = new Padding(0, 2, 12, 2)
            };
            Panel capturedSwatch = swatch;
            var btn = new Button
            {
                Text = "Choose…",
                AutoSize = true,
                MinimumSize = new Size(96, 30),
                FlatStyle = FlatStyle.System
            };
            btn.Click += (_, _) =>
            {
                using var cd = new ColorDialog { Color = capturedSwatch.BackColor };
                if (cd.ShowDialog() == DialogResult.OK)
                {
                    onChosen(cd.Color);
                }
            };
            row.Controls.Add(swatch);
            row.Controls.Add(btn);
            return row;
        }

        private void BuildScreenMirrorTab(TabPage page)
        {
            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 10,
                Padding = new Padding(0)
            };
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var enableBlock = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 14)
            };
            _chkEnableMirror = new CheckBox
            {
                Text = "Enable screen mirror when idle (applies to all lights)",
                AutoSize = true,
                Checked = _config.AmbientMode == AmbientModes.ScreenMirror,
                Margin = new Padding(0, 0, 0, 4)
            };
            _chkEnableMirror.CheckedChanged += EnableMirror_CheckedChanged;
            enableBlock.Controls.Add(_chkEnableMirror, 0, 0);
            enableBlock.Controls.Add(new Label
            {
                Text = "While this tab is open, sampled colors stream live to all lights for preview. With 2+ lights, every zone on this monitor is drawn at once — blue is the one you edit; click another zone (or use Zone for light) to switch.",
                AutoSize = true,
                ForeColor = Color.DimGray,
                Margin = new Padding(22, 0, 0, 0)
            }, 0, 1);
            layout.Controls.Add(enableBlock, 0, 0);

            var zoneLightRow = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 12)
            };
            zoneLightRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110F));
            zoneLightRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            _lblZoneLight = new Label
            {
                Text = "Zone for light",
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 10, 8, 10)
            };
            zoneLightRow.Controls.Add(_lblZoneLight, 0, 0);
            _cmbZoneLight = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 6, 0, 6)
            };
            _cmbZoneLight.SelectedIndexChanged += (_, _) => OnZoneLightChanged();
            zoneLightRow.Controls.Add(_cmbZoneLight, 1, 0);
            layout.Controls.Add(zoneLightRow, 0, 1);

            var monitorRow = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 12)
            };
            monitorRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90F));
            monitorRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            monitorRow.Controls.Add(new Label
            {
                Text = "Monitor",
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 10, 8, 10)
            }, 0, 0);
            _cmbMonitor = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 6, 0, 6)
            };
            PopulateMonitors();
            _cmbMonitor.SelectedIndexChanged += (_, _) =>
            {
                if (SyncingLightUi)
                {
                    return;
                }

                if (_cmbMonitor.SelectedIndex >= 0 && _zonePanel != null)
                {
                    _zonePanel.SetMonitorIndex(_cmbMonitor.SelectedIndex);
                    PersistZoneToSelectedLight();
                    UpdateZoneInfo();
                }
            };
            monitorRow.Controls.Add(_cmbMonitor, 1, 0);
            layout.Controls.Add(monitorRow, 0, 2);

            var optionsRow = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 6,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 10)
            };
            optionsRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            optionsRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            optionsRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            optionsRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            optionsRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            optionsRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            optionsRow.Controls.Add(new Label
            {
                Text = "Sample rate (Hz)",
                AutoSize = true,
                Margin = new Padding(0, 10, 8, 10)
            }, 0, 0);
            _numMirrorHz = new NumericUpDown
            {
                Minimum = 5,
                Maximum = 30,
                Value = Math.Clamp(_config.ScreenMirrorHz, 5, 30),
                Width = 72,
                Margin = new Padding(0, 6, 24, 6)
            };
            optionsRow.Controls.Add(_numMirrorHz, 1, 0);

            optionsRow.Controls.Add(new Label
            {
                Text = "Saturation",
                AutoSize = true,
                Margin = new Padding(0, 10, 8, 10)
            }, 2, 0);
            _numSaturation = new NumericUpDown
            {
                Minimum = 0.5M,
                Maximum = 3.0M,
                DecimalPlaces = 1,
                Increment = 0.1M,
                Value = (decimal)Math.Clamp(_config.ScreenMirrorSaturation, 0.5, 3.0),
                Width = 72,
                Margin = new Padding(0, 6, 24, 6)
            };
            optionsRow.Controls.Add(_numSaturation, 3, 0);

            _chkReverseMirror = new CheckBox
            {
                Text = "Reverse LEDs",
                AutoSize = true,
                Checked = false,
                Margin = new Padding(0, 8, 16, 0)
            };
            _chkReverseMirror.CheckedChanged += (_, _) =>
            {
                if (!SyncingLightUi)
                {
                    PersistZoneToSelectedLight();
                }
            };
            optionsRow.Controls.Add(_chkReverseMirror, 4, 0);
            optionsRow.Controls.Add(new Label
            {
                Text = "Raise saturation if colors look washed out.",
                AutoSize = true,
                ForeColor = Color.DimGray,
                Margin = new Padding(0, 10, 0, 10)
            }, 5, 0);
            layout.Controls.Add(optionsRow, 0, 3);

            var wbRow = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 8,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 10)
            };
            for (int i = 0; i < 7; i++)
            {
                wbRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            }
            wbRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            wbRow.Controls.Add(new Label
            {
                Text = "White balance",
                AutoSize = true,
                Margin = new Padding(0, 10, 12, 10)
            }, 0, 0);

            _numGainR = CreateGainSpinner(_config.ScreenMirrorGainR);
            _numGainG = CreateGainSpinner(_config.ScreenMirrorGainG);
            _numGainB = CreateGainSpinner(_config.ScreenMirrorGainB);

            wbRow.Controls.Add(new Label { Text = "R", AutoSize = true, Margin = new Padding(0, 10, 4, 10) }, 1, 0);
            wbRow.Controls.Add(_numGainR, 2, 0);
            wbRow.Controls.Add(new Label { Text = "G", AutoSize = true, Margin = new Padding(12, 10, 4, 10) }, 3, 0);
            wbRow.Controls.Add(_numGainG, 4, 0);
            wbRow.Controls.Add(new Label { Text = "B", AutoSize = true, Margin = new Padding(12, 10, 4, 10) }, 5, 0);
            wbRow.Controls.Add(_numGainB, 6, 0);
            wbRow.Controls.Add(new Label
            {
                Text = "Lower B if white looks too blue.",
                AutoSize = true,
                ForeColor = Color.DimGray,
                Margin = new Padding(16, 10, 0, 10)
            }, 7, 0);
            layout.Controls.Add(wbRow, 0, 4);

            layout.Controls.Add(BuildSampleOrNothingBlock(), 0, 5);

            var zoneHelpRow = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 10)
            };
            zoneHelpRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            zoneHelpRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            zoneHelpRow.Controls.Add(new Label
            {
                Text = "Press Sample screenshot to capture and hold a still of the monitor (no continuous capture). Then zoom/pan and drag the blue (active) zone. Other lights on this monitor show as dashed labeled zones. Move this window aside before sampling if it covers the area.",
                AutoSize = true,
                ForeColor = Color.DimGray,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 6, 12, 0)
            }, 0, 0);
            var btnRefreshShot = new Button
            {
                Text = "Sample screenshot",
                AutoSize = true,
                MinimumSize = new Size(140, 30),
                FlatStyle = FlatStyle.System,
                Anchor = AnchorStyles.Right
            };
            btnRefreshShot.Click += (_, _) => _zonePanel?.RefreshScreenshot();
            zoneHelpRow.Controls.Add(btnRefreshShot, 1, 0);
            layout.Controls.Add(zoneHelpRow, 0, 6);

            _zonePanel = new ScreenZonePanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 0, 10),
                MinimumSize = new Size(240, 200)
            };
            _zonePanel.ZoneChanged += (_, _) =>
            {
                PersistZoneToSelectedLight();
                UpdateZoneInfo();
            };
            _zonePanel.OverlayZoneClicked += (_, lightIndex) => OnOverlayZoneClicked(lightIndex);
            layout.Controls.Add(_zonePanel, 0, 7);

            _lblZoneInfo = new Label
            {
                AutoSize = true,
                ForeColor = Color.FromArgb(60, 70, 80),
                Margin = new Padding(0, 0, 0, 10)
            };
            layout.Controls.Add(_lblZoneInfo, 0, 8);

            var previewRow = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                AutoSize = true,
                MinimumSize = new Size(0, 40),
                Margin = new Padding(0)
            };
            previewRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            previewRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            previewRow.Controls.Add(new Label
            {
                Text = "Live LED preview",
                AutoSize = true,
                Margin = new Padding(0, 10, 14, 10)
            }, 0, 0);
            _pnlLedPreview = new Panel
            {
                Height = 30,
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Color.Black,
                Margin = new Padding(0, 6, 0, 6)
            };
            _pnlLedPreview.Paint += PnlLedPreview_Paint;
            previewRow.Controls.Add(_pnlLedPreview, 1, 0);
            layout.Controls.Add(previewRow, 0, 9);

            page.Controls.Add(layout);
            RefreshZoneLightPicker();
            RefreshSampleSwatches();
            UpdateZoneInfo();
        }

        private Control BuildSampleOrNothingBlock()
        {
            var block = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 12)
            };

            _chkSampleOrNothing = new CheckBox
            {
                Text = "Sample or nothing — only show colors from a captured sample; everything else drops to black",
                AutoSize = true,
                Checked = _config.SampleOrNothingEnabled,
                Margin = new Padding(0, 0, 0, 6)
            };
            block.Controls.Add(_chkSampleOrNothing, 0, 0);

            var row = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 5,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 6)
            };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            var btnCapture = new Button
            {
                Text = "Capture sample from current zone",
                AutoSize = true,
                MinimumSize = new Size(220, 30),
                FlatStyle = FlatStyle.System,
                Margin = new Padding(0, 0, 10, 0)
            };
            btnCapture.Click += (_, _) => CaptureSampleFromCurrentZone();
            row.Controls.Add(btnCapture, 0, 0);

            var btnClear = new Button
            {
                Text = "Clear sample",
                AutoSize = true,
                MinimumSize = new Size(100, 30),
                FlatStyle = FlatStyle.System,
                Margin = new Padding(0, 0, 16, 0)
            };
            btnClear.Click += (_, _) =>
            {
                _workingSamplePalette.Clear();
                RefreshSampleSwatches();
            };
            row.Controls.Add(btnClear, 1, 0);

            row.Controls.Add(new Label
            {
                Text = "Match tolerance",
                AutoSize = true,
                Margin = new Padding(0, 8, 8, 0)
            }, 2, 0);
            _numSampleTolerance = new NumericUpDown
            {
                Minimum = 1,
                Maximum = 180,
                Value = Math.Clamp(_config.SampleOrNothingTolerance, 1, 180),
                Width = 72,
                Margin = new Padding(0, 4, 12, 0)
            };
            row.Controls.Add(_numSampleTolerance, 3, 0);
            row.Controls.Add(new Label
            {
                Text = "Higher = looser match. Frame the UI colors in the zone, then Capture.",
                AutoSize = true,
                ForeColor = Color.DimGray,
                Margin = new Padding(0, 8, 0, 0)
            }, 4, 0);
            block.Controls.Add(row, 0, 1);

            _pnlSampleSwatches = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                WrapContents = true,
                MinimumSize = new Size(0, 28),
                Margin = new Padding(0, 0, 0, 4)
            };
            block.Controls.Add(_pnlSampleSwatches, 0, 2);

            _lblSampleStatus = new Label
            {
                AutoSize = true,
                ForeColor = Color.DimGray,
                Margin = new Padding(0, 0, 0, 0)
            };
            block.Controls.Add(_lblSampleStatus, 0, 3);
            return block;
        }

        private void RefreshSampleSwatches()
        {
            if (_pnlSampleSwatches == null)
            {
                return;
            }

            _pnlSampleSwatches.Controls.Clear();
            foreach (SampleColor sample in _workingSamplePalette)
            {
                _pnlSampleSwatches.Controls.Add(new Panel
                {
                    Width = 22,
                    Height = 22,
                    Margin = new Padding(0, 0, 6, 4),
                    BorderStyle = BorderStyle.FixedSingle,
                    BackColor = Color.FromArgb(sample.R, sample.G, sample.B)
                });
            }

            if (_lblSampleStatus != null)
            {
                _lblSampleStatus.Text = _workingSamplePalette.Count == 0
                    ? "No sample captured yet."
                    : $"Sample palette: {_workingSamplePalette.Count} color(s).";
            }
        }

        private void CaptureSampleFromCurrentZone()
        {
            PersistZoneToSelectedLight();
            WledLight? light = GetZoneEditLight();
            if (light == null)
            {
                MessageBox.Show("Add a light and set a zone first.", "Sample or nothing", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            Rectangle zone = ScreenSampler.GetZonePixels(light);
            var captured = new List<SampleColor>();
            if (!_previewSampler.TryCaptureSamplePalette(zone, captured))
            {
                MessageBox.Show(
                    "Could not capture colors from the current zone.\nMake sure the zone covers visible UI colors (not just black).",
                    "Sample or nothing",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            _workingSamplePalette.Clear();
            _workingSamplePalette.AddRange(captured);
            if (!_chkSampleOrNothing.Checked)
            {
                _chkSampleOrNothing.Checked = true;
            }

            RefreshSampleSwatches();
            _lblSampleStatus.Text = $"Captured {_workingSamplePalette.Count} color(s) from the current zone.";
            _lblSampleStatus.ForeColor = Color.ForestGreen;
        }

        private static NumericUpDown CreateGainSpinner(double value) => new()
        {
            Minimum = 0.2M,
            Maximum = 2.5M,
            DecimalPlaces = 2,
            Increment = 0.05M,
            Value = (decimal)Math.Clamp(value, 0.2, 2.5),
            Width = 72,
            Margin = new Padding(0, 6, 0, 6)
        };

        private void RefreshLightsList(string? selectIp = null)
        {
            BeginLightUiSync();
            try
            {
                string? keepIp = selectIp;
                if (string.IsNullOrWhiteSpace(keepIp) && _lstLights.SelectedIndex >= 0 && _lstLights.SelectedIndex < _workingLights.Count)
                {
                    keepIp = _workingLights[_lstLights.SelectedIndex].Ip;
                }

                _lstLights.Items.Clear();
                foreach (WledLight light in _workingLights)
                {
                    _lstLights.Items.Add(string.IsNullOrWhiteSpace(light.Ip) ? "(empty)" : light.DisplayName);
                }

                int select = 0;
                if (!string.IsNullOrWhiteSpace(keepIp))
                {
                    for (int i = 0; i < _workingLights.Count; i++)
                    {
                        if (string.Equals(_workingLights[i].Ip, keepIp, StringComparison.OrdinalIgnoreCase))
                        {
                            select = i;
                            break;
                        }
                    }
                }

                if (_lstLights.Items.Count > 0)
                {
                    _lstLights.SelectedIndex = Math.Clamp(select, 0, _lstLights.Items.Count - 1);
                }

                RefreshProgressLightCombo();
                LoadSelectedLightIntoFields();
                RefreshZoneLightPicker();
            }
            finally
            {
                EndLightUiSync();
            }
        }

        private void RefreshProgressLightCombo()
        {
            string previous = _cmbProgressLight.SelectedItem as string
                ?? _workingProgressIp
                ?? "";

            _cmbProgressLight.Items.Clear();
            foreach (WledLight light in WorkingConnectedLights())
            {
                _cmbProgressLight.Items.Add(light.Ip);
            }

            if (_cmbProgressLight.Items.Count == 0)
            {
                return;
            }

            int idx = 0;
            for (int i = 0; i < _cmbProgressLight.Items.Count; i++)
            {
                if (string.Equals(_cmbProgressLight.Items[i]?.ToString(), previous, StringComparison.OrdinalIgnoreCase))
                {
                    idx = i;
                    break;
                }
            }

            _cmbProgressLight.SelectedIndex = idx;
        }

        private void OnSelectedLightChanged()
        {
            if (SyncingLightUi)
            {
                return;
            }

            LoadSelectedLightIntoFields();
        }

        private void LoadSelectedLightIntoFields()
        {
            if (_lstLights.SelectedIndex < 0 || _lstLights.SelectedIndex >= _workingLights.Count)
            {
                _txtIp.Text = "";
                _numLedCount.Value = 35;
                return;
            }

            BeginLightUiSync();
            try
            {
                WledLight light = _workingLights[_lstLights.SelectedIndex];
                _txtIp.Text = light.Ip;
                _numLedCount.Value = Math.Clamp(light.LedCount, 1, 1000);
            }
            finally
            {
                EndLightUiSync();
            }
        }

        private void PersistSelectedLightFields()
        {
            if (SyncingLightUi || _lstLights.SelectedIndex < 0 || _lstLights.SelectedIndex >= _workingLights.Count)
            {
                return;
            }

            WledLight light = _workingLights[_lstLights.SelectedIndex];
            string oldIp = light.Ip;
            light.Ip = _txtIp.Text.Trim();
            light.LedCount = (int)_numLedCount.Value;

            if (string.Equals(_workingProgressIp, oldIp, StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(light.Ip))
            {
                _workingProgressIp = light.Ip;
            }

            int idx = _lstLights.SelectedIndex;
            BeginLightUiSync();
            try
            {
                _lstLights.Items[idx] = string.IsNullOrWhiteSpace(light.Ip) ? "(empty)" : light.DisplayName;
                RefreshProgressLightCombo();
                RefreshZoneLightPicker();
            }
            finally
            {
                EndLightUiSync();
                if (_lstLights.Items.Count > idx)
                {
                    _lstLights.SelectedIndex = idx;
                }
            }
        }

        private void AddLight()
        {
            string? ip = PromptForIp(_workingLights.Count == 0
                ? "Enter the WLED IP address for this light:"
                : "Enter the IP address for the additional light:");
            if (ip == null)
            {
                return;
            }

            if (FindWorkingLightByIp(ip) != null)
            {
                MessageBox.Show("That IP is already in the lights list.", "Add Light", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var light = new WledLight { Ip = ip, LedCount = 35 };
            AppConfig.ApplyDefaultMirrorZone(light, _workingLights.Count);
            _workingLights.Add(light);

            if (string.IsNullOrWhiteSpace(_workingProgressIp))
            {
                _workingProgressIp = ip;
            }

            RefreshLightsList(selectIp: ip);
            _lblStatus.Text = $"Added light {ip}. Pair-test recommended.";
            _lblStatus.ForeColor = Color.DimGray;
        }

        private void RemoveSelectedLight()
        {
            if (_lstLights.SelectedIndex < 0 || _lstLights.SelectedIndex >= _workingLights.Count)
            {
                return;
            }

            if (_workingLights.Count <= 1)
            {
                MessageBox.Show("Keep at least one light, or clear the IP if unused.", "Remove Light", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string removedIp = _workingLights[_lstLights.SelectedIndex].Ip;
            _workingLights.RemoveAt(_lstLights.SelectedIndex);

            if (string.Equals(_workingProgressIp, removedIp, StringComparison.OrdinalIgnoreCase))
            {
                _workingProgressIp = WorkingConnectedLights().FirstOrDefault()?.Ip ?? "";
            }

            RefreshLightsList();
        }

        private static string? PromptForIp(string message)
        {
            using var form = new Form
            {
                Text = "Add light",
                FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterParent,
                ClientSize = new Size(360, 130),
                MaximizeBox = false,
                MinimizeBox = false,
                ShowInTaskbar = false,
                Font = new Font("Segoe UI", 9F)
            };

            var lbl = new Label
            {
                Text = message,
                AutoSize = false,
                Location = new Point(14, 14),
                Size = new Size(330, 36)
            };
            var txt = new TextBox
            {
                Location = new Point(14, 54),
                Width = 330
            };
            var btnOk = new Button
            {
                Text = "Add",
                DialogResult = DialogResult.OK,
                Location = new Point(178, 90),
                Size = new Size(80, 28)
            };
            var btnCancel = new Button
            {
                Text = "Cancel",
                DialogResult = DialogResult.Cancel,
                Location = new Point(264, 90),
                Size = new Size(80, 28)
            };
            form.Controls.Add(lbl);
            form.Controls.Add(txt);
            form.Controls.Add(btnOk);
            form.Controls.Add(btnCancel);
            form.AcceptButton = btnOk;
            form.CancelButton = btnCancel;

            if (form.ShowDialog() != DialogResult.OK)
            {
                return null;
            }

            string ip = txt.Text.Trim();
            return string.IsNullOrEmpty(ip) ? null : ip;
        }

        private void RefreshZoneLightPicker()
        {
            if (_cmbZoneLight == null)
            {
                return;
            }

            BeginLightUiSync();
            try
            {
                string? keepIp = null;
                if (_cmbZoneLight.SelectedIndex >= 0 && _cmbZoneLight.SelectedIndex < _workingLights.Count)
                {
                    keepIp = _workingLights[_cmbZoneLight.SelectedIndex].Ip;
                }
                else if (_zoneLightIndex >= 0 && _zoneLightIndex < _workingLights.Count)
                {
                    keepIp = _workingLights[_zoneLightIndex].Ip;
                }

                _cmbZoneLight.Items.Clear();
                for (int i = 0; i < _workingLights.Count; i++)
                {
                    WledLight light = _workingLights[i];
                    string label = string.IsNullOrWhiteSpace(light.Ip) ? "(empty)" : light.DisplayName;
                    _cmbZoneLight.Items.Add($"{i + 1}. {label}");
                }

                bool multi = _workingLights.Count > 1;
                _cmbZoneLight.Enabled = multi;
                _lblZoneLight.Enabled = multi;
                _lblZoneLight.Text = multi
                    ? "Zone for light (each keeps its own)"
                    : "Zone for light (add 2+ lights for more zones)";

                if (_cmbZoneLight.Items.Count == 0)
                {
                    return;
                }

                int select = 0;
                if (!string.IsNullOrWhiteSpace(keepIp))
                {
                    for (int i = 0; i < _workingLights.Count; i++)
                    {
                        if (string.Equals(_workingLights[i].Ip, keepIp, StringComparison.OrdinalIgnoreCase))
                        {
                            select = i;
                            break;
                        }
                    }
                }

                _cmbZoneLight.SelectedIndex = Math.Clamp(select, 0, _cmbZoneLight.Items.Count - 1);
                _zoneLightIndex = _cmbZoneLight.SelectedIndex;
                LoadZoneFromLight(_zoneLightIndex);
            }
            finally
            {
                EndLightUiSync();
            }
        }

        private void OnZoneLightChanged()
        {
            if (SyncingLightUi || _cmbZoneLight == null)
            {
                return;
            }

            // SelectedIndex already points at the new light — save the panel to the previous one.
            PersistZoneToLight(_zoneLightIndex);
            _zoneLightIndex = _cmbZoneLight.SelectedIndex;
            LoadZoneFromLight(_zoneLightIndex);
        }

        private void OnOverlayZoneClicked(int lightIndex)
        {
            if (SyncingLightUi || _cmbZoneLight == null)
            {
                return;
            }

            if (lightIndex < 0 || lightIndex >= _cmbZoneLight.Items.Count || lightIndex == _cmbZoneLight.SelectedIndex)
            {
                return;
            }

            _cmbZoneLight.SelectedIndex = lightIndex;
        }

        private void LoadZoneFromLight(int index)
        {
            if (_zonePanel == null || index < 0 || index >= _workingLights.Count)
            {
                return;
            }

            WledLight light = _workingLights[index];
            BeginLightUiSync();
            try
            {
                int monitor = Math.Clamp(light.ScreenMonitorIndex, 0, Math.Max(0, _cmbMonitor.Items.Count - 1));
                if (_cmbMonitor.Items.Count > 0)
                {
                    _cmbMonitor.SelectedIndex = monitor;
                }

                _chkReverseMirror.Checked = light.ScreenMirrorReverse;
                _zonePanel.SetZone(
                    light.ScreenZoneX,
                    light.ScreenZoneY,
                    light.ScreenZoneW,
                    light.ScreenZoneH,
                    monitor);
                RefreshZoneOverlays();
                UpdateZoneInfo();
            }
            finally
            {
                EndLightUiSync();
            }
        }

        private void PersistZoneToSelectedLight()
        {
            // Prefer the light currently being edited (_zoneLightIndex), not just combo SelectedIndex,
            // so Save / drag / reverse never write into the wrong light after a switch.
            int index = _zoneLightIndex;
            if (index < 0 || index >= _workingLights.Count)
            {
                index = _cmbZoneLight?.SelectedIndex ?? -1;
            }

            PersistZoneToLight(index);
        }

        private void PersistZoneToLight(int index)
        {
            if (SyncingLightUi || _zonePanel == null)
            {
                return;
            }

            if (index < 0 || index >= _workingLights.Count)
            {
                return;
            }

            WledLight light = _workingLights[index];
            light.ScreenZoneX = _zonePanel.ZoneX;
            light.ScreenZoneY = _zonePanel.ZoneY;
            light.ScreenZoneW = _zonePanel.ZoneW;
            light.ScreenZoneH = _zonePanel.ZoneH;
            light.ScreenMonitorIndex = _cmbMonitor.SelectedIndex >= 0 ? _cmbMonitor.SelectedIndex : 0;
            light.ScreenMirrorReverse = _chkReverseMirror?.Checked ?? false;
            RefreshZoneOverlays();
        }

        /// <summary>Draw every other light's zone on the diagram (same monitor as the active edit).</summary>
        private void RefreshZoneOverlays()
        {
            if (_zonePanel == null)
            {
                return;
            }

            int active = _zoneLightIndex;
            if (active < 0 || active >= _workingLights.Count)
            {
                active = _cmbZoneLight?.SelectedIndex ?? -1;
            }

            var overlays = new List<ZoneOverlayInfo>();
            for (int i = 0; i < _workingLights.Count; i++)
            {
                if (i == active)
                {
                    continue;
                }

                WledLight light = _workingLights[i];
                string name = string.IsNullOrWhiteSpace(light.Ip) ? "(empty)" : light.Ip;
                overlays.Add(new ZoneOverlayInfo
                {
                    LightIndex = i,
                    Label = $"{i + 1}. {name}",
                    MonitorIndex = light.ScreenMonitorIndex,
                    X = light.ScreenZoneX,
                    Y = light.ScreenZoneY,
                    W = light.ScreenZoneW,
                    H = light.ScreenZoneH
                });
            }

            _zonePanel.SetOverlays(overlays);
        }

        private void EnableMirror_CheckedChanged(object? sender, EventArgs e)
        {
            if (_syncingAmbientUi)
            {
                return;
            }

            _syncingAmbientUi = true;
            try
            {
                if (_chkEnableMirror.Checked)
                {
                    int current = GetSelectedAmbientMode();
                    if (current != AmbientModes.ScreenMirror)
                    {
                        _ambientBeforeMirror = current;
                    }

                    _cmbAmbientMode.SelectedIndex = AmbientModes.ScreenMirror;
                }
                else
                {
                    _cmbAmbientMode.SelectedIndex = Math.Clamp(_ambientBeforeMirror, 0, 3);
                }
            }
            finally
            {
                _syncingAmbientUi = false;
            }

            UpdateAmbientStyleControls();
        }

        private void BuildWifiTab(TabPage page)
        {
            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                Padding = new Padding(4)
            };
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            layout.Controls.Add(new Label
            {
                Text = "Connect WLED board to your Wi-Fi network",
                Font = new Font("Segoe UI", 11F, FontStyle.Bold),
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 14)
            }, 0, 0);

            layout.Controls.Add(new Label
            {
                Text = "If your WLED board is brand new or cannot connect to Wi-Fi, it will boot in Access Point mode:\n\n" +
                       "1. Open your computer's Wi-Fi menu and connect to \"WLED-AP\".\n" +
                       "2. When prompted for a password, enter: wled1234\n" +
                       "3. Once connected, click the button below to launch the setup portal.",
                AutoSize = true,
                MaximumSize = new Size(680, 0),
                Margin = new Padding(0, 0, 0, 18)
            }, 0, 1);

            var btnOpenPortal = new Button
            {
                Text = "Open WLED Setup Portal (http://4.3.2.1)",
                AutoSize = true,
                MinimumSize = new Size(300, 42),
                BackColor = Color.FromArgb(0, 150, 136),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                Margin = new Padding(0, 0, 0, 18),
                Anchor = AnchorStyles.Left
            };
            btnOpenPortal.FlatAppearance.BorderSize = 0;
            btnOpenPortal.Click += (_, _) =>
            {
                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "http://4.3.2.1",
                        UseShellExecute = true
                    });
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Could not open browser: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            };
            layout.Controls.Add(btnOpenPortal, 0, 2);

            layout.Controls.Add(new Label
            {
                Text = "In the portal, open Wi-Fi Setup, enter your home SSID and password, then click Save & Connect. The board will reboot and join your network.",
                AutoSize = true,
                ForeColor = Color.DimGray,
                Font = new Font("Segoe UI", 8.5F, FontStyle.Italic),
                MaximumSize = new Size(680, 0),
                Dock = DockStyle.Top
            }, 0, 3);

            page.Controls.Add(layout);
        }

        private void SyncEnableMirrorCheckbox()
        {
            if (_chkEnableMirror == null)
            {
                return;
            }

            bool enabled = GetSelectedAmbientMode() == AmbientModes.ScreenMirror;
            if (_chkEnableMirror.Checked == enabled)
            {
                return;
            }

            _syncingAmbientUi = true;
            try
            {
                _chkEnableMirror.Checked = enabled;
            }
            finally
            {
                _syncingAmbientUi = false;
            }
        }

        private void PopulateMonitors()
        {
            _cmbMonitor.Items.Clear();
            Screen[] screens = Screen.AllScreens;
            for (int i = 0; i < screens.Length; i++)
            {
                Screen s = screens[i];
                string label = s.Primary
                    ? $"Monitor {i + 1} (Primary) — {s.Bounds.Width}×{s.Bounds.Height}"
                    : $"Monitor {i + 1} — {s.Bounds.Width}×{s.Bounds.Height}";
                _cmbMonitor.Items.Add(label);
            }

            if (_cmbMonitor.Items.Count == 0)
            {
                _cmbMonitor.Items.Add("Primary display");
            }

            _cmbMonitor.SelectedIndex = Math.Clamp(_config.ScreenMonitorIndex, 0, _cmbMonitor.Items.Count - 1);
        }

        private void UpdateZoneInfo()
        {
            if (_lblZoneInfo == null || _zonePanel == null)
            {
                return;
            }

            Screen screen = ScreenSampler.GetScreen(_zonePanel.MonitorIndex);
            int px = (int)Math.Round(_zonePanel.ZoneX * screen.Bounds.Width);
            int py = (int)Math.Round(_zonePanel.ZoneY * screen.Bounds.Height);
            int pw = (int)Math.Round(_zonePanel.ZoneW * screen.Bounds.Width);
            int ph = (int)Math.Round(_zonePanel.ZoneH * screen.Bounds.Height);
            string lightLabel = "";
            int idx = _cmbZoneLight?.SelectedIndex ?? _zoneLightIndex;
            if (idx >= 0 && idx < _workingLights.Count)
            {
                lightLabel = $" · {_workingLights[idx].DisplayName}";
            }

            _lblZoneInfo.Text = $"Zone: {pw}×{ph} px at ({px}, {py}) on {screen.Bounds.Width}×{screen.Bounds.Height}{lightLabel}";
        }

        private void StartPreviewTimer()
        {
            if (_previewTimer != null)
            {
                return;
            }

            _previewTimer = new System.Windows.Forms.Timer { Interval = 50 };
            _previewTimer.Tick += (_, _) => RefreshLedPreview();
            _previewTimer.Start();
            RefreshLedPreview();
        }

        private void StopPreviewTimer()
        {
            if (_previewTimer == null)
            {
                return;
            }

            _previewTimer.Stop();
            _previewTimer.Dispose();
            _previewTimer = null;
        }

        private void RefreshLedPreview()
        {
            if (_zonePanel == null || _pnlLedPreview == null)
            {
                return;
            }

            PersistZoneToSelectedLight();

            WledLight? previewLight = GetZoneEditLight();
            int leds = Math.Max(1, previewLight?.LedCount ?? (int)_numLedCount.Value);
            if (_previewRgb.Length != leds * 3)
            {
                _previewRgb = new byte[leds * 3];
            }

            var tempConfig = BuildPreviewConfig();
            bool sampled;
            if (previewLight != null)
            {
                sampled = _previewSampler.TrySampleLight(previewLight, tempConfig, _previewRgb);
            }
            else
            {
                sampled = _previewSampler.TrySample(tempConfig, leds, _previewRgb);
            }

            if (!sampled)
            {
                return;
            }

            _pnlLedPreview.Invalidate();

            byte timeout = (byte)_numTimeout.Value;
            byte maxBrightness = (byte)Math.Clamp((int)Math.Round((double)_numMaxBrightness.Value / 100.0 * 255), 0, 255);

            // Stream each light its own zone while the Mirror tab is open.
            foreach (WledLight light in WorkingConnectedLights())
            {
                byte[] buf = new byte[Math.Max(1, light.LedCount) * 3];
                if (_previewSampler.TrySampleLight(light, tempConfig, buf))
                {
                    _udpController.SendRgbFrame(light.Ip, light.LedCount, timeout, buf, maxBrightness);
                }
            }
        }

        private WledLight? GetZoneEditLight()
        {
            int idx = _cmbZoneLight?.SelectedIndex ?? _zoneLightIndex;
            if (idx >= 0 && idx < _workingLights.Count)
            {
                return _workingLights[idx];
            }

            return WorkingConnectedLights().FirstOrDefault();
        }

        private AppConfig BuildPreviewConfig() => new()
        {
            ScreenMonitorIndex = _cmbMonitor.SelectedIndex >= 0 ? _cmbMonitor.SelectedIndex : 0,
            ScreenZoneX = _zonePanel.ZoneX,
            ScreenZoneY = _zonePanel.ZoneY,
            ScreenZoneW = _zonePanel.ZoneW,
            ScreenZoneH = _zonePanel.ZoneH,
            ScreenMirrorSaturation = _numSaturation != null ? (double)_numSaturation.Value : 1.6,
            ScreenMirrorGainR = _numGainR != null ? (double)_numGainR.Value : 1.05,
            ScreenMirrorGainG = _numGainG != null ? (double)_numGainG.Value : 1.0,
            ScreenMirrorGainB = _numGainB != null ? (double)_numGainB.Value : 0.75,
            ScreenMirrorReverse = _chkReverseMirror?.Checked ?? false,
            SampleOrNothingEnabled = _chkSampleOrNothing?.Checked ?? false,
            SampleOrNothingTolerance = _numSampleTolerance != null ? (int)_numSampleTolerance.Value : 48,
            SamplePalette = _workingSamplePalette
                .Select(c => new SampleColor(c.R, c.G, c.B))
                .ToList()
        };

        private void PnlLedPreview_Paint(object? sender, PaintEventArgs e)
        {
            int leds = _previewRgb.Length / 3;
            if (leds <= 0 || _pnlLedPreview.Width < 2)
            {
                return;
            }

            float cellW = _pnlLedPreview.ClientSize.Width / (float)leds;
            for (int i = 0; i < leds; i++)
            {
                int idx = i * 3;
                using var brush = new SolidBrush(Color.FromArgb(_previewRgb[idx], _previewRgb[idx + 1], _previewRgb[idx + 2]));
                e.Graphics.FillRectangle(brush, i * cellW, 0, cellW + 0.5f, _pnlLedPreview.ClientSize.Height);
            }
        }

        private int GetSelectedAmbientMode()
        {
            if (_cmbAmbientMode.SelectedIndex >= 0)
            {
                return _cmbAmbientMode.SelectedIndex;
            }

            return _config.AmbientMode;
        }

        private void PopulateAmbientStyleCombo()
        {
            int selectedStyleId = GetSelectedAmbientStyleId();
            _cmbAmbientStyle.Items.Clear();

            if (GetSelectedAmbientMode() == AmbientModes.Effect)
            {
                foreach (WledPreset effect in _ambientEffects)
                {
                    _cmbAmbientStyle.Items.Add(effect);
                }
            }
            else if (GetSelectedAmbientMode() == AmbientModes.Palette)
            {
                foreach (WledPreset palette in _ambientPalettes)
                {
                    _cmbAmbientStyle.Items.Add(palette);
                }
            }
            else if (GetSelectedAmbientMode() == AmbientModes.Preset)
            {
                foreach (WledPreset preset in _ambientPresets)
                {
                    _cmbAmbientStyle.Items.Add(preset);
                }
            }

            SelectAmbientStyle(selectedStyleId);
        }

        private int GetSelectedAmbientStyleId()
        {
            if (_cmbAmbientStyle?.SelectedItem is WledPreset selected)
            {
                return selected.Id;
            }

            return _config.AmbientStyleId;
        }

        private void SelectAmbientStyle(int styleId)
        {
            for (int i = 0; i < _cmbAmbientStyle.Items.Count; i++)
            {
                if (_cmbAmbientStyle.Items[i] is WledPreset item && item.Id == styleId)
                {
                    _cmbAmbientStyle.SelectedIndex = i;
                    return;
                }
            }

            if (_cmbAmbientStyle.Items.Count > 0)
            {
                _cmbAmbientStyle.SelectedIndex = 0;
            }
        }

        private void UpdateAmbientStyleControls()
        {
            int mode = GetSelectedAmbientMode();
            bool hasSelection = mode == AmbientModes.Effect
                || mode == AmbientModes.Palette
                || mode == AmbientModes.Preset;

            _cmbAmbientStyle.Enabled = hasSelection;
            _lblAmbientSelection.Text = mode switch
            {
                AmbientModes.Effect => "Effect",
                AmbientModes.Palette => "Palette",
                AmbientModes.Preset => "Preset",
                AmbientModes.ScreenMirror => "Zone",
                _ => "Selection"
            };

            PopulateAmbientStyleCombo();
            SyncEnableMirrorCheckbox();
        }

        private async Task<(bool EffectsOk, string EffectsMessage, int EffectCount, bool PalettesOk, string PalettesMessage, int PaletteCount, bool PresetsOk, string PresetsMessage, int PresetCount)> LoadAmbientOptionsAsync(string ip)
        {
            var effectsTask = _udpController.GetEffectsAsync(ip);
            var palettesTask = _udpController.GetPalettesAsync(ip);
            var presetsTask = _udpController.GetPresetsAsync(ip);

            await Task.WhenAll(effectsTask, palettesTask, presetsTask);

            var (effectsOk, effectsMsg, effects) = await effectsTask;
            var (palettesOk, palettesMsg, palettes) = await palettesTask;
            var (presetsOk, presetsMsg, presets) = await presetsTask;

            if (effectsOk)
            {
                _ambientEffects = effects;
            }

            if (palettesOk)
            {
                _ambientPalettes = palettes;
            }

            if (presetsOk)
            {
                _ambientPresets = presets;
            }

            for (int i = 0; i < _cmbAmbientMode.Items.Count; i++)
            {
                if (i == _config.AmbientMode)
                {
                    _cmbAmbientMode.SelectedIndex = i;
                    break;
                }
            }

            UpdateAmbientStyleControls();

            return (effectsOk, effectsMsg, effects.Count, palettesOk, palettesMsg, palettes.Count, presetsOk, presetsMsg, presets.Count);
        }

        private async Task TryLoadPresetsAsync()
        {
            string ip = GetActiveIp();
            if (string.IsNullOrEmpty(ip))
            {
                return;
            }

            var (effectsOk, effectsMsg, effectCount, palettesOk, palettesMsg, paletteCount, presetsOk, presetsMsg, presetCount) = await LoadAmbientOptionsAsync(ip);
            if (!effectsOk && !palettesOk && !presetsOk)
            {
                _lblStatus.Text = $"Could not load ambient styles: {effectsMsg}";
                _lblStatus.ForeColor = Color.DimGray;
            }
            else if (presetCount == 0)
            {
                _lblStatus.Text = $"Loaded {effectCount} effect(s) and {paletteCount} palette(s). No saved presets — use Effect or Palette.";
                _lblStatus.ForeColor = Color.DimGray;
            }
        }

        private string GetActiveIp()
        {
            PersistSelectedLightFields();
            string ip = _txtIp.Text.Trim();
            if (!string.IsNullOrEmpty(ip))
            {
                return ip;
            }

            return WorkingConnectedLights().FirstOrDefault()?.Ip ?? "";
        }

        private async Task TestWledConnection()
        {
            PersistSelectedLightFields();
            string ip = GetActiveIp();
            if (string.IsNullOrEmpty(ip))
            {
                _lblStatus.Text = "Please enter an IP address first.";
                _lblStatus.ForeColor = Color.Red;
                return;
            }

            _lblStatus.Text = "Contacting WLED...";
            _lblStatus.ForeColor = Color.DarkOrange;

            var (success, name, ledsReported) = await _udpController.TestConnectionAsync(ip);

            if (success)
            {
                if (_lstLights.SelectedIndex >= 0 && _lstLights.SelectedIndex < _workingLights.Count && ledsReported > 0)
                {
                    _workingLights[_lstLights.SelectedIndex].LedCount = ledsReported;
                    BeginLightUiSync();
                    try
                    {
                        _numLedCount.Value = Math.Clamp(ledsReported, 1, 1000);
                    }
                    finally
                    {
                        EndLightUiSync();
                    }
                }

                var (effectsOk, effectsMsg, effectCount, palettesOk, palettesMsg, paletteCount, presetsOk, presetsMsg, presetCount) = await LoadAmbientOptionsAsync(ip);

                string ambientNote;
                if (effectsOk || palettesOk)
                {
                    ambientNote = $"\nLoaded {effectCount} effect(s) and {paletteCount} palette(s)";
                    if (presetsOk && presetCount > 0)
                    {
                        ambientNote += $" plus {presetCount} preset(s).";
                    }
                    else
                    {
                        ambientNote += ". Pick Effect or Palette for ambient (not both).";
                    }
                }
                else
                {
                    ambientNote = $"\nAmbient styles unavailable: {effectsMsg}";
                }

                _lblStatus.Text = $"Pair success!\nDevice: {name}\nWLED reports {ledsReported} LEDs.{ambientNote}\nSettings saved.";
                _lblStatus.ForeColor = Color.Green;
                ApplyAndSaveSettings();
            }
            else
            {
                _lblStatus.Text = $"Pair failed. Device offline.\n{name}";
                _lblStatus.ForeColor = Color.Red;
            }
        }

        private async Task TriggerTestPattern()
        {
            PersistSelectedLightFields();
            string ip = GetActiveIp();
            int leds = (int)_numLedCount.Value;
            byte timeout = (byte)_numTimeout.Value;
            byte maxBrightness = (byte)Math.Clamp((int)Math.Round((double)_numMaxBrightness.Value / 100.0 * 255), 0, 255);

            if (string.IsNullOrEmpty(ip))
            {
                MessageBox.Show("Please enter an IP address first.", "Test Strip", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _lblStatus.Text = "Sending 3s test pattern...";
            _lblStatus.ForeColor = Color.DarkCyan;

            await Task.Run(() =>
            {
                for (int i = 0; i < 30; i++)
                {
                    if (i < 10)
                    {
                        _udpController.SendSolidColor(ip, leds, timeout, _fillColor.R, _fillColor.G, _fillColor.B, maxBrightness);
                    }
                    else if (i < 20)
                    {
                        _udpController.SendSolidColor(ip, leds, timeout, _headColor.R, _headColor.G, _headColor.B, maxBrightness);
                    }
                    else
                    {
                        _udpController.SendSolidColor(ip, leds, timeout, 0, 255, 0, maxBrightness);
                    }
                    System.Threading.Thread.Sleep(100);
                }
            });

            _lblStatus.Text = "Test pattern completed!";
            _lblStatus.ForeColor = Color.Green;
        }

        private void BtnSave_Click(object? sender, EventArgs e)
        {
            ApplyAndSaveSettings();
        }

        private void SettingsForm_FormClosing(object? sender, FormClosingEventArgs e)
        {
            if (IsSaved || DialogResult == DialogResult.Cancel)
            {
                return;
            }

            if (HasUnsavedChanges())
            {
                var result = MessageBox.Show(
                    "Save your WLED settings before closing?\n\nWithout saving, your lights will reset after restart.",
                    "Save Settings?",
                    MessageBoxButtons.YesNoCancel,
                    MessageBoxIcon.Question
                );

                if (result == DialogResult.Yes)
                {
                    ApplyAndSaveSettings();
                }
                else if (result == DialogResult.Cancel)
                {
                    e.Cancel = true;
                }
            }
        }

        private bool HasUnsavedChanges()
        {
            // Lights are edited live on the shared config object; compare persisted snapshot via key fields.
            PersistSelectedLightFields();
            PersistZoneToSelectedLight();

            int mirrorHz = _numMirrorHz != null ? (int)_numMirrorHz.Value : _config.ScreenMirrorHz;
            double sat = _numSaturation != null ? (double)_numSaturation.Value : _config.ScreenMirrorSaturation;
            double gainR = _numGainR != null ? (double)_numGainR.Value : _config.ScreenMirrorGainR;
            double gainG = _numGainG != null ? (double)_numGainG.Value : _config.ScreenMirrorGainG;
            double gainB = _numGainB != null ? (double)_numGainB.Value : _config.ScreenMirrorGainB;

            string progressIp = _cmbProgressLight.SelectedItem as string ?? _workingProgressIp;

            return (byte)_numTimeout.Value != _config.TimeoutS
                || (byte)Math.Clamp((int)Math.Round((double)_numMaxBrightness.Value / 100.0 * 255), 0, 255) != _config.MaxBrightness
                || _fillColor.R != _config.FillR
                || _fillColor.G != _config.FillG
                || _fillColor.B != _config.FillB
                || _headColor.R != _config.HeadR
                || _headColor.G != _config.HeadG
                || _headColor.B != _config.HeadB
                || GetSelectedAmbientMode() != _config.AmbientMode
                || GetSelectedAmbientStyleId() != _config.AmbientStyleId
                || !string.Equals(progressIp, _config.ProgressLightIp, StringComparison.OrdinalIgnoreCase)
                || mirrorHz != _config.ScreenMirrorHz
                || Math.Abs(sat - _config.ScreenMirrorSaturation) > 0.01
                || Math.Abs(gainR - _config.ScreenMirrorGainR) > 0.001
                || Math.Abs(gainG - _config.ScreenMirrorGainG) > 0.001
                || Math.Abs(gainB - _config.ScreenMirrorGainB) > 0.001
                || (_chkSampleOrNothing?.Checked ?? false) != _config.SampleOrNothingEnabled
                || (_numSampleTolerance != null && (int)_numSampleTolerance.Value != _config.SampleOrNothingTolerance)
                || !SamplePaletteEqual(_workingSamplePalette, _config.SamplePalette)
                || !LightsEqual(_workingLights, _config.Lights);
        }

        private static bool SamplePaletteEqual(List<SampleColor> a, List<SampleColor>? b)
        {
            b ??= new List<SampleColor>();
            if (a.Count != b.Count)
            {
                return false;
            }

            for (int i = 0; i < a.Count; i++)
            {
                if (a[i].R != b[i].R || a[i].G != b[i].G || a[i].B != b[i].B)
                {
                    return false;
                }
            }

            return true;
        }

        private static bool LightsEqual(List<WledLight> a, List<WledLight> b)
        {
            if (a.Count != b.Count)
            {
                return false;
            }

            for (int i = 0; i < a.Count; i++)
            {
                WledLight x = a[i];
                WledLight y = b[i];
                if (!string.Equals(x.Ip, y.Ip, StringComparison.OrdinalIgnoreCase)
                    || x.LedCount != y.LedCount
                    || x.ScreenMonitorIndex != y.ScreenMonitorIndex
                    || Math.Abs(x.ScreenZoneX - y.ScreenZoneX) > 0.0001
                    || Math.Abs(x.ScreenZoneY - y.ScreenZoneY) > 0.0001
                    || Math.Abs(x.ScreenZoneW - y.ScreenZoneW) > 0.0001
                    || Math.Abs(x.ScreenZoneH - y.ScreenZoneH) > 0.0001
                    || x.ScreenMirrorReverse != y.ScreenMirrorReverse)
                {
                    return false;
                }
            }

            return true;
        }

        private void ApplyAndSaveSettings()
        {
            PersistSelectedLightFields();
            PersistZoneToSelectedLight();

            if (_cmbProgressLight.SelectedItem is string selectedProgress && !string.IsNullOrWhiteSpace(selectedProgress))
            {
                _workingProgressIp = selectedProgress.Trim();
            }
            else
            {
                _workingProgressIp = WorkingConnectedLights().FirstOrDefault()?.Ip ?? "";
            }

            _config.Lights = CloneLights(_workingLights);
            _config.ProgressLightIp = _workingProgressIp;
            _config.TimeoutS = (byte)_numTimeout.Value;
            _config.MaxBrightness = (byte)Math.Clamp((int)Math.Round((double)_numMaxBrightness.Value / 100.0 * 255), 0, 255);
            _config.FillR = _fillColor.R;
            _config.FillG = _fillColor.G;
            _config.FillB = _fillColor.B;
            _config.HeadR = _headColor.R;
            _config.HeadG = _headColor.G;
            _config.HeadB = _headColor.B;
            _config.AmbientMode = GetSelectedAmbientMode();
            _config.AmbientStyleId = GetSelectedAmbientStyleId();
            _config.AmbientPaletteId = 0;
            _config.AmbientPresetId = _config.AmbientMode == AmbientModes.Preset ? _config.AmbientStyleId : -1;

            if (_numMirrorHz != null)
            {
                _config.ScreenMirrorHz = (int)_numMirrorHz.Value;
            }

            if (_numSaturation != null)
            {
                _config.ScreenMirrorSaturation = (double)_numSaturation.Value;
            }

            if (_numGainR != null)
            {
                _config.ScreenMirrorGainR = (double)_numGainR.Value;
            }

            if (_numGainG != null)
            {
                _config.ScreenMirrorGainG = (double)_numGainG.Value;
            }

            if (_numGainB != null)
            {
                _config.ScreenMirrorGainB = (double)_numGainB.Value;
            }

            _config.SampleOrNothingEnabled = _chkSampleOrNothing?.Checked ?? false;
            _config.SampleOrNothingTolerance = _numSampleTolerance != null
                ? (int)_numSampleTolerance.Value
                : 48;
            _config.SamplePalette = _workingSamplePalette
                .Select(c => new SampleColor(c.R, c.G, c.B))
                .ToList();

            _config.SyncLegacyFieldsFromLights();
            ConfigManager.Save(_config);
            IsSaved = true;
        }
    }
}
