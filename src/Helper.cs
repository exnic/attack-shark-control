using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;
using WF = System.Windows.Forms;

namespace X3Pro
{
    /// <summary>
    /// Tray process that turns F13-F18 from the mouse into media keys. The mouse's own media codes get
    /// stuck (press and release sometimes travel on different dongle channels) and its firmware ignores
    /// the keyboard volume keys. Raw input drives the action, and repeated downs without an up are ignored,
    /// so a lost release costs nothing. Do not add RegisterHotKey for these keys: it hides the
    /// key-down from raw input, and its own MOD_NOREPEAT is defeated by the media key sent in between.
    /// </summary>
    public sealed class Helper : WF.NativeWindow
    {
        public const string Arg = "--fundal";
        const string MutexName = "X3ProHelper", RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunValue = "X3Pro";
        const int FirstVk = 0x7C, FirstUsage = 104;
        // F13.. -> volume up, volume down, mute, play/pause, next, previous
        static readonly byte[] MediaVk = { 0xAF, 0xAE, 0xAD, 0xB3, 0xB0, 0xB1 };

        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, int flags, IntPtr extra);

        [StructLayout(LayoutKind.Sequential)] struct RawDevice { public ushort Page, Usage; public int Flags; public IntPtr Target; }
        [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterRawInputDevices(RawDevice[] d, int n, int size);
        [DllImport("user32.dll")] static extern int GetRawInputData(IntPtr h, int cmd, byte[] data, ref int size, int headerSize);

        readonly bool[] _held = new bool[MediaVk.Length];
        readonly int[] _lastDown = new int[MediaVk.Length];

        public static bool Handles(byte[] code) { return code[0] == 0 && code[1] >= FirstUsage && code[1] < FirstUsage + MediaVk.Length && code[2] == 0 && code[3] == 0; }

        static string Exe { get { return System.Reflection.Assembly.GetExecutingAssembly().Location; } }

        public static void EnsureRunning()
        {
            Mutex m;
            if (Mutex.TryOpenExisting(MutexName, out m)) { m.Dispose(); return; }
            Process.Start(new ProcessStartInfo(Exe, Arg) { UseShellExecute = false });
        }

        public static bool AutoStart
        {
            get { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && string.Equals(k.GetValue(RunValue) as string, Command, StringComparison.OrdinalIgnoreCase); }
            set { using (var k = Registry.CurrentUser.CreateSubKey(RunKey)) { if (value) k.SetValue(RunValue, Command); else k.DeleteValue(RunValue, false); } }
        }
        static string Command { get { return "\"" + Exe + "\" " + Arg; } }

        public static int Run()
        {
            bool created;
            using (var mutex = new Mutex(true, MutexName, out created))
            {
                if (!created) return 0;
                var w = new Helper();
                w.CreateHandle(new WF.CreateParams());
                var raw = new[] { new RawDevice { Page = 1, Usage = 6, Flags = 0x100, Target = w.Handle } };   // keyboards, also in background
                bool ok = RegisterRawInputDevices(raw, 1, Marshal.SizeOf(typeof(RawDevice)));
                using (var icon = new WF.NotifyIcon { Icon = System.Drawing.Icon.ExtractAssociatedIcon(Exe), Text = "X3 Pro – media buttons", Visible = true })
                {
                    Action open = () => Process.Start(new ProcessStartInfo(Exe) { UseShellExecute = false });
                    icon.DoubleClick += (s, e) => open();
                    icon.ContextMenu = new WF.ContextMenu(new[]
                    {
                        new WF.MenuItem("Mouse settings", (s, e) => open()),
                        new WF.MenuItem("Exit (media buttons will stop working)", (s, e) => WF.Application.Exit()),
                    });
                    if (!ok) icon.ShowBalloonTip(8000, "X3 Pro", "Can't read key presses, so the media buttons won't work.", WF.ToolTipIcon.Warning);
                    WF.Application.Run();
                    icon.Visible = false;
                }
                return 0;
            }
        }

        void Key(int k, bool down)
        {
            if (k < 0 || k >= MediaVk.Length) return;
            if (!down) { _held[k] = false; return; }
            int now = Environment.TickCount;
            // Windows repeats a held key within 1 s, so a longer silence means a new press.
            bool repeat = _held[k] && now - _lastDown[k] < 1200;
            _held[k] = true; _lastDown[k] = now;
            if (repeat) return;
            keybd_event(MediaVk[k], 0, 1, IntPtr.Zero); keybd_event(MediaVk[k], 0, 3, IntPtr.Zero);
        }

        protected override void WndProc(ref WF.Message m)
        {
            if (m.Msg == 0x00FF)
            {
                int header = 8 + 2 * IntPtr.Size, size = 0;
                GetRawInputData(m.LParam, 0x10000003, null, ref size, header);
                var b = new byte[size];
                if (size >= header + 8 && GetRawInputData(m.LParam, 0x10000003, b, ref size, header) == size && BitConverter.ToInt32(b, 0) == 1)
                    Key(BitConverter.ToUInt16(b, header + 6) - FirstVk, (b[header + 2] & 1) == 0);
            }
            base.WndProc(ref m);
        }
    }
}
