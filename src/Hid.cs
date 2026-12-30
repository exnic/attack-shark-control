using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace X3Pro
{
    public class HidInfo
    {
        public string Path;
        public int Vid, Pid, UsagePage, Usage, FeatureLen, InputLen, OutputLen;
    }

    /// <summary>What the protocols need from a device; the tests put a simulated mouse behind it.</summary>
    public interface IPort : IDisposable
    {
        /// <summary>Sends a feature report; the first byte is the report id.</summary>
        void SetFeature(byte[] report);
        /// <summary>Reads a feature report, returned with its id as the first byte.</summary>
        byte[] GetFeature(byte id);
    }

    /// <summary>Thin wrapper over the Windows HID API.</summary>
    public sealed class HidDevice : IPort
    {
        [StructLayout(LayoutKind.Sequential)]
        struct IfData { public int Size; public Guid Guid; public int Flags; public IntPtr Reserved; }
        [StructLayout(LayoutKind.Sequential)]
        struct Attr { public int Size; public ushort Vid, Pid, Ver; }
        [StructLayout(LayoutKind.Sequential)]
        struct Caps
        {
            public ushort Usage, UsagePage, InputLen, OutputLen, FeatureLen;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 27)] public ushort[] Rest;
        }

        [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
        [DllImport("hid.dll")] static extern bool HidD_GetAttributes(SafeFileHandle h, ref Attr a);
        [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr p);
        [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr p);
        [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr p, out Caps c);
        [DllImport("hid.dll", SetLastError = true)] static extern bool HidD_SetFeature(SafeFileHandle h, byte[] b, int len);
        [DllImport("hid.dll", SetLastError = true)] static extern bool HidD_GetFeature(SafeFileHandle h, byte[] b, int len);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern IntPtr SetupDiGetClassDevsW(ref Guid g, IntPtr e, IntPtr hwnd, int flags);
        [DllImport("setupapi.dll")] static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, int i, ref IfData data);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr s, ref IfData d, IntPtr detail, int size, out int need, IntPtr info);
        [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafeFileHandle CreateFileW(string p, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr t);

        readonly SafeFileHandle _h;
        readonly int _featureLen;

        HidDevice(SafeFileHandle h, int featureLen) { _h = h; _featureLen = featureLen; }

        static SafeFileHandle OpenRaw(string path, bool rw)
        {
            return CreateFileW(path, rw ? 0xC0000000u : 0u, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        }

        public static List<HidInfo> Enumerate(int vid)
        {
            var res = new List<HidInfo>();
            Guid g; HidD_GetHidGuid(out g);
            IntPtr set = SetupDiGetClassDevsW(ref g, IntPtr.Zero, IntPtr.Zero, 0x12);
            if (set == new IntPtr(-1)) return res;
            try
            {
                var d = new IfData(); d.Size = Marshal.SizeOf(typeof(IfData));
                for (int i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref d); i++)
                {
                    int need;
                    SetupDiGetDeviceInterfaceDetailW(set, ref d, IntPtr.Zero, 0, out need, IntPtr.Zero);
                    if (need <= 0) continue;
                    IntPtr buf = Marshal.AllocHGlobal(need);
                    string path;
                    try
                    {
                        Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                        if (!SetupDiGetDeviceInterfaceDetailW(set, ref d, buf, need, out need, IntPtr.Zero)) continue;
                        path = Marshal.PtrToStringUni(new IntPtr(buf.ToInt64() + 4));
                    }
                    finally { Marshal.FreeHGlobal(buf); }
                    if (path.IndexOf("vid_" + vid.ToString("x4"), StringComparison.OrdinalIgnoreCase) < 0) continue;
                    using (var h = OpenRaw(path, false))
                    {
                        if (h.IsInvalid) continue;
                        var a = new Attr(); a.Size = Marshal.SizeOf(typeof(Attr));
                        IntPtr pp; Caps c;
                        if (!HidD_GetAttributes(h, ref a) || !HidD_GetPreparsedData(h, out pp)) continue;
                        HidP_GetCaps(pp, out c); HidD_FreePreparsedData(pp);
                        res.Add(new HidInfo { Path = path, Vid = a.Vid, Pid = a.Pid, UsagePage = c.UsagePage, Usage = c.Usage,
                            FeatureLen = c.FeatureLen, InputLen = c.InputLen, OutputLen = c.OutputLen });
                    }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
            return res;
        }

        public static HidDevice Open(HidInfo i)
        {
            var h = OpenRaw(i.Path, true);
            if (h.IsInvalid) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            return new HidDevice(h, i.FeatureLen);
        }

        public void SetFeature(byte[] report)
        {
            // Windows wants the length of the longest feature report of the collection, whatever the id.
            var b = new byte[_featureLen];
            Array.Copy(report, b, Math.Min(report.Length, _featureLen));
            if (!HidD_SetFeature(_h, b, b.Length)) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        }

        public byte[] GetFeature(byte id)
        {
            var b = new byte[_featureLen]; b[0] = id;
            if (!HidD_GetFeature(_h, b, b.Length)) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            return b;
        }

        /// <summary>Hands input reports to the callback until it returns true or the time is up.</summary>
        public static void Listen(HidInfo i, int ms, Func<byte[], bool> got)
        {
            var h = CreateFileW(i.Path, 0x80000000u, 3, IntPtr.Zero, 3, 0x40000000u, IntPtr.Zero);
            if (h.IsInvalid) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            var until = DateTime.UtcNow.AddMilliseconds(ms);
            using (var f = new System.IO.FileStream(h, System.IO.FileAccess.Read, Math.Max(1, i.InputLen), true))
                while (true)
                {
                    var b = new byte[i.InputLen];
                    var r = f.BeginRead(b, 0, b.Length, null, null);
                    int left = (int)(until - DateTime.UtcNow).TotalMilliseconds;
                    if (left <= 0 || !r.AsyncWaitHandle.WaitOne(left)) return;   // closing the handle cancels the read
                    f.EndRead(r);
                    if (got(b)) return;
                }
        }

        public void Dispose() { _h.Dispose(); }
    }
}
