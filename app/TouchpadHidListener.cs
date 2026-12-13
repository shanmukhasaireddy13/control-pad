using System.Runtime.InteropServices;

namespace TouchpadEdgeControl;

public sealed class EdgeSlideEventArgs : EventArgs
{
    public EdgeSide Side { get; init; }
    public double DeltaYNormalized { get; init; } // Positive = sliding UP, negative = sliding DOWN
}

public sealed class TouchTelemetryEventArgs : EventArgs
{
    public bool IsTouching { get; init; }
    public double XNorm { get; init; }
    public double YNorm { get; init; }
    public int ContactCount { get; init; }
    public string StateLabel { get; init; } = "Idle";
}

/// <summary>
/// Listens to Windows Precision Touchpad HID reports (UsagePage 0x0D, Usage 0x05) via Raw Input (WM_INPUT)
/// and detects deliberate single-finger vertical slides along the left or right edge of the touchpad.
/// </summary>
public sealed class TouchpadHidListener : NativeWindow, IDisposable
{
    private const int WM_INPUT = 0x00FF;
    private const uint RIDEV_INPUTSINK = 0x00000100;
    private const uint RID_INPUT = 0x10000003;
    private const uint RIDI_PREPARSEDDATA = 0x20000005;

    private const ushort USAGE_PAGE_GENERIC_DESKTOP = 0x01;
    private const ushort USAGE_X = 0x30;
    private const ushort USAGE_Y = 0x31;

    private const ushort USAGE_PAGE_DIGITIZER = 0x0D;
    private const ushort USAGE_TOUCHPAD = 0x05;
    private const ushort USAGE_TIP_SWITCH = 0x42;
    private const ushort USAGE_CONTACT_ID = 0x51;
    private const ushort USAGE_CONTACT_COUNT = 0x54;

    private enum GestureState
    {
        Idle,
        PendingCornerHold,
        PendingEdge,
        LockedEdge,
        SuppressedUntilLift
    }

    private sealed class TouchpadDeviceCache : IDisposable
    {
        public IntPtr PreparsedData;
        public ushort ContactCountLinkCollection;
        public int XMin, XMax, YMin, YMax;
        public List<ushort> SlotLinkCollections = new();

        public void Dispose()
        {
            if (PreparsedData != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(PreparsedData);
                PreparsedData = IntPtr.Zero;
            }
        }
    }

    private readonly AppSettings _settings;
    private readonly MouseFreezeHook _mouseFreeze;
    private readonly System.Windows.Forms.Timer _watchdogTimer;
    private readonly Dictionary<IntPtr, TouchpadDeviceCache> _devices = new();

    // Pre-allocated buffers to eliminate per-packet GC pressure during 200Hz touchpad motion
    private IntPtr _rawInputBuffer = Marshal.AllocHGlobal(256);
    private int _rawInputBufferCapacity = 256;
    private byte[] _reportBuffer = new byte[64];
    private readonly ushort[] _usageBuffer = new ushort[16];

    private GestureState _state = GestureState.Idle;
    private EdgeSide _activeSide;
    private uint _trackedContactId;
    private double _startXNorm;
    private double _startYNorm;
    private double _anchorYNorm;
    private long _cornerHoldStartTickMs;
    private long _lastPacketTickMs;
    private bool _disposed;

    public event EventHandler<EdgeSide>? EdgeDragStarted;
    public event EventHandler<EdgeSlideEventArgs>? EdgeDragMoved;
    public event EventHandler? EdgeDragEnded;
    public event EventHandler<CornerTrigger>? CornerHoldTriggered;
    public event EventHandler<TouchTelemetryEventArgs>? TouchTelemetry;

    public bool TelemetryActive { get; set; }
    public bool IsTouchpadRegistered { get; }

