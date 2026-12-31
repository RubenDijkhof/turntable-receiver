using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

// The turntable's entry in the Windows volume mixer. Windows plays the sound and labels it as a
// microphone; this finds that entry, gives it our name and icon, and controls its volume.
class VolumeEntry
{
    const string Name = "Turntable Receiver";
    const string SourceProperty = "{233164c8-1b2c-4c7d-bc68-b671687a2567},1";
    ISessionControl control;
    ISimpleVolume volume;
    IMeter meter;
    static float levelBeforeMute = 1;

    // Returns null while the source is not sending sound, unless Windows stopped it because of a mute.
    public static VolumeEntry Find(string sourceId)
    {
        VolumeEntry silenced = null;
        IDeviceCollection devices;
        int count;
        var all = (IDeviceEnumerator)new DeviceEnumerator();
        if (all.EnumAudioEndpoints(0, 1, out devices) != 0 || devices.GetCount(out count) != 0) return null;
        for (int i = 0; i < count; i++)
        {
            IDevice device;
            object o;
            ISessionEnumerator sessions;
            int n;
            var iid = typeof(ISessionManager).GUID;
            if (devices.Item(i, out device) != 0 || device.Activate(ref iid, 23, IntPtr.Zero, out o) != 0) continue;
            if (((ISessionManager)o).GetSessionEnumerator(out sessions) != 0 || sessions.GetCount(out n) != 0) continue;
            for (int j = 0; j < n; j++)
            {
                object s;
                string id;
                int state;
                if (sessions.GetSession(j, out s) != 0) continue;
                var c = (ISessionControl)s;
                if (c.GetState(out state) != 0 || state == 2 || c.GetSessionIdentifier(out id) != 0 || !BelongsTo(id, sourceId)) continue;
                var found = new VolumeEntry { control = c, volume = (ISimpleVolume)s, meter = (IMeter)s };
                if (state != 1 && !found.MutedInWindows) continue;
                var none = Guid.Empty;
                c.SetDisplayName(Name, ref none);
                c.SetIconPath(Assembly.GetExecutingAssembly().Location + ",-32512", ref none);
                if (state == 1) return found;
                silenced = found;
            }
        }
        return silenced;
    }

    // The entry's id ends with the hidden recording device it plays, which names the Bluetooth source.
    static bool BelongsTo(string sessionId, string sourceId)
    {
        var m = Regex.Match(sessionId ?? "", @"%b(\{[0-9A-Fa-f-]{36}\})");
        if (!m.Success) return false;
        using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
        using (var k = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Capture\" + m.Groups[1].Value + @"\Properties"))
        {
            string source = k == null ? null : k.GetValue(SourceProperty) as string;
            return source != null && source.EndsWith(sourceId, StringComparison.OrdinalIgnoreCase);
        }
    }

    public bool IsActive { get { int s; return control.GetState(out s) == 0 && s == 1; } }

    public float Peak { get { float p; return meter.GetPeakValue(out p) == 0 ? p : 0; } }

    public float Volume
    {
        get { float v; return volume.GetMasterVolume(out v) == 0 ? v : 0; }
        set { var none = Guid.Empty; volume.SetMasterVolume(Math.Max(0, Math.Min(1, value)), ref none); }
    }

    // The real Windows mute, for example from the volume mixer. It stops the whole Bluetooth stream.
    public bool MutedInWindows { get { int m; return volume.GetMute(out m) == 0 && m != 0; } }

    // Mutes with the volume level instead, so the stream keeps running.
    public bool Muted
    {
        get { return MutedInWindows || Volume == 0; }
        set
        {
            float now = Volume;
            if (value)
            {
                if (now > 0) levelBeforeMute = now;
                Volume = 0;
                return;
            }
            var none = Guid.Empty;
            if (now == 0) Volume = Math.Max(0.1f, levelBeforeMute);
            volume.SetMute(0, ref none);
        }
    }

    // Windows audio interfaces; unused methods only hold their place in the table.
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class DeviceEnumerator { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDeviceEnumerator { [PreserveSig] int EnumAudioEndpoints(int flow, int states, out IDeviceCollection devices); }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDeviceCollection { [PreserveSig] int GetCount(out int n); [PreserveSig] int Item(int i, out IDevice d); }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevice { [PreserveSig] int Activate(ref Guid iid, int context, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o); }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISessionManager
    {
        [PreserveSig] int Unused1();
        [PreserveSig] int Unused2();
        [PreserveSig] int GetSessionEnumerator(out ISessionEnumerator e);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISessionEnumerator { [PreserveSig] int GetCount(out int n); [PreserveSig] int GetSession(int i, [MarshalAs(UnmanagedType.IUnknown)] out object s); }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISessionControl
    {
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int Unused1();
        [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, ref Guid context);
        [PreserveSig] int Unused2();
        [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, ref Guid context);
        [PreserveSig] int Unused3();
        [PreserveSig] int Unused4();
        [PreserveSig] int Unused5();
        [PreserveSig] int Unused6();
        [PreserveSig] int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISimpleVolume
    {
        [PreserveSig] int SetMasterVolume(float v, ref Guid context);
        [PreserveSig] int GetMasterVolume(out float v);
        [PreserveSig] int SetMute(int m, ref Guid context);
        [PreserveSig] int GetMute(out int m);
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMeter { [PreserveSig] int GetPeakValue(out float p); }
}
