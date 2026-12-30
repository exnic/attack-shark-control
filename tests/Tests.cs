using System; using System.Collections.Generic; using System.IO; using System.Linq; using X3Pro;
class Rong : IPort {   // simulated 3151 mouse; "New" = ry66 opcodes
  public int Id; public bool New, Dongle; public byte[] Opt, Dpi, Btn; public List<string> Writes = new List<string>(); byte[] reply = new byte[64], pending; bool armed;
  public static byte[] H(string s) { return s.Trim().Split(' ','-').Select(x => Convert.ToByte(x, 16)).ToArray(); }
  public void SetFeature(byte[] r) {
    if (r.Length != 65 || r[0] != 0) throw new Exception("size"); var p = r.Skip(1).ToArray();
    if (Dongle && !armed) { switch (p[0]) { case 0xF6: return; case 0xFE: armed = true; return; case 0xF7: reply = new byte[64]; reply[0] = 1; reply[2] = 66; return; case 0xFC: reply = pending; return; default: throw new Exception("raw to dongle " + p[0].ToString("X2")); } }
    armed = false; if (p[7] != (byte)(255 - p.Take(7).Sum(x => x))) throw new Exception("checksum");
    var o = Handle(p); if (Dongle) pending = o; else reply = o; }
  byte[] Handle(byte[] p) {
    if (p[0] == 0x8F) { var a = new byte[64]; a[0] = 0x8F; BitConverter.GetBytes(Id).CopyTo(a, 1); return a; }
    if (p[0] == (New ? 0x9F : 0xD3)) return Opt; if (p[0] == (New ? 0x90 : 0xD4)) return Dpi; if (p[0] == (New ? 0x81 : 0xD0)) return Btn;
    Writes.Add(BitConverter.ToString(p).Replace("-", " "));
    if (p[0] == (New ? 0x1F : 0x53)) { var n = (byte[])p.Clone(); n[0] = Opt[0]; Array.Copy(Opt, 1, n, 1, 7); if (New) Array.Copy(Opt, 28, n, 28, 36); Opt = n; }
    else if (p[0] == (New ? 0x10 : 0x54)) { var n = (byte[])p.Clone(); n[0] = Dpi[0]; n[1] = 0; n[7] = Dpi[7]; Dpi = n; }
    else if (p[0] == (New ? 0x00 : 0x50)) Array.Copy(p, 8, Btn, 4 * p[New ? 1 : 2], 4);
    else throw new Exception("DANGEROUS opcode " + p[0].ToString("X2")); return new byte[64]; }
  public byte[] GetFeature(byte id) { return new byte[] { 0 }.Concat(reply).ToArray(); }
  public void Dispose() { } }
