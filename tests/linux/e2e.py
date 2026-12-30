#!/usr/bin/env python3
"""End-to-end tests: the installed app, a virtual display and simulated mice made by the kernel (uhid).
Run as root in a VM: OUT=<folder> python3 e2e.py x3pro|models|media|rules
Coordinates are for the 1240x780 window."""
import glob, struct, subprocess, sys, threading
from lab import *

for m in ("uhid", "uinput", "evdev", "hid-generic"): subprocess.run(["modprobe", m])
os.makedirs(OUT, exist_ok=True)
suite = sys.argv[1]
DISPLAY = ":5"
APPLY, DISCARD = (1070, 734), (880, 734)
TABS = {"X3 Pro": (224, 315, 420), "X6": (173, 264, 369), "X11": (180, 271, 376)}
ACCENT = (62, 198, 232)


def display():
    subprocess.Popen(["Xvfb", DISPLAY, "-screen", "0", "1300x850x24", "-ac"], stderr=subprocess.DEVNULL); time.sleep(1)
def near(a, b, d=6): return len(a) == 3 and all(abs(x - y) <= d for x, y in zip(a, b))
def connected(a): return wait(lambda: near(a.pixel(*LED(a)), ACCENT), 15)
def LED(a):
    """The status dot moves with the text, so look for its colour in the header."""
    o = subprocess.run(["import", "-window", a.win, "-crop", "432x1+808+32", "-depth", "8", "rgb:-"], env=a.env, capture_output=True).stdout
    for i in range(0, len(o) - 2, 3):
        if near(tuple(o[i:i + 3]), ACCENT): return 808 + i // 3, 32
    return 808, 32
def can_apply(a): return near(a.pixel(960, 734), ACCENT)
def lit(a, x, y):
    """Part highlight: the blue channel clearly above the red one."""
    p = a.pixel(int(20 + 0.98462 * x) + 9, int(99.9 + 0.98462 * y) + 7); return p[2] - p[0] > 40
def saved(f, n): return wait(lambda: len(f.state()["writes"]) >= n, 15)


def x3pro():
    display(); f = Fake("x3pro"); f.say("sleep"); a = App(DISPLAY, OUT + "/x3pro"); time.sleep(2)
    check("asleep: not connected", bool(near(a.pixel(*LED(a)), ACCENT)), False); a.shot("asleep")
    f.say("wake"); check("wakes up and connects by itself", bool(connected(a)), True); time.sleep(1); a.shot("buttons")
    check("nothing lit at start", [lit(a, *p) for p in ((302, 411), (237, 365))], [False, False])
    check("nothing to apply", can_apply(a), False)
    check("reading writes nothing", f.state()["writes"], [])
    a.stage(302, 411); time.sleep(0.4); a.shot("rear"); check("rear side lit, front not", [lit(a, 302, 411), lit(a, 237, 365)], [True, False])
    a.click(925, 588 + 48); check("Mute can be applied", can_apply(a), True); a.shot("mute")
    a.click(*DISCARD); time.sleep(0.4); check("discard", can_apply(a), False)
    a.click(925, 636); a.click(*APPLY); saved(f, 1); w = f.state()["writes"]
    check("only the rear button written", [x[:6] + " " + x[16:24] for x in w], ["500004 006a0000"]); time.sleep(2); a.shot("saved")
    check("saved and nothing left to apply", can_apply(a), False)
    helper = lambda: subprocess.run(["pgrep", "-f", "attack-shark-control --background"], capture_output=True).returncode == 0
    check("a media function starts the background process", bool(wait(helper, 8)), True)
    a.stage(520, 380); time.sleep(0.4); check("click on empty space deselects", lit(a, 302, 411), False)
    # record Ctrl+Shift+K on the wheel
    a.stage(253, 193); a.x("mousemove", "--window", a.win, "1000", "600"); [a.x("click", "5") for _ in range(14)]; time.sleep(0.6); a.shot("wheel")
    a.click(1120, 637); a.shot("listening"); a.key("ctrl+shift+k"); a.shot("recorded"); a.click(*APPLY); saved(f, 2)
    check("recorded keys written to the wheel", f.state()["writes"][1][:6] + " " + f.state()["writes"][1][16:24], "500002 00e0e10e"); time.sleep(2)
    dpi, perf, system = TABS["X3 Pro"]
    a.click(dpi, 32); a.click(1160, 279); a.type("825"); a.shot("dpi-bad"); check("825 DPI is refused", can_apply(a), False)
    a.type("1800"); check("1800 DPI is accepted", can_apply(a), True); a.click(849, 232); a.shot("dpi"); a.click(*APPLY); saved(f, 3)
    w = bytes.fromhex(f.state()["writes"][2]); check("DPI written", (w[0], w[2], struct.unpack_from("<6H", w, 8)), (0x54, 1, (800, 1600, 1800, 4600, 7950, 26000))); time.sleep(2)
    a.x("mousemove", "--window", a.win, "979", "184"); a.x("mousedown", "1"); [a.x("mousemove", "--window", a.win, str(x), "184") for x in range(984, 1054, 7)]; a.x("mouseup", "1"); time.sleep(0.4); a.shot("slider")
    check("slider changes the value", can_apply(a), True); a.click(*DISCARD)
    a.click(perf, 32); a.click(1160, 179); a.click(1220 - 26, 480); a.shot("perf"); a.click(*APPLY); saved(f, 4)
    w = bytes.fromhex(f.state()["writes"][3]); check("1000 Hz and ripple control written", (w[0], w[9], w[12]), (0x53, 1, 4)); time.sleep(2)
    a.click(system, 32); a.click(1108, 179); a.type("300"); a.shot("system"); a.click(*APPLY); saved(f, 5)
    w = bytes.fromhex(f.state()["writes"][4]); check("sleep written, Bluetooth kept", struct.unpack_from("<H", w, 44) + struct.unpack_from("<H", w, 40), (300, 20)); time.sleep(2)
    a.click(1020, 507); time.sleep(0.5); a.shot("restore"); check("original settings can be loaded", can_apply(a), True); a.click(*APPLY); saved(f, 8); time.sleep(2)
    check("original settings written back", len(f.state()["writes"]) >= 8, True)
    check("second copy refuses to start", subprocess.run([APP], env=a.env, capture_output=True, timeout=20).returncode, 1)
    a.click(686, 716); time.sleep(0.4); a.shot("red"); check("files the app wrote", sorted(os.path.basename(x) for x in glob.glob(a.config + "/attack-shark-control/*")), ["color.txt", "original-settings-1660.txt", "settings.lock"])
    auto = glob.glob(a.config + "/autostart/*"); a.click(1191, 341); time.sleep(1.5); a.shot("autostart"); entry = glob.glob(a.config + "/autostart/*.desktop")
    check("start at login off, then on", (auto, len(entry)), ([], 1)); check("login entry is valid", subprocess.run(["desktop-file-validate", *entry]).returncode, 0); check("and starts the installed app", [l for l in open(entry[0]) if l.startswith("Exec=")][0].replace('"', "").strip(), "Exec=/usr/bin/attack-shark-control --background")
    a.click(1191, 341); time.sleep(1); check("and off again", glob.glob(a.config + "/autostart/*"), [])
    check("no protocol errors", f.state()["errors"], []); check("still running", a.alive(), True); a.close(); f.close()
    print("app output:", open(OUT + "/x3pro.log").read()[-600:])


