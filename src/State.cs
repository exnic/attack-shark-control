using System;
using System.Linq;

namespace X3Pro
{
    /// <summary>What one mouse model can do; the window shows only that.</summary>
    public class Caps
    {
        public string Key, Name;
        public int MinDpi = 50, MaxDpi = 26000, MaxStages = 6, MaxRate = 8000;
        /// <summary>PAW3311 mice store a sensor code instead of the DPI, with coarser steps higher up.</summary>
        public bool SensorTable;
        public int DebounceMin = 1, DebounceMax = 10, DebounceStep = 1;
        public string[] Lift = { "1 mm", "2 mm" };
        public bool Motion, Buttons = true, NativeMedia, StageColors = true;
        public string SleepLabel = "On the 2.4G receiver", Sleep2Label = "On Bluetooth";
        public int SleepMin = 0, SleepMax = 65535, SleepStep = 1, Sleep2Min = 0, Sleep2Max = 65535, Sleep2Step = 1;
        /// <summary>Models that look the same over USB, so the user had to pick this one.</summary>
        public bool Picked;

        public static readonly Caps X3Pro = new Caps { Key = "1660", Name = "X3 Pro" };

        public int StepAt(int dpi) { return !SensorTable ? 50 : dpi > 20000 ? 200 : dpi > 10000 ? 100 : MinDpi; }
        public int Snap(double dpi)
        {
            int v = Math.Max(MinDpi, Math.Min(MaxDpi, (int)Math.Round(dpi))), step = StepAt(v);
            return Math.Max(MinDpi, Math.Min(MaxDpi, (int)Math.Round(v / (double)step) * step));
        }
    }

    /// <summary>
    /// Settings in the byte layout of the X3 Pro (replies D3, D4, D0). On that family the blocks are exactly what the
    /// mouse returned, so unknown bytes survive. The other protocols translate to and from the same layout
    /// and keep their own untouched reports in Native.
    /// </summary>
    public class MouseState
    {
        public Caps Caps = Caps.X3Pro;
        public byte[] Options = new byte[64], Dpi = new byte[64], Buttons = new byte[64];
        public byte[][] Native;
        public int Battery = -1;
        /// <summary>The DPI values on the mouse are not understood: show nothing, change nothing.</summary>
        public bool DpiLocked;

        public MouseState Clone()
        {
            var s = (MouseState)MemberwiseClone();
            s.Options = (byte[])Options.Clone(); s.Dpi = (byte[])Dpi.Clone(); s.Buttons = (byte[])Buttons.Clone();
            return s;
        }

        static readonly int[] RateCodes = { 8, 4, 2, 1, 132, 130, 129 };
        public static readonly int[] Rates = { 125, 250, 500, 1000, 2000, 4000, 8000 };

        public int Profile { get { return Options[8]; } }
        public int Rate
        {
            get { int i = Array.IndexOf(RateCodes, (int)Options[9]); return i < 0 ? 0 : Rates[i]; }
            set { int i = Array.IndexOf(Rates, value); if (i < 0 || value > Caps.MaxRate) throw new ArgumentException("rate"); Options[9] = (byte)RateCodes[i]; }
        }
        public int Debounce { get { return Options[10]; } set { Range(value, Caps.DebounceMin, Caps.DebounceMax, Caps.DebounceStep); Options[10] = (byte)value; } }
        public bool RippleControl { get { return (Options[12] & 4) != 0; } set { Options[12] = (byte)(value ? Options[12] | 4 : Options[12] & ~4); } }
        public int SleepBt { get { return U16(Options, 40); } set { Range(value, Caps.Sleep2Min, Caps.Sleep2Max, Caps.Sleep2Step); U16(Options, 40, value); } }
        public int Sleep24 { get { return U16(Options, 44); } set { Range(value, Caps.SleepMin, Caps.SleepMax, Caps.SleepStep); U16(Options, 44, value); } }
        /// <summary>Index into Caps.Lift; anything else is a value this app does not know and keeps.</summary>
        public int LiftOff { get { return Options[52]; } set { Range(value, 0, Caps.Lift.Length - 1, 1); Options[52] = (byte)value; } }
        public bool AngleSnap { get { return Options[53] == 1; } set { Options[53] = (byte)(value ? 1 : 0); } }
        /// <summary>Only for models with Caps.Motion; the X3 Pro family does not have this byte.</summary>
        public bool MotionSync { get { return Options[63] == 1; } set { if (!Caps.Motion) throw new ArgumentException("motion"); Options[63] = (byte)(value ? 1 : 0); } }

        public int StageCount { get { return Dpi[3]; } set { Range(value, 1, Caps.MaxStages, 1); Dpi[3] = (byte)value; } }
        public int CurrentStage { get { return Dpi[2]; } set { Range(value, 0, StageCount - 1, 1); Dpi[2] = (byte)value; } }
        public int GetDpi(int i) { return U16(Dpi, 8 + i * 2); }
        public void SetDpi(int i, int v)
        {
            Range(v, Caps.MinDpi, Caps.MaxDpi, 1);
            if (v % Caps.StepAt(v) != 0) throw new ArgumentException("dpi");
            U16(Dpi, 8 + i * 2, v); U16(Dpi, 24 + i * 2, v);
        }
        public byte[] GetColor(int i) { return new[] { Dpi[40 + i * 3], Dpi[41 + i * 3], Dpi[42 + i * 3] }; }

        public byte[] GetButton(int i) { return Buttons.Skip(i * 4).Take(4).ToArray(); }
        public void SetButton(int i, byte[] code) { Array.Copy(code, 0, Buttons, i * 4, 4); }

        static bool Tail(byte[] a, byte[] b) { return a.Skip(8).SequenceEqual(b.Skip(8)); }
        public bool SameOptions(MouseState o) { return Tail(Options, o.Options); }
        /// <summary>Compares only the stages in use; what is stored in the others does not matter.</summary>
        public bool SameDpi(MouseState o) { return Dpi[2] == o.Dpi[2] && Dpi[3] == o.Dpi[3] && Enumerable.Range(0, StageCount).All(i => GetDpi(i) == o.GetDpi(i) && GetColor(i).SequenceEqual(o.GetColor(i))); }
        public bool SameButtons(MouseState o) { return Buttons.SequenceEqual(o.Buttons); }

        static void Range(int v, int lo, int hi, int step) { if (v < lo || v > hi || v % step != 0) throw new ArgumentOutOfRangeException("value", v + " (" + lo + "-" + hi + ")"); }
        public static int U16(byte[] b, int o) { return b[o] | b[o + 1] << 8; }
        public static void U16(byte[] b, int o, int v) { b[o] = (byte)v; b[o + 1] = (byte)(v >> 8); }
    }
}
