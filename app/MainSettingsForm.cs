using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace TouchpadEdgeControl;

/// <summary>
/// Apple System Settings-inspired calibration and settings window (hidden from the taskbar; lives in the tray).
/// Uses Windows 11 DWM native rounded corners, inset grouped rows, System Blue buttons, System Green switches,
/// and smooth animated macOS segmented pickers with zero idle CPU usage.
/// </summary>
public sealed class MainSettingsForm : Form
{
    private const int WM_NCLBUTTONDOWN = 0xA1;
    private const int HTCAPTION = 0x2;

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWCP_ROUND = 2;

    // Apple macOS Dark System Settings palette
    private static readonly Color BgWindow = Color.FromArgb(28, 28, 30);        // #1C1C1E
    private static readonly Color BgGroup = Color.FromArgb(38, 38, 41);         // #262629
    private static readonly Color BgWell = Color.FromArgb(20, 20, 22);          // #141416
    private static readonly Color BgThumb = Color.FromArgb(58, 58, 63);         // #3A3A3F
    private static readonly Color BgButtonSec = Color.FromArgb(44, 44, 47);     // #2C2C2F
    private static readonly Color BgButtonSecHover = Color.FromArgb(56, 56, 60);// #38383C
    private static readonly Color BgRowHover = Color.FromArgb(46, 46, 50);      // #2E2E32
    private static readonly Color Hairline = Color.FromArgb(23, 255, 255, 255); // ~9% white
    private static readonly Color TopSpecular = Color.FromArgb(36, 255, 255, 255);
    private static readonly Color TextPrimary = Color.FromArgb(245, 245, 247);  // #F5F5F7
    private static readonly Color TextSecondary = Color.FromArgb(174, 174, 178);// #AEAEB2
    private static readonly Color TextMuted = Color.FromArgb(142, 142, 147);    // #8E8E93
    private static readonly Color AppleBlue = Color.FromArgb(10, 132, 255);     // #0A84FF
    private static readonly Color AppleBlueHover = Color.FromArgb(36, 146, 255);
    private static readonly Color AppleBluePress = Color.FromArgb(0, 113, 227);
    private static readonly Color AppleGreen = Color.FromArgb(48, 209, 88);     // #30D158
    private static readonly Color AppleSwitchOff = Color.FromArgb(58, 58, 62);  // #3A3A3E

    private readonly AppSettings _settings;
    private readonly Action _onSettingsChanged;
    private readonly Action _onPreviewHud;

    private readonly TouchpadPreviewCanvas _padCanvas;
    private readonly ActiveMapCard _mapCard;
    private readonly AppleToggleSwitch _masterToggle;
    private readonly AppleSegmentedControl<double> _edgeWidthControl;
    private readonly AppleSegmentedControl<double> _sensitivityControl;
    private readonly AppleSegmentedControl<int> _cornerControl;
    private readonly AppleSegmentedControl<int> _holdMsControl;
    private readonly AppleToggleSwitch _freezeToggle;
    private readonly AppleToggleSwitch _unmuteToggle;
    private readonly AppleToggleSwitch _autoStartToggle;

    private long _lastTelemetryPaintTickMs;
    private string _lastTelemetryState = string.Empty;

