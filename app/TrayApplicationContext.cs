using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace TouchpadEdgeControl;

/// <summary>
/// Manages the system tray icon, settings menu, and connects touchpad edge slides to Brightness and Volume.
/// </summary>
public sealed class TrayApplicationContext : ApplicationContext
{
    private readonly AppSettings _settings;
    private readonly BrightnessController _brightness;
    private readonly CoreAudioVolume _audioVolume;
    private readonly MouseFreezeHook _mouseFreeze;
    private readonly TouchpadHidListener _hidListener;
    private readonly HudOverlayForm _hud;
    private readonly NotifyIcon _trayIcon;
    private readonly Icon _appIcon;
    private readonly EventWaitHandle _showUiEvent;
    private readonly ManualResetEventSlim _exitEvent = new(false);
    private readonly Thread _uiSignalThread;
    private readonly SynchronizationContext _uiSyncContext;
    private MainSettingsForm? _settingsForm;
    private TrayMenuForm? _trayMenuForm;

    private EdgeSide _dragSide;
    private bool _dragIsBrightness;
    private bool _dragMuted;
    private double _virtualValue;
    private double _lastDeltaY;
    private int _lastAppliedValue = -1;

    public TrayApplicationContext(bool showOnStart = false)
    {
        _settings = SettingsStore.Load();
        _brightness = new BrightnessController();
        _audioVolume = new CoreAudioVolume();
        _mouseFreeze = new MouseFreezeHook();
        _hud = new HudOverlayForm();
        _hidListener = new TouchpadHidListener(_settings, _mouseFreeze);
        _uiSyncContext = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();

        _hidListener.EdgeDragStarted += OnEdgeDragStarted;
        _hidListener.EdgeDragMoved += OnEdgeDragMoved;
        _hidListener.EdgeDragEnded += (_, _) =>
        {
            if (!_dragIsBrightness) _audioVolume.EndSession();
        };
        _hidListener.CornerHoldTriggered += (_, _) => WindowsShortcuts.OpenClipboardHistory();
        _hidListener.TouchTelemetry += (_, te) => _settingsForm?.UpdateTelemetry(te);

        _showUiEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ShowUiEventName);
        _uiSignalThread = new Thread(WaitForShowSignal)
        {
            IsBackground = true,
            Name = "SingleInstanceUiSignalWaiter"
        };
        _uiSignalThread.Start();