    public TouchpadHidListener(AppSettings settings, MouseFreezeHook mouseFreeze)
    {
        _settings = settings;
        _mouseFreeze = mouseFreeze;

        CreateHandle(new CreateParams
        {
            Caption = "TouchpadEdgeControl_RawInputSink",
            X = 0,
            Y = 0,
            Width = 0,
            Height = 0
        });

        var rid = new RAWINPUTDEVICE[]
        {
            new()
            {
                usUsagePage = USAGE_PAGE_DIGITIZER,
                usUsage = USAGE_TOUCHPAD,
                dwFlags = RIDEV_INPUTSINK,
                hwndTarget = Handle
            }
        };

        IsTouchpadRegistered = RegisterRawInputDevices(rid, (uint)rid.Length, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());

        // On-demand timer: stays stopped when Idle or during normal pointing (0 wakeups/sec at idle)
        _watchdogTimer = new System.Windows.Forms.Timer { Interval = 240 };
        _watchdogTimer.Tick += OnWatchdogTick;
    }

    private void OnWatchdogTick(object? sender, EventArgs e)
    {
        if (_state == GestureState.PendingCornerHold)
        {
            if (Environment.TickCount64 - _cornerHoldStartTickMs >= _settings.CornerHoldMs)
            {
                _watchdogTimer.Stop();
                _state = GestureState.SuppressedUntilLift;
                CornerHoldTriggered?.Invoke(this, _settings.ClipboardCorner);
            }
        }
        else if (_state == GestureState.PendingEdge || _state == GestureState.LockedEdge)
        {
            if (Environment.TickCount64 - _lastPacketTickMs > 350)
            {
                ResetToIdle();
            }
        }
        else
        {
            _watchdogTimer.Stop();
        }
    }

