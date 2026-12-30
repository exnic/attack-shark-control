using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace X3Pro
{
    public class HidInfo
    {
        public string Path;
        public int Vid, Pid, UsagePage, Usage, FeatureLen, InputLen, OutputLen;
        /// <summary>The device puts a report id in front of every report.</summary>
        public bool Numbered;
    }

    /// <summary>What the protocols need from a device; the tests put a simulated mouse behind it.</summary>
    public interface IPort : IDisposable
    {
        /// <summary>Sends a feature report; the first byte is the report id.</summary>
        void SetFeature(byte[] report);
        /// <summary>Reads a feature report, returned with its id as the first byte.</summary>
        byte[] GetFeature(byte id);
    }

    static class Libc
    {
        public const int ReadOnly = 0, WriteOnly = 1, ReadWrite = 2, NonBlock = 0x800, CloseOnExec = 0x80000, NoAccess = 13;
        [StructLayout(LayoutKind.Sequential)] public struct PollFd { public int Fd; public short Events, Got; }
        [DllImport("libc", SetLastError = true)] public static extern int open(string path, int flags);
        [DllImport("libc", SetLastError = true)] public static extern int close(int fd);
        [DllImport("libc", SetLastError = true)] public static extern int ioctl(int fd, nuint request, byte[] data);
        [DllImport("libc", SetLastError = true)] public static extern int ioctl(int fd, nuint request, nint value);
        [DllImport("libc", SetLastError = true)] public static extern nint read(int fd, byte[] b, nint n);
        [DllImport("libc", SetLastError = true)] public static extern nint write(int fd, byte[] b, nint n);
        [DllImport("libc", SetLastError = true)] public static extern int poll([In, Out] PollFd[] fds, nuint n, int ms);
        [DllImport("libc", SetLastError = true)] public static extern int access(string path, int mode);
        public static int Check(int r) { if (r < 0) throw new Win32Exception(Marshal.GetLastWin32Error()); return r; }
    }

    /// <summary>The kernel's hidraw interface, with the same shape as the Windows class in src/Hid.cs.</summary>
    public sealed class HidDevice : IPort
    {
        readonly int _featureLen; int _fd;
        HidDevice(int fd, int featureLen) { _fd = fd; _featureLen = featureLen; }

        /// <summary>Files in /sys claim a size they don't have, which File.ReadAllBytes takes for a read error.</summary>
        static byte[] ReadSys(string path) { using (var f = File.OpenRead(path)) using (var m = new MemoryStream()) { f.CopyTo(m); return m.ToArray(); } }

        /// <summary>One entry per top-level collection, as Windows lists them. Works without access to the device itself.</summary>
        public static List<HidInfo> Enumerate(int vid)
        {
            var res = new List<HidInfo>();
            const string root = "/sys/class/hidraw";
            if (!Directory.Exists(root)) return res;
            foreach (var dir in Directory.GetDirectories(root).OrderBy(d => d, StringComparer.Ordinal))
                try
                {
                    // HID_ID=0003:00003151:0000402D (bus, vendor, product)
                    var id = File.ReadLines(dir + "/device/uevent").First(l => l.StartsWith("HID_ID=")).Substring(7).Split(':').Select(x => Convert.ToInt32(x, 16)).ToArray();
                    if (id[0] != 3 || id[1] != vid) continue;
                    foreach (var c in Parse(ReadSys(dir + "/device/report_descriptor"))) { c.Path = "/dev/" + Path.GetFileName(dir); c.Vid = id[1]; c.Pid = id[2]; res.Add(c); }
                }
                catch (Exception e) when (e is IOException || e is InvalidOperationException || e is UnauthorizedAccessException) { }   // unplugged meanwhile
            return res;
        }

        /// <summary>Collections and report sizes from a HID report descriptor. Sizes include the id byte, like on Windows.</summary>
        public static List<HidInfo> Parse(byte[] d)
        {
            var res = new List<HidInfo>(); var stack = new Stack<int[]>();
            var bits = new Dictionary<(HidInfo, int, int), int>();   // collection, kind, report id
            int page = 0, size = 0, count = 0, id = 0, usage = -1, depth = 0; HidInfo now = null; bool numbered = false;
            for (int i = 0; i < d.Length;)
            {
                int head = d[i++];
                if (head == 0xFE) { if (i >= d.Length) break; i += 2 + d[i]; continue; }
                int n = head & 3; if (n == 3) n = 4;
                if (i + n > d.Length) break;
                uint v = 0; for (int k = 0; k < n; k++) v |= (uint)d[i + k] << 8 * k;
                i += n;
                switch (head & 0xFC)
                {
                    case 0x04: page = (int)(v & 0xFFFF); break;
                    case 0x74: size = (int)v; break;
                    case 0x94: count = (int)v; break;
                    case 0x84: id = (int)v; numbered = true; break;
                    case 0xA4: stack.Push(new[] { page, size, count, id }); break;
                    case 0xB4: if (stack.Count > 0) { var s = stack.Pop(); page = s[0]; size = s[1]; count = s[2]; id = s[3]; } break;
                    case 0x08: if (usage < 0) usage = (int)v; break;
                    case 0xA0:
                        if (depth++ == 0) { now = new HidInfo { UsagePage = n > 0 && usage > 0xFFFF ? usage >> 16 & 0xFFFF : page, Usage = usage < 0 ? 0 : usage & 0xFFFF }; res.Add(now); }
                        usage = -1; break;
                    case 0xC0: if (depth > 0) depth--; usage = -1; break;
                    case 0x80: case 0x90: case 0xB0:
                        if (now != null) { var key = (now, head & 0xFC, id); int b; bits.TryGetValue(key, out b); bits[key] = b + size * count; }
                        usage = -1; break;
                }
            }
            foreach (var c in res)
            {
                Func<int, int> max = kind => bits.Where(b => b.Key.Item1 == c && b.Key.Item2 == kind && b.Value > 0).Select(b => (b.Value + 7) / 8 + 1).DefaultIfEmpty(0).Max();
                c.InputLen = max(0x80); c.OutputLen = max(0x90); c.FeatureLen = max(0xB0); c.Numbered = numbered;
            }
            return res;
        }

        static int OpenRaw(string path, int flags)
        {
            int fd = Libc.open(path, flags | Libc.CloseOnExec);
            if (fd >= 0) return fd;
            int e = Marshal.GetLastWin32Error();
            if (e == Libc.NoAccess) throw new MouseException("No permission to use the mouse. Run install.sh (or install the .deb), then unplug the receiver and plug it back in.");
            throw new Win32Exception(e);
        }
        public static HidDevice Open(HidInfo i) { return new HidDevice(OpenRaw(i.Path, Libc.ReadWrite), i.FeatureLen); }

        static nuint Request(int number, int length) { return 0xC0000000u | (uint)length << 16 | 0x4800u | (uint)number; }
        public void SetFeature(byte[] report) { Libc.Check(Libc.ioctl(_fd, Request(6, report.Length), report)); }
        public byte[] GetFeature(byte id)
        {
            var b = new byte[_featureLen]; b[0] = id;
            Libc.Check(Libc.ioctl(_fd, Request(7, b.Length), b));
            return b;
        }

        /// <summary>Hands input reports to the callback until it returns true or the time is up.</summary>
        public static void Listen(HidInfo i, int ms, Func<byte[], bool> got)
        {
            int fd = OpenRaw(i.Path, Libc.ReadOnly);
            try
            {
                var until = DateTime.UtcNow.AddMilliseconds(ms); var p = new[] { new Libc.PollFd { Fd = fd, Events = 1 } };
                while (true)
                {
                    int left = (int)(until - DateTime.UtcNow).TotalMilliseconds;
                    if (left <= 0 || Libc.poll(p, 1, left) <= 0 || (p[0].Got & 1) == 0) return;
                    var raw = new byte[4096]; int n = (int)Libc.read(fd, raw, raw.Length); if (n <= 0) return;
                    // The node carries the reports of all collections; pad short ones so callers can index safely.
                    var b = new byte[Math.Max(i.InputLen, n + 1)]; Array.Copy(raw, 0, b, i.Numbered ? 0 : 1, n);
                    if (got(b)) return;
                }
            }
            finally { Libc.close(fd); }
        }

        public void Dispose() { if (_fd >= 0) Libc.close(_fd); _fd = -1; }
    }
}