        _appIcon = CreateTrayIcon();
        _trayIcon = new NotifyIcon
        {
            Icon = _appIcon,
            Visible = true
        };
        _trayIcon.MouseUp += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) ShowSettingsWindow();
            else if (e.Button == MouseButtons.Right) ShowTrayMenu();
        };
        UpdateTrayText();

        if (showOnStart)
        {
            ShowSettingsWindow();
        }
        else
        {
            TrimWorkingSet();
        }

        if (!_hidListener.IsTouchpadRegistered)
        {
            _trayIcon.ShowBalloonTip(
                4000,
                "Touchpad Edge Control",
                "Could not register Windows Precision Touchpad Raw Input.",
                ToolTipIcon.Warning);
        }
        else
        {
            string left = _settings.GetFunctionForSide(EdgeSide.Left);
            string right = _settings.GetFunctionForSide(EdgeSide.Right);
            string corner = _settings.ClipboardCorner == CornerTrigger.TopRight ? "Top-Right Hold" : "Top-Left Hold";
            _trayIcon.ShowBalloonTip(
                3500,
                "Touchpad Edge Control is active",
                $"Left: {left} | Right: {right} | {corner}: Clipboard",
                ToolTipIcon.Info);
        }
    }

    private void OnEdgeDragStarted(object? sender, EdgeSide side)
    {
        _dragSide = side;
        _dragIsBrightness = _settings.SwapSides ? side == EdgeSide.Right : side == EdgeSide.Left;
        _lastDeltaY = 0;

        if (_dragIsBrightness)
        {
            int cur = _brightness.GetBrightness();
            _virtualValue = cur;
            _lastAppliedValue = cur;
            _dragMuted = false;
            _hud.ShowValue(HudKind.Brightness, cur, isMuted: false);
        }
        else
        {
            var (vol, muted) = _audioVolume.BeginSessionAndGetState();
            _virtualValue = vol;
            _lastAppliedValue = vol;
            _dragMuted = muted;
            _hud.ShowValue(HudKind.Volume, vol, muted);
        }
    }

    private void OnEdgeDragMoved(object? sender, EdgeSlideEventArgs e)
    {
        if (e.Side != _dragSide) return;

        double stepDelta = e.DeltaYNormalized - _lastDeltaY;
        _lastDeltaY = e.DeltaYNormalized;

        _virtualValue = Math.Clamp(_virtualValue + stepDelta * 100.0 * _settings.Sensitivity, 0.0, 100.0);
        int target = (int)Math.Round(_virtualValue);

        if (_dragIsBrightness)
        {
            if (target != _lastAppliedValue)
            {
                _brightness.QueueBrightness(target);
                _lastAppliedValue = target;
            }
            _hud.ShowValue(HudKind.Brightness, _virtualValue, isMuted: false);
        }
        else
        {
            if (target != _lastAppliedValue)
            {
                (_, _dragMuted) = _audioVolume.SetVolumePercent(target, _settings.UnmuteOnVolumeChange, _lastAppliedValue);
                _lastAppliedValue = target;
            }
            _hud.ShowValue(HudKind.Volume, _virtualValue, _dragMuted);
        }
    }

    private void ShowTrayMenu()
    {
        if (_trayMenuForm is { IsDisposed: false })
        {
            _trayMenuForm.Close();
            return;
        }

        _trayMenuForm = new TrayMenuForm(
            _settings,
            onSettingsChanged: SaveAndRefresh,
            onOpenControls: ShowSettingsWindow,
            onOpenClipboard: WindowsShortcuts.OpenClipboardHistory,
            onPreviewHud: ShowPreviewHud,
            onQuitApp: ExitThread);
        _trayMenuForm.FormClosed += (_, _) =>
        {
            _trayMenuForm = null;
            if (_settingsForm == null) TrimWorkingSet();
        };
        _trayMenuForm.ShowAtCursor();
    }

    private void WaitForShowSignal()
    {
        WaitHandle[] handles = { _showUiEvent, _exitEvent.WaitHandle };
        while (WaitHandle.WaitAny(handles) == 0)
        {
            try
            {
                _uiSyncContext.Post(_ => ShowSettingsWindow(), null);
            }
            catch
            {
                break;
            }
        }
    }

    private void ShowSettingsWindow()
    {
        if (_settingsForm == null || _settingsForm.IsDisposed)
        {
            _settingsForm = new MainSettingsForm(
                _settings,
                onSettingsChanged: SaveAndRefresh,
                onPreviewHud: ShowPreviewHud);
            _settingsForm.FormClosed += (_, _) =>
            {
                _hidListener.TelemetryActive = false;
                _settingsForm = null;
                TrimWorkingSet();
            };
        }

        _hidListener.TelemetryActive = true;
        _settingsForm.ShowAndFocus();
    }

    private static void TrimWorkingSet()
    {
        try
        {
            SetProcessWorkingSetSize(GetCurrentProcess(), new IntPtr(-1), new IntPtr(-1));
        }
        catch { }
    }

    private void ShowPreviewHud()
    {
        var (vol, muted) = _audioVolume.GetVolumeState();
        _audioVolume.EndSession();
        _hud.ShowValue(HudKind.Volume, vol, muted);
    }

    private void SaveAndRefresh()
    {
        SettingsStore.Save(_settings);
        UpdateTrayText();
        if (_settingsForm is { IsDisposed: false })
        {
            _settingsForm.SyncFromSettings();
        }
    }

    private void UpdateTrayText()
    {
        string left = _settings.GetFunctionForSide(EdgeSide.Left);
        string right = _settings.GetFunctionForSide(EdgeSide.Right);
        string text = _settings.Enabled
            ? $"Touchpad Edge Control\nLeft: {left} | Right: {right}"
            : "Touchpad Edge Control (Paused)";
        _trayIcon.Text = text.Length > 63 ? text[..63] : text;
    }

    private static Icon CreateTrayIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using Graphics g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);

        // Apple Dark trackpad outline with white brightness rail & System Blue volume rail
        using var padBrush = new SolidBrush(Color.FromArgb(28, 28, 30));
        using var padPen = new Pen(Color.FromArgb(190, 245, 245, 247), 2f);
        using var path = new GraphicsPath();
        int r = 6;
        path.AddArc(2, 5, r, r, 180, 90);
        path.AddArc(24, 5, r, r, 270, 90);
        path.AddArc(24, 21, r, r, 0, 90);
        path.AddArc(2, 21, r, r, 90, 90);
        path.CloseFigure();
        g.FillPath(padBrush, path);
        g.DrawPath(padPen, path);

        using var leftPen = new Pen(Color.FromArgb(245, 245, 247), 3f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var rightPen = new Pen(Color.FromArgb(10, 132, 255), 3f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(leftPen, 6, 10, 6, 22);
        g.DrawLine(rightPen, 26, 10, 26, 22);

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var tempIcon = Icon.FromHandle(hIcon);
            return (Icon)tempIcon.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    protected override void ExitThreadCore()
    {
        _exitEvent.Set();
        _uiSignalThread.Join(250);
        _showUiEvent.Dispose();
        _exitEvent.Dispose();
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        _appIcon.Dispose();
        _hidListener.Dispose();
        _mouseFreeze.Dispose();
        _audioVolume.Dispose();
        _brightness.Dispose();
        _trayMenuForm?.Dispose();
        _settingsForm?.Dispose();
        _hud.Dispose();
        base.ExitThreadCore();
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr dwMinimumWorkingSetSize, IntPtr dwMaximumWorkingSetSize);
}