    private void EnsureWatchdog(int intervalMs)
    {
        if (_watchdogTimer.Interval != intervalMs) _watchdogTimer.Interval = intervalMs;
        if (!_watchdogTimer.Enabled) _watchdogTimer.Start();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_INPUT)
        {
            ProcessRawInput(m.LParam);
        }
        base.WndProc(ref m);
    }

    private void ProcessRawInput(IntPtr hRawInput)
    {
        if (!_settings.Enabled && !TelemetryActive)
        {
            if (_state != GestureState.Idle) ResetToIdle();
            return;
        }

        uint headerSize = (uint)Marshal.SizeOf<RAWINPUTHEADER>();
        uint size = 0;
        if (GetRawInputData(hRawInput, RID_INPUT, IntPtr.Zero, ref size, headerSize) != 0 || size == 0)
            return;

        if ((int)size > _rawInputBufferCapacity)
        {
            Marshal.FreeHGlobal(_rawInputBuffer);
            _rawInputBuffer = Marshal.AllocHGlobal((int)size);
            _rawInputBufferCapacity = (int)size;
        }

        if (GetRawInputData(hRawInput, RID_INPUT, _rawInputBuffer, ref size, headerSize) != size)
            return;

        uint dwType = (uint)Marshal.ReadInt32(_rawInputBuffer, 0);
        if (dwType != 2) // RIM_TYPEHID
            return;

        IntPtr hDevice = Marshal.ReadIntPtr(_rawInputBuffer, 8);
        var device = GetOrBuildDeviceCache(hDevice);
        if (device == null || device.SlotLinkCollections.Count == 0)
            return;

        uint dwSizeHid = (uint)Marshal.ReadInt32(_rawInputBuffer, (int)headerSize);
        uint dwCount = (uint)Marshal.ReadInt32(_rawInputBuffer, (int)headerSize + 4);
        int dataOffset = (int)headerSize + 8;

        if (dwSizeHid == 0 || dwCount == 0 || dataOffset + (int)(dwSizeHid * dwCount) > (int)size)
            return;

        if (_reportBuffer.Length < dwSizeHid)
        {
            _reportBuffer = new byte[dwSizeHid];
        }

        for (int r = 0; r < dwCount; r++)
        {
            Marshal.Copy(IntPtr.Add(_rawInputBuffer, dataOffset + r * (int)dwSizeHid), _reportBuffer, 0, (int)dwSizeHid);
            HandleHidReport(device, _reportBuffer, dwSizeHid);
        }
    }

    private void HandleHidReport(TouchpadDeviceCache device, byte[] report, uint reportLength)
    {
        _lastPacketTickMs = Environment.TickCount64;
        if (_state == GestureState.LockedEdge)
        {
            _mouseFreeze.RefreshTouchHeartbeat();
        }

        uint contactCount = 0;
        HidP_GetUsageValue(0, USAGE_PAGE_DIGITIZER, device.ContactCountLinkCollection, USAGE_CONTACT_COUNT,
            out contactCount, device.PreparsedData, report, reportLength);

        int activeCount = 0;
        uint activeId = 0;
        int activeX = 0;
        int activeY = 0;

        bool needCoords = _state != GestureState.SuppressedUntilLift || TelemetryActive;
        foreach (ushort lc in device.SlotLinkCollections)
        {
            uint usageLen = (uint)_usageBuffer.Length;
            int status = HidP_GetUsages(0, USAGE_PAGE_DIGITIZER, lc, _usageBuffer, ref usageLen,
                device.PreparsedData, report, reportLength);

            bool tipDown = false;
            if (status >= 0)
            {
                for (int i = 0; i < usageLen; i++)
                {
                    if (_usageBuffer[i] == USAGE_TIP_SWITCH)
                    {
                        tipDown = true;
                        break;
                    }
                }
            }

            if (!tipDown) continue;

            activeCount++;
            if (activeCount > 1) break; // Multi-finger gesture; never hijack

            if (needCoords)
            {
                HidP_GetUsageValue(0, USAGE_PAGE_DIGITIZER, lc, USAGE_CONTACT_ID, out activeId,
                    device.PreparsedData, report, reportLength);
                HidP_GetUsageValue(0, USAGE_PAGE_GENERIC_DESKTOP, lc, USAGE_X, out uint ux,
                    device.PreparsedData, report, reportLength);
                HidP_GetUsageValue(0, USAGE_PAGE_GENERIC_DESKTOP, lc, USAGE_Y, out uint uy,
                    device.PreparsedData, report, reportLength);
                activeX = (int)ux;
                activeY = (int)uy;
            }
        }

        if (activeCount == 0)
        {
            ResetToIdle();
            EmitTelemetry(false, 0, 0, 0, "Idle");
            return;
        }

        if (!_settings.Enabled)
        {
            if (TelemetryActive && activeCount == 1)
            {
                double xr = Math.Max(1, device.XMax - device.XMin);
                double yr = Math.Max(1, device.YMax - device.YMin);
                EmitTelemetry(true, Math.Clamp((activeX - device.XMin) / xr, 0.0, 1.0), Math.Clamp((activeY - device.YMin) / yr, 0.0, 1.0), 1, "Paused");
            }
            return;
        }

        if (activeCount > 1 || contactCount > 1)
        {
            EndLockedIfNeeded();
            _watchdogTimer.Stop();
            _state = GestureState.SuppressedUntilLift;
            EmitTelemetry(true, 0.5, 0.5, Math.Max(activeCount, (int)contactCount), "Multi-finger");
            return;
        }

        if (!needCoords)
        {
            return;
        }

        double xRange = Math.Max(1, device.XMax - device.XMin);
        double yRange = Math.Max(1, device.YMax - device.YMin);
        double xNorm = Math.Clamp((activeX - device.XMin) / xRange, 0.0, 1.0);
        double yNorm = Math.Clamp((activeY - device.YMin) / yRange, 0.0, 1.0);

        double edgeFrac = _settings.EdgeWidthPercent / 100.0;
        bool inLeftEdge = xNorm <= edgeFrac;
        bool inRightEdge = xNorm >= (1.0 - edgeFrac);
        bool inTargetCorner = _settings.ClipboardHistoryEnabled &&
            ((_settings.ClipboardCorner == CornerTrigger.TopRight && xNorm >= 0.86 && yNorm <= 0.18) ||
             (_settings.ClipboardCorner == CornerTrigger.TopLeft && xNorm <= 0.14 && yNorm <= 0.18));

        switch (_state)
        {
            case GestureState.Idle:
                if (inTargetCorner)
                {
                    _state = GestureState.PendingCornerHold;
                    _trackedContactId = activeId;
                    _startXNorm = xNorm;
                    _startYNorm = yNorm;
                    _cornerHoldStartTickMs = Environment.TickCount64;
                    _activeSide = _settings.ClipboardCorner == CornerTrigger.TopRight ? EdgeSide.Right : EdgeSide.Left;
                    EnsureWatchdog(Math.Max(30, _settings.CornerHoldMs));
                }
                else if (inLeftEdge || inRightEdge)
                {
                    _state = GestureState.PendingEdge;
                    _activeSide = inLeftEdge ? EdgeSide.Left : EdgeSide.Right;
                    _trackedContactId = activeId;
                    _startXNorm = xNorm;
                    _startYNorm = yNorm;
                }
                else
                {
                    _state = GestureState.SuppressedUntilLift;
                }
                break;

            case GestureState.PendingCornerHold:
                if (activeId != _trackedContactId)
                {
                    _watchdogTimer.Stop();
                    _state = GestureState.SuppressedUntilLift;
                    break;
                }

                double cdx = Math.Abs(xNorm - _startXNorm);
                double cdy = Math.Abs(yNorm - _startYNorm);

                // Only transition to edge slider if movement is strictly vertical along the outer edge (not diagonal)
                bool onActiveEdge = _activeSide == EdgeSide.Left ? xNorm <= edgeFrac + 0.015 : xNorm >= (1.0 - edgeFrac - 0.015);
                if (onActiveEdge && cdy >= 0.035 && cdy >= cdx * 2.2)
                {
                    _state = GestureState.LockedEdge;
                    _anchorYNorm = yNorm;
                    EnsureWatchdog(200);
                    if (_settings.FreezeCursorWhileSliding)
                    {
                        _mouseFreeze.SetFrozen(true);
                    }
                    EdgeDragStarted?.Invoke(this, _activeSide);
                    break;
                }

                if (cdx > 0.022 || cdy > 0.035 || !inTargetCorner)
                {
                    _watchdogTimer.Stop();
                    _state = GestureState.SuppressedUntilLift;
                    break;
                }

                if (Environment.TickCount64 - _cornerHoldStartTickMs >= _settings.CornerHoldMs)
                {
                    _watchdogTimer.Stop();
                    _state = GestureState.SuppressedUntilLift;
                    CornerHoldTriggered?.Invoke(this, _settings.ClipboardCorner);
                }
                break;

            case GestureState.PendingEdge:
                if (activeId != _trackedContactId)
                {
                    _state = GestureState.SuppressedUntilLift;
                    break;
                }

                // Cancel immediately if finger leaves the edge strip or moves diagonally/inward
                double dx = Math.Abs(xNorm - _startXNorm);
                double dy = Math.Abs(yNorm - _startYNorm);
                bool stillOnEdge = _activeSide == EdgeSide.Left
                    ? xNorm <= edgeFrac + 0.015
                    : xNorm >= (1.0 - edgeFrac - 0.015);

                if (!stillOnEdge || dx > 0.025 || (dx > 0.012 && dy < dx * 1.8))
                {
                    _state = GestureState.SuppressedUntilLift;
                    break;
                }

                // Lock only on deliberate vertical motion (~3.5% of pad height, >2.2x vertical vs horizontal)
                if (dy >= 0.035 && dy >= dx * 2.2)
                {
                    _state = GestureState.LockedEdge;
                    _anchorYNorm = yNorm;
                    EnsureWatchdog(200);
                    if (_settings.FreezeCursorWhileSliding)
                    {
                        _mouseFreeze.SetFrozen(true);
                    }
                    EdgeDragStarted?.Invoke(this, _activeSide);
                }
                break;

            case GestureState.LockedEdge:
                if (activeId != _trackedContactId)
                {
                    ResetToIdle();
                    break;
                }

                // Keep edge slider strictly inside the vertical edge corridor; diagonal exit cancels immediately
                double driftX = Math.Abs(xNorm - _startXNorm);
                double travelY = Math.Abs(yNorm - _anchorYNorm);
                bool withinCorridor = _activeSide == EdgeSide.Left
                    ? xNorm <= edgeFrac + 0.03 && driftX <= 0.045
                    : xNorm >= (1.0 - edgeFrac - 0.03) && driftX <= 0.045;

                if (!withinCorridor || (driftX > 0.03 && driftX > travelY * 0.55))
                {
                    EndLockedIfNeeded();
                    _watchdogTimer.Stop();
                    _state = GestureState.SuppressedUntilLift;
                    break;
                }

                EdgeDragMoved?.Invoke(this, new EdgeSlideEventArgs
                {
                    Side = _activeSide,
                    DeltaYNormalized = _anchorYNorm - yNorm
                });
                break;

            case GestureState.SuppressedUntilLift:
                break;
        }

        string telemetryLabel = _state switch
        {
            GestureState.PendingCornerHold => "Corner hold",
            GestureState.PendingEdge => "Edge check",
            GestureState.LockedEdge => _activeSide == EdgeSide.Left ? "Left edge active" : "Right edge active",
            _ => "Pointer"
        };
        EmitTelemetry(true, xNorm, yNorm, 1, telemetryLabel);
    }

    private void EmitTelemetry(bool touching, double x, double y, int count, string label)
    {
        if (!TelemetryActive) return;
        TouchTelemetry?.Invoke(this, new TouchTelemetryEventArgs
        {
            IsTouching = touching,
            XNorm = x,
            YNorm = y,
            ContactCount = count,
            StateLabel = label
        });
    }

    private void EndLockedIfNeeded()
    {
        if (_state == GestureState.LockedEdge)
        {
            _mouseFreeze.SetFrozen(false);
            EdgeDragEnded?.Invoke(this, EventArgs.Empty);
        }
    }

    private void ResetToIdle()
    {
        EndLockedIfNeeded();
        _watchdogTimer.Stop();
        _state = GestureState.Idle;
    }

    private TouchpadDeviceCache? GetOrBuildDeviceCache(IntPtr hDevice)
    {
        if (_devices.TryGetValue(hDevice, out var existing))
            return existing;

        uint ppdSize = 0;
        if (GetRawInputDeviceInfo(hDevice, RIDI_PREPARSEDDATA, IntPtr.Zero, ref ppdSize) != 0 || ppdSize == 0)
            return null;

        IntPtr ppd = Marshal.AllocHGlobal((int)ppdSize);
        if (GetRawInputDeviceInfo(hDevice, RIDI_PREPARSEDDATA, ppd, ref ppdSize) == uint.MaxValue)
        {
            Marshal.FreeHGlobal(ppd);
            return null;
        }

        if (HidP_GetCaps(ppd, out HIDP_CAPS caps) < 0)
        {
            Marshal.FreeHGlobal(ppd);
            return null;
        }

        ushort valCount = caps.NumberInputValueCaps;
        var valCaps = new HIDP_VALUE_CAPS[valCount];
        if (HidP_GetValueCaps(0, valCaps, ref valCount, ppd) < 0)
        {
            Marshal.FreeHGlobal(ppd);
            return null;
        }

        var cache = new TouchpadDeviceCache { PreparsedData = ppd };
        var slotMap = new Dictionary<ushort, (bool hasX, bool hasY, int xMin, int xMax, int yMin, int yMax)>();

        foreach (var vc in valCaps)
        {
            if (vc.UsagePage == USAGE_PAGE_DIGITIZER && vc.UsageMin == USAGE_CONTACT_COUNT)
            {
                cache.ContactCountLinkCollection = vc.LinkCollection;
            }
            else if (vc.LinkCollection > 0 && vc.UsagePage == USAGE_PAGE_GENERIC_DESKTOP)
            {
                slotMap.TryGetValue(vc.LinkCollection, out var cur);
                if (vc.UsageMin == USAGE_X)
                    cur = (true, cur.hasY, vc.LogicalMin, vc.LogicalMax, cur.yMin, cur.yMax);
                else if (vc.UsageMin == USAGE_Y)
                    cur = (cur.hasX, true, cur.xMin, cur.xMax, vc.LogicalMin, vc.LogicalMax);
                slotMap[vc.LinkCollection] = cur;
            }
        }

        foreach (var kv in slotMap.OrderBy(k => k.Key))
        {
            if (kv.Value.hasX && kv.Value.hasY)
            {
                if (cache.SlotLinkCollections.Count == 0)
                {
                    cache.XMin = kv.Value.xMin;
                    cache.XMax = kv.Value.xMax;
                    cache.YMin = kv.Value.yMin;
                    cache.YMax = kv.Value.yMax;
                }
                cache.SlotLinkCollections.Add(kv.Key);
            }
        }

        _devices[hDevice] = cache;
        return cache;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _watchdogTimer.Stop();
        _watchdogTimer.Dispose();
        ResetToIdle();
        foreach (var dev in _devices.Values) dev.Dispose();
        _devices.Clear();
        if (_rawInputBuffer != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(_rawInputBuffer);
            _rawInputBuffer = IntPtr.Zero;
        }
        if (Handle != IntPtr.Zero) DestroyHandle();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTDEVICE
    {
        public ushort usUsagePage;
        public ushort usUsage;
        public uint dwFlags;
        public IntPtr hwndTarget;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTHEADER
    {
        public uint dwType;
        public uint dwSize;
        public IntPtr hDevice;
        public IntPtr wParam;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HIDP_CAPS
    {
        public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
        public ushort NumberLinkCollectionNodes, NumberInputButtonCaps, NumberInputValueCaps, NumberInputDataIndices;
        public ushort NumberOutputButtonCaps, NumberOutputValueCaps, NumberOutputDataIndices;
        public ushort NumberFeatureButtonCaps, NumberFeatureValueCaps, NumberFeatureDataIndices;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HIDP_VALUE_CAPS
    {
        public ushort UsagePage;
        public byte ReportID, IsAlias;
        public ushort BitField, LinkCollection, LinkUsage, LinkUsagePage;
        public byte IsRange, IsStringRange, IsDesignatorRange, IsAbsolute;
        public byte HasNull, Reserved;
        public ushort BitSize, ReportCount;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 5)] public ushort[] Reserved2;
        public uint UnitsExp, Units;
        public int LogicalMin, LogicalMax, PhysicalMin, PhysicalMax;
        public ushort UsageMin, UsageMax, StringMin, StringMax, DesignatorMin, DesignatorMax, DataIndexMin, DataIndexMax;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] pRawInputDevices, uint uiNumDevices, uint cbSize);

    [DllImport("user32.dll")]
    private static extern uint GetRawInputData(IntPtr hRawInput, uint uiCommand, IntPtr pData, ref uint pcbSize, uint cbSizeHeader);

    [DllImport("user32.dll")]
    private static extern uint GetRawInputDeviceInfo(IntPtr hDevice, uint uiCommand, IntPtr pData, ref uint pcbSize);

    [DllImport("hid.dll")]
    private static extern int HidP_GetCaps(IntPtr PreparsedData, out HIDP_CAPS Capabilities);

    [DllImport("hid.dll")]
    private static extern int HidP_GetValueCaps(int ReportType, [Out] HIDP_VALUE_CAPS[] ValueCaps, ref ushort ValueCapsLength, IntPtr PreparsedData);

    [DllImport("hid.dll")]
    private static extern int HidP_GetUsageValue(int ReportType, ushort UsagePage, ushort LinkCollection, ushort Usage,
        out uint UsageValue, IntPtr PreparsedData, [In] byte[] Report, uint ReportLength);

    [DllImport("hid.dll")]
    private static extern int HidP_GetUsages(int ReportType, ushort UsagePage, ushort LinkCollection, [Out] ushort[] UsageList,
        ref uint UsageLength, IntPtr PreparsedData, [In] byte[] Report, uint ReportLength);
}
