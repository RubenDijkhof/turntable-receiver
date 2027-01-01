using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;
using Windows.Devices.Enumeration;
using Windows.Foundation;
using Windows.Media.Audio;

// Lets a Bluetooth turntable (Lenco LS-15) play through this PC as if it were a speaker.
static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        string cmd = args.Length > 0 ? args[0] : "";
        try
        {
            if (cmd == "--apply") { Identity.Apply(); return 0; }
            if (cmd == "--enable") return (int)AudioService.Enable(Convert.ToUInt64(args[1], 16));
            if (cmd == "--undo") { Identity.Undo(); return 0; }
            if (cmd == "--selftest") return SelfTest();
            if (cmd == "--preview") { MainWindow.Preview(args[1], args[2]); return 0; }
        }
        catch (Exception ex)
        {
            if (cmd == "--selftest") Console.WriteLine("FAILED: " + ex);
            else MessageBox.Show(ex.Message, "Turntable Receiver", MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }

        bool first;
        using (new System.Threading.Mutex(true, "TurntableReceiver.SingleInstance", out first))
        {
            if (!first)
            {
                if (!MainWindow.ShowRunning()) MessageBox.Show("Turntable Receiver is already running.", "Turntable Receiver");
                return 0;
            }
            new MainWindow().Run(cmd == "--minimized");
        }
        return 0;
    }

    // Read-only: changes nothing on the PC.
    static int SelfTest()
    {
        Console.WriteLine("Struct sizes (expect 560, 576, 48): {0}, {1}, {2}",
            Marshal.SizeOf(typeof(Native.DeviceInfo)),
            Marshal.SizeOf(typeof(Native.AuthParams)),
            Marshal.SizeOf(typeof(Native.AuthResponse)));
        Console.WriteLine("Radio: " + Identity.Describe());
        Console.WriteLine("Discoverable: " + Native.BluetoothIsDiscoverable(IntPtr.Zero));
        Console.WriteLine("Override present: " + Identity.IsApplied);
        Console.WriteLine("Speaker mode: " + Identity.Mode);
        var found = Task.Run(async () =>
            await Async.Of(DeviceInformation.FindAllAsync(AudioPlaybackConnection.GetDeviceSelector()))).Result;
        Console.WriteLine("Paired audio sources: " + found.Count);
        foreach (var d in found)
        {
            Console.WriteLine("  " + d.Name + " | " + d.Id);
            using (var c = AudioPlaybackConnection.TryCreateFromId(d.Id))
                Console.WriteLine("  connection object: " + (c == null ? "none" : c.State.ToString()));
            var v = VolumeEntry.Find(d.Id);
            Console.WriteLine(v == null ? "  no sound stream" : string.Format("  volume entry: {0:P0}, muted {1}, level {2:0.000}", v.Volume, v.Muted, v.Peak));
        }
        foreach (var s in AudioService.NeedingSetup()) Console.WriteLine("Needs setup: " + s.Name + " | " + s.Id);
        return 0;
    }
}

// The Bluetooth "Class of Device" Windows broadcasts.
enum SpeakerMode { Ready, Off, NeedsRestart, NotAccepted, NoBluetooth }

static class Identity
{
    const string KeyPath = @"SYSTEM\CurrentControlSet\Services\BTHPORT\Parameters";
    const string BackupPath = @"SOFTWARE\TurntableReceiver";
    const int MajorAudio = 4, MinorLoudspeaker = 5;
    static readonly string[] Names = { "COD Major", "COD Type" };
    const string AppliedAt = "AppliedAt";

    static RegistryKey Open(string path, bool write)
    {
        using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            return hklm.OpenSubKey(path, write);
    }

    public static bool IsApplied
    {
        get { using (var k = Open(BackupPath, false)) return k != null; }
    }