def models():
    display()
    f = Fake("x6"); a = App(DISPLAY, OUT + "/x6"); check("X6 connects", bool(connected(a)), True); time.sleep(1); a.shot("buttons"); dpi, perf, _ = TABS["X6"]
    a.click(dpi, 32); a.click(1160, 184); a.type("12850"); a.shot("dpi"); a.click(*APPLY); saved(f, 1); w = f.state()["writes"]
    check("X6 DPI written", (w[0][:12], w[0][16:18], w[0][32:34]), ("043801000" + "03f", "00", "01")); time.sleep(3); check("X6 verified", can_apply(a), False); check("X6 no errors", f.state()["errors"], []); a.close(); f.close()
    f = Fake("x11"); a = App(DISPLAY, OUT + "/x11"); check("X11 connects", bool(connected(a)), True); time.sleep(1); a.stage(237, 365); a.shot("front"); a.click(925, 537); a.shot("vol")
    a.click(*APPLY); saved(f, 1); w = bytes.fromhex(f.state()["writes"][0]); check("X11 front button is its own Volume +", (w[0], w[3 + 18]), (8, 0x1B)); check("X11 no errors", f.state()["errors"], []); a.close(); f.close()
    f = Fake("shared"); a = App(DISPLAY, OUT + "/shared"); time.sleep(4); a.shot("ask"); check("asks which model", bool(near(a.pixel(*LED(a)), ACCENT)), False)
    a.click(404, 216); check("connects after the choice", bool(connected(a)), True); time.sleep(1); a.shot("picked"); check("choice remembered", open(a.config + "/attack-shark-control/model.txt").read(), "X6"); a.close(); f.close()


def events(path, out):
    """Collects (key, value) from an input device."""
    fd = os.open(path, os.O_RDONLY)
    def run():
        while True:
            try: b = os.read(fd, 24 * 64)
            except OSError: return   # unplugged
            for o in range(0, len(b), 24):
                t, c, v = struct.unpack_from("<HHi", b, o + 16)
                if t == 1: out.append((c, v))
    threading.Thread(target=run, daemon=True).start()
