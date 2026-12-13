using System.Runtime.InteropServices;

namespace TouchpadEdgeControl;

/// <summary>
/// Controls the default Windows audio render endpoint volume via Core Audio COM interfaces.
/// Caches the endpoint during an active drag session for sub-millisecond updates without UI thread stutter.
/// </summary>
public sealed class CoreAudioVolume : IDisposable
{
    private const int CLSCTX_ALL = 23;
    private static readonly Guid CLSID_MMDeviceEnumerator = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid IID_IAudioEndpointVolume = new("5CDF2C82-841E-4546-9722-0CF74078229A");

    private IMMDeviceEnumerator? _enumerator;
    private IMMDevice? _device;
    private IAudioEndpointVolume? _endpoint;
    private bool _disposed;

    public (int VolumePercent, bool IsMuted) BeginSessionAndGetState()
    {
        ReleaseCached();
        EnsureEndpoint();
        return ReadState();
    }

    public void EndSession()
    {
        ReleaseCached();
    }

    public (int VolumePercent, bool IsMuted) GetVolumeState()
    {
        try
        {
            EnsureEndpoint();
            return ReadState();
        }
        catch
        {
            ReleaseCached();
            EnsureEndpoint();
            return ReadState();
        }
    }

    public (int VolumePercent, bool IsMuted) SetVolumePercent(int percent, bool unmuteIfRaising, int? previousPercent = null)
    {
        int clamped = Math.Clamp(percent, 0, 100);
        try
        {
            return ApplyScalar(clamped, unmuteIfRaising, previousPercent);
        }
        catch
        {
            ReleaseCached();
            EnsureEndpoint();
            return ApplyScalar(clamped, unmuteIfRaising, previousPercent);
        }
    }

    private (int VolumePercent, bool IsMuted) ReadState()
    {
        Marshal.ThrowExceptionForHR(_endpoint!.GetMasterVolumeLevelScalar(out float scalar));
        Marshal.ThrowExceptionForHR(_endpoint.GetMute(out bool muted));
        return ((int)Math.Round(Math.Clamp(scalar, 0f, 1f) * 100f), muted);
    }

    private (int VolumePercent, bool IsMuted) ApplyScalar(int clamped, bool unmuteIfRaising, int? previousPercent)
    {
        Marshal.ThrowExceptionForHR(_endpoint!.GetMute(out bool muted));
        if (unmuteIfRaising && muted && clamped > 0 && (previousPercent == null || clamped >= previousPercent.Value))
        {
            Guid ctx = Guid.Empty;
            _endpoint.SetMute(false, ref ctx);
            muted = false;
        }
        Guid eventCtx = Guid.Empty;
        Marshal.ThrowExceptionForHR(_endpoint.SetMasterVolumeLevelScalar(clamped / 100f, ref eventCtx));
        return (clamped, muted);
    }

    private void EnsureEndpoint()
    {
        if (_endpoint != null) return;

        var type = Type.GetTypeFromCLSID(CLSID_MMDeviceEnumerator)
            ?? throw new InvalidOperationException("MMDeviceEnumerator CLSID not found.");
        _enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(type)!;
        Marshal.ThrowExceptionForHR(_enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out _device));
        Guid iid = IID_IAudioEndpointVolume;
        Marshal.ThrowExceptionForHR(_device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out object epObj));
        _endpoint = (IAudioEndpointVolume)epObj;
    }

    private void ReleaseCached()
    {
        if (_endpoint != null && Marshal.IsComObject(_endpoint)) Marshal.ReleaseComObject(_endpoint);
        if (_device != null && Marshal.IsComObject(_device)) Marshal.ReleaseComObject(_device);
        if (_enumerator != null && Marshal.IsComObject(_enumerator)) Marshal.ReleaseComObject(_enumerator);
        _endpoint = null;
        _device = null;
        _enumerator = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ReleaseCached();
    }

    private enum EDataFlow { eRender = 0, eCapture = 1, eAll = 2 }
    private enum ERole { eConsole = 0, eMultimedia = 1, eCommunications = 2 }

    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        int EnumAudioEndpoints(EDataFlow dataFlow, uint dwStateMask, out IntPtr ppDevices);
        [PreserveSig]
        int GetDefaultAudioEndpoint(EDataFlow dataFlow, ERole role, out IMMDevice ppEndpoint);
    }

    [ComImport]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig]
        int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
    }

    [ComImport]
    [Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        int RegisterControlChangeNotify(IntPtr pNotify);
        int UnregisterControlChangeNotify(IntPtr pNotify);
        int GetChannelCount(out uint pnChannelCount);
        int SetMasterVolumeLevel(float fLevelDB, ref Guid pguidEventContext);
        [PreserveSig]
        int SetMasterVolumeLevelScalar(float fLevel, ref Guid pguidEventContext);
        int GetMasterVolumeLevel(out float pfLevelDB);
        [PreserveSig]
        int GetMasterVolumeLevelScalar(out float pfLevel);
        int SetChannelVolumeLevel(uint nChannel, float fLevelDB, ref Guid pguidEventContext);
        int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, ref Guid pguidEventContext);
        int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);
        int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);
        [PreserveSig]
        int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid pguidEventContext);
        [PreserveSig]
        int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
    }
}
