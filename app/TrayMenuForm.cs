using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace TouchpadEdgeControl;

/// <summary>
/// Apple Dark Mode tray popover replacing the default Windows ContextMenuStrip on right-click.
/// Uses Windows 11 DWM rounded corners, Apple System Blue hover highlights, inline compact pills,
/// and auto-dismisses on focus loss or Escape.
/// </summary>
public sealed class TrayMenuForm : Form
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWCP_ROUND = 2;

    private static readonly Color BgMenu = Color.FromArgb(30, 30, 34);           // #1E1E22
    private static readonly Color BgWell = Color.FromArgb(20, 20, 22);           // #141416
    private static readonly Color BgThumb = Color.FromArgb(58, 58, 63);          // #3A3A3F
    private static readonly Color Hairline = Color.FromArgb(24, 255, 255, 255);  // ~9% white
    private static readonly Color TextPrimary = Color.FromArgb(245, 245, 247);   // #F5F5F7
    private static readonly Color TextSecondary = Color.FromArgb(174, 174, 178); // #AEAEB2
    private static readonly Color TextMuted = Color.FromArgb(142, 142, 147);     // #8E8E93
    private static readonly Color AppleBlue = Color.FromArgb(10, 132, 255);      // #0A84FF
    private static readonly Color AppleGreen = Color.FromArgb(48, 209, 88);      // #30D158
    private static readonly Color AppleRed = Color.FromArgb(255, 69, 58);        // #FF453A
    private static readonly Color SwitchOff = Color.FromArgb(58, 58, 62);        // #3A3A3E

    private readonly AppSettings _settings;
    private readonly Action _onSettingsChanged;
    private readonly Action _onOpenControls;
    private readonly Action _onOpenClipboard;
    private readonly Action _onPreviewHud;
    private readonly Action _onQuitApp;

    private long _openedTickMs;

    public TrayMenuForm(
        AppSettings settings,
        Action onSettingsChanged,
        Action onOpenControls,
        Action onOpenClipboard,
        Action onPreviewHud,
        Action onQuitApp)
    {
        _settings = settings;
        _onSettingsChanged = onSettingsChanged;
        _onOpenControls = onOpenControls;
        _onOpenClipboard = onOpenClipboard;
        _onPreviewHud = onPreviewHud;
        _onQuitApp = onQuitApp;

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        Size = new Size(276, 372); // Strict 4px grid
        BackColor = BgMenu;
        DoubleBuffered = true;
        KeyPreview = true;

        BuildContent();

        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape)
            {
                Close();
                e.Handled = true;
            }
        };

        Deactivate += (_, _) =>
        {
            if (Environment.TickCount64 - _openedTickMs > 120)
            {
                Close();
            }
        };
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int dark = 1;
        int round = DWMWCP_ROUND;
        int borderColor = 0x0044403E;
        DwmSetWindowAttribute(Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
        DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
        DwmSetWindowAttribute(Handle, DWMWA_BORDER_COLOR, ref borderColor, sizeof(int));
    }

    public void ShowAtCursor()
    {
        Point cursor = Cursor.Position;
        Rectangle work = Screen.FromPoint(cursor).WorkingArea;

        int x = Math.Clamp(cursor.X - Width + 24, work.Left + 8, Math.Max(work.Left + 8, work.Right - Width - 8));
        int y = cursor.Y - Height - 12;
        if (y < work.Top + 8)
        {
            y = Math.Min(work.Bottom - Height - 8, cursor.Y + 12);
        }
        Location = new Point(x, y);

        _openedTickMs = Environment.TickCount64;
        Show();
        SetForegroundWindow(Handle);
        Activate();
    }

    private void BuildContent()
    {
        int y = 8;
        int w = Width - 16;

        // Header: Status + Master Toggle (36px)
        var headerRow = new HeaderToggleRow(_settings)
        {
            Location = new Point(8, y),
            Size = new Size(w, 36)
        };
        headerRow.Toggled += (_, val) =>
        {
            _settings.Enabled = val;
            _onSettingsChanged();
            Invalidate(true);
        };
        Controls.Add(headerRow);
        y += 44; // 36 + 8 (divider at y - 4)

        // Primary actions (32px each)
        AddMenuItem("Open Controls", null, y, () =>
        {
            Close();
            _onOpenControls();
        });
        y += 32;

        AddMenuItem("Clipboard History", "Win + V", y, () =>
        {
            Close();
            _onOpenClipboard();
        });
        y += 32;

        string swapSub = _settings.SwapSides ? "Left Vol · Right Brt" : "Left Brt · Right Vol";
        AddMenuItem("Swap Edge Sides", swapSub, y, () =>
        {
            _settings.SwapSides = !_settings.SwapSides;
            _onSettingsChanged();
            Close();
        });
        y += 32;

        AddMenuItem("Preview HUD", null, y, () =>
        {
            Close();
            _onPreviewHud();
        });
        y += 40; // +8 gap for divider

        // Compact inline segmented selectors (Edge width & Sensitivity)
        var widthRow = new CompactSegmentRow<double>(
            "Edge width",
            new (string, double)[] { ("5%", 5.0), ("8%", 8.0), ("12%", 12.0) },
            Math.Abs(_settings.EdgeWidthPercent - 5.0) < 0.5 ? 5.0 :
            (Math.Abs(_settings.EdgeWidthPercent - 12.0) < 0.5 ? 12.0 : 8.0))
        {
            Location = new Point(8, y),
            Size = new Size(w, 32)
        };
        widthRow.SelectionChanged += (_, val) => { _settings.EdgeWidthPercent = val; _onSettingsChanged(); };
        Controls.Add(widthRow);
        y += 34;

        var sensRow = new CompactSegmentRow<double>(
            "Sensitivity",
            new (string, double)[] { ("Slow", 0.9), ("Norm", 1.25), ("Fast", 1.75) },
            _settings.Sensitivity < 1.05 ? 0.9 : (_settings.Sensitivity > 1.5 ? 1.75 : 1.25))
        {
            Location = new Point(8, y),
            Size = new Size(w, 32)
        };
        sensRow.SelectionChanged += (_, val) => { _settings.Sensitivity = val; _onSettingsChanged(); };
        Controls.Add(sensRow);
        y += 40;

        // Checkable toggle rows (32px each)
        var freezeItem = new MenuCheckRow("Freeze cursor while sliding", _settings.FreezeCursorWhileSliding)
        {
            Location = new Point(8, y),
            Size = new Size(w, 32)
        };
        freezeItem.Toggled += (_, val) => { _settings.FreezeCursorWhileSliding = val; _onSettingsChanged(); };
        Controls.Add(freezeItem);
        y += 32;

        var autoStartItem = new MenuCheckRow("Start with Windows", SettingsStore.IsAutoStartEnabled())
        {
            Location = new Point(8, y),
            Size = new Size(w, 32)
        };
        autoStartItem.Toggled += (_, val) => { SettingsStore.SetAutoStart(val); };
        Controls.Add(autoStartItem);
        y += 40;

        // Quit row
        AddMenuItem("Quit Touchpad Edge Control", null, y, () =>
        {
            Close();
            _onQuitApp();
        }, isDanger: true);
    }

    private void AddMenuItem(string text, string? rightBadge, int y, Action onClick, bool isDanger = false)
    {
        var row = new MenuActionRow(text, rightBadge, isDanger)
        {
            Location = new Point(8, y),
            Size = new Size(Width - 16, 32)
        };
        row.Click += (_, _) => onClick();
        Controls.Add(row);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var divPen = new Pen(Hairline, 1f);
        // Dividers at 48, 176, 252, 328 (4px grid)
        e.Graphics.DrawLine(divPen, 14, 48, Width - 14, 48);
        e.Graphics.DrawLine(divPen, 14, 180, Width - 14, 180);
        e.Graphics.DrawLine(divPen, 14, 254, Width - 14, 254);
        e.Graphics.DrawLine(divPen, 14, 326, Width - 14, 326);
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

    private sealed class HeaderToggleRow : Control
    {
        private readonly AppSettings _settings;
        public event EventHandler<bool>? Toggled;

        public HeaderToggleRow(AppSettings settings)
        {
            _settings = settings;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Cursor = Cursors.Hand;
            BackColor = BgMenu;
        }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            Toggled?.Invoke(this, !_settings.Enabled);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            using var dotBrush = new SolidBrush(_settings.Enabled ? AppleGreen : TextMuted);
            g.FillEllipse(dotBrush, 8, 14, 8, 8);

            using var titleFont = new Font("Segoe UI Semibold", 9.5f, FontStyle.Regular);
            using var titleBrush = new SolidBrush(TextPrimary);
            g.DrawString("Edge Controls", titleFont, titleBrush, 22, 9);

            // Compact Apple switch on right
            Rectangle track = new(Width - 44, 7, 36, 22);
            using GraphicsPath tp = CreateRoundedRect(track, 10);
            using var tb = new SolidBrush(_settings.Enabled ? AppleGreen : SwitchOff);
            g.FillPath(tb, tp);

            int kx = _settings.Enabled ? track.Right - 19 : track.Left + 3;
            using var kb = new SolidBrush(Color.White);
            g.FillEllipse(kb, kx, track.Y + 3, 16, 16);
        }
    }

    private sealed class MenuActionRow : Control
    {
        private readonly string? _badge;
        private readonly bool _isDanger;
        private bool _hovered;

        public MenuActionRow(string text, string? badge, bool isDanger)
        {
            Text = text;
            _badge = badge;
            _isDanger = isDanger;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Cursor = Cursors.Hand;
            BackColor = BgMenu;
        }

        protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hovered = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            if (_hovered)
            {
                Rectangle r = new(0, 1, Width - 1, Height - 3);
                using GraphicsPath p = CreateRoundedRect(r, 6);
                using var b = new SolidBrush(_isDanger ? Color.FromArgb(42, AppleRed) : AppleBlue);
                g.FillPath(b, p);
            }

            Color fg = _hovered
                ? (_isDanger ? AppleRed : Color.White)
                : (_isDanger ? TextSecondary : TextPrimary);

            using var font = new Font("Segoe UI", 9.25f, FontStyle.Regular);
            using var brush = new SolidBrush(fg);
            g.DrawString(Text, font, brush, 10, 7);

            if (!string.IsNullOrEmpty(_badge))
            {
                using var badgeFont = new Font("Segoe UI", 8.25f, FontStyle.Regular);
                SizeF sz = g.MeasureString(_badge, badgeFont);
                Color badgeCol = _hovered ? Color.FromArgb(225, 255, 255, 255) : TextMuted;
                using var bBrush = new SolidBrush(badgeCol);
                g.DrawString(_badge, badgeFont, bBrush, Width - 10 - sz.Width, 8);
            }
        }
    }

    private sealed class MenuCheckRow : Control
    {
        private bool _checked;
        private bool _hovered;
        public event EventHandler<bool>? Toggled;

        public MenuCheckRow(string text, bool isChecked)
        {
            Text = text;
            _checked = isChecked;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Cursor = Cursors.Hand;
            BackColor = BgMenu;
        }

        protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hovered = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            _checked = !_checked;
            Invalidate();
            Toggled?.Invoke(this, _checked);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            if (_hovered)
            {
                Rectangle r = new(0, 1, Width - 1, Height - 3);
                using GraphicsPath p = CreateRoundedRect(r, 6);
                using var b = new SolidBrush(AppleBlue);
                g.FillPath(b, p);
            }

            // Crisp checkmark or subtle empty indicator on left
            if (_checked)
            {
                using var pen = new Pen(_hovered ? Color.White : AppleBlue, 1.75f)
                { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                g.DrawLines(pen, new PointF[] { new(10, 16), new(13.5f, 19.5f), new(20, 12.5f) });
            }

            using var font = new Font("Segoe UI", 9.25f, FontStyle.Regular);
            using var brush = new SolidBrush(_hovered ? Color.White : TextPrimary);
            g.DrawString(Text, font, brush, 28, 7);
        }
    }

    private sealed class CompactSegmentRow<T> : Control where T : notnull
    {
        private readonly string _label;
        private readonly (string Label, T Value)[] _options;
        private int _selectedIndex;
        private int _hoverIndex = -1;
        private Rectangle _wellRect;

        public event EventHandler<T>? SelectionChanged;

        public CompactSegmentRow(string label, (string Label, T Value)[] options, T initial)
        {
            _label = label;
            _options = options;
            _selectedIndex = Math.Max(0, Array.FindIndex(options, o => EqualityComparer<T>.Default.Equals(o.Value, initial)));
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Cursor = Cursors.Hand;
            BackColor = BgMenu;
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            _wellRect = new Rectangle(Width - 144, 4, 136, Height - 8);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int idx = _wellRect.Contains(e.Location)
                ? Math.Clamp((e.X - _wellRect.X) * _options.Length / Math.Max(1, _wellRect.Width), 0, _options.Length - 1)
                : -1;
            if (idx != _hoverIndex) { _hoverIndex = idx; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e) { _hoverIndex = -1; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button != MouseButtons.Left || !_wellRect.Contains(e.Location)) return;
            int idx = Math.Clamp((e.X - _wellRect.X) * _options.Length / Math.Max(1, _wellRect.Width), 0, _options.Length - 1);
            _selectedIndex = idx;
            Invalidate();
            SelectionChanged?.Invoke(this, _options[idx].Value);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            using var labelFont = new Font("Segoe UI", 9f, FontStyle.Regular);
            using var labelBrush = new SolidBrush(TextSecondary);
            g.DrawString(_label, labelFont, labelBrush, 10, 7);

            using (GraphicsPath wp = CreateRoundedRect(_wellRect, 6))
            using (var wb = new SolidBrush(BgWell))
            using (var wPen = new Pen(Hairline, 1f))
            {
                g.FillPath(wb, wp);
                g.DrawPath(wPen, wp);
            }

            float segW = (_wellRect.Width - 4f) / _options.Length;
            using var segFont = new Font("Segoe UI", 8f, FontStyle.Regular);
            using var activeFont = new Font("Segoe UI Semibold", 8f, FontStyle.Regular);

            for (int i = 0; i < _options.Length; i++)
            {
                bool sel = i == _selectedIndex;
                RectangleF seg = new(_wellRect.X + 2 + i * segW, _wellRect.Y + 2, segW, _wellRect.Height - 4);
                if (sel)
                {
                    using GraphicsPath sp = CreateRoundedRect(Rectangle.Round(seg), 4);
                    using var sb = new SolidBrush(BgThumb);
                    g.FillPath(sb, sp);
                }
                Color fg = sel ? TextPrimary : (i == _hoverIndex ? TextPrimary : TextMuted);
                TextRenderer.DrawText(g, _options[i].Label, sel ? activeFont : segFont, Rectangle.Round(seg), fg,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}
