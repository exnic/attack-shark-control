using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace X3Pro
{
    /// <summary>
    /// X3, X6, R1, X11, X11 Pro, X11 SE, X1 and G3 (vendor id 1D57). One receiver id serves all of them; the mouse names itself in
    /// its status messages. Protocol facts: HarukaYamamoto0/attack-shark-x11-driver and Roysmaster/attack-shark-g3 (both MIT), plus the
    /// published notes of N1xUser, AlternativeLua and IsmarWolf. Reports 0x10 (bootloader) and 0x0B (unpair) must never be sent.
    /// </summary>
    public class Xenta : Protocol
    {
        public const int Vid = 0x1D57;
        const int PidReceiver = 0xFA60, PidShared = 0xFA61;
        /// <summary>Factory colours of the DPI stages.</summary>
        public static readonly byte[] StageColors = { 255,0,0, 0,255,0, 0,0,255, 255,255,0, 0,255,255, 255,0,255, 255,64,0, 255,255,255 };

        // Place of each button in the table, for reading and for writing. Known only for some models; the X11 returns it in another order.
        class Slots { public int[] Read, Write; }
        static readonly int[] Ui = { 0, 1, 2, 3, 4, 6 };
        static readonly Slots X11Slots = new Slots { Read = new[] { 0, 1, 2, 4, 5, 7 }, Write = new[] { 0, 1, 2, 6, 7, 5 } };
        static readonly Slots G3Slots = new Slots { Read = new[] { 0, 1, 2, 4, 3, 5 }, Write = new[] { 0, 1, 2, 4, 3, 5 } };
        // Where every slot written to an X11 comes from in the table read from it (-1: always "disabled").
        static readonly int[] X11Order = { 0, 1, 2, 3, -1, 7, 4, 5, 8, 9, 10, 11, 12, 13, 14, 15, 17, 16 };

        static Caps C(string name, int maxDpi, bool table, bool lift, bool buttons)
        {
            return new Caps { Key = name.Replace(" ", ""), Name = name, MaxDpi = maxDpi, SensorTable = table, MaxStages = 8, MaxRate = 1000, DebounceMin = 4, DebounceMax = 50, DebounceStep = 2,
                Lift = lift ? new[] { "1 mm", "2 mm" } : new string[0], Motion = !table, Buttons = buttons, NativeMedia = true,
                SleepLabel = "Sleep", SleepMin = 30, SleepMax = 1800, SleepStep = 30, Sleep2Label = "Deep sleep", Sleep2Min = 60, Sleep2Max = 3600, Sleep2Step = 60 };
        }
        public static readonly Caps X3 = C("X3", 26000, false, true, false), X6 = C("X6", 26000, false, false, false), R1 = C("R1", 18000, true, false, false),
            X11 = C("X11", 22000, true, false, true), X11Pro = C("X11 Pro", 24000, true, false, false), X11Se = C("X11 SE", 24000, true, false, false),
            X1 = C("X1", 26000, false, false, false), G3 = C("G3", 26000, false, true, true);
        static Xenta() { R1.MinDpi = 100; }
        static readonly Dictionary<int, Caps> Cables = new Dictionary<int, Caps> { { 0xFA55, X11 }, { 0x2055, X6 }, { 0x2111, X1 }, { 0x211D, X11Pro }, { 0x2125, X11Se } };
        static readonly Dictionary<int, Caps> Ids = new Dictionary<int, Caps> { { 0x4D, X3 }, { 0x85, X6 }, { 0x55, X11 }, { 0xBE, X11Pro }, { 0x07, X11Se }, { 0xB1, X1 }, { 0x0E, G3 } };
        static readonly Caps[] Shared = { X3, X6, R1 };   // all of them answer with id 0x10

        readonly IPort _port; readonly int _battery;

        public static IEnumerable<Candidate> Find()
        {
            var all = HidDevice.Enumerate(Vid);
            return all.Where(x => x.UsagePage == 0x0B && x.FeatureLen >= 59 && (x.Pid == PidReceiver || x.Pid == PidShared || Cables.ContainsKey(x.Pid))).Select(x =>
            {
                bool w = x.Pid == PidReceiver;
                return new Candidate { Wireless = w, Open = () =>
                {
                    byte[] hello = null; int battery = -1;
                    // About every two seconds an awake mouse sends: 03, model id, event, two values.
                    foreach (var e in all.Where(y => y.Pid == x.Pid && y.UsagePage == 0x0A && y.InputLen >= 5).Take(1))
                        HidDevice.Listen(e, 4500, r => { if (r[0] != 3) return false; hello = r; if (r[2] == 0x40) battery = Percent(r); return battery >= 0; });
                    return Open(HidDevice.Open(x), w, x.Pid, hello == null ? -1 : hello[1], battery, Mouse.Picked);
                } };
            });
        }
        static int Percent(byte[] r) { return r[1] != 0x0E && r[4] <= 10 ? r[4] * 10 : Math.Min(100, (int)r[4]); }

        public static Mouse Open(IPort port, bool wireless, int pid, int id, int battery, string picked)
        {
            try
            {
                Caps caps;
                if (!Cables.TryGetValue(pid, out caps) && !Ids.TryGetValue(id, out caps))
                {
                    if (id == -1 && wireless) throw new MouseAsleepException();
                    if (id != -1 && id != 0x10) throw new MouseException("This Attack Shark model isn't supported yet (code " + id.ToString("X2") + "). Nothing was changed on it.");
                    var pick = Shared.FirstOrDefault(c => c.Key == picked);
                    if (pick == null) throw new PickModelException("Which Attack Shark is this? X3, X6 and R1 look the same to Windows.", Shared);
                    caps = Copy(pick);
                }
                return new Mouse(port, new Xenta(port, battery) { Caps = caps }, wireless);
            }
            catch { port.Dispose(); throw; }
        }
        static Caps Copy(Caps c) { return new Caps { Key = c.Key, Name = c.Name, MinDpi = c.MinDpi, MaxDpi = c.MaxDpi, MaxStages = c.MaxStages, MaxRate = c.MaxRate, SensorTable = c.SensorTable, DebounceMin = c.DebounceMin, DebounceMax = c.DebounceMax,
            DebounceStep = c.DebounceStep, Lift = c.Lift, Motion = c.Motion, Buttons = c.Buttons, NativeMedia = c.NativeMedia, SleepLabel = c.SleepLabel, SleepMin = c.SleepMin, SleepMax = c.SleepMax, SleepStep = c.SleepStep,
            Sleep2Label = c.Sleep2Label, Sleep2Min = c.Sleep2Min, Sleep2Max = c.Sleep2Max, Sleep2Step = c.Sleep2Step, Picked = true }; }

        Xenta(IPort port, int battery) { _port = port; _battery = battery; }

        // ---- transport
        /// <summary>The receiver now and then refuses a request; the same one works 50 ms later.</summary>
        static T Retry<T>(Func<T> f)
        {
            for (int i = 0; ; i++) try { return f(); } catch (System.ComponentModel.Win32Exception) { if (i == 4) throw; Thread.Sleep(50); }
        }
        void Set(byte[] r)
        {
            if (!new byte[] { 0x04, 0x05, 0x06, 0x08, 0xA0 }.Contains(r[0])) throw new InvalidOperationException("report " + r[0]);
            Retry(() => { _port.SetFeature(r); return 0; });
        }
        /// <summary>Every read has to be requested first, for the exact length the mouse expects.</summary>
        byte[] Get(byte id, byte length, byte profile, int need)
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                Set(new byte[] { 0xA0, id, length, 0, profile, 0, 0, 0 });
                for (int i = 0; i < 12; i++)
                {
                    Thread.Sleep(50);
                    if (Retry(() => _port.GetFeature(0xA0))[1] != 1) continue;
                    var r = Retry(() => _port.GetFeature(id));
                    Thread.Sleep(200);   // reading in a tight loop can hang the receiver
                    if (r[0] == id && r.Length >= need && (r[1] == length || r[1] == length + 2)) return r;
                    break;
                }
            }
            throw new MouseException("The mouse doesn't report its settings, so they can't be changed safely. Nothing was changed.");
        }
        static int Sum(byte[] r, int from, int to) { int s = 0; for (int i = from; i <= to; i++) s += r[i]; return s & 0xFFFF; }
        static void Need(bool ok) { if (!ok) throw new MouseException("Unexpected answer from the mouse. Nothing was changed."); }
        static bool Sealed(byte[] r, int last) { return Sum(r, 3, last) == (r[last + 1] << 8 | r[last + 2]); }
        static byte[] Seal(byte[] from, byte length, byte profile, int last, Action<byte[]> edit)
        {
            var r = from.Take(last + 3).ToArray(); r[1] = length; r[2] = profile; edit(r);
            int s = Sum(r, 3, last); r[last + 1] = (byte)(s >> 8); r[last + 2] = (byte)s;
            return r;
        }

        // ---- DPI: [5] stages in use, [8..15] low, [16..23] high; sensor-table mice also use [6] and [7] as "upper range" flags
        static readonly int[] Gaps = { 7, 13, 20, 26, 33, 40, 46, 53, 60, 66, 73, 80, 86, 93, 100, 106, 113, 120, 126, 133, 140, 146, 153, 160, 166, 173, 180, 186, 193, 200, 206, 213, 220, 226, 233 };
        static readonly byte[] Table = BuildTable();
        static byte[] BuildTable()
        {
            var t = Enumerable.Range(1, 235).Where(v => !Gaps.Contains(v)).Select(v => (byte)v).ToList();   // 200 sensor codes with regular gaps
            t.AddRange(t.Skip(100).Take(20).ToArray());
            return t.ToArray();
        }
        /// <summary>Test hook: the sensor codes, for comparison with the published table.</summary>
        public static byte[] SensorCodes { get { return (byte[])Table.Clone(); } }

        /// <summary>{ low, high, flag } or null.</summary>
        public static int[] Encode(int dpi, bool table)
        {
            if (!table) { int raw = dpi / 50 - 1; return new[] { raw & 255, raw >> 8, 0 }; }
            int k = dpi / 100;
            if (dpi <= 10000) return new[] { (int)Table[dpi / 50 - 1], 0, 0 };
            if (k <= 120) return new[] { (int)Table[k + 99], 1, 0 };
            if (k <= 200) return new[] { (int)Table[k - 1], 0, 1 };
            return new[] { (int)Table[(k - 200) / 2 + 199], 1, 1 };
        }
        static readonly Dictionary<int, int> Decoded = BuildDecoded();
        static Dictionary<int, int> BuildDecoded()
        {
            var d = new Dictionary<int, int>();
            for (int dpi = 50; dpi <= 24000; dpi += dpi < 10000 ? 50 : dpi < 20000 ? 100 : 200) { var e = Encode(dpi, true); d[e[0] | e[1] << 8 | e[2] << 9] = dpi; }
            return d;
        }
        /// <summary>DPI of a stage, or 0 when the bytes make no sense for this model.</summary>
        static int Decode(byte[] r, int i, bool table)
        {
            if (!table) { int v = ((r[8 + i] | r[16 + i] << 8) + 1) * 50; return v <= 26000 ? v : 0; }
            int f = r[6] >> i & 1, dpi;
            return r[16 + i] <= 1 && f == (r[7] >> i & 1) && Decoded.TryGetValue(r[8 + i] | r[16 + i] << 8 | f << 9, out dpi) ? dpi : 0;
        }

        // ---- button codes: three bytes here, four in the window
        static readonly byte[][] Pairs =
        {
            new byte[] { 0x02, 1,0,240,0 }, new byte[] { 0x03, 1,0,241,0 }, new byte[] { 0x04, 1,0,242,0 }, new byte[] { 0x06, 1,0,244,0 }, new byte[] { 0x05, 1,0,243,0 },
            new byte[] { 0x0D, 20,0,0,0 }, new byte[] { 0x0E, 20,0,1,0 }, new byte[] { 0x0F, 20,0,2,0 }, new byte[] { 0x01, 0,0,0,0 },
            new byte[] { 0x1B, 0,104,0,0 }, new byte[] { 0x1C, 0,105,0,0 }, new byte[] { 0x1A, 0,106,0,0 }, new byte[] { 0x18, 0,107,0,0 }, new byte[] { 0x17, 0,108,0,0 }, new byte[] { 0x16, 0,109,0,0 },
        };
        const byte Other = 0xB0;   // marks a code this app does not know, kept as it is
        public static byte[] FromMouse(byte[] c)
        {
            if (c[1] == 0 && c[2] == 0) foreach (var p in Pairs) if (p[0] == c[0]) return p.Skip(1).ToArray();
            if (c[0] == 0x11 && c[2] != 0 && c[2] < 224 && c[1] < 16)
            {
                var mods = Enumerable.Range(0, 4).Where(i => (c[1] >> i & 1) == 1).Select(i => 224 + i).ToList();
                var a = ButtonAction.Combo(mods, c[2]);
                if (a != null) return a.Code;
            }
            return new byte[] { Other, c[0], c[1], c[2] };
        }
        public static byte[] ToMouse(byte[] c)
        {
            if (c[0] == Other) return c.Skip(1).ToArray();
            foreach (var p in Pairs) if (p.Skip(1).SequenceEqual(c)) return new byte[] { p[0], 0, 0 };
            var keys = c.Skip(1).Where(x => x != 0).ToList();
            if (c[0] != 0 || keys.Count(x => x < 224) != 1 || keys.Any(x => x > 227)) throw new MouseException("This mouse can't store that function on a button.");
            return new byte[] { 0x11, (byte)keys.Where(x => x >= 224).Sum(x => 1 << (x - 224)), keys.First(x => x < 224) };
        }

        // ---- settings
        public override MouseState Read()
        {
            var s = new MouseState { Caps = Caps, Battery = _battery }; var o = s.Options;
            // Reading another profile would also switch to it, so ask for the current one first.
            var meta = Get(0x0C, 0x0A, 1, 6); Need((meta[3] ^ meta[4]) == 0xFF && meta[3] >= 1 && meta[3] <= 5);
            byte p = meta[3];
            var sensor = Get(0x04, 0x38, p, 52); Need(Sealed(sensor, 49));
            var power = Get(0x05, 0x0F, p, 13); Need(Sealed(power, 10));
            var rate = Get(0x06, 0x09, p, 5); Need((rate[3] ^ rate[4]) == 0xFF && new byte[] { 1, 2, 4, 8 }.Contains(rate[3]));
            var keys = Caps.Buttons ? Get(0x08, 0x3B, p, 59) : null; if (keys != null) Need(Sealed(keys, 56));
            s.Native = new[] { sensor, power, rate, keys };

            o[8] = p; o[9] = rate[3]; o[10] = (byte)(power[10] * 2);
            MouseState.U16(o, 44, power[9] * 30); MouseState.U16(o, 40, ((power[4] & 0xF0) | power[5] >> 4) * 60);
            bool t = Caps.SensorTable;
            o[12] = (byte)((sensor[4] & 15) != 0 ? 4 : 0); o[53] = (byte)((t ? sensor[3] & 15 : sensor[6]) != 0 ? 1 : 0);
            if (Caps.Motion) o[63] = (byte)(sensor[7] != 0 ? 1 : 0);
            o[52] = Caps.Lift.Length > 0 ? sensor[3] : (byte)0;

            int count = Enumerable.Range(0, 8).TakeWhile(i => (sensor[5] >> i & 1) == 1).Count();
            Need(count >= 1 && sensor[24] >= 1 && sensor[24] <= 8);
            s.DpiLocked = sensor[5] != (1 << count) - 1 || sensor[24] > count || !t && (sensor[6] > 1 || sensor[7] > 1);
            s.Dpi[3] = (byte)count; s.Dpi[2] = (byte)Math.Min(count - 1, sensor[24] - 1);
            for (int i = 0; i < 8; i++)
            {
                int v = Decode(sensor, i, t);
                if (v == 0 && i < count) s.DpiLocked = true;
                MouseState.U16(s.Dpi, 8 + 2 * i, v); MouseState.U16(s.Dpi, 24 + 2 * i, v);
            }
            if (s.DpiLocked && Caps.Picked) throw new PickModelException("The DPI table on this mouse doesn't fit the " + Caps.Name + ". Which model is it?", Shared);
            Array.Copy(sensor, 25, s.Dpi, 40, 24);

            var slots = Caps == X11 ? X11Slots : G3Slots;
            for (int i = 0; keys != null && i < Ui.Length; i++) s.SetButton(Ui[i], FromMouse(keys.Skip(3 + 3 * slots.Read[i]).Take(3).ToArray()));
            return s;
        }

        void Write(byte[] r) { Set(r); Thread.Sleep(500); }

        public override void Push(MouseState now, MouseState want)
        {
            byte p = (byte)want.Profile; bool t = Caps.SensorTable;
            bool sensorOptions = now.LiftOff != want.LiftOff || now.RippleControl != want.RippleControl || now.AngleSnap != want.AngleSnap || now.MotionSync != want.MotionSync;
            if (sensorOptions || !now.SameDpi(want)) Write(Seal(now.Native[0], 0x38, p, 49, r =>
            {
                if (now.LiftOff != want.LiftOff) r[3] = (byte)want.LiftOff;
                if (now.RippleControl != want.RippleControl) r[4] = (byte)(r[4] & 0xF0 | (want.RippleControl ? 1 : 0));
                if (now.AngleSnap != want.AngleSnap)
                {
                    byte a = (byte)(want.AngleSnap ? 1 : 0);
                    if (!t) r[6] = a;
                    if (t || Caps.Key == X6.Key) r[3] = (byte)(r[3] & 0xF0 | a);   // the X6 software sets both
                }
                if (Caps.Motion && now.MotionSync != want.MotionSync) r[7] = (byte)(want.MotionSync ? 1 : 0);
                if (now.DpiLocked || now.SameDpi(want)) return;
                r[5] = (byte)((1 << want.StageCount) - 1); r[24] = (byte)(want.CurrentStage + 1);
                for (int i = 0; i < want.StageCount; i++)
                {
                    if (now.GetDpi(i) == want.GetDpi(i)) continue;
                    var e = Encode(want.GetDpi(i), t); r[8 + i] = (byte)e[0]; r[16 + i] = (byte)e[1];
                    if (t) foreach (int f in new[] { 6, 7 }) r[f] = (byte)(r[f] & ~(1 << i) | e[2] << i);
                }
            }));
            if (now.Debounce != want.Debounce || now.Sleep24 != want.Sleep24 || now.SleepBt != want.SleepBt) Write(Seal(now.Native[1], 0x0F, p, 10, r =>
            {
                if (now.Debounce != want.Debounce) r[10] = (byte)(want.Debounce / 2);
                if (now.Sleep24 != want.Sleep24) r[9] = (byte)(want.Sleep24 / 30);
                if (now.SleepBt != want.SleepBt) { int m = want.SleepBt / 60; r[4] = (byte)(m & 0xF0 | r[4] & 15); r[5] = (byte)(m << 4 | r[5] & 15); }
            }));
            if (now.Rate != want.Rate) { byte v = want.Options[9]; Write(new byte[] { 6, 9, p, v, (byte)~v, 0, 0, 0, 0 }); }
            if (!now.SameButtons(want))
            {
                bool x11 = Caps == X11; var slots = x11 ? X11Slots : G3Slots; var old = now.Native[3];
                Write(Seal(old, 0x3B, p, 56, r =>
                {
                    for (int i = 0; x11 && i < 18; i++)
                        if (X11Order[i] < 0) { r[3 + 3 * i] = 1; r[4 + 3 * i] = r[5 + 3 * i] = 0; } else Array.Copy(old, 3 + 3 * X11Order[i], r, 3 + 3 * i, 3);
                    for (int i = 0; i < Ui.Length; i++)
                        if (!now.GetButton(Ui[i]).SequenceEqual(want.GetButton(Ui[i]))) Array.Copy(ToMouse(want.GetButton(Ui[i])), 0, r, 3 + 3 * slots.Write[i], 3);
                }));
            }
        }
    }
}
