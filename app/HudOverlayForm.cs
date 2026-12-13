using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace TouchpadEdgeControl;

public enum HudKind
{
    Brightness,
    Volume
}

/// <summary>
/// Apple Control Center-inspired, click-through floating OSD pill using Windows 11 DWM smooth rounded corners.
/// </summary>
public sealed class HudOverlayForm : Form
{
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWCP_ROUND = 2;

    // Apple macOS Dark palette
    private static readonly Color SurfaceBg = Color.FromArgb(30, 30, 34);        // #1E1E22
    private static readonly Color TrackBg = Color.FromArgb(52, 52, 58);          // #34343A
    private static readonly Color TextPrimary = Color.FromArgb(245, 245, 247);   // #F5F5F7
    private static readonly Color TextSecondary = Color.FromArgb(174, 174, 178); // #AEAEB2
    private static readonly Color AppleBlue = Color.FromArgb(10, 132, 255);      // #0A84FF
    private static readonly Color AppleWhite = Color.FromArgb(245, 245, 247);    // #F5F5F7
    private static readonly Color AppleRed = Color.FromArgb(255, 69, 58);        // #FF453A

    private static readonly SolidBrush TrackBrush = new(TrackBg);
    private static readonly SolidBrush TitleBrush = new(TextSecondary);
    private static readonly SolidBrush PctBrush = new(TextPrimary);
    private static readonly SolidBrush WhiteFillBrush = new(AppleWhite);
    private static readonly SolidBrush BlueFillBrush = new(AppleBlue);
    private static readonly SolidBrush RedFillBrush = new(AppleRed);
    private static readonly Font TitleFont = new("Segoe UI", 9.5f, FontStyle.Regular);
    private static readonly Font PctFont = new("Segoe UI Semibold", 9.5f, FontStyle.Regular);

    private readonly System.Windows.Forms.Timer _holdTimer;
    private readonly System.Windows.Forms.Timer _fadeTimer;

    private HudKind _kind = HudKind.Volume;
    private double _smoothValue;
    private int _value;
    private bool _muted;
    private long _lastPaintTickMs;

    public HudOverlayForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        Size = new Size(264, 64); // 4px grid
        BackColor = SurfaceBg;
        DoubleBuffered = true;
        Opacity = 0;

        _fadeTimer = new System.Windows.Forms.Timer { Interval = 20 };
        _fadeTimer.Tick += (_, _) =>
        {
            if (Opacity > 0.08)
            {
                Opacity = Math.Max(0, Opacity - 0.1);
            }
            else
            {
                _fadeTimer.Stop();
                Opacity = 0;
                Hide();
            }
        };

        _holdTimer = new System.Windows.Forms.Timer { Interval = 1050 };
        _holdTimer.Tick += (_, _) =>
        {
            _holdTimer.Stop();
            _fadeTimer.Start();
        };
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int dark = 1;
        int round = DWMWCP_ROUND;
        int borderColor = 0x00403C3A; // COLORREF 0x00BBGGRR (~#3A3C40 hairline)
        DwmSetWindowAttribute(Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
        DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
        DwmSetWindowAttribute(Handle, DWMWA_BORDER_COLOR, ref borderColor, sizeof(int));
    }

    public void ShowValue(HudKind kind, double exactPercent, bool isMuted)
    {
        _kind = kind;
        _smoothValue = Math.Clamp(exactPercent, 0.0, 100.0);
        _value = (int)Math.Round(_smoothValue);
        _muted = isMuted;

        bool wasHidden = !Visible;
        if (wasHidden)
        {
            PositionOnActiveScreen();
        }

        _fadeTimer.Stop();
        _holdTimer.Stop();
        Opacity = 0.96;
        if (wasHidden)
        {
            Show();
        }

        long now = Environment.TickCount64;
        if (wasHidden || now - _lastPaintTickMs >= 16)
        {
            _lastPaintTickMs = now;
            Invalidate();
            Update();
        }
        else
        {
            Invalidate();
        }
        _holdTimer.Start();
    }

