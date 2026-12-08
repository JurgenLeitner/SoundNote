using System.Runtime.InteropServices;

namespace SoundNote;

internal sealed record AudioDevice(string Id, string Name);

/// <summary>
/// Watches the Windows default playback and recording devices and raises events
/// on the UI thread when either one changes.
/// </summary>
internal sealed class AudioMonitor : IDisposable
{
    private readonly IMMDeviceEnumerator _enumerator;
    private readonly NotificationClient _client;
    private readonly SynchronizationContext _ui;
    private readonly System.Windows.Forms.Timer _debounce;
    private bool _outputDirty, _inputDirty;

    public AudioDevice? CurrentOutput { get; private set; }
    public AudioDevice? CurrentInput { get; private set; }

    public event Action<AudioDevice?>? OutputChanged;
    public event Action<AudioDevice?>? InputChanged;
    /// <summary>Raised for any device list change (added, removed, renamed, default changed).</summary>
    public event Action? DevicesChanged;

    public AudioMonitor()
    {
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        _enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
        CurrentOutput = GetDefault(EDataFlow.Render);
        CurrentInput = GetDefault(EDataFlow.Capture);

        // Windows fires one notification per role (console, multimedia, communications),
        // so changes are collected for a moment and handled once.
        _debounce = new System.Windows.Forms.Timer { Interval = 120 };
        _debounce.Tick += (_, _) => { _debounce.Stop(); Flush(); };

        _client = new NotificationClient(this);
        _enumerator.RegisterEndpointNotificationCallback(_client);
    }

    private void OnNotification(EDataFlow? flow)
    {
        // Called on a COM worker thread: hop to the UI thread.
        _ui.Post(_ =>
        {
            if (flow is null or EDataFlow.Render) _outputDirty = true;
            if (flow is null or EDataFlow.Capture) _inputDirty = true;
            _debounce.Stop();
            _debounce.Start();
        }, null);
    }

    private void Flush()
    {
        if (_outputDirty)
        {
            _outputDirty = false;
            var now = GetDefault(EDataFlow.Render);
            if (now?.Id != CurrentOutput?.Id || now?.Name != CurrentOutput?.Name)
            {
                bool idChanged = now?.Id != CurrentOutput?.Id;
                CurrentOutput = now;
                if (idChanged) OutputChanged?.Invoke(now);
            }
        }
        if (_inputDirty)
        {
            _inputDirty = false;
            var now = GetDefault(EDataFlow.Capture);
            if (now?.Id != CurrentInput?.Id || now?.Name != CurrentInput?.Name)
            {
                bool idChanged = now?.Id != CurrentInput?.Id;
                CurrentInput = now;
                if (idChanged) InputChanged?.Invoke(now);
            }
        }
        DevicesChanged?.Invoke();
    }

    public AudioDevice? GetDefault(EDataFlow flow)
    {
        try
        {
            if (_enumerator.GetDefaultAudioEndpoint(flow, ERole.Multimedia, out var dev) != 0 || dev == null)
                return null;
            try { return Describe(dev); }
            finally { Marshal.ReleaseComObject(dev); }
        }
        catch { return null; }
    }

    public AudioDevice? GetById(string id)
    {
        try
        {
            if (_enumerator.GetDevice(id, out var dev) != 0 || dev == null) return null;
            try { return Describe(dev); }
            finally { Marshal.ReleaseComObject(dev); }
        }
        catch { return null; }
    }

    public List<AudioDevice> ListActive(EDataFlow flow)
    {
        var list = new List<AudioDevice>();
        try
        {
            if (_enumerator.EnumAudioEndpoints(flow, CoreAudioNative.DEVICE_STATE_ACTIVE, out var col) != 0) return list;
            try
            {
                col.GetCount(out int n);
                for (int i = 0; i < n; i++)
                {
                    if (col.Item(i, out var dev) != 0 || dev == null) continue;
                    try
                    {
                        var d = Describe(dev);
                        if (d != null) list.Add(d);
                    }
                    finally { Marshal.ReleaseComObject(dev); }
                }
            }
            finally { Marshal.ReleaseComObject(col); }
        }
        catch { /* ignore */ }
        list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
        return list;
    }