def device(name):
    for d in glob.glob("/sys/class/input/event*"):
        if open(d + "/device/name").read().strip() == name: return "/dev/input/" + os.path.basename(d)


def media():
    f = Fake("x3pro"); config = OUT + "/media"; os.makedirs(config); env = dict(os.environ, XDG_CONFIG_HOME=config, XDG_RUNTIME_DIR=config, HOME=config)
    p = subprocess.Popen([APP, "--background"], env=env); path = wait(lambda: device("Attack Shark media buttons"), 20); check("virtual keyboard appears", bool(path), True); time.sleep(1.5)
    out, raw = [], []; events(path, out); events(device("Fake X3 Pro Keyboard"), raw); time.sleep(0.3)
    for usage, key in ((104, 115), (105, 114), (106, 113), (107, 164), (108, 163), (109, 165)):
        out.clear(); f.say("tap %d" % usage); time.sleep(0.4); check("F%d becomes key %d, once" % (usage - 91, key), out, [(key, 1), (key, 0)])
    out.clear(); f.say("down 104"); time.sleep(2.5); check("a held or lost release is still one step", out, [(115, 1), (115, 0)]); f.say("up"); time.sleep(0.3)
    out.clear(); f.say("tap 14"); time.sleep(0.4); check("other keys pass through", out, [(37, 1), (37, 0)]); check("desktop doesn't see the raw keys", raw, [])
    out.clear(); [f.say("tap 104") for _ in range(10)]; time.sleep(1); check("ten quick presses are ten steps", out.count((115, 1)), 10)
    check("a second helper exits quietly", subprocess.run([APP, "--background"], env=env, timeout=20).returncode, 0)
    out.clear(); f.say("down 14"); time.sleep(0.4); f.close(); time.sleep(1); check("unplugging releases a held key", out, [(37, 1), (37, 0)])
    f = Fake("x3pro"); time.sleep(3); out.clear(); f.say("tap 105"); time.sleep(0.5); check("works again after replugging", out, [(114, 1), (114, 0)])
    def cpu(): s = open("/proc/%d/stat" % p.pid).read().split(); return int(s[13]) + int(s[14])
    c = cpu(); time.sleep(10); used = (cpu() - c) / 10; print("cpu %.2f%%" % used); check("idle uses almost no CPU", used < 1, True)
    check("helper still running", p.poll(), None); p.kill(); f.close()


def rules():
    f = Fake("x3pro"); time.sleep(1)
    tags = lambda path: "uaccess" in subprocess.run(["udevadm", "info", "-q", "property", "--property=CURRENT_TAGS", "--value", path], capture_output=True, text=True).stdout
    subprocess.run(["udevadm", "control", "--reload"]); subprocess.run(["udevadm", "trigger", "--action=change", "--subsystem-match=hidraw", "--subsystem-match=input", "--subsystem-match=misc"]); subprocess.run(["udevadm", "settle"])
    check("hidraw nodes of the mouse are opened", [tags(p) for p in sorted(glob.glob("/dev/hidraw*"))], [True, True]); check("its keyboard interface too", tags(device("Fake X3 Pro Keyboard")), True); check("uinput", tags("/dev/uinput"), True)
    others = [p for p in glob.glob("/dev/input/event*") if p != device("Fake X3 Pro Keyboard")]; check("no other input device is opened (%d checked)" % len(others), [p for p in others if tags(p) and "Fake" not in open("/sys/class/input/%s/device/name" % os.path.basename(p)).read()], [])
    r = subprocess.run(["udevadm", "verify", "/usr/lib/udev/rules.d/60-attack-shark-control.rules"], capture_output=True, text=True); check("udevadm verify", r.returncode, 0); print(r.stdout[-200:], r.stderr[-400:])
    display(); config = "/tmp/noaccess"; os.makedirs(config); os.chmod(config, 0o777)
    env = dict(os.environ, DISPLAY=DISPLAY, XDG_CONFIG_HOME=config, XDG_RUNTIME_DIR=config, HOME=config); p = subprocess.Popen([APP], env=env, user=65534, group=65534, extra_groups=[]); find = lambda: subprocess.run(["xdotool", "search", "--name", "^Attack Shark Control$"], env=env, capture_output=True, text=True).stdout.strip()
    check("runs without access", bool(wait(find, 25)), True); time.sleep(4); subprocess.run(["import", "-window", find().split("\n")[0], OUT + "/noaccess.png"], env=env)   # look at it: it must explain the permission
    check("and keeps running", p.poll(), None); p.kill(); f.close()


{"x3pro": x3pro, "models": models, "media": media, "rules": rules}[suite]()
import lab
print("%s: %s" % (suite, "ALL PASS" if lab.failures == 0 else "%d FAILED" % lab.failures)); sys.stdout.flush(); os._exit(lab.failures > 0)
