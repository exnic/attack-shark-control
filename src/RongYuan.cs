using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace X3Pro
{
    /// <summary>
    /// Mice with vendor id 3151 (X3 Pro, R2, R3, X1). They share the transport, the receiver and the identify command, but
    /// two chip generations use different command numbers. Models, layouts and receivers come from the official driver.
    /// </summary>
    public class RongYuan : Protocol
    {
        public const int Vid = 0x3151;
        static readonly int[] Cables = { 0x402A, 0x4026, 0x5032, 0x503A, 0x5043 };
        static readonly int[] Receivers = { 0x402D, 0x4011, 0x4014, 0x4017, 0x4021, 0x4027, 0x4038, 0x5006, 0x5007, 0x5008, 0x5020, 0x5026, 0x502B, 0x5031,
            0x5037, 0x5038, 0x503D, 0x503F, 0x5040, 0x5045, 0x504B, 0x504E, 0x5050, 0x5055 };

        class Model { public Caps Caps; public bool New; public int DpiSlot; }
        static Model M(int id, string name, int maxDpi, int maxRate, bool isNew)
        {
            return new Model { Caps = new Caps { Key = id.ToString(), Name = name, MaxDpi = maxDpi, MaxRate = maxRate, Motion = isNew }, New = isNew, DpiSlot = 5 };
        }
        static readonly Dictionary<int, Model> Models = new Dictionary<int, Model>
        {
            { 1660, new Model { Caps = Caps.X3Pro, DpiSlot = 6 } },
            { 1643, M(1643, "R3", 26000, 8000, false) },
            { 1893, M(1893, "R2", 42000, 8000, false) }, { 3009, M(3009, "R2", 42000, 8000, false) },
            { 2249, M(2249, "X1", 40000, 1000, false) },
            { 3015, M(3015, "X3 Pro", 26000, 8000, true) },
            { 3016, M(3016, "R2", 42000, 8000, true) },
            { 3309, M(3309, "R3", 30000, 8000, true) }, { 3310, M(3310, "R3", 30000, 8000, true) },
        };

        readonly IPort _port; readonly bool _wireless; readonly Model _model;
        int _battery = -1;

        public static IEnumerable<Candidate> Find()
        {
            return HidDevice.Enumerate(Vid).Where(x => x.UsagePage == 0xFFFF && x.Usage == 2 && x.FeatureLen == 65 && (Cables.Contains(x.Pid) || Receivers.Contains(x.Pid)))
                .Select(x => { bool w = Receivers.Contains(x.Pid); return new Candidate { Wireless = w, Open = () => Open(HidDevice.Open(x), w) }; });
        }

        public static Mouse Open(IPort port, bool wireless)
        {
            try { return new Mouse(port, new RongYuan(port, wireless), wireless); }
            catch { port.Dispose(); throw; }
        }

        RongYuan(IPort port, bool wireless)
        {
            _port = port; _wireless = wireless;
            int id = BitConverter.ToInt32(Query(0x8F), 1);
            if (!Models.TryGetValue(id, out _model)) throw new MouseException("This device isn't supported yet (ID " + id + "). Nothing was changed on it.");
            Caps = _model.Caps;
        }

        /// <summary>With checksum, byte 7 becomes 255 - sum(bytes 0..6).</summary>
        void Raw(bool checksum, params byte[] payload)
        {
            var b = new byte[65]; Array.Copy(payload, 0, b, 1, payload.Length);
            if (checksum) b[8] = (byte)(255 - b.Skip(1).Take(7).Sum(x => x));
            _port.SetFeature(b);
        }
        byte[] Reply() { return _port.GetFeature(0).Skip(1).ToArray(); }

        void Send(byte[] payload)
        {
            if (_wireless)
            {
                Raw(false, 0xF6, 0x0D); Thread.Sleep(5);   // route to the mouse
                Raw(false, 0xFE, 0x40); Thread.Sleep(5);   // 64-byte message
            }
            Raw(true, payload);
        }

        byte[] Query(byte cmd, params byte[] args)
        {
            var p = new byte[64]; p[0] = cmd; Array.Copy(args, 0, p, 1, args.Length);
            for (int attempt = 0; attempt < 3; attempt++)
            {
                Send(p);
                byte[] r;
                if (!_wireless) { Thread.Sleep(20); r = Reply(); }
                else
                {
                    bool ready = false;
                    for (int i = 0; i < 50 && !ready; i++)
                    {
                        Thread.Sleep(5);
                        Raw(false, 0xF7); Thread.Sleep(2);     // receiver status
                        var s = Reply();
                        ready = s[0] == 1;
                        if (s[2] > 0 && s[2] <= 100) _battery = s[2];
                    }
                    if (!ready) continue;
                    Raw(false, 0xFC); Thread.Sleep(5);         // fetch the reply
                    r = Reply();
                }
                // The button table comes back without echoing the command byte.
                if (cmd == 0xD0 || cmd == 0x81 ? r.Any(x => x != 0) && r[0] < 0x80 : r[0] == cmd) return r;
            }
            throw new MouseAsleepException();
        }

        // The DPI button sits on a different slot on some models; the window always uses the X3 Pro's slot 6.
        void SwapDpiSlot(byte[] b)
        {
            for (int i = 0; _model.DpiSlot != 6 && i < 4; i++) { var t = b[24 + i]; b[24 + i] = b[_model.DpiSlot * 4 + i]; b[_model.DpiSlot * 4 + i] = t; }
        }
        int NativeSlot(int i) { return i == 6 ? _model.DpiSlot : i == _model.DpiSlot ? 6 : i; }

        public override MouseState Read()
        {
            var s = new MouseState { Caps = Caps };
            byte[] all = null;
            if (_model.New)
            {
                all = Query(0x9F); var o = s.Options;
                o[8] = all[8]; o[9] = all[15]; o[10] = all[9];
                o[44] = all[11]; o[45] = all[12]; o[40] = all[13]; o[41] = all[14];
                o[52] = all[16]; o[53] = all[17]; o[12] = (byte)(all[18] == 1 ? 4 : 0); o[63] = all[19];
                s.Native = new[] { all };
            }
            else s.Options = Query(0xD3);
            s.Dpi = Query((byte)(_model.New ? 0x90 : 0xD4), s.Options[8]);
            s.Buttons = _model.New ? Query(0x81, s.Options[8], 1) : Query(0xD0, s.Options[8]);
            SwapDpiSlot(s.Buttons);
            s.Battery = _battery;
            if (s.StageCount < 1 || s.StageCount > 8 || s.CurrentStage >= 8 || s.Rate == 0) throw new MouseException("Unexpected answer from the mouse. Nothing was changed.");
            return s;
        }

        static byte[] Block(byte cmd, byte[] reply) { var p = (byte[])reply.Clone(); Array.Clear(p, 0, 8); p[0] = cmd; return p; }
        void Write(byte[] p) { Send(p); Thread.Sleep(150); }

        public override void Push(MouseState now, MouseState want)
        {
            byte profile = (byte)want.Profile;
            if (!now.SameOptions(want))
            {
                if (!_model.New) Write(Block(0x53, want.Options));
                else
                {
                    var p = Block(0x1F, now.Native[0]); var o = want.Options;
                    p[15] = o[9]; p[9] = o[10]; p[11] = o[44]; p[12] = o[45]; p[13] = o[40]; p[14] = o[41];
                    p[16] = o[52]; p[17] = o[53]; p[18] = (byte)(want.RippleControl ? 1 : 0); p[19] = o[63];
                    Write(p);
                }
            }
            if (!now.SameDpi(want))
            {
                var p = Block((byte)(_model.New ? 0x10 : 0x54), want.Dpi);
                p[1] = profile; p[2] = want.Dpi[2]; p[3] = want.Dpi[3];
                Write(p);
            }
            for (int i = 0; i < 16; i++)
            {
                var code = want.GetButton(i);
                if (now.GetButton(i).SequenceEqual(code)) continue;
                var p = new byte[64];
                if (_model.New) { p[0] = 0x00; p[1] = (byte)NativeSlot(i); }
                else { p[0] = 0x50; p[1] = profile; p[2] = (byte)NativeSlot(i); }
                Array.Copy(code, 0, p, 8, 4);
                Write(p);
            }
        }
    }
}