    public static void Apply()
    {
        using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
        using (var k = hklm.OpenSubKey(KeyPath, true))
        {
            if (k == null) throw new InvalidOperationException("Windows Bluetooth settings were not found.");
            // Keep the first backup, so applying twice can't lose the original values.
            if (!IsApplied)
                using (var b = hklm.CreateSubKey(BackupPath))
                    foreach (var n in Names)
                    {
                        object old = k.GetValue(n);
                        if (old != null) b.SetValue(n, old, k.GetValueKind(n));
                    }
            k.SetValue("COD Major", MajorAudio, RegistryValueKind.DWord);
            k.SetValue("COD Type", MinorLoudspeaker, RegistryValueKind.DWord);
            using (var b = hklm.CreateSubKey(BackupPath)) b.SetValue(AppliedAt, DateTime.UtcNow.Ticks, RegistryValueKind.QWord);
        }
    }

    public static void Undo()
    {
        using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
        {
            using (var b = hklm.OpenSubKey(BackupPath))
            using (var k = hklm.OpenSubKey(KeyPath, true))
            {
                if (b == null) return;
                foreach (var n in Names)
                {
                    object old = b.GetValue(n);
                    if (old != null) k.SetValue(n, old, b.GetValueKind(n));
                    else k.DeleteValue(n, false);
                }
            }
            hklm.DeleteSubKeyTree(BackupPath, false);
        }
    }

    // Whether a turntable can find this PC as a speaker, and if not, why.
    public static SpeakerMode Mode
    {
        get
        {
            int cod = LiveClass();
            if (cod < 0) return SpeakerMode.NoBluetooth;
            if (LooksLikeSpeaker(cod)) return SpeakerMode.Ready;
            if (!IsApplied || !IsSet) return SpeakerMode.Off;
            return RestartedSinceApply ? SpeakerMode.NotAccepted : SpeakerMode.NeedsRestart;
        }
    }

    // A Windows or driver update can reset the values while our backup stays.
    static bool IsSet
    {
        get
        {
            using (var k = Open(KeyPath, false))
                return k != null && MajorAudio.Equals(k.GetValue("COD Major")) && MinorLoudspeaker.Equals(k.GetValue("COD Type"));
        }
    }

    // Shutting down with Fast Startup does not count: Windows keeps this clock running, and the radio keeps its type.
    static bool RestartedSinceApply
    {
        get
        {
            using (var k = Open(BackupPath, false))
            {
                object at = k == null ? null : k.GetValue(AppliedAt);
                return at is long && DateTime.UtcNow.AddMilliseconds(-(double)Native.GetTickCount64()).Ticks > (long)at;
            }
        }
    }

    // What the radio reports right now, or -1 if there is no radio.
    public static int LiveClass()
    {
        var p = new Native.FindRadioParams { dwSize = 4 };
        IntPtr radio;
        IntPtr find = Native.BluetoothFindFirstRadio(ref p, out radio);
        if (find == IntPtr.Zero) return -1;
        try
        {
            var info = new Native.RadioInfo();
            info.dwSize = (uint)Marshal.SizeOf(typeof(Native.RadioInfo));
            return Native.BluetoothGetRadioInfo(radio, ref info) == 0 ? (int)info.classOfDevice : -1;
        }
        finally { Native.CloseHandle(radio); Native.BluetoothFindRadioClose(find); }
    }

    public static bool LooksLikeSpeaker(int cod)
    {
        return cod >= 0 && ((cod >> 8) & 0x1F) == MajorAudio && ((cod >> 2) & 0x3F) == MinorLoudspeaker;
    }

    public static string Describe()
    {
        int cod = LiveClass();
        if (cod < 0) return "Bluetooth is off or not available";
        string kind = LooksLikeSpeaker(cod) ? "speaker"
            : ((cod >> 8) & 0x1F) == 1 ? "computer" : "other";
        return string.Format("{0} (0x{1:X6})", kind, cod);
    }
}