    private void PositionOnActiveScreen()
    {
        Screen screen = Screen.FromPoint(Cursor.Position);
        Rectangle work = screen.WorkingArea;
        int x = work.Left + (work.Width - Width) / 2;
        int y = work.Bottom - Height - 36;
        if (Location.X != x || Location.Y != y)
        {
            Location = new Point(x, y);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        bool isMutedVol = _kind == HudKind.Volume && _muted;
        SolidBrush fillBrush = isMutedVol
            ? RedFillBrush
            : (_kind == HudKind.Brightness ? WhiteFillBrush : BlueFillBrush);
        Color iconColor = isMutedVol ? AppleRed : TextPrimary;

        Rectangle iconRect = new(16, 20, 24, 24);
        if (_kind == HudKind.Brightness)
        {
            DrawSunIcon(g, iconRect, iconColor);
        }
        else
        {
            DrawSpeakerIcon(g, iconRect, iconColor, _muted, _value);
        }

        string title = _kind == HudKind.Brightness ? "Brightness" : (_muted ? "Volume (muted)" : "Volume");
        string pctText = $"{_value}%";

        g.DrawString(title, TitleFont, TitleBrush, 52, 12);

        SizeF pctSize = g.MeasureString(pctText, PctFont);
        g.DrawString(pctText, PctFont, PctBrush, Width - 16 - pctSize.Width, 12);

        Rectangle track = new(52, 40, Width - 68, 8);
        using (GraphicsPath trackPath = CreateRoundedRect(track, 4))
        {
            g.FillPath(TrackBrush, trackPath);
        }

        int fillWidth = (int)Math.Round(track.Width * (_smoothValue / 100.0));
        if (fillWidth > 0)
        {
            int clampedW = Math.Max(8, fillWidth);
            Rectangle fillRect = new(track.X, track.Y, Math.Min(track.Width, clampedW), track.Height);
            using GraphicsPath fillPath = CreateRoundedRect(fillRect, 4);
            g.FillPath(fillBrush, fillPath);
        }
    }

    private static void DrawSunIcon(Graphics g, Rectangle r, Color color)
    {
        float cx = r.X + r.Width / 2f;
        float cy = r.Y + r.Height / 2f;
        using var pen = new Pen(color, 1.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round };

        g.DrawEllipse(pen, cx - 3.5f, cy - 3.5f, 7f, 7f);
        for (int i = 0; i < 8; i++)
        {
            double angle = i * Math.PI / 4.0;
            g.DrawLine(pen,
                cx + (float)(Math.Cos(angle) * 6.0), cy + (float)(Math.Sin(angle) * 6.0),
                cx + (float)(Math.Cos(angle) * 8.2), cy + (float)(Math.Sin(angle) * 8.2));
        }
    }

    private static void DrawSpeakerIcon(Graphics g, Rectangle r, Color color, bool muted, int value)
    {
        float cx = r.X + 3f;
        float cy = r.Y + r.Height / 2f;
        using var pen = new Pen(color, 1.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };

        PointF[] outline =
        {
            new(cx, cy - 2.5f),
            new(cx + 3.5f, cy - 2.5f),
            new(cx + 8.5f, cy - 6.5f),
            new(cx + 8.5f, cy + 6.5f),
            new(cx + 3.5f, cy + 2.5f),
            new(cx, cy + 2.5f)
        };
        g.DrawPolygon(pen, outline);

        if (muted || value == 0)
        {
            g.DrawLine(pen, cx + 12f, cy - 3f, cx + 17f, cy + 3f);
            g.DrawLine(pen, cx + 17f, cy - 3f, cx + 12f, cy + 3f);
        }
        else
        {
            g.DrawArc(pen, cx + 9f, cy - 4f, 6f, 8f, -50, 100);
            if (value >= 45)
            {
                g.DrawArc(pen, cx + 10.5f, cy - 6.5f, 10f, 13f, -50, 100);
            }
        }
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

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _holdTimer.Dispose();
            _fadeTimer.Dispose();
        }
        base.Dispose(disposing);
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
}