    public MainSettingsForm(
        AppSettings settings,
        Action onSettingsChanged,
        Action onPreviewHud)
    {
        _settings = settings;
        _onSettingsChanged = onSettingsChanged;
        _onPreviewHud = onPreviewHud;

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(720, 520); // Strict 4px grid
        BackColor = BgWindow;
        DoubleBuffered = true;
        KeyPreview = true;

        // Top titlebar (48px): title left, rounded-square close button right
        var titleLabel = new Label
        {
            Text = "Touchpad Edge Control",
            ForeColor = TextPrimary,
            Font = new Font("Segoe UI Semibold", 10.5f, FontStyle.Regular),
            AutoSize = true,
            Location = new Point(20, 14),
            BackColor = Color.Transparent
        };
        titleLabel.MouseDown += DragWindowMouseDown;

        var closeBtn = new SquareCloseButton
        {
            Location = new Point(680, 12),
            Size = new Size(24, 24)
        };
        closeBtn.Click += (_, _) => Close();

        Controls.Add(titleLabel);
        Controls.Add(closeBtn);

        // Left column (x=20, w=296): Trackpad preview + Active map + Buttons
        var padCard = new InsetGroupCard(1)
        {
            Location = new Point(20, 64),
            Size = new Size(296, 228)
        };
        var padTitle = new Label
        {
            Text = "Trackpad",
            ForeColor = TextPrimary,
            Font = new Font("Segoe UI Semibold", 9.5f, FontStyle.Regular),
            AutoSize = true,
            Location = new Point(16, 12),
            BackColor = Color.Transparent
        };
        var padSpec = new Label
        {
            Text = "104.4 × 59.4 mm",
            ForeColor = TextMuted,
            Font = new Font("Segoe UI", 8.5f, FontStyle.Regular),
            AutoSize = false,
            Size = new Size(140, 20),
            Location = new Point(140, 12),
            TextAlign = ContentAlignment.MiddleRight,
            BackColor = Color.Transparent
        };
        _padCanvas = new TouchpadPreviewCanvas(_settings)
        {
            Location = new Point(16, 40),
            Size = new Size(264, 176) // 152px pad + 24px live telemetry row
        };
        padCard.Controls.Add(padTitle);
        padCard.Controls.Add(padSpec);
        padCard.Controls.Add(_padCanvas);
        Controls.Add(padCard);

        _mapCard = new ActiveMapCard(_settings)
        {
            Location = new Point(20, 304),
            Size = new Size(296, 144)
        };
        Controls.Add(_mapCard);

        var swapBtn = new AppleButton("Swap sides", isPrimary: false, subtleBorder: true)
        {
            Location = new Point(20, 464),
            Size = new Size(144, 36)
        };
        swapBtn.Click += (_, _) =>
        {
            _settings.SwapSides = !_settings.SwapSides;
            NotifyUpdated();
        };

        var previewBtn = new AppleButton("Preview HUD", isPrimary: true, subtleBorder: false)
        {
            Location = new Point(172, 464),
            Size = new Size(144, 36)
        };
        previewBtn.Click += (_, _) => _onPreviewHud();

        Controls.Add(swapBtn);
        Controls.Add(previewBtn);

        // Right column (x=332, w=368): Apple System Settings inset grouped lists (48px rows)
        // Group 1: Touchpad controls + Edge width + Sensitivity (3 rows = 144px)
        var group1 = new InsetGroupCard(3, 48)
        {
            Location = new Point(332, 64),
            Size = new Size(368, 144)
        };
        _masterToggle = new AppleToggleSwitch { Location = new Point(312, 12), Size = new Size(40, 24) };
        _masterToggle.Toggled += (_, val) => { _settings.Enabled = val; NotifyUpdated(); };
        AddRowLabel(group1, "Enable edge controls", 0, bold: true);
        group1.Controls.Add(_masterToggle);

        _edgeWidthControl = new AppleSegmentedControl<double>(new (string, double)[]
        {
            ("5%", 5.0), ("8%", 8.0), ("12%", 12.0)
        })
        { Location = new Point(196, 48 + 10), Size = new Size(156, 28) };
        _edgeWidthControl.SelectionChanged += (_, val) => { _settings.EdgeWidthPercent = val; NotifyUpdated(); };
        AddRowLabel(group1, "Edge width", 48);
        group1.Controls.Add(_edgeWidthControl);

        _sensitivityControl = new AppleSegmentedControl<double>(new (string, double)[]
        {
            ("Slow", 0.9), ("Normal", 1.25), ("Fast", 1.75)
        })
        { Location = new Point(180, 96 + 10), Size = new Size(172, 28) };
        _sensitivityControl.SelectionChanged += (_, val) => { _settings.Sensitivity = val; NotifyUpdated(); };
        AddRowLabel(group1, "Sensitivity", 96);
        group1.Controls.Add(_sensitivityControl);
        Controls.Add(group1);

        // Group 2: Clipboard corner + Hold duration (2 rows = 96px)
        var group2 = new InsetGroupCard(2, 48)
        {
            Location = new Point(332, 224),
            Size = new Size(368, 96)
        };
        _cornerControl = new AppleSegmentedControl<int>(new (string, int)[]
        {
            ("Right", 0), ("Left", 1), ("Off", 2)
        })
        { Location = new Point(180, 10), Size = new Size(172, 28) };
        _cornerControl.SelectionChanged += (_, val) =>
        {
            if (val == 2) _settings.ClipboardHistoryEnabled = false;
            else
            {
                _settings.ClipboardHistoryEnabled = true;
                _settings.ClipboardCorner = val == 0 ? CornerTrigger.TopRight : CornerTrigger.TopLeft;
            }
            NotifyUpdated();
        };
        AddRowLabel(group2, "Clipboard corner", 0);
        group2.Controls.Add(_cornerControl);

        _holdMsControl = new AppleSegmentedControl<int>(new (string, int)[]
        {
            ("180ms", 180), ("240ms", 240), ("340ms", 340)
        })
        { Location = new Point(172, 48 + 10), Size = new Size(180, 28) };
        _holdMsControl.SelectionChanged += (_, val) => { _settings.CornerHoldMs = val; NotifyUpdated(); };
        AddRowLabel(group2, "Hold delay", 48);
        group2.Controls.Add(_holdMsControl);
        Controls.Add(group2);

        // Group 3: Behavior toggles (3 rows = 144px)
        var group3 = new InsetGroupCard(3, 48)
        {
            Location = new Point(332, 336),
            Size = new Size(368, 144)
        };
        _freezeToggle = new AppleToggleSwitch { Location = new Point(312, 12), Size = new Size(40, 24) };
        _freezeToggle.Toggled += (_, val) => { _settings.FreezeCursorWhileSliding = val; NotifyUpdated(); };
        AddRowLabel(group3, "Freeze cursor while sliding", 0);
        group3.Controls.Add(_freezeToggle);

        _unmuteToggle = new AppleToggleSwitch { Location = new Point(312, 48 + 12), Size = new Size(40, 24) };
        _unmuteToggle.Toggled += (_, val) => { _settings.UnmuteOnVolumeChange = val; NotifyUpdated(); };
        AddRowLabel(group3, "Auto-unmute on volume up", 48);
        group3.Controls.Add(_unmuteToggle);

        _autoStartToggle = new AppleToggleSwitch { Location = new Point(312, 96 + 12), Size = new Size(40, 24) };
        _autoStartToggle.Toggled += (_, val) => { SettingsStore.SetAutoStart(val); SyncFromSettings(); };
        AddRowLabel(group3, "Start with Windows", 96);
        group3.Controls.Add(_autoStartToggle);
        Controls.Add(group3);

        var footerHint = new Label
        {
            Text = "Hides to system tray with no taskbar icon",
            ForeColor = TextMuted,
            Font = new Font("Segoe UI", 8.5f, FontStyle.Regular),
            AutoSize = true,
            Location = new Point(336, 492),
            BackColor = Color.Transparent
        };
        Controls.Add(footerHint);

        MouseDown += DragWindowMouseDown;
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape)
            {
                Close();
                e.Handled = true;
            }
        };

        SyncFromSettings();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int dark = 1;
        int round = DWMWCP_ROUND;
        int borderColor = 0x00403C3A;
        DwmSetWindowAttribute(Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
        DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
        DwmSetWindowAttribute(Handle, DWMWA_BORDER_COLOR, ref borderColor, sizeof(int));
    }

    public void ShowAndFocus()
    {
        SyncFromSettings();
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
    }

    public void UpdateTelemetry(TouchTelemetryEventArgs e)
    {
        if (!Visible || IsDisposed) return;
        long now = Environment.TickCount64;
        if (e.IsTouching && e.StateLabel == _lastTelemetryState && now - _lastTelemetryPaintTickMs < 22)
        {
            return;
        }
        _lastTelemetryPaintTickMs = now;
        _lastTelemetryState = e.StateLabel;
        _padCanvas.UpdateTouch(e);
    }

    public void SyncFromSettings()
    {
        _masterToggle.SetChecked(_settings.Enabled, animate: false);

        double w = Math.Abs(_settings.EdgeWidthPercent - 5.0) < 0.5 ? 5.0 :
                   Math.Abs(_settings.EdgeWidthPercent - 12.0) < 0.5 ? 12.0 : 8.0;
        _edgeWidthControl.SetSelectedValue(w, animate: false);

        double s = _settings.Sensitivity < 1.05 ? 0.9 :
                   _settings.Sensitivity > 1.5 ? 1.75 : 1.25;
        _sensitivityControl.SetSelectedValue(s, animate: false);

        _cornerControl.SetSelectedValue(
            !_settings.ClipboardHistoryEnabled ? 2 : (_settings.ClipboardCorner == CornerTrigger.TopRight ? 0 : 1),
            animate: false);

        int h = _settings.CornerHoldMs <= 200 ? 180 :
                _settings.CornerHoldMs > 290 ? 340 : 240;
        _holdMsControl.SetSelectedValue(h, animate: false);
        _holdMsControl.Enabled = _settings.ClipboardHistoryEnabled;

        _freezeToggle.SetChecked(_settings.FreezeCursorWhileSliding, animate: false);
        _unmuteToggle.SetChecked(_settings.UnmuteOnVolumeChange, animate: false);
        _autoStartToggle.SetChecked(SettingsStore.IsAutoStartEnabled(), animate: false);

        _padCanvas.Invalidate();
        _mapCard.Invalidate();
    }

    private void NotifyUpdated()
    {
        _onSettingsChanged();
        SyncFromSettings();
    }

    private void DragWindowMouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && e.Y <= 52)
        {
            ReleaseCapture();
            SendMessage(Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
        }
    }

    private static void AddRowLabel(Control parent, string text, int rowTop, bool bold = false)
    {
        parent.Controls.Add(new Label
        {
            Text = text,
            ForeColor = bold ? TextPrimary : TextSecondary,
            Font = new Font(bold ? "Segoe UI Semibold" : "Segoe UI", 9.5f, FontStyle.Regular),
            AutoSize = true,
            Location = new Point(16, rowTop + 15),
            BackColor = Color.Transparent
        });
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var linePen = new Pen(Hairline, 1f);
        e.Graphics.DrawLine(linePen, 0, 48, Width, 48);
    }

    private static GraphicsPath CreateRoundedRect(Rectangle rect, int radius)
    {
        int d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private sealed class InsetGroupCard : Panel
    {
        private readonly int _rows;
        private readonly int _rowHeight;

        public InsetGroupCard(int rows, int rowHeight = 48)
        {
            _rows = rows;
            _rowHeight = rowHeight;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = BgWindow;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle rect = new(0, 0, Width - 1, Height - 1);
            using (GraphicsPath path = CreateRoundedRect(rect, 12))
            using (var bg = new SolidBrush(BgGroup))
            using (var border = new Pen(Hairline, 1f))
            {
                g.FillPath(bg, path);
                g.DrawPath(border, path);
            }

            if (_rows > 1)
            {
                using var divPen = new Pen(Hairline, 1f);
                for (int i = 1; i < _rows; i++)
                {
                    int y = i * _rowHeight;
                    g.DrawLine(divPen, 16, y, Width - 16, y);
                }
            }
        }
    }

    private sealed class TouchpadPreviewCanvas : Control
    {
        private readonly AppSettings _settings;
        private bool _touching;
        private double _xNorm;
        private double _yNorm;
        private string _stateLabel = "Idle";

        public TouchpadPreviewCanvas(AppSettings settings)
        {
            _settings = settings;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = BgGroup;
        }

        public void UpdateTouch(TouchTelemetryEventArgs e)
        {
            _touching = e.IsTouching;
            _xNorm = e.XNorm;
            _yNorm = e.YNorm;
            _stateLabel = e.StateLabel;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Rectangle pad = new(0, 0, Width - 1, 151);
            using (GraphicsPath padPath = CreateRoundedRect(pad, 10))
            using (var padBrush = new LinearGradientBrush(pad, Color.FromArgb(24, 24, 27), BgWell, LinearGradientMode.Vertical))
            using (var padBorder = new Pen(Hairline, 1f))
            {
                g.FillPath(padBrush, padPath);
                g.SetClip(padPath);

                // Subtle anodized top rim highlight
                using (var rimPen = new Pen(TopSpecular, 1f))
                {
                    g.DrawLine(rimPen, pad.Left + 10, pad.Top + 1, pad.Right - 10, pad.Top + 1);
                }

                double edgeFrac = _settings.EdgeWidthPercent / 100.0;
                int edgePx = Math.Max(14, (int)Math.Round(pad.Width * edgeFrac));

                bool leftActive = _touching && _stateLabel == "Left edge active";
                bool rightActive = _touching && _stateLabel == "Right edge active";
                bool cornerActive = _touching && _stateLabel == "Corner hold";

                Rectangle leftZone = new(pad.X, pad.Y, edgePx, pad.Height);
                using (var leftBrush = new SolidBrush(leftActive ? Color.FromArgb(115, AppleBlue) : Color.FromArgb(36, AppleBlue)))
                {
                    g.FillRectangle(leftBrush, leftZone);
                }

                Rectangle rightZone = new(pad.Right - edgePx + 1, pad.Y, edgePx, pad.Height);
                using (var rightBrush = new SolidBrush(rightActive ? Color.FromArgb(115, AppleBlue) : Color.FromArgb(36, AppleBlue)))
                {
                    g.FillRectangle(rightBrush, rightZone);
                }

                using (var divPen = new Pen(Color.FromArgb(34, 255, 255, 255), 1f))
                {
                    g.DrawLine(divPen, leftZone.Right, pad.Top, leftZone.Right, pad.Bottom);
                    g.DrawLine(divPen, rightZone.Left, pad.Top, rightZone.Left, pad.Bottom);
                }

                if (_settings.ClipboardHistoryEnabled)
                {
                    int cw = (int)Math.Round(pad.Width * 0.14);
                    int ch = (int)Math.Round(pad.Height * 0.18);
                    Rectangle cornerRect = _settings.ClipboardCorner == CornerTrigger.TopRight
                        ? new Rectangle(pad.Right - cw + 1, pad.Top, cw, ch)
                        : new Rectangle(pad.Left, pad.Top, cw, ch);
                    using var cBrush = new SolidBrush(cornerActive ? Color.FromArgb(135, AppleGreen) : Color.FromArgb(52, AppleGreen));
                    using var cPen = new Pen(Color.FromArgb(145, AppleGreen), 1f);
                    g.FillRectangle(cBrush, cornerRect);
                    g.DrawRectangle(cPen, cornerRect);
                }

                using var zoneFont = new Font("Segoe UI", 8f, FontStyle.Regular);
                using var zoneBrush = new SolidBrush(TextSecondary);
                string leftTag = _settings.SwapSides ? "Vol" : "Brt";
                string rightTag = _settings.SwapSides ? "Brt" : "Vol";
                g.DrawString(leftTag, zoneFont, zoneBrush, leftZone.Left + 4, pad.Bottom - 18);
                SizeF rSz = g.MeasureString(rightTag, zoneFont);
                g.DrawString(rightTag, zoneFont, zoneBrush, rightZone.Right - rSz.Width - 3, pad.Bottom - 18);

                if (_touching)
                {
                    float fx = (float)(pad.X + _xNorm * pad.Width);
                    float fy = (float)(pad.Y + _yNorm * pad.Height);
                    Color ringColor = cornerActive ? AppleGreen : (leftActive || rightActive ? AppleBlue : TextSecondary);
                    using var ringPen = new Pen(ringColor, 2f);
                    using var dotBrush = new SolidBrush(TextPrimary);
                    g.DrawEllipse(ringPen, fx - 9, fy - 9, 18, 18);
                    g.FillEllipse(dotBrush, fx - 4, fy - 4, 8, 8);
                }

                g.ResetClip();
                g.DrawPath(padBorder, padPath);
            }

            using var stateFont = new Font("Segoe UI", 8.75f, FontStyle.Regular);
            using var coordFont = new Font("Consolas", 8.75f, FontStyle.Regular);
            Color stateCol = !_touching ? TextMuted : (_stateLabel == "Pointer" ? TextSecondary : AppleBlue);
            using var stateBrush = new SolidBrush(stateCol);
            using var coordBrush = new SolidBrush(TextMuted);

            g.DrawString(_stateLabel, stateFont, stateBrush, 0, 158);
            string coords = _touching ? $"X {_xNorm:0.00}  Y {_yNorm:0.00}" : "Touch pad to test";
            SizeF cSz = g.MeasureString(coords, coordFont);
            g.DrawString(coords, coordFont, coordBrush, Width - cSz.Width, 159);
        }
    }

    private sealed class ActiveMapCard : Control
    {
        private readonly AppSettings _settings;

        public ActiveMapCard(AppSettings settings)
        {
            _settings = settings;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = BgWindow;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Rectangle rect = new(0, 0, Width - 1, Height - 1);
            using (GraphicsPath path = CreateRoundedRect(rect, 12))
            using (var bg = new SolidBrush(BgGroup))
            using (var border = new Pen(Hairline, 1f))
            {
                g.FillPath(bg, path);
                g.DrawPath(border, path);
            }

            using (var divPen = new Pen(Hairline, 1f))
            {
                g.DrawLine(divPen, 42, 48, Width - 16, 48);
                g.DrawLine(divPen, 42, 96, Width - 16, 96);
            }

            using var labelFont = new Font("Segoe UI", 9.5f, FontStyle.Regular);
            using var valueFont = new Font("Segoe UI", 9.5f, FontStyle.Regular);
            using var keyFont = new Font("Segoe UI Semibold", 8.5f, FontStyle.Regular);

            string leftTarget = _settings.GetFunctionForSide(EdgeSide.Left);
            string rightTarget = _settings.GetFunctionForSide(EdgeSide.Right);
            string cornerTitle = !_settings.ClipboardHistoryEnabled
                ? "Clipboard corner"
                : (_settings.ClipboardCorner == CornerTrigger.TopRight ? "Top-right hold" : "Top-left hold");
            string cornerTarget = _settings.ClipboardHistoryEnabled ? "Win + V" : "Off";

            DrawMapRow(g, 0, "Left edge", leftTarget, leftTarget == "Brightness" ? "sun" : "vol", labelFont, valueFont, keyFont);
            DrawMapRow(g, 48, "Right edge", rightTarget, rightTarget == "Brightness" ? "sun" : "vol", labelFont, valueFont, keyFont);
            DrawMapRow(g, 96, cornerTitle, cornerTarget, "clip", labelFont, valueFont, keyFont);
        }

        private void DrawMapRow(Graphics g, int rowY, string label, string value, string iconKind, Font labelFont, Font valueFont, Font keyFont)
        {
            Rectangle iconBox = new(16, rowY + 16, 16, 16);
            DrawLineIcon(g, iconBox, iconKind, TextMuted);

            using var lBrush = new SolidBrush(TextSecondary);
            using var vBrush = new SolidBrush(TextPrimary);
            g.DrawString(label, labelFont, lBrush, 42, rowY + 14);

            if (value == "Win + V")
            {
                Rectangle keycap = new(Width - 76, rowY + 13, 60, 22);
                using GraphicsPath kp = CreateRoundedRect(keycap, 6);
                using var kb = new SolidBrush(BgButtonSec);
                using var kPen = new Pen(Hairline, 1f);
                g.FillPath(kb, kp);
                g.DrawPath(kPen, kp);
                TextRenderer.DrawText(g, value, keyFont, keycap, TextPrimary,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
            else
            {
                SizeF sz = g.MeasureString(value, valueFont);
                g.DrawString(value, valueFont, value == "Off" ? new SolidBrush(TextMuted) : vBrush, Width - 16 - sz.Width, rowY + 14);
            }
        }

        private static void DrawLineIcon(Graphics g, Rectangle r, string kind, Color color)
        {
            float cx = r.X + r.Width / 2f;
            float cy = r.Y + r.Height / 2f;
            using var pen = new Pen(color, 1.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };

            switch (kind)
            {
                case "sun":
                    g.DrawEllipse(pen, cx - 2.5f, cy - 2.5f, 5f, 5f);
                    for (int i = 0; i < 8; i++)
                    {
                        double a = i * Math.PI / 4.0;
                        g.DrawLine(pen,
                            cx + (float)(Math.Cos(a) * 4.5), cy + (float)(Math.Sin(a) * 4.5),
                            cx + (float)(Math.Cos(a) * 6.5), cy + (float)(Math.Sin(a) * 6.5));
                    }
                    break;
                case "vol":
                    PointF[] cone =
                    {
                        new(r.X + 2, cy - 2), new(r.X + 5, cy - 2),
                        new(r.X + 8.5f, cy - 5), new(r.X + 8.5f, cy + 5),
                        new(r.X + 5, cy + 2), new(r.X + 2, cy + 2)
                    };
                    g.DrawPolygon(pen, cone);
                    g.DrawArc(pen, r.X + 9, cy - 3.5f, 5, 7, -50, 100);
                    break;
                case "clip":
                    g.DrawRectangle(pen, r.X + 3, r.Y + 3, 10, 11);
                    g.DrawLine(pen, r.X + 6, r.Y + 2, r.X + 10, r.Y + 2);
                    break;
            }
        }
    }

    private sealed class SquareCloseButton : Control
    {
        private bool _hovered;
        private bool _pressed;

        public SquareCloseButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Cursor = Cursors.Hand;
            BackColor = BgWindow;
        }

        protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hovered = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { _pressed = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _pressed = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            Rectangle rect = new(0, 0, Width - 1, Height - 1);
            Color fill = _pressed
                ? Color.FromArgb(215, 55, 48)
                : (_hovered ? Color.FromArgb(255, 105, 97) : Color.FromArgb(255, 69, 58));

            using (GraphicsPath path = CreateRoundedRect(rect, 6))
            using (var brush = new SolidBrush(fill))
            {
                g.FillPath(brush, path);
                using var specPen = new Pen(Color.FromArgb(45, 255, 255, 255), 1f);
                g.DrawLine(specPen, rect.Left + 5, rect.Top + 1, rect.Right - 5, rect.Top + 1);
            }

            // Always-visible crisp white X centered in the rounded square
            float cx = Width / 2f;
            float cy = Height / 2f;
            using var crossPen = new Pen(Color.White, 1.75f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(crossPen, cx - 4f, cy - 4f, cx + 4f, cy + 4f);
            g.DrawLine(crossPen, cx + 4f, cy - 4f, cx - 4f, cy + 4f);
        }
    }

    private sealed class AppleButton : Control
    {
        private readonly bool _isPrimary;
        private readonly bool _subtleBorder;
        private bool _hovered;
        private bool _pressed;

        public AppleButton(string text, bool isPrimary, bool subtleBorder)
        {
            Text = text;
            _isPrimary = isPrimary;
            _subtleBorder = subtleBorder;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Cursor = Cursors.Hand;
            BackColor = BgWindow;
        }

        protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hovered = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { _pressed = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _pressed = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Rectangle r = new(0, 0, Width - 1, Height - 1);
            Color bg = _isPrimary
                ? (_pressed ? AppleBluePress : (_hovered ? AppleBlueHover : AppleBlue))
                : (_pressed ? BgThumb : (_hovered ? BgButtonSecHover : (_subtleBorder ? BgButtonSec : BgWindow)));
            Color fg = _isPrimary ? Color.White : (_hovered ? TextPrimary : TextSecondary);

            using (GraphicsPath path = CreateRoundedRect(r, 8))
            using (var fill = new SolidBrush(bg))
            {
                g.FillPath(fill, path);
                if (_isPrimary || _subtleBorder)
                {
                    // Soft top edge specular highlight characteristic of macOS push buttons
                    using var specPen = new Pen(Color.FromArgb(_isPrimary ? 55 : 24, 255, 255, 255), 1f);
                    g.DrawLine(specPen, r.Left + 8, r.Top + 1, r.Right - 8, r.Top + 1);
                    if (!_isPrimary)
                    {
                        using var border = new Pen(Hairline, 1f);
                        g.DrawPath(border, path);
                    }
                }
            }

            using var font = new Font(_isPrimary ? "Segoe UI Semibold" : "Segoe UI", 9.25f, FontStyle.Regular);
            TextRenderer.DrawText(g, Text, font, r, fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }

    private sealed class AppleToggleSwitch : Control
    {
        private readonly System.Windows.Forms.Timer _animTimer;
        private bool _checked;
        private double _pos; // 0.0 = off, 1.0 = on
        private double _startPos;
        private long _animStartMs;
        private const int AnimDurationMs = 140;

        public event EventHandler<bool>? Toggled;

        public AppleToggleSwitch()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Cursor = Cursors.Hand;
            BackColor = BgGroup;

            _animTimer = new System.Windows.Forms.Timer { Interval = 16 };
            _animTimer.Tick += (_, _) =>
            {
                double t = Math.Clamp((Environment.TickCount64 - _animStartMs) / (double)AnimDurationMs, 0.0, 1.0);
                // Ease-out cubic matching unslop motion curve
                double eased = 1.0 - Math.Pow(1.0 - t, 3);
                double target = _checked ? 1.0 : 0.0;
                _pos = _startPos + (target - _startPos) * eased;
                Invalidate();
                if (t >= 1.0)
                {
                    _pos = target;
                    _animTimer.Stop();
                }
            };
        }

        public void SetChecked(bool value, bool animate)
        {
            if (_checked == value && (!animate || Math.Abs(_pos - (value ? 1.0 : 0.0)) < 0.01)) return;
            _checked = value;
            if (!animate || !IsHandleCreated)
            {
                _animTimer.Stop();
                _pos = value ? 1.0 : 0.0;
                Invalidate();
                return;
            }
            _startPos = _pos;
            _animStartMs = Environment.TickCount64;
            if (!_animTimer.Enabled) _animTimer.Start();
        }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            SetChecked(!_checked, animate: true);
            Toggled?.Invoke(this, _checked);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            Rectangle track = new(0, 1, Width - 1, Height - 3);
            Color trackColor = LerpColor(AppleSwitchOff, AppleGreen, _pos);

            using GraphicsPath path = CreateRoundedRect(track, 10);
            using var fill = new SolidBrush(trackColor);
            g.FillPath(fill, path);

            float knobSize = 18f;
            float minX = 2.5f;
            float maxX = Width - knobSize - 3.5f;
            float knobX = minX + (float)((maxX - minX) * _pos);
            float knobY = (Height - knobSize) / 2f;

            // Subtle contact shadow + pure white macOS thumb
            using var shadowBrush = new SolidBrush(Color.FromArgb(45, 0, 0, 0));
            g.FillEllipse(shadowBrush, knobX, knobY + 1f, knobSize, knobSize);
            using var knobBrush = new SolidBrush(Color.White);
            g.FillEllipse(knobBrush, knobX, knobY, knobSize, knobSize);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _animTimer.Dispose();
            base.Dispose(disposing);
        }
    }

    private sealed class AppleSegmentedControl<T> : Control where T : notnull
    {
        private readonly (string Label, T Value)[] _options;
        private readonly System.Windows.Forms.Timer _animTimer;
        private T _selected;
        private int _selectedIndex;
        private double _thumbPos;
        private double _startThumbPos;
        private long _animStartMs;
        private int _hoverIndex = -1;
        private const int AnimDurationMs = 150;

        public event EventHandler<T>? SelectionChanged;

        public AppleSegmentedControl((string Label, T Value)[] options)
        {
            _options = options;
            _selected = options[0].Value;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Cursor = Cursors.Hand;
            BackColor = BgGroup;

            _animTimer = new System.Windows.Forms.Timer { Interval = 16 };
            _animTimer.Tick += (_, _) =>
            {
                double t = Math.Clamp((Environment.TickCount64 - _animStartMs) / (double)AnimDurationMs, 0.0, 1.0);
                double eased = 1.0 - Math.Pow(1.0 - t, 3);
                _thumbPos = _startThumbPos + (_selectedIndex - _startThumbPos) * eased;
                Invalidate();
                if (t >= 1.0)
                {
                    _thumbPos = _selectedIndex;
                    _animTimer.Stop();
                }
            };
        }

        public void SetSelectedValue(T value, bool animate)
        {
            int idx = Array.FindIndex(_options, o => EqualityComparer<T>.Default.Equals(o.Value, value));
            if (idx < 0) idx = 0;
            _selected = _options[idx].Value;
            _selectedIndex = idx;

            if (!animate || !IsHandleCreated)
            {
                _animTimer.Stop();
                _thumbPos = idx;
                Invalidate();
                return;
            }
            _startThumbPos = _thumbPos;
            _animStartMs = Environment.TickCount64;
            if (!_animTimer.Enabled) _animTimer.Start();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int idx = Math.Clamp(e.X * _options.Length / Math.Max(1, Width), 0, _options.Length - 1);
            if (idx != _hoverIndex) { _hoverIndex = idx; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hoverIndex = -1;
            Invalidate();
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (!Enabled || e.Button != MouseButtons.Left) return;
            int idx = Math.Clamp(e.X * _options.Length / Math.Max(1, Width), 0, _options.Length - 1);
            SetSelectedValue(_options[idx].Value, animate: true);
            SelectionChanged?.Invoke(this, _selected);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Rectangle outer = new(0, 0, Width - 1, Height - 1);
            using (GraphicsPath op = CreateRoundedRect(outer, 8))
            using (var ob = new SolidBrush(BgWell))
            using (var oPen = new Pen(Hairline, 1f))
            {
                g.FillPath(ob, op);
                g.DrawPath(oPen, op);
            }

            float segW = (Width - 6f) / _options.Length;
            float thumbX = 3f + (float)(_thumbPos * segW);
            RectangleF thumbRect = new(thumbX, 3f, segW, Height - 7f);

            using (GraphicsPath tp = CreateRoundedRect(Rectangle.Round(thumbRect), 6))
            using (var tb = new SolidBrush(Enabled ? BgThumb : Color.FromArgb(30, 30, 33)))
            {
                g.FillPath(tb, tp);
                if (Enabled)
                {
                    using var specPen = new Pen(TopSpecular, 1f);
                    g.DrawLine(specPen, thumbRect.Left + 6, thumbRect.Top + 1, thumbRect.Right - 6, thumbRect.Top + 1);
                }
            }

            using var font = new Font("Segoe UI", 8.75f, FontStyle.Regular);
            using var activeFont = new Font("Segoe UI Semibold", 8.75f, FontStyle.Regular);

            for (int i = 0; i < _options.Length; i++)
            {
                bool isSelected = i == _selectedIndex;
                bool isHover = i == _hoverIndex && Enabled && !isSelected;
                Rectangle seg = new((int)(3 + i * segW), 3, (int)segW, Height - 6);

                Color fg = !Enabled ? TextMuted : (isSelected ? TextPrimary : (isHover ? TextPrimary : TextSecondary));
                TextRenderer.DrawText(g, _options[i].Label, isSelected ? activeFont : font, seg, fg,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _animTimer.Dispose();
            base.Dispose(disposing);
        }
    }

    private static Color LerpColor(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0.0, 1.0);
        return Color.FromArgb(
            (int)Math.Round(a.A + (b.A - a.A) * t),
            (int)Math.Round(a.R + (b.R - a.R) * t),
            (int)Math.Round(a.G + (b.G - a.G) * t),
            (int)Math.Round(a.B + (b.B - a.B) * t));
    }

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
}