// Turns Windows async operations into tasks that can be awaited.
static class Async
{
    public static Task<T> Of<T>(IAsyncOperation<T> op)
    {
        var t = new TaskCompletionSource<T>();
        op.Completed = (o, s) => Finish(t, s, o.ErrorCode, () => o.GetResults());
        return t.Task;
    }

    public static Task Of(IAsyncAction op)
    {
        var t = new TaskCompletionSource<bool>();
        op.Completed = (o, s) => Finish(t, s, o.ErrorCode, () => true);
        return t.Task;
    }

    static void Finish<T>(TaskCompletionSource<T> t, AsyncStatus s, Exception error, Func<T> result)
    {
        if (s == AsyncStatus.Completed) t.TrySetResult(result());
        else if (s == AsyncStatus.Canceled) t.TrySetCanceled();
        else t.TrySetException(error ?? new InvalidOperationException("Windows reported an unknown error."));
    }
}

// Pairing started by the turntable leaves its audio service switched off in Windows.
// This finds such devices and switches the service on.
static class AudioService
{
    static readonly Guid AudioSource = new Guid("0000110a-0000-1000-8000-00805f9b34fb");
    public const uint AccessDenied = 5;

    static T WithRadio<T>(T none, Func<IntPtr, T> use)
    {
        var p = new Native.FindRadioParams { dwSize = 4 };
        IntPtr radio;
        IntPtr find = Native.BluetoothFindFirstRadio(ref p, out radio);
        if (find == IntPtr.Zero) return none;
        try { return use(radio); }
        finally { Native.CloseHandle(radio); Native.BluetoothFindRadioClose(find); }
    }

    static Native.DeviceInfo NewInfo(ulong address)
    {
        return new Native.DeviceInfo { dwSize = (uint)Marshal.SizeOf(typeof(Native.DeviceInfo)), address = address };
    }

    static bool IsOn(IntPtr radio, ref Native.DeviceInfo d)
    {
        var services = new Guid[64];
        uint n = 64;
        return Native.BluetoothEnumerateInstalledServices(radio, ref d, ref n, services) == 0
            && services.Take((int)n).Contains(AudioSource);
    }

    // Returns 0 when the service is on, otherwise a Windows error code.
    public static uint Enable(ulong address)
    {
        return WithRadio(1168u, radio =>
        {
            var d = NewInfo(address);
            uint err = Native.BluetoothGetDeviceInfo(radio, ref d);
            if (err != 0) return err;
            if (IsOn(radio, ref d)) return 0u;
            var service = AudioSource;
            return Native.BluetoothSetServiceState(radio, ref d, ref service, 1);
        });
    }

    // Paired devices that offer audio, are not headphones or speakers, and have the service off.
    public static List<SourceItem> NeedingSetup()
    {
        return WithRadio(new List<SourceItem>(), radio =>
        {
            var list = new List<SourceItem>();
            var p = new Native.DeviceSearchParams { authenticated = 1, radio = radio };
            p.dwSize = (uint)Marshal.SizeOf(typeof(Native.DeviceSearchParams));
            var d = NewInfo(0);
            IntPtr find = Native.BluetoothFindFirstDevice(ref p, ref d);
            if (find == IntPtr.Zero) return list;
            do
            {
                bool offersAudio = (d.classOfDevice & 0x200000) != 0, isSpeaker = ((d.classOfDevice >> 8) & 0x1F) == 4;
                if (offersAudio && !isSpeaker && !IsOn(radio, ref d))
                    list.Add(new SourceItem { Id = "setup:" + d.address.ToString("X12"), Name = d.name + " (needs setup)", SetupAddress = d.address });
                d = NewInfo(0);
            } while (Native.BluetoothFindNextDevice(find, ref d));
            Native.BluetoothFindDeviceClose(find);
            return list;
        });
    }
}

class SourceItem
{
    public string Id, Name;
    public ulong SetupAddress;  // not 0: paired, but its audio service is still off
    public override string ToString() { return Name; }
}

static class Native
{
    public const int Legacy = 1, NumericComparison = 3;