class Xen : IPort {   // simulated 1D57 mouse
  public Dictionary<int, byte[]> R = new Dictionary<int, byte[]>(); public List<string> Writes = new List<string>(); public bool X11, Mute; public int Stall; int granted = -1, sets;
  static bool Sum(byte[] r, int last) { int s = 0; for (int i = 3; i <= last; i++) s += r[i]; return (s >> 8) == r[last + 1] && (byte)s == r[last + 2]; }
  public void SetFeature(byte[] r) {
    if (Stall > 0 && ++sets % 3 == 0) { Stall--; throw new System.ComponentModel.Win32Exception(31); }
    if (r[0] == 0xA0) { var len = new Dictionary<int,int> { {4,0x38},{5,0x0F},{6,9},{8,0x3B},{0x0C,0x0A} }; granted = !Mute && len.ContainsKey(r[1]) && len[r[1]] == r[2] ? r[1] : -1; return; }
    Writes.Add(BitConverter.ToString(r).Replace("-", " "));
    if (r[2] != 1) throw new Exception("profile");
    if (r[0] == 4) { if (r[1] != 0x38 || !Sum(r, 49)) throw new Exception("bad 04"); } else if (r[0] == 5) { if (r[1] != 0x0F || !Sum(r, 10)) throw new Exception("bad 05"); }
    else if (r[0] == 6) { if ((r[3] ^ r[4]) != 255) throw new Exception("bad 06"); } else if (r[0] == 8) { if (r[1] != 0x3B || !Sum(r, 56)) throw new Exception("bad 08"); } else throw new Exception("DANGEROUS report " + r[0]);
    var n = (byte[])r.Clone();
    if (r[0] == 8 && X11) { int[] to = { 0,1,2,3,-1,7,4,5,8,9,10,11,12,13,14,15,17,16 }; for (int i = 0; i < 18; i++) if (to[i] >= 0) Array.Copy(r, 3+3*i, n, 3+3*to[i], 3); n[21] = 0x3C; n[22] = n[23] = 0; int s = 0; for (int i = 3; i <= 56; i++) s += n[i]; n[57] = (byte)(s >> 8); n[58] = (byte)s; }
    R[r[0]] = n; }
  public byte[] GetFeature(byte id) { var o = new byte[262]; o[0] = id; if (id == 0xA0) { o[1] = (byte)(granted >= 0 ? 1 : 0); return o; } if (granted != id) { o[1] = 0x77; return o; } granted = -1; R[id].CopyTo(o, 0); return o; }
  public void Dispose() { } }
class Six : IPort {   // simulated R6
  public Dictionary<string, byte[]> V = new Dictionary<string, byte[]>(); public List<string> Writes = new List<string>(); byte[] rep = new byte[65]; public bool Asleep;
  public void SetFeature(byte[] r) { rep = new byte[65]; Array.Copy(r, 3, rep, 3, 4); rep[1] = (byte)(Asleep ? 0xA0 : 0xA1); if (Asleep) return; string k = r[5] + "/" + (r[6] & 0x7F); if (!V.ContainsKey(k)) throw new Exception("DANGEROUS cmd " + k);
    if (r[6] >= 0x80) V[k].CopyTo(rep, 7); else { Writes.Add(k); if (k != "0/5" && r[7] != 2) throw new Exception("profile"); V[k] = r.Skip(7).Take(26).ToArray(); if (k == "1/1") V["1/2"] = new byte[] { 2, 1 }; } }
  public byte[] GetFeature(byte id) { return rep; }
  public void Dispose() { } }
