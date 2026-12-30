using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace X3Pro
{
    /// <summary>
    /// Background process that turns F13-F18 from the mouse into media keys. The mouse's own media codes get stuck in its
    /// firmware (see src/Helper.cs). Desktops give F13-F18 meanings of their own, so the mouse's keyboard interface
    /// is grabbed: F13-F18 become one short tap of a media key and every other key is passed on unchanged.
    /// </summary>
    public static class MediaHelper
    {
        public const string Arg = "--background";
        const int FirstKey = 183;   // KEY_F13
        // F13.. -> volume up, volume down, mute, play/pause, next, previous (linux/input-event-codes.h)
        static readonly ushort[] Media = { 115, 114, 113, 164, 163, 165 };
        const int LastKey = 247, EventSize = 24;

        static string LockPath { get { return Path.Combine(Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") ?? Mouse.DataDir, "attack-shark-control-media.lock"); } }
        /// <summary>Null when another process holds the lock.</summary>
        public static FileStream Lock(string path) { try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); } catch (IOException) { return null; } }

        /// <summary>Why the media buttons can't work, or null.</summary>
        public static string Problem { get { return Libc.access("/dev/uinput", 2) == 0 ? null : "Media buttons need access to /dev/uinput. Run install.sh (or install the .deb), then log out and back in."; } }

        public static void EnsureRunning()
        {
            var l = Lock(LockPath); if (l == null) return;
            l.Dispose();
            if (Problem == null) Process.Start(new ProcessStartInfo(Environment.ProcessPath, Arg) { UseShellExecute = false }).Dispose();
        }

        static string AutoStartPath { get { return Path.Combine(Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is string c && c != "" ? c : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config"), "autostart", "attack-shark-control-media.desktop"); } }
        public static bool AutoStart
        {
            get { return File.Exists(AutoStartPath); }
            set
            {
                if (!value) { File.Delete(AutoStartPath); return; }
                Directory.CreateDirectory(Path.GetDirectoryName(AutoStartPath));
                File.WriteAllText(AutoStartPath, "[Desktop Entry]\nType=Application\nName=Attack Shark media buttons\nExec=\"" + Environment.ProcessPath + "\" " + Arg + "\nNoDisplay=true\n");
            }
        }

        // ---- the virtual keyboard
        static int CreateKeyboard()
        {
            int fd = Libc.Check(Libc.open("/dev/uinput", Libc.WriteOnly | Libc.NonBlock | Libc.CloseOnExec));
            Libc.Check(Libc.ioctl(fd, 0x40045564, (nint)1));                                              // UI_SET_EVBIT EV_KEY
            for (int k = 1; k <= LastKey; k++) Libc.Check(Libc.ioctl(fd, 0x40045565, (nint)k));           // UI_SET_KEYBIT
            var setup = new byte[92]; setup[0] = 6; Encoding.ASCII.GetBytes("Attack Shark media buttons").CopyTo(setup, 8);   // BUS_VIRTUAL
            Libc.Check(Libc.ioctl(fd, 0x405C5503, setup)); Libc.Check(Libc.ioctl(fd, 0x5501, (nint)0));   // UI_DEV_SETUP, UI_DEV_CREATE
            return fd;
        }
        static void Emit(int fd, ushort key, int value)
        {
            var b = new byte[2 * EventSize];                                                              // the key, then EV_SYN
            BitConverter.GetBytes((ushort)1).CopyTo(b, 16); BitConverter.GetBytes(key).CopyTo(b, 18); BitConverter.GetBytes(value).CopyTo(b, 20);
            Libc.write(fd, b, b.Length);
        }

        // ---- the mouse's keyboard interface
        static IEnumerable<string> FindKeyboards()
        {
            foreach (var dir in Directory.GetDirectories("/sys/class/input", "event*"))
            {
                bool ok = false;
                try { ok = File.ReadAllText(dir + "/device/id/vendor").Trim() == RongYuan.Vid.ToString("x4") && HasKey(File.ReadAllText(dir + "/device/capabilities/key"), FirstKey); }
                catch (IOException) { }
                if (ok) yield return "/dev/input/" + Path.GetFileName(dir);
            }
        }
        /// <summary>Bitmap printed as 64-bit hex words, highest first.</summary>
        public static bool HasKey(string bitmap, int key)
        {
            var w = bitmap.Split((char[])null, StringSplitOptions.RemoveEmptyEntries); int i = w.Length - 1 - key / 64;
            return i >= 0 && (Convert.ToUInt64(w[i], 16) >> key % 64 & 1) == 1;
        }

        class Source { public int Fd; public string Path; public readonly HashSet<ushort> Held = new HashSet<ushort>(); }
        static Source TryGrab(string path)
        {
            int fd = Libc.open(path, Libc.ReadOnly | Libc.NonBlock | Libc.CloseOnExec); if (fd < 0) return null;
            // Grabbing while a key is down would leave it pressed for the desktop, so wait for a quiet moment.
            var down = new byte[96];
            if (Libc.ioctl(fd, 0x80604518, down) >= 0 && down.All(x => x == 0) && Libc.ioctl(fd, 0x40044590, (nint)1) == 0) return new Source { Fd = fd, Path = path };   // EVIOCGKEY, EVIOCGRAB
            Libc.close(fd); return null;
        }

        public static int Run()
        {
            using (var l = Lock(LockPath))
            {
                if (l == null) return 0;
                int keyboard;
                try { keyboard = CreateKeyboard(); } catch (Win32Exception e) { Console.Error.WriteLine("/dev/uinput: " + e.Message); return 2; }
                var sources = new List<Source>(); var next = DateTime.MinValue;
                while (true)
                {
                    if (DateTime.UtcNow >= next)
                    {
                        foreach (var p in FindKeyboards().Where(p => sources.All(s => s.Path != p)).ToList()) { var s = TryGrab(p); if (s != null) sources.Add(s); }
                        next = DateTime.UtcNow.AddSeconds(2);
                    }
                    var fds = sources.Select(s => new Libc.PollFd { Fd = s.Fd, Events = 1 }).ToArray();
                    Libc.poll(fds, (nuint)fds.Length, 2000);
                    for (int i = fds.Length - 1; i >= 0; i--) if (fds[i].Got != 0 && !Drain(sources[i], keyboard))
                    {
                        foreach (var k in sources[i].Held) Emit(keyboard, k, 0);   // unplugged with a key down
                        Libc.close(sources[i].Fd); sources.RemoveAt(i);
                    }
                }
            }
        }
        static bool Drain(Source s, int keyboard)
        {
            var b = new byte[64 * EventSize]; int n = (int)Libc.read(s.Fd, b, b.Length);
            if (n <= 0) return n < 0 && Marshal.GetLastWin32Error() == 11;   // EAGAIN
            for (int o = 0; o + EventSize <= n; o += EventSize)
            {
                ushort key = BitConverter.ToUInt16(b, o + 18); int value = BitConverter.ToInt32(b, o + 20);
                if (BitConverter.ToUInt16(b, o + 16) != 1 || value > 1) continue;   // keys only; the desktop repeats held keys itself
                if (key >= FirstKey && key < FirstKey + Media.Length) { if (value == 1) { Emit(keyboard, Media[key - FirstKey], 1); Emit(keyboard, Media[key - FirstKey], 0); } }
                else if (key <= LastKey) { if (value == 1) s.Held.Add(key); else s.Held.Remove(key); Emit(keyboard, key, value); }
            }
            return true;
        }
    }
}