    [StructLayout(LayoutKind.Sequential)]
    public struct FindRadioParams { public uint dwSize; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct RadioInfo
    {
        public uint dwSize;
        public ulong address;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 248)] public string name;
        public uint classOfDevice;
        public ushort subversion, manufacturer;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SystemTime { public ushort y, m, dw, d, h, min, s, ms; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DeviceInfo
    {
        public uint dwSize;
        public ulong address;
        public uint classOfDevice;
        public int connected, remembered, authenticated;
        public SystemTime lastSeen, lastUsed;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 248)] public string name;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct AuthParams
    {
        public DeviceInfo device;
        public int method, ioCapability, requirements;
        public uint number;
    }

    // BLUETOOTH_AUTHENTICATE_RESPONSE: a 32-byte union at offset 12.
    [StructLayout(LayoutKind.Explicit, Size = 48)]
    public struct AuthResponse
    {
        [FieldOffset(0)] public ulong address;
        [FieldOffset(8)] public int method;
        [FieldOffset(12)] public uint data0;
        [FieldOffset(28)] public byte data16;
        [FieldOffset(44)] public byte negative;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DeviceSearchParams
    {
        public uint dwSize;
        public int authenticated, remembered, unknown, connected, inquiry;
        public byte timeout;
        public IntPtr radio;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public delegate bool AuthCallback(IntPtr param, ref AuthParams p);

    const string Dll = "bthprops.cpl";
    [DllImport("kernel32.dll")] public static extern ulong GetTickCount64();
    [DllImport(Dll, SetLastError = true)] public static extern IntPtr BluetoothFindFirstRadio(ref FindRadioParams p, out IntPtr radio);
    [DllImport(Dll)] public static extern bool BluetoothFindRadioClose(IntPtr find);
    [DllImport(Dll, CharSet = CharSet.Unicode)] public static extern uint BluetoothGetRadioInfo(IntPtr radio, ref RadioInfo info);
    [DllImport(Dll)] public static extern bool BluetoothIsDiscoverable(IntPtr radio);
    [DllImport(Dll)] public static extern bool BluetoothIsConnectable(IntPtr radio);
    [DllImport(Dll)] public static extern bool BluetoothEnableDiscovery(IntPtr radio, bool enabled);
    [DllImport(Dll)] public static extern bool BluetoothEnableIncomingConnections(IntPtr radio, bool enabled);
    [DllImport(Dll)] public static extern uint BluetoothRegisterForAuthenticationEx(IntPtr device, out IntPtr handle, AuthCallback callback, IntPtr param);
    [DllImport(Dll)] public static extern bool BluetoothUnregisterAuthentication(IntPtr handle);
    [DllImport(Dll)] public static extern uint BluetoothSendAuthenticationResponseEx(IntPtr radio, ref AuthResponse response);
    [DllImport(Dll, CharSet = CharSet.Unicode)] public static extern uint BluetoothGetDeviceInfo(IntPtr radio, ref DeviceInfo d);
    [DllImport(Dll, CharSet = CharSet.Unicode)] public static extern uint BluetoothEnumerateInstalledServices(IntPtr radio, ref DeviceInfo d, ref uint count, [Out] Guid[] services);
    [DllImport(Dll, CharSet = CharSet.Unicode)] public static extern uint BluetoothSetServiceState(IntPtr radio, ref DeviceInfo d, ref Guid service, uint flags);
    [DllImport(Dll, CharSet = CharSet.Unicode)] public static extern IntPtr BluetoothFindFirstDevice(ref DeviceSearchParams p, ref DeviceInfo d);
    [DllImport(Dll, CharSet = CharSet.Unicode)] public static extern bool BluetoothFindNextDevice(IntPtr find, ref DeviceInfo d);
    [DllImport(Dll, CharSet = CharSet.Unicode)] public static extern bool BluetoothFindDeviceClose(IntPtr find);
    [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
}
