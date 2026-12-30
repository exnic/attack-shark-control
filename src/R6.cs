using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace X3Pro
{
    /// <summary>
    /// R6, R8, R5 Ultra and M5 Ultra (vendor id 373E): one value per command, always answered.
    /// Protocol facts: Itsmetibo/ATTACK-SHARK-R6-MOUSE-software (MIT). Button remapping is not documented there.
    /// </summary>
    public class R6 : Protocol
    {
        public const int Vid = 0x373E;
        static readonly Dictionary<int, string> Cables = new Dictionary<int, string> { { 0x21, "R6" }, { 0x3A, "R8" }, { 0x46, "R5 Ultra" }, { 0x51, "M5 Ultra" } };
        static readonly Dictionary<int, string> Receivers = new Dictionary<int, string> { { 0x22, "R6" }, { 0x3B, "R8" }, { 0x47, "R5 Ultra" }, { 0x50, "M5 Ultra" } };
        static readonly byte[] LiftCodes = { 0x87, 1, 2 }, RateCodes = { 8, 4, 2, 1, 0x20, 0x40, 0x80 };
        const byte Rd = 0x80;
        readonly IPort _port;

        public static IEnumerable<Candidate> Find()
        {
            return HidDevice.Enumerate(Vid).Where(x => x.FeatureLen == 65 && x.UsagePage == 0xFFFF && (Cables.ContainsKey(x.Pid) || Receivers.ContainsKey(x.Pid)))
                .Select(x => { bool w = Receivers.ContainsKey(x.Pid); string n = (w ? Receivers : Cables)[x.Pid]; return new Candidate { Wireless = w, Open = () => Open(HidDevice.Open(x), w, n) }; });
        }

        public static Mouse Open(IPort port, bool wireless, string name)
        {
            return new Mouse(port, new R6(port) { Caps = new Caps { Key = name.Replace(" ", ""), Name = name, MaxDpi = 42000, DebounceMin = 0, DebounceMax = 15, Lift = new[] { "0.7 mm", "1 mm", "2 mm" },
                Motion = true, Buttons = false, StageColors = false, SleepLabel = "After", Sleep2Label = null, SleepMax = 1800 } }, wireless);
        }
        R6(IPort port) { _port = port; }

        /// <summary>Report: [3] target (2 = mouse), [4] length, [5] page, [6] command, [7..] payload; reply [1] is the status.</summary>
        byte[] Do(byte len, byte page, byte cmd, params byte[] payload)
        {
            var q = new byte[65]; q[3] = 2; q[4] = len; q[5] = page; q[6] = cmd; Array.Copy(payload, 0, q, 7, payload.Length);
            int status = 0;
            for (int n = 0; n < 2; n++)
            {
                _port.SetFeature(q);
                for (int i = 0; i < 6; i++)
                {
                    Thread.Sleep(30);
                    var r = _port.GetFeature(0); status = r[1];
                    if (status == 0xA1 && r[5] == page && r[6] == cmd) return r;
                    if (status != 0xA1 && status != 0xA0) break;
                }
            }
            if (status == 0xA0) throw new MouseAsleepException();
            throw new MouseException("Unexpected answer from the mouse (0x" + status.ToString("X2") + ").");
        }

        public override MouseState Read()
        {
            var s = new MouseState { Caps = Caps }; var o = s.Options;
            var b = Do(2, 0, 0x03 | Rd); s.Battery = Math.Min(100, (int)b[8]);
            byte p = Do(1, 0, 0x05 | Rd)[7]; o[8] = p;
            Func<byte, byte> one = cmd => Do(2, 1, (byte)(cmd | Rd), p)[8];

            byte rate = one(0x00); int ri = Array.IndexOf(RateCodes, rate == 0x10 ? (byte)1 : rate);
            if (p < 1 || p > 3 || ri < 0) throw new MouseException("Unexpected answer from the mouse. Nothing was changed.");
            s.Rate = MouseState.Rates[ri];
            o[53] = one(0x04); if (one(0x0A) != 0) o[12] = 4; o[63] = one(0x09);
            byte lift = one(0x08); int li = Array.IndexOf(LiftCodes, lift == 7 ? (byte)0x87 : lift); o[52] = (byte)(li < 0 ? 255 : li);
            o[10] = Do(2, 0, 0x08 | Rd, p)[8];
            var z = Do(3, 0, 0x07 | Rd, p); int sleep = z[8] << 8 | z[9]; MouseState.U16(o, 44, sleep == 0xFFFF ? 0 : sleep);

            var d = Do(0x0A, 1, 0x01 | Rd, p, 6); int count = d[8], active = one(0x02);
            if (count < 1 || count > 6 || active < 1 || active > count) throw new MouseException("Unexpected DPI table on the mouse. Nothing was changed.");
            s.Dpi[3] = (byte)count; s.Dpi[2] = (byte)(active - 1);
            for (int i = 0; i < 6; i++)
            {
                if (i < count)
                {
                    int x = d[9 + 4 * i] << 8 | d[10 + 4 * i], y = d[11 + 4 * i] << 8 | d[12 + 4 * i];
                    if (x != y || x < 50 || x > 42000) s.DpiLocked = true;   // separate X/Y values: would be lost on writing
                    MouseState.U16(s.Dpi, 8 + 2 * i, x); MouseState.U16(s.Dpi, 24 + 2 * i, y);
                }
                Array.Copy(Xenta.StageColors, i * 3, s.Dpi, 40 + i * 3, 3);
            }
            return s;
        }

        public override void Push(MouseState now, MouseState want)
        {
            byte p = (byte)want.Profile;
            Action<byte, int, int> one = (cmd, a, b) => { if (a != b) Do(2, 1, cmd, p, (byte)b); };
            one(0x00, RateCodes[Array.IndexOf(MouseState.Rates, now.Rate)], RateCodes[Array.IndexOf(MouseState.Rates, want.Rate)]);
            one(0x04, now.Options[53], want.Options[53]); one(0x09, now.Options[63], want.Options[63]); one(0x0A, now.RippleControl ? 1 : 0, want.RippleControl ? 1 : 0);
            if (now.LiftOff != want.LiftOff && want.LiftOff < LiftCodes.Length) Do(2, 1, 0x08, p, LiftCodes[want.LiftOff]);
            if (now.Debounce != want.Debounce) Do(2, 0, 0x08, p, (byte)want.Debounce);
            if (now.Sleep24 != want.Sleep24)
            {
                int v = want.Sleep24; if (v == 0) v = 0xFFFF; else if (v < 15) throw new MouseException("The shortest sleep time on this mouse is 15 seconds. 0 means never.");
                Do(3, 0, 0x07, p, (byte)(v >> 8), (byte)v);
            }
            if (now.DpiLocked) return;
            if (now.StageCount != want.StageCount || Enumerable.Range(0, want.StageCount).Any(i => now.GetDpi(i) != want.GetDpi(i)))
            {
                int n = want.StageCount;
                var t = new List<byte> { p, (byte)n };
                for (int i = 0; i < n; i++) { byte hi = (byte)(want.GetDpi(i) >> 8), lo = (byte)want.GetDpi(i); t.AddRange(new[] { hi, lo, hi, lo }); }
                Do((byte)(4 * n + 2), 1, 0x01, t.ToArray());
                Do(2, 1, 0x02, p, (byte)(want.CurrentStage + 1));   // the mouse may drop back to stage 1
            }
            else one(0x02, now.CurrentStage + 1, want.CurrentStage + 1);
        }
    }
}
