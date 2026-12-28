// Finding Yuna on Windows, talking to the chip's loader through WinUSB, and giving that loader its driver.
//
// The loader has no driver of its own on a fresh PC. Windows ships one that fits (winusb.inf, signed by Microsoft) but only
// picks it for devices that ask for it, and this chip's loader does not. InstallDriver() selects it for this one device, as
// Device Manager's "Let me pick" does. Nothing is downloaded and no certificate is added.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace JunaUpdater
{
    static class Native
    {
        public static readonly IntPtr Invalid = new IntPtr(-1);
        [StructLayout(LayoutKind.Sequential)]
        public struct DevInfo { public int cbSize; public Guid Class; public int DevInst; public IntPtr Reserved; }
        [StructLayout(LayoutKind.Sequential)]
        public struct IfaceData { public int cbSize; public Guid Class; public int Flags; public IntPtr Reserved; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct InstallParams
        {
            public int cbSize; public int Flags; public int FlagsEx; public IntPtr hwnd; public IntPtr handler; public IntPtr context;
            public IntPtr queue; public IntPtr classReserved; public int reserved;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DriverPath;
        }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct DrvInfo
        {
            public int cbSize; public int DriverType; public IntPtr Reserved;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Description;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Mfg;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Provider;
            public System.Runtime.InteropServices.ComTypes.FILETIME Date; public long Version;
        }
        [StructLayout(LayoutKind.Sequential)]
        public struct PropChange { public int cbSize; public int Function; public int StateChange; public int Scope; public int HwProfile; }

        const string S = "setupapi.dll";
        [DllImport(S, CharSet = CharSet.Unicode, SetLastError = true)] public static extern IntPtr SetupDiGetClassDevs(IntPtr cls, string enumerator, IntPtr hwnd, int flags);
        [DllImport(S, CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SetupDiGetClassDevs")] public static extern IntPtr SetupDiGetClassDevsG(ref Guid cls, string enumerator, IntPtr hwnd, int flags);
        [DllImport(S, SetLastError = true)] public static extern bool SetupDiEnumDeviceInfo(IntPtr set, int i, ref DevInfo d);
        [DllImport(S, CharSet = CharSet.Unicode, SetLastError = true)] public static extern bool SetupDiGetDeviceInstanceId(IntPtr set, ref DevInfo d, StringBuilder id, int size, out int need);
        [DllImport(S, SetLastError = true)] public static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
        [DllImport(S, SetLastError = true)] public static extern IntPtr SetupDiCreateDeviceInfoList(IntPtr cls, IntPtr hwnd);
        [DllImport(S, CharSet = CharSet.Unicode, SetLastError = true)] public static extern bool SetupDiOpenDeviceInfo(IntPtr set, string id, IntPtr hwnd, int flags, ref DevInfo d);
        [DllImport(S, SetLastError = true)] public static extern SafeRegistryHandle SetupDiOpenDevRegKey(IntPtr set, ref DevInfo d, int scope, int profile, int type, int access);
        [DllImport(S, CharSet = CharSet.Unicode, SetLastError = true)] public static extern SafeRegistryHandle SetupDiCreateDevRegKey(IntPtr set, ref DevInfo d, int scope, int profile, int type, IntPtr inf, string section);
        [DllImport(S, CharSet = CharSet.Unicode, SetLastError = true)] public static extern bool SetupDiGetDeviceRegistryProperty(IntPtr set, ref DevInfo d, int prop, out int type, byte[] buf, int size, out int need);
        [DllImport(S, CharSet = CharSet.Unicode, SetLastError = true)] public static extern bool SetupDiSetDeviceRegistryProperty(IntPtr set, ref DevInfo d, int prop, byte[] buf, int size);
        [DllImport(S, SetLastError = true)] public static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, ref DevInfo d, ref Guid cls, int i, ref IfaceData data);
        [DllImport(S, CharSet = CharSet.Unicode, SetLastError = true)] public static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref IfaceData data, IntPtr detail, int size, out int need, IntPtr dev);
        [DllImport(S, CharSet = CharSet.Unicode, SetLastError = true)] public static extern bool SetupDiGetDeviceInstallParams(IntPtr set, ref DevInfo d, ref InstallParams p);
        [DllImport(S, CharSet = CharSet.Unicode, SetLastError = true)] public static extern bool SetupDiSetDeviceInstallParams(IntPtr set, ref DevInfo d, ref InstallParams p);
        [DllImport(S, SetLastError = true)] public static extern bool SetupDiBuildDriverInfoList(IntPtr set, ref DevInfo d, int type);
        [DllImport(S, CharSet = CharSet.Unicode, SetLastError = true)] public static extern bool SetupDiEnumDriverInfo(IntPtr set, ref DevInfo d, int type, int i, ref DrvInfo drv);
        [DllImport(S, CharSet = CharSet.Unicode, SetLastError = true)] public static extern bool SetupDiGetDriverInfoDetail(IntPtr set, ref DevInfo d, ref DrvInfo drv, IntPtr detail, int size, out int need);
        [DllImport(S, SetLastError = true)] public static extern bool SetupDiSetClassInstallParams(IntPtr set, ref DevInfo d, ref PropChange p, int size);
        [DllImport(S, SetLastError = true)] public static extern bool SetupDiCallClassInstaller(int function, IntPtr set, ref DevInfo d);
        [DllImport("newdev.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern bool DiInstallDevice(IntPtr hwnd, IntPtr set, ref DevInfo d, ref DrvInfo drv, int flags, out bool reboot);
        [DllImport("cfgmgr32.dll")] public static extern int CM_Get_DevNode_Status(out int status, out int problem, int devInst, int flags);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern SafeFileHandle CreateFile(string name, uint access, int share, IntPtr sec, int disposition, int flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool DeviceIoControl(SafeFileHandle h, uint code, byte[] inb, int ins, byte[] outb, int outs, out int got, IntPtr ov);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern uint SetThreadExecutionState(uint flags);

        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool ReadFile(SafeFileHandle h, byte[] b, int n, out int got, IntPtr ov);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool WriteFile(SafeFileHandle h, byte[] b, int n, out int put, IntPtr ov);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern bool BuildCommDCB(string def, byte[] dcb);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool SetCommState(SafeFileHandle h, byte[] dcb);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool SetCommTimeouts(SafeFileHandle h, int[] t);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool EscapeCommFunction(SafeFileHandle h, int f);

        const string W = "winusb.dll";
        [StructLayout(LayoutKind.Sequential, Pack = 1)] public struct Setup { public byte Type, Request; public ushort Value, Index, Length; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] public struct IfaceDesc { public byte Len, Type, Number, Alt, Eps, Class, Sub, Proto, Str; }
        [DllImport(W, SetLastError = true)] public static extern bool WinUsb_Initialize(SafeFileHandle h, out IntPtr usb);
        [DllImport(W, SetLastError = true)] public static extern bool WinUsb_Free(IntPtr usb);
        [DllImport(W, SetLastError = true)] public static extern bool WinUsb_ControlTransfer(IntPtr usb, Setup s, byte[] buf, int len, out int got, IntPtr ov);
        [DllImport(W, SetLastError = true)] public static extern bool WinUsb_GetDescriptor(IntPtr usb, byte type, byte index, ushort lang, byte[] buf, int len, out int got);
        [DllImport(W, SetLastError = true)] public static extern bool WinUsb_QueryInterfaceSettings(IntPtr usb, byte alt, out IfaceDesc d);
        [DllImport(W, SetLastError = true)] public static extern bool WinUsb_SetPipePolicy(IntPtr usb, byte pipe, int policy, int len, ref int value);
    }

    sealed class WinUsbPipe : IControlPipe
    {
        SafeFileHandle file; IntPtr usb;
        public int TransferSize; public string Layout = "";

        public WinUsbPipe(string path)
        {
            file = Native.CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0x40000080, IntPtr.Zero);     // overlapped, as WinUSB requires
            if (file.IsInvalid) throw new LostException("Could not open Yuna's update mode (Windows error " + Marshal.GetLastWin32Error() + "). Close other programs that may be using it, such as STM32CubeProgrammer.");
            if (!Native.WinUsb_Initialize(file, out usb))
            {
                int e = Marshal.GetLastWin32Error(); file.Dispose();
                throw new LostException("Could not talk to Yuna's update mode (Windows error " + e + ").");
            }
            int ms = 20000;
            Native.WinUsb_SetPipePolicy(usb, 0, 3, 4, ref ms);
            var b = new byte[512]; int got;
            if (Native.WinUsb_GetDescriptor(usb, 2, 0, 0, b, b.Length, out got))
                for (int i = 0; i + 2 <= got && b[i] >= 2; i += b[i])
                    if (b[i + 1] == 0x21 && i + 7 <= got) TransferSize = b[i + 5] | b[i + 6] << 8;
            Native.IfaceDesc d;
            if (Native.WinUsb_QueryInterfaceSettings(usb, 0, out d) && d.Str != 0 && Native.WinUsb_GetDescriptor(usb, 3, d.Str, 0x409, b, b.Length, out got) && got > 2)
                Layout = Encoding.Unicode.GetString(b, 2, got - 2);
        }
        int Transfer(byte type, byte request, ushort value, byte[] buf, int len)
        {
            var s = new Native.Setup { Type = type, Request = request, Value = value, Index = 0, Length = (ushort)len };
            int got;
            if (!Native.WinUsb_ControlTransfer(usb, s, buf ?? new byte[1], len, out got, IntPtr.Zero))
                throw new LostException("The USB connection to Yuna was lost (Windows error " + Marshal.GetLastWin32Error() + ").");
            return got;
        }
        public int In(byte request, ushort value, byte[] b, int n) { return Transfer(0xA1, request, value, b, n); }
        public void Out(byte request, ushort value, byte[] b, int n)
        {
            if (Transfer(0x21, request, value, b, n) != n) throw new LostException("The USB connection to Yuna was cut short.");
        }
        public void Dispose()
        {
            if (usb != IntPtr.Zero) { Native.WinUsb_Free(usb); usb = IntPtr.Zero; }
            file.Dispose();
        }
    }

    // Her serial console. (.NET's SerialPort can bring the whole program down when the device disappears while it is open,
    // which is exactly what happens here.)
    sealed class YunaConsole : IDisposable
    {
        public sealed class OpenException : IOException { public OpenException(string m) : base(m) { } }
        readonly SafeFileHandle h;
        public YunaConsole(string port)
        {
            h = Native.CreateFile("\\\\.\\" + port, 0xC0000000, 0, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (h.IsInvalid) throw new OpenException("could not be opened (Windows error " + Marshal.GetLastWin32Error() + ").");
            var dcb = new byte[28]; dcb[0] = 28;
            if (!Native.BuildCommDCB("baud=115200 parity=N data=8 stop=1 dtr=on rts=on", dcb) || !Native.SetCommState(h, dcb)
                || !Native.SetCommTimeouts(h, new[] { 20, 0, 100, 0, 2000 }) || !Native.EscapeCommFunction(h, 5))
            {
                int e = Marshal.GetLastWin32Error(); h.Dispose();
                throw new IOException("could not be set up (Windows error " + e + ").");
            }
        }
        public string Read()                                // what has arrived, waiting 0.1 s at most
        {
            var b = new byte[4096]; int got;
            if (!Native.ReadFile(h, b, b.Length, out got, IntPtr.Zero)) throw new IOException("stopped answering (Windows error " + Marshal.GetLastWin32Error() + ").");
            return Encoding.ASCII.GetString(b, 0, got);
        }
        public void Write(char c)
        {
            int put;
            if (!Native.WriteFile(h, new[] { (byte)c }, 1, out put, IntPtr.Zero) || put != 1) throw new IOException("did not take a key (Windows error " + Marshal.GetLastWin32Error() + ").");
        }
        public void Dispose() { h.Dispose(); }
    }

    public sealed class Found
    {
        public string Id;                                   // Windows' device instance id
        public string Port;                                 // running: its serial port, e.g. COM5
        public string Path;                                 // update mode: what to open, or null while the driver is missing
        public string Serial { get { string s = Id.Substring(Id.LastIndexOf('\\') + 1); return s.IndexOf('&') >= 0 ? "" : s; } }
    }

    public static class Usb
    {
        public const string LoaderId = "USB\\VID_0483&PID_DF11\\";
        const string RunningId = "USB\\VID_CAFE&PID_4D44&MI_00\\";
        static readonly Guid OurGuid = new Guid("6E1D3B52-7C0A-4B7E-9B63-4A554E410001");
        const string WinUsbHwId = "USB\\MS_COMP_WINUSB";

        static List<Found> Present(string prefix, Func<IntPtr, Native.DevInfo, string, Found> make)
        {
            var r = new List<Found>();
            IntPtr set = Native.SetupDiGetClassDevs(IntPtr.Zero, "USB", IntPtr.Zero, 2 | 4);    // present, all classes
            if (set == Native.Invalid) return r;
            try
            {
                var d = new Native.DevInfo(); d.cbSize = Marshal.SizeOf(typeof(Native.DevInfo));
                for (int i = 0; Native.SetupDiEnumDeviceInfo(set, i, ref d); i++)
                {
                    var id = new StringBuilder(512); int need;
                    if (!Native.SetupDiGetDeviceInstanceId(set, ref d, id, id.Capacity, out need)) continue;
                    if (!id.ToString().StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                    Found f = make(set, d, id.ToString());
                    if (f != null) r.Add(f);
                }
            }
            finally { Native.SetupDiDestroyDeviceInfoList(set); }
            return r;
        }

        public static List<Found> Running()
        {
            return Present(RunningId, delegate(IntPtr set, Native.DevInfo d, string id)
            {
                using (RegistryKey k = Params(set, d, false))
                {
                    string port = k == null ? null : k.GetValue("PortName") as string;
                    return port == null ? null : new Found { Id = id, Port = port };
                }
            });
        }
        public static List<Found> Loaders()
        {
            return Present(LoaderId, delegate(IntPtr set, Native.DevInfo d, string id) { return new Found { Id = id, Path = LoaderPath(set, d, id) }; });
        }

        static RegistryKey Params(IntPtr set, Native.DevInfo d, bool write)     // the device's "Device Parameters" key
        {
            SafeRegistryHandle h = Native.SetupDiOpenDevRegKey(set, ref d, 1, 0, 1, write ? 0xF003F : 0x20019);
            if (h.IsInvalid && write) h = Native.SetupDiCreateDevRegKey(set, ref d, 1, 0, 1, IntPtr.Zero, null);
            return h.IsInvalid ? null : RegistryKey.FromHandle(h);
        }
        static string LoaderPath(IntPtr set, Native.DevInfo d, string id)
        {
            int type, need; var b = new byte[512];
            if (!Native.SetupDiGetDeviceRegistryProperty(set, ref d, 4, out type, b, b.Length, out need)) return null;     // service
            if (!Encoding.Unicode.GetString(b, 0, need).TrimEnd('\0').Equals("WinUSB", StringComparison.OrdinalIgnoreCase)) return null;
            var guids = new List<string>();
            using (RegistryKey k = Params(set, d, false))
            {
                if (k == null) return null;
                foreach (string name in new[] { "DeviceInterfaceGUIDs", "DeviceInterfaceGUID" })
                {
                    object v = k.GetValue(name);
                    if (v is string[]) guids.AddRange((string[])v); else if (v is string) guids.Add((string)v);
                }
            }
            foreach (string s in guids) { Guid g; if (Guid.TryParse(s, out g)) { string p = InterfacePath(g, id); if (p != null) return p; } }
            return null;
        }
        static string InterfacePath(Guid g, string id)
        {
            IntPtr set = Native.SetupDiGetClassDevsG(ref g, id, IntPtr.Zero, 2 | 16);
            if (set == Native.Invalid) return null;
            try
            {
                var d = new Native.DevInfo(); d.cbSize = Marshal.SizeOf(typeof(Native.DevInfo));
                var f = new Native.IfaceData(); f.cbSize = Marshal.SizeOf(typeof(Native.IfaceData));
                if (!Native.SetupDiEnumDeviceInfo(set, 0, ref d) || !Native.SetupDiEnumDeviceInterfaces(set, ref d, ref g, 0, ref f)) return null;
                int need;
                Native.SetupDiGetDeviceInterfaceDetail(set, ref f, IntPtr.Zero, 0, out need, IntPtr.Zero);
                if (need < 8) return null;
                IntPtr m = Marshal.AllocHGlobal(need);
                try
                {
                    Marshal.WriteInt32(m, 8);               // cbSize of the 64-bit structure
                    return Native.SetupDiGetDeviceInterfaceDetail(set, ref f, m, need, out need, IntPtr.Zero) ? Marshal.PtrToStringUni(m + 4) : null;
                }
                finally { Marshal.FreeHGlobal(m); }
            }
            finally { Native.SetupDiDestroyDeviceInfoList(set); }
        }

        // Runs elevated (Program.cs, --install-driver). Only ever touches a device with the STM32 loader's USB id.
        public static void InstallDriver(string id)
        {
            if (!id.StartsWith(LoaderId, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("not an STM32 loader");
            IntPtr set = Native.SetupDiCreateDeviceInfoList(IntPtr.Zero, IntPtr.Zero);
            Check(set != Native.Invalid, "device list");
            try
            {
                var d = new Native.DevInfo(); d.cbSize = Marshal.SizeOf(typeof(Native.DevInfo));
                Check(Native.SetupDiOpenDeviceInfo(set, id, IntPtr.Zero, 0, ref d), "device");
                using (RegistryKey k = Params(set, d, true))
                {
                    Check(k != null, "device key");
                    k.SetValue("DeviceInterfaceGUIDs", new[] { OurGuid.ToString("B").ToUpperInvariant() }, RegistryValueKind.MultiString);
                }
                // A driver of another kind (ST's DfuSe, libusb) puts the device in another class, and Windows only offers drivers
                // of the device's own class. Move it to the class of winusb.inf.
                var usbDevice = new Guid("88BAE032-5A81-49F0-BC3D-A4FF138216D6");
                if (d.Class != Guid.Empty && d.Class != usbDevice)
                {
                    byte[] g = Encoding.Unicode.GetBytes(usbDevice.ToString("B").ToUpperInvariant() + "\0");
                    Check(Native.SetupDiSetDeviceRegistryProperty(set, ref d, 8, g, g.Length), "device class");
                    d.Class = usbDevice;
                }
                var p = new Native.InstallParams(); p.cbSize = Marshal.SizeOf(typeof(Native.InstallParams));
                Check(Native.SetupDiGetDeviceInstallParams(set, ref d, ref p), "install parameters");
                p.Flags |= 0x00010000;                      // DI_ENUMSINGLEINF: look in this one file
                p.FlagsEx |= 0x00000800;                    // DI_FLAGSEX_ALLOWEXCLUDEDDRVS
                p.DriverPath = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "INF\\winusb.inf");
                Check(Native.SetupDiSetDeviceInstallParams(set, ref d, ref p), "install parameters");
                Check(Native.SetupDiBuildDriverInfoList(set, ref d, 1), "driver list");                                 // SPDIT_CLASSDRIVER
                var drv = new Native.DrvInfo(); drv.cbSize = Marshal.SizeOf(typeof(Native.DrvInfo));
                int i = 0;
                while (true)
                {
                    Check(Native.SetupDiEnumDriverInfo(set, ref d, 1, i++, ref drv), "Windows' own WinUSB driver");
                    if (HardwareId(set, d, drv).Equals(WinUsbHwId, StringComparison.OrdinalIgnoreCase)) break;
                }
                bool reboot;
                Check(Native.DiInstallDevice(IntPtr.Zero, set, ref d, ref drv, 0, out reboot), "driver installation");
                for (int n = 0; n < 20; n++) { if (Ready(id)) return; System.Threading.Thread.Sleep(250); }
                // Installed before under another program's id: restart the device so that it picks up ours.
                var c = new Native.PropChange { cbSize = 8, Function = 0x12, StateChange = 3, Scope = 2 };
                Check(Native.SetupDiSetClassInstallParams(set, ref d, ref c, Marshal.SizeOf(c)) && Native.SetupDiCallClassInstaller(0x12, set, ref d), "device restart");
                for (int n = 0; n < 40; n++) { if (Ready(id)) return; System.Threading.Thread.Sleep(250); }
                throw new UpdaterException("Windows installed the driver but the device did not start.");
            }
            finally { Native.SetupDiDestroyDeviceInfoList(set); }
        }
        static bool Ready(string id) { return Loaders().Exists(delegate(Found f) { return f.Path != null && f.Id.Equals(id, StringComparison.OrdinalIgnoreCase); }); }
        static void Check(bool ok, string what)
        {
            if (ok) return;
            int e = Marshal.GetLastWin32Error();
            throw new UpdaterException("Driver setup failed at: " + what + " (Windows error 0x" + e.ToString("X") + ", " + new Win32Exception(e).Message + ")");
        }
        static string HardwareId(IntPtr set, Native.DevInfo d, Native.DrvInfo drv)
        {
            const int Fixed = 1576, Size = 8192;            // SP_DRVINFO_DETAIL_DATA_W, 64-bit: HardwareID starts at 1576
            IntPtr m = Marshal.AllocHGlobal(Size);
            try
            {
                for (int i = 0; i < Size; i++) Marshal.WriteByte(m, i, 0);
                Marshal.WriteInt32(m, 1584);
                int need;
                return Native.SetupDiGetDriverInfoDetail(set, ref d, ref drv, m, Size, out need) ? Marshal.PtrToStringUni(m + Fixed) : "";
            }
            finally { Marshal.FreeHGlobal(m); }
        }
    }

    // Yuna's microSD card, seen as a drive while she runs.
    public sealed class Card : IDisposable
    {
        public string Root;                                 // "E:\"
        SafeFileHandle locked;

        public static Card Find()
        {
            foreach (DriveInfo d in DriveInfo.GetDrives())
            {
                if (d.DriveType != DriveType.Removable && d.DriveType != DriveType.Fixed) continue;
                using (SafeFileHandle h = Native.CreateFile("\\\\.\\" + d.Name.Substring(0, 2), 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                {
                    if (h.IsInvalid) continue;
                    var b = new byte[1024]; int got;
                    if (!Native.DeviceIoControl(h, 0x2D1400, new byte[12], 12, b, b.Length, out got, IntPtr.Zero) || got < 32) continue;
                    if (Text(b, 12, got).StartsWith("LMM") && Text(b, 16, got).StartsWith("Yuna card")) return new Card { Root = d.Name };
                }
            }
            return null;
        }
        static string Text(byte[] b, int at, int got)
        {
            int o = (int)Image.U32(b, at); if (o <= 0 || o >= got) return "";
            int e = o; while (e < got && b[e] != 0) e++;
            return Encoding.ASCII.GetString(b, o, e - o);
        }
        public bool Ready { get { try { return new DriveInfo(Root).IsReady; } catch (IOException) { return false; } } }

        // Everything written, and nothing can write until Dispose: safe to restart her.
        public enum LockResult { Locked, InUse, NotAllowed }
        public LockResult Lock()
        {
            SafeFileHandle h = Native.CreateFile("\\\\.\\" + Root.Substring(0, 2), 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (h.IsInvalid) return Marshal.GetLastWin32Error() == 32 ? LockResult.InUse : LockResult.NotAllowed;
            int got;
            for (int i = 0; i < 10; i++)
            {
                if (Native.DeviceIoControl(h, 0x90018, null, 0, null, 0, out got, IntPtr.Zero))
                {
                    Native.DeviceIoControl(h, 0x90020, null, 0, null, 0, out got, IntPtr.Zero);     // dismount
                    locked = h; return LockResult.Locked;
                }
                System.Threading.Thread.Sleep(400);
            }
            h.Dispose();
            return LockResult.InUse;
        }
        public void Dispose() { if (locked != null) { locked.Dispose(); locked = null; } }
    }
}
