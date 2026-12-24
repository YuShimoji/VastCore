using System;
using System.Runtime.InteropServices;

// Read the Player's peak signal on the default render device. Never adjust
// session or endpoint volume. Missing sessions are not evidence of silence.
internal sealed class ExplorationAudioMeter : IDisposable
{
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDeviceEnumerator
    {
        void EnumAudioEndpoints();
        void GetDefaultAudioEndpoint(int flow, int role, out IDevice device);
    }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevice
    {
        void Activate(ref Guid iid, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object manager);
    }
    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IManager
    {
        void GetAudioSessionControl();
        void GetSimpleAudioVolume();
        void GetSessionEnumerator(out ISessions sessions);
    }
    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISessions
    {
        void GetCount(out int count);
        void GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object control);
    }
    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IControl
    {
        // IAudioSessionControl slots preceding IAudioSessionControl2.GetProcessId.
        void GetState(); void GetDisplayName(); void SetDisplayName();
        void GetIconPath(); void SetIconPath(); void GetGroupingParam(); void SetGroupingParam();
        void RegisterAudioSessionNotification(); void UnregisterAudioSessionNotification();
        void GetSessionIdentifier(); void GetSessionInstanceIdentifier();
        void GetProcessId(out uint pid);
    }
    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMeter
    {
        void GetPeakValue(out float value);
    }

    private IMeter meter;
    private long nextSearch;
    private int samples;
    private float peak;
    private string error;

    private static IMeter Find(uint pid)
    {
        var clsid = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E");
        var devices = (IDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(clsid));
        IDevice device = null;
        object manager = null;
        ISessions sessions = null;
        try
        {
            devices.GetDefaultAudioEndpoint(0, 0, out device);
            var iid = typeof(IManager).GUID;
            device.Activate(ref iid, 23, IntPtr.Zero, out manager);
            ((IManager)manager).GetSessionEnumerator(out sessions);
            int count;
            sessions.GetCount(out count);
            for (int i = 0; i < count; i++)
            {
                object control;
                sessions.GetSession(i, out control);
                uint owner;
                ((IControl)control).GetProcessId(out owner);
                if (owner == pid) return (IMeter)control;
                Marshal.ReleaseComObject(control);
            }
            return null;
        }
        finally
        {
            if (sessions != null) Marshal.ReleaseComObject(sessions);
            if (manager != null) Marshal.ReleaseComObject(manager);
            if (device != null) Marshal.ReleaseComObject(device);
            Marshal.ReleaseComObject(devices);
        }
    }

    public void Sample(uint pid, long elapsed)
    {
        if (error != null) return;
        try
        {
            if (meter == null && elapsed >= nextSearch)
            {
                nextSearch = elapsed + 200;
                meter = Find(pid);
            }
            if (meter == null) return;
            float value;
            meter.GetPeakValue(out value);
            peak = Math.Max(peak, value);
            samples++;
        }
        catch (Exception ex) { error = ex.Message; }
    }

    public void Dispose()
    {
        if (meter != null) Marshal.ReleaseComObject(meter);
        Console.WriteLine("Player audio peak={0}, samples={1} {2}",
            samples == 0 ? "unknown" : peak.ToString("R"), samples, error);
    }
}