    /// <summary>Makes the device the Windows default for all roles.</summary>
    public bool SetDefault(string deviceId)
    {
        object? obj = null;
        try
        {
            obj = new PolicyConfigClientCom();
            var policy = (IPolicyConfig)obj;
            int hr = policy.SetDefaultEndpoint(deviceId, ERole.Console);
            policy.SetDefaultEndpoint(deviceId, ERole.Multimedia);
            policy.SetDefaultEndpoint(deviceId, ERole.Communications);
            return hr == 0;
        }
        catch { return false; }
        finally { if (obj != null) Marshal.ReleaseComObject(obj); }
    }

    /// <summary>
    /// Short hardware ID in the form SteelSeries Sonar uses for its excluded-device lists:
    /// vendor ID in hex without leading zeros, then the 4-digit product ID (USB VID_03F0 PID_0491 = "3F00491").
    /// Null for devices without one (virtual devices, for example).
    /// </summary>
    public string? GetHardwareId(string deviceId)
    {
        try
        {
            if (_enumerator.GetDevice(deviceId, out var dev) != 0 || dev == null) return null;
            try
            {
                var path = ReadString(dev, CoreAudioNative.PKEY_Endpoint_InstancePath);
                if (path == null) return null;
                var m = System.Text.RegularExpressions.Regex.Match(path,
                    @"(?:VID_|(?<![A-Z_])VEN_)([0-9A-F]{4})&(?:PID_|DEV_)([0-9A-F]{4})",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (!m.Success) return null;
                var vendor = m.Groups[1].Value.ToUpperInvariant().TrimStart('0');
                return (vendor.Length == 0 ? "0" : vendor) + m.Groups[2].Value.ToUpperInvariant();
            }
            finally { Marshal.ReleaseComObject(dev); }
        }
        catch { return null; }
    }

    private static string? ReadString(IMMDevice dev, PropertyKey key)
    {
        if (dev.OpenPropertyStore(CoreAudioNative.STGM_READ, out var store) != 0 || store == null) return null;
        try
        {
            if (store.GetValue(ref key, out var pv) != 0) return null;
            try
            {
                const ushort VT_LPWSTR = 31;
                return pv.vt == VT_LPWSTR && pv.p1 != IntPtr.Zero ? Marshal.PtrToStringUni(pv.p1) : null;
            }
            finally { CoreAudioNative.PropVariantClear(ref pv); }
        }
        finally { Marshal.ReleaseComObject(store); }
    }

    private static AudioDevice? Describe(IMMDevice dev)
    {
        if (dev.GetId(out var id) != 0 || id == null) return null;
        var name = ReadString(dev, CoreAudioNative.PKEY_Device_FriendlyName) ?? "Unknown device";
        return new AudioDevice(id, name);
    }

    public void Dispose()
    {
        try { _enumerator.UnregisterEndpointNotificationCallback(_client); } catch { }
        _debounce.Dispose();
        try { Marshal.ReleaseComObject(_enumerator); } catch { }
    }

    private sealed class NotificationClient : IMMNotificationClient
    {
        private readonly AudioMonitor _owner;
        public NotificationClient(AudioMonitor owner) => _owner = owner;

        public int OnDefaultDeviceChanged(EDataFlow flow, ERole role, string? id) { _owner.OnNotification(flow); return 0; }
        public int OnDeviceStateChanged(string deviceId, int newState) { _owner.OnNotification(null); return 0; }
        public int OnDeviceAdded(string deviceId) { _owner.OnNotification(null); return 0; }
        public int OnDeviceRemoved(string deviceId) { _owner.OnNotification(null); return 0; }
        public int OnPropertyValueChanged(string deviceId, PropertyKey key)
        {
            if (key.fmtid == CoreAudioNative.PKEY_Device_FriendlyName.fmtid && key.pid == CoreAudioNative.PKEY_Device_FriendlyName.pid)
                _owner.OnNotification(null);
            return 0;
        }
    }
}
