using System;
using System.Collections.Generic;
using System.Linq;

namespace X3Pro
{
    public class ButtonAction
    {
        public string Name; public byte[] Code;
        public ButtonAction(string n, params byte[] c) { Name = n; Code = c; }
        public override string ToString() { return Name; }

        public static readonly ButtonAction[] All =
        {
            new ButtonAction("Left click", 1,0,240,0), new ButtonAction("Right click", 1,0,241,0),
            new ButtonAction("Middle click", 1,0,242,0), new ButtonAction("Forward", 1,0,244,0), new ButtonAction("Back", 1,0,243,0),
            new ButtonAction("Next DPI stage", 20,0,0,0), new ButtonAction("DPI +", 20,0,1,0), new ButtonAction("DPI −", 20,0,2,0),
            // F13-F18, turned into media keys by Helper.cs or linux/MediaHelper.cs (see there for why).
            new ButtonAction("Volume +", 0,104,0,0), new ButtonAction("Volume −", 0,105,0,0), new ButtonAction("Mute", 0,106,0,0),
            new ButtonAction("Play / Pause", 0,107,0,0), new ButtonAction("Next track", 0,108,0,0), new ButtonAction("Previous track", 0,109,0,0),
            new ButtonAction("Disabled", 0,0,0,0),
        };
        /// <summary>F13-F18: they only become media keys while the background helper runs.</summary>
        public static bool NeedsHelper(byte[] c) { return c[0] == 0 && c[1] >= 104 && c[1] <= 109 && c[2] == 0 && c[3] == 0; }
        // Codes written by the vendor software; recognised, but no longer offered.
        static readonly ButtonAction[] Legacy =
        {
            new ButtonAction("Volume + (old, gets stuck)", 3,0,233,0), new ButtonAction("Volume − (old, gets stuck)", 3,0,234,0), new ButtonAction("Mute (old, gets stuck)", 3,0,226,0),
            new ButtonAction("Play / Pause (old, gets stuck)", 3,0,205,0), new ButtonAction("Next track (old, gets stuck)", 3,0,181,0), new ButtonAction("Previous track (old, gets stuck)", 3,0,182,0),
        };

        static readonly Dictionary<int, string> Mods = new Dictionary<int, string>
        { {224,"Ctrl"},{225,"Shift"},{226,"Alt"},{227,"Win"},{228,"Right Ctrl"},{229,"Right Shift"},{230,"Right Alt"},{231,"Right Win"} };
        static readonly Dictionary<int, string> Keys = BuildKeys();

        static Dictionary<int, string> BuildKeys()
        {
            var d = new Dictionary<int, string>();
            for (int i = 0; i < 26; i++) d[4 + i] = ((char)('A' + i)).ToString();
            for (int i = 0; i < 9; i++) d[30 + i] = (i + 1).ToString();
            d[39] = "0";
            var n = new[] { "Enter", "Esc", "Backspace", "Tab", "Space", "-", "=", "[", "]", "\\" };
            for (int i = 0; i < n.Length; i++) d[40 + i] = n[i];
            d[51] = ";"; d[52] = "'"; d[53] = "`"; d[54] = ","; d[55] = "."; d[56] = "/"; d[57] = "Caps Lock";
            for (int i = 0; i < 12; i++) { d[58 + i] = "F" + (i + 1); d[104 + i] = "F" + (i + 13); }
            var m = new[] { "Print Screen", "Scroll Lock", "Pause", "Insert", "Home", "Page Up", "Delete", "End", "Page Down", "→", "←", "↓", "↑" };
            for (int i = 0; i < m.Length; i++) d[70 + i] = m[i];
            return d;
        }

        /// <summary>HID usage for a Windows virtual key (US layout), or 0.</summary>
        public static int UsageFromVk(int vk)
        {
            if (vk >= 'A' && vk <= 'Z') return vk - 'A' + 4;
            if (vk >= '1' && vk <= '9') return vk - '1' + 30;
            if (vk == '0') return 39;
            if (vk >= 0x70 && vk <= 0x7B) return vk - 0x70 + 58;
            if (vk >= 0x7C && vk <= 0x87) return vk - 0x7C + 104;
            switch (vk)
            {
                case 0x0D: return 40; case 0x1B: return 41; case 0x08: return 42; case 0x09: return 43; case 0x20: return 44;
                case 0xBD: return 45; case 0xBB: return 46; case 0xDB: return 47; case 0xDD: return 48; case 0xDC: return 49;
                case 0xBA: return 51; case 0xDE: return 52; case 0xC0: return 53; case 0xBC: return 54; case 0xBE: return 55; case 0xBF: return 56;
                case 0x14: return 57; case 0x2C: return 70; case 0x91: return 71; case 0x13: return 72; case 0x2D: return 73; case 0x24: return 74;
                case 0x21: return 75; case 0x2E: return 76; case 0x23: return 77; case 0x22: return 78; case 0x27: return 79; case 0x25: return 80;
                case 0x28: return 81; case 0x26: return 82;
            }
            return 0;
        }

        /// <summary>Up to two modifiers and one key: the mouse stores three usages.</summary>
        public static ButtonAction Combo(IList<int> mods, int key)
        {
            var u = mods.Concat(new[] { key }).ToList();
            if (u.Count > 3) return null;
            var c = new byte[4];
            if (u.Count == 1) c[2] = (byte)u[0];                       // single key lives in byte 2
            else for (int i = 0; i < u.Count; i++) c[1 + i] = (byte)u[i];
            return FromCode(c);
        }

        public static ButtonAction FromCode(byte[] c)
        {
            var known = All.Concat(Legacy).FirstOrDefault(a => a.Code.SequenceEqual(c));
            if (known != null) return known;
            if (c[0] == 0)
            {
                var parts = c.Skip(1).Where(x => x != 0).Select(x => Mods.ContainsKey(x) ? Mods[x] : Keys.ContainsKey(x) ? Keys[x] : "0x" + x.ToString("X2"));
                return new ButtonAction("Key: " + string.Join(" + ", parts), c);
            }
            return new ButtonAction("Other function (" + BitConverter.ToString(c) + ")", c);
        }
    }
}
