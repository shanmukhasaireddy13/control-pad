namespace TouchpadEdgeControl;

/// <summary>
/// Controls internal laptop display brightness via WMI (WmiMonitorBrightness / WmiMonitorBrightnessMethods)
/// using a coalescing STA background worker so rapid finger slides never back up WMI calls.
/// </summary>
public sealed class BrightnessController : IDisposable
{
    private readonly object _lock = new();
    private readonly AutoResetEvent _signal = new(false);
    private readonly Thread _worker;
    private int _pendingBrightness = -1;
    private volatile int _lastApplied = -1;
    private bool _disposed;

    public BrightnessController()
    {
        _worker = new Thread(WorkerLoop)
        {
            IsBackground = true,
            Name = "BrightnessWmiWorker"
        };
        _worker.SetApartmentState(ApartmentState.STA);
        _worker.Start();
    }

    public int GetBrightness()
    {
        _lastApplied = -1; // Force fresh apply on next drag in case brightness changed externally
        try
        {
            var locatorType = Type.GetTypeFromProgID("WbemScripting.SWbemLocator")
                ?? throw new InvalidOperationException("WbemScripting.SWbemLocator unavailable.");
            dynamic locator = Activator.CreateInstance(locatorType)!;
            dynamic service = locator.ConnectServer(".", @"root\wmi");
            dynamic items = service.ExecQuery("SELECT CurrentBrightness FROM WmiMonitorBrightness");
            foreach (dynamic item in items)
            {
                return Convert.ToInt32(item.Properties_.Item("CurrentBrightness").Value);
            }
        }
        catch
        {
            // Return fallback if WMI query fails transiently.
        }
        return 50;
    }

    public void QueueBrightness(int percent)
    {
        int clamped = Math.Clamp(percent, 0, 100);
        lock (_lock)
        {
            _pendingBrightness = clamped;
        }
        _signal.Set();
    }

    private void WorkerLoop()
    {
        dynamic? service = null;
        dynamic? methodInstance = null;
        int failedTarget = -1;

        while (!_disposed)
        {
            _signal.WaitOne();
            if (_disposed) break;

            while (!_disposed)
            {
                int target;
                lock (_lock)
                {
                    target = _pendingBrightness;
                    _pendingBrightness = -1;
                }

                if (target < 0) break;
                if (target == _lastApplied) continue;

                try
                {
                    service ??= ConnectWmi();
                    methodInstance ??= GetMethodInstance(service);
                    if (methodInstance != null)
                    {
                        methodInstance.WmiSetBrightness(1, (byte)target);
                        _lastApplied = target;
                        failedTarget = -1;
                    }
                }
                catch
                {
                    // Reconnect and retry once if WMI object went stale; avoid spinning on persistent failures
                    methodInstance = null;
                    service = null;
                    if (failedTarget != target)
                    {
                        failedTarget = target;
                        lock (_lock)
                        {
                            if (_pendingBrightness < 0) _pendingBrightness = target;
                        }
                        Thread.Sleep(50);
                        continue;
                    }
                }

                // Coalesce bursty HID packets (~35ms cadence feels smooth and avoids WMI throttling)
                Thread.Sleep(35);
            }
        }
    }

    private static dynamic ConnectWmi()
    {
        var locatorType = Type.GetTypeFromProgID("WbemScripting.SWbemLocator")
            ?? throw new InvalidOperationException("WbemScripting.SWbemLocator unavailable.");
        dynamic locator = Activator.CreateInstance(locatorType)!;
        return locator.ConnectServer(".", @"root\wmi");
    }

    private static dynamic? GetMethodInstance(dynamic service)
    {
        dynamic methods = service.ExecQuery("SELECT * FROM WmiMonitorBrightnessMethods");
        foreach (dynamic obj in methods)
        {
            return obj;
        }
        return null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _signal.Set();
        _worker.Join(500);
        _signal.Dispose();
    }
}