static class T {
  static int fail; static void Eq(string n, object a, object b) { bool ok = Equals(a, b); if (!ok) fail++; Console.WriteLine((ok ? "PASS " : "FAIL ") + n + (ok ? "" : ": got '" + a + "' want '" + b + "'")); }
  static string Err(Action a) { try { a(); return "none"; } catch (Exception e) { return e.GetType().Name; } }
  const string O = "D3-00-00-00-00-00-00-2C-00-84-01-00-00-00-0C-FF-01-00-00-00-00-00-00-00-03-03-04-07-00-00-00-00-00-00-00-00-00-00-00-00-14-00-00-00-14-00-00-00-00-00-64-64-00-00-00-00-00-00-00-00-00-00-00-00";
  const string D = "D4-00-02-06-00-00-00-2B-20-03-40-06-8C-0A-F8-11-0E-1F-90-65-00-00-00-00-20-03-40-06-8C-0A-F8-11-0E-1F-90-65-00-00-00-00-FF-00-00-00-FF-00-00-00-FF-00-FF-FF-FF-FF-00-FF-00-FF-FF-00-FF-FF-FF-FF";
  static string B(int dpi) { return "01-00-F0-00-01-00-F1-00-01-00-F2-00-01-00-F4-00-01-00-F3-00-" + (dpi == 6 ? "0A-05-00-00-14-00-00-00" : "14-00-00-00-0A-05-00-00") + string.Concat(Enumerable.Repeat("-00", 20)) + "-01-00-F9-01-01-00-F9-FF-01-00-F5-01-01-00-F5-FF"; }
  static void Common(string n, Mouse m, List<string> w, int dpiSlotNative, Func<int, byte[]> native, int dpi) {
    var s = m.Read(); Eq(n + " stages", s.StageCount, 6); m.Write(s.Clone()); Eq(n + " unchanged state writes nothing", w.Count, 0);
    Eq(n + " dpi button found", s.GetButton(6)[0], (byte)20);
    var e = s.Clone(); e.SetButton(6, new byte[] { 0, 0, 14, 0 }); e.SetDpi(1, dpi); e.Debounce = 3; e.AngleSnap = true; e.Rate = 1000; e.LiftOff = 1; if (e.Caps.Motion) e.MotionSync = true;
    var g = m.Write(e); Eq(n + " verified", g.GetDpi(1) + "," + g.Debounce + "," + g.AngleSnap + "," + g.Rate + "," + g.LiftOff + "," + (g.Caps.Motion && g.MotionSync), dpi + ",3,True,1000,1," + g.Caps.Motion);
    Eq(n + " native dpi slot", string.Join(",", native(dpiSlotNative)), "0,0,14,0"); Eq(n + " writes", w.Count, 3); }
  static byte[] Fit(string hex, int last) { var b = Rong.H(hex); int s = 0; for (int i = 3; i <= last; i++) s += b[i]; b[last + 1] = (byte)(s >> 8); b[last + 2] = (byte)s; return b; }
  static Xen X(string dpi, string keys, bool x11) { var x = new Xen { X11 = x11 }; x.R[0x0C] = Rong.H("0c 0a 01 01 fe 01 fe 00 00 00"); x.R[4] = Rong.H(dpi); x.R[5] = Fit("05 0f 01 50 03 a8 00 ff 00 01 04 00 00", 10); x.R[6] = Rong.H("06 09 01 01 fe 00 00 00 00"); if (keys != null) x.R[8] = Fit(keys, 56); return x; }
  const string x6 = "04 38 01 00 00 3f 00 01 0f 17 1f 3f 6f 07 00 00 00 00 00 00 00 02 00 00 02 ff 00 00 00 ff 00 00 00 ff ff ff 00 00 ff ff ff 00 ff ff 40 00 ff ff ff 01 0e 72";
  static int Main(string[] a) { string part = a[0];
    if (part == "old") {
    // --- X3 Pro over the receiver and by cable
    foreach (bool dongle in new[] { true, false }) { var r = new Rong { Id = 1660, Dongle = dongle, Opt = Rong.H(O), Dpi = Rong.H(D), Btn = Rong.H(B(6)) }; var m = RongYuan.Open(r, dongle); Common("1660" + (dongle ? " 2.4G" : " cable"), m, r.Writes, 6, i => r.Btn.Skip(4 * i).Take(4).ToArray(), 1800); if (dongle) Eq("battery", m.Read().Battery, 66);
      Eq("1660 opcodes", string.Join(",", r.Writes.Select(w => w.Substring(0, 2))), "53,54,50"); Eq("1660 options bytes", r.Writes[0], "53 00 00 00 00 00 00 AC 00 01 03 00 00 00 0C FF 01 00 00 00 00 00 00 00 03 03 04 07 00 00 00 00 00 00 00 00 00 00 00 00 14 00 00 00 14 00 00 00 00 00 64 64 01 01 00 00 00 00 00 00 00 00 00 00"); }
    foreach (int id in new[] { 1643, 1893, 3009 }) { var r = new Rong { Id = id, Dongle = true, Opt = Rong.H(O), Dpi = Rong.H(D), Btn = Rong.H(B(5)) }; Common(id.ToString(), RongYuan.Open(r, true), r.Writes, 5, i => r.Btn.Skip(4 * i).Take(4).ToArray(), id == 1643 ? 26000 : 42000); }
    }
    if (part == "new") {
    foreach (int id in new[] { 3015, 3016, 3309, 3310 }) { var o = new byte[64]; Rong.H("9f 00 00 00 00 00 00 60 00 01 0a 78 00 3c 00 84 00 00 01 00 01 01 01 84 82 81 01 01").CopyTo(o, 0); o[40] = 0x5A;
      var d = Rong.H(D); d[0] = 0x90; var r = new Rong { Id = id, New = true, Dongle = true, Opt = o, Dpi = d, Btn = Rong.H(B(5)) }; var m = RongYuan.Open(r, true); var s = m.Read(); Eq(id + " sleep/ripple", s.Sleep24 + "," + s.SleepBt + "," + s.RippleControl, "120,60,True"); Common(id.ToString(), m, r.Writes, 5, i => r.Btn.Skip(4 * i).Take(4).ToArray(), 26000); Eq(id + " opcodes", string.Join(",", r.Writes.Select(w => w.Substring(0, 2))), "1F,10,00"); Eq(id + " rate list and scroll time kept", r.Opt[10] + "," + r.Opt[23] + "," + r.Opt[40], "10,132,90"); }
    Eq("unknown 3151 id refused", Err(() => RongYuan.Open(new Rong { Id = 2726, Opt = Rong.H(O), Dpi = Rong.H(D), Btn = Rong.H(B(5)) }, false)), "MouseException");
    }
    if (part == "xenta") {
    // --- sensor codes against the published table and captured packets
    // SHA-256 of the 220 codes published in HarukaYamamoto0/attack-shark-x11-driver
    Eq("sensor table", BitConverter.ToString(System.Security.Cryptography.SHA256.Create().ComputeHash(Xenta.SensorCodes)).Replace("-", "").ToLower(), "7c985cfa7e9308c68a5a86c7b2d7c1c74f54ab64f074c9ae7bf5bb8cba767b7e");
    Func<int, string> en = v => string.Join(",", Xenta.Encode(v, true)); Eq("codes", en(100) + " " + en(10000) + " " + en(10100) + " " + en(18000) + " " + en(22000) + " " + en(800) + " " + en(5000), "2,0,0 235,0,0 118,1,0 211,0,1 129,1,1 18,0,0 117,0,0");
    // --- X6 (packet captured from hardware), X3, G3, X11 (vendor default), R1 (reference packet)
    foreach (var id in new[] { 0x85, 0x4D, 0xB1 }) { var x = X(x6, null, false); x.Stall = 2; var m = Xenta.Open(x, true, 0xFA60, id, 70, null); var s = m.Read(); string n = m.Caps.Name;
      Eq(n + " read", string.Join(",", Enumerable.Range(0, 6).Select(s.GetDpi)) + "|" + s.CurrentStage + "|" + s.Rate + "|" + s.Debounce + "|" + s.Sleep24 + "|" + s.SleepBt + "|" + s.MotionSync, "800,1200,1600,3200,5600,26000|1|1000|8|30|600|True"); m.Write(s.Clone()); Eq(n + " no-op", x.Writes.Count, 0);
      var e = s.Clone(); e.SetDpi(0, 12850); e.AngleSnap = true; e.RippleControl = true; e.Rate = 500; e.Sleep24 = 300; e.SleepBt = 1800; e.Debounce = 12; e.StageCount = 5; if (e.Caps.Lift.Length > 0) e.LiftOff = 1; m.Write(e); var g = m.Read();
      Eq(n + " write", g.GetDpi(0) + "," + g.StageCount + "," + g.Rate + "," + g.Sleep24 + "," + g.SleepBt + "," + g.Debounce + "," + g.AngleSnap + g.RippleControl, "12850,5,500,300,1800,12,TrueTrue"); Eq(n + " 04", x.Writes[0].Substring(0, 23), n == "X3" ? "04 38 01 01 01 1F 01 01" : n == "X6" ? "04 38 01 01 01 1F 01 01" : "04 38 01 00 01 1F 01 01"); Eq(n + " 05 light kept", x.Writes[1].Substring(0, 32), "05 0F 01 50 13 E8 00 FF 00 0A 06"); }
    }
    if (part == "xenta2") {
    string x11 = "04 38 01 00 01 3f 20 20 12 25 38 4b 75 81 00 00 00 00 00 00 00 01 00 00 02 ff 00 00 00 ff 00 00 00 ff ff ff 00 00 ff ff ff 00 ff ff 40 00 ff ff ff 02 0f 68";
    string k11 = "08 3b 01 02 00 00 03 00 00 04 00 00 01 00 00 06 00 00 05 00 00 3c 00 00 0d 00 00 01 00 00 01 00 00 01 00 00 01 00 00 01 00 00 01 00 00 01 00 00 01 00 00 0a 00 00 09 00 00 00 00";
    { var x = X(x11, k11, true); var m = Xenta.Open(x, false, 0xFA55, -1, -1, null); var s = m.Read(); Eq("X11 dpi", string.Join(",", Enumerable.Range(0, 6).Select(s.GetDpi)), "800,1600,2400,3200,5000,22000"); Eq("X11 buttons", string.Join(" ", new[] { 0, 1, 2, 3, 4, 6 }.Select(i => ButtonAction.FromCode(s.GetButton(i)).Name)), "Left click Right click Middle click Forward Back Next DPI stage");
      var e = s.Clone(); e.SetButton(3, new byte[] { 0, 104, 0, 0 }); e.SetButton(6, ButtonAction.Combo(new[] { 224, 225 }, 6).Code); m.Write(e); Eq("X11 table sent", x.Writes[0], "08 3B 01 02 00 00 03 00 00 04 00 00 01 00 00 01 00 00 11 03 06 1B 00 00 05 00 00 01 00 00 01 00 00 01 00 00 01 00 00 01 00 00 01 00 00 01 00 00 01 00 00 09 00 00 0A 00 00 00 60"); 
      e = m.Read(); e.SetDpi(5, 9000); e.SetDpi(0, 15000); m.Write(e); Eq("X11 flags follow", x.R[4][6] + "," + x.R[4][7] + "," + m.Read().GetDpi(0), "1,1,15000"); Eq("X11 odd dpi refused", Err(() => e.SetDpi(0, 10050)), "ArgumentException"); Eq("X11 rate limit", Err(() => e.Rate = 8000), "ArgumentException"); }
    { var x = X(x6, "08 3b 01 02 00 00 03 00 00 04 00 00 05 00 00 06 00 00 0d 00 00 3c 00 00 01 00 00 01 00 00 01 00 00 01 00 00 01 00 00 01 00 00 01 00 00 01 00 00 01 00 00 0a 00 00 09 00 00 00 00", false); var m = Xenta.Open(x, true, 0xFA60, 0x0E, 88, null); var e = m.Read(); Eq("G3 sides", ButtonAction.FromCode(e.GetButton(3)).Name + "/" + ButtonAction.FromCode(e.GetButton(4)).Name, "Forward/Back"); e.SetButton(4, new byte[] { 0, 106, 0, 0 }); m.Write(e); Eq("G3 rear only", x.R[8][12] + "," + x.R[8][15] + "," + x.R[8][21], "26,6,60"); }
    string r1 = "04 38 01 00 00 3f 20 20 3d 59 6e 73 91 d3 00 00 00 00 00 00 00 00 00 00 04 ff 00 00 00 ff 00 00 00 ff ff ff 00 00 ff ff ff 00 ff ff 40 00 ff ff ff 02 10 93";
    Eq("shared id asks", Err(() => Xenta.Open(X(r1, null, false), true, 0xFA60, 0x10, 90, null)), "PickModelException"); Eq("cable without id asks", Err(() => Xenta.Open(X(r1, null, false), false, 0xFA61, -1, -1, null)), "PickModelException");
    { var s = Xenta.Open(X(r1, null, false), true, 0xFA60, 0x10, 90, "R1").Read(); Eq("R1 dpi", string.Join(",", Enumerable.Range(0, 6).Select(s.GetDpi)), "2600,3800,4700,4900,6200,18000"); }
    Eq("R1 picked as X3 caught", Err(() => Xenta.Open(X(r1, null, false), true, 0xFA60, 0x10, 90, "X3").Read()), "PickModelException"); Eq("X6 picked as R1 caught", Err(() => Xenta.Open(X(x6, null, false), true, 0xFA60, 0x10, 90, "R1").Read()), "PickModelException");
    Eq("no answer = asleep", Err(() => Xenta.Open(X(x6, null, false), true, 0xFA60, -1, -1, null)), "MouseAsleepException"); Eq("unknown model refused", Err(() => Xenta.Open(X(x6, null, false), true, 0xFA60, 0x4F, -1, null)), "MouseException");
    { var x = X(x6, null, false); x.Mute = true; Eq("no readback = no writes", Err(() => { var m = Xenta.Open(x, true, 0xFA60, 0x85, 1, null); m.Write(new MouseState { Caps = m.Caps }); }) + x.Writes.Count, "MouseException0"); x = X(x6, null, false); x.R[4][20] ^= 1; Eq("bad checksum refused", Err(() => Xenta.Open(x, true, 0xFA60, 0x85, 1, null).Read()), "MouseException"); }
    for (int i = 0; i < 256; i++) { var c = new byte[] { (byte)i, 0, 0 }; if (!Xenta.ToMouse(Xenta.FromMouse(c)).SequenceEqual(c)) Eq("code " + i, "x", ""); var k = new byte[] { 0x11, (byte)(i & 15), (byte)i }; if (!Xenta.ToMouse(Xenta.FromMouse(k)).SequenceEqual(k)) Eq("combo " + i, "x", ""); } Eq("codes round trip", true, true);
    }
    // --- R6
    if (part == "r6")
    { var x = new Six(); x.V["0/3"] = new byte[] { 0, 81 }; x.V["0/5"] = new byte[] { 2 }; x.V["0/7"] = new byte[] { 2, 0xFF, 0xFF }; x.V["0/8"] = new byte[] { 2, 4 }; foreach (var kv in new Dictionary<int, int> { {0,0x20},{2,2},{4,0},{8,0x87},{9,1},{10,0} }) x.V["1/" + kv.Key] = new byte[] { 2, (byte)kv.Value }; x.V["1/1"] = new byte[] { 2, 3, 1,0x90,1,0x90, 3,0x20,3,0x20, 6,0x40,6,0x40 };
      var m = R6.Open(x, true, "R6"); var s = m.Read(); Eq("R6 read", s.GetDpi(0) + "," + s.GetDpi(2) + "," + s.StageCount + "," + s.CurrentStage + "," + s.Rate + "," + s.LiftOff + "," + s.Sleep24 + "," + s.Battery, "400,1600,3,1,2000,0,0,81"); m.Write(s.Clone()); Eq("R6 no-op", x.Writes.Count, 0);
      var e = s.Clone(); e.StageCount = 4; e.SetDpi(3, 42000); e.CurrentStage = 3; e.Rate = 8000; e.LiftOff = 2; e.Sleep24 = 300; e.Debounce = 0; e.AngleSnap = true; e.MotionSync = false; var g = m.Write(e); Eq("R6 write", g.GetDpi(3) + "," + g.CurrentStage + "," + g.Rate + "," + g.LiftOff + "," + g.Sleep24 + "," + g.Debounce + g.AngleSnap + g.MotionSync, "42000,3,8000,2,300,0TrueFalse");
      e = g.Clone(); e.Sleep24 = 5; Eq("R6 short sleep refused", Err(() => m.Write(e)), "MouseException"); x.Asleep = true; Eq("R6 asleep", Err(() => m.Read()), "MouseAsleepException"); }
    Console.WriteLine(part + ": " + (fail == 0 ? "ALL PASS" : fail + " FAILED")); return fail; } }
