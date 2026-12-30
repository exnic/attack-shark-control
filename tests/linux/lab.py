"""Helpers for tests/linux/e2e.py: a virtual display, simulated mice, clicks and screenshots."""
import json, os, subprocess, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("OUT", "/tmp/e2e")
APP = os.environ.get("APP", "/usr/bin/attack-shark-control")
failures = 0


def check(name, got, want):
    global failures
    ok = got == want
    failures += not ok
    print(("PASS " if ok else "FAIL ") + name + ("" if ok else ": got %r want %r" % (got, want)), flush=True)


def wait(f, seconds=12):
    end = time.time() + seconds
    while time.time() < end:
        v = f()
        if v: return v
        time.sleep(0.1)
    return f()


class Fake:
    def __init__(self, kind):
        self.log = "%s/%s.json" % (OUT, kind)
        if os.path.exists(self.log): os.remove(self.log)
        self.p = subprocess.Popen([sys.executable, HERE + "/fake_mouse.py", kind, self.log], stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True)
        self.p.stdout.readline(); time.sleep(0.7)

    def say(self, text): self.p.stdin.write(text + "\n"); self.p.stdin.flush()
    def state(self): return json.load(open(self.log)) if os.path.exists(self.log) else {"writes": [], "errors": []}
    def close(self): self.say("quit"); self.p.wait(5); time.sleep(0.5)


class App:
    """The real app in its own window; coordinates are window pixels at 1240x780."""
    def __init__(self, display, config, args=()):
        self.name = os.path.basename(config); self.config = config
        self.env = dict(os.environ, DISPLAY=display, XDG_CONFIG_HOME=config, XDG_RUNTIME_DIR=config, HOME=config)
        os.makedirs(config, exist_ok=True)
        self.p = subprocess.Popen([APP, *args], env=self.env, stdout=open(OUT + "/" + self.name + ".log", "w"), stderr=subprocess.STDOUT)
        self.win = wait(lambda: self.x("search", "--name", "^Attack Shark Control$"), 25).split("\n")[0]
        time.sleep(0.5); self.x("windowsize", "--sync", self.win, "1240", "780"); self.x("windowmove", self.win, "0", "0"); self.x("windowfocus", self.win)

    def x(self, *a): return subprocess.run(["xdotool", *a], env=self.env, capture_output=True, text=True).stdout.strip()
    def click(self, x, y): self.x("mousemove", "--window", self.win, str(int(x)), str(int(y))); time.sleep(0.15); self.x("click", "1"); time.sleep(0.35)
    def stage(self, x, y): self.click(20 + 0.98462 * x, 99.9 + 0.98462 * y)
    def type(self, text): self.x("key", "ctrl+a"); self.x("type", text); time.sleep(0.4)
    def key(self, k): self.x("key", k); time.sleep(0.4)
    def shot(self, name): subprocess.run(["import", "-window", self.win, OUT + "/" + self.name + "-" + name + ".png"], env=self.env)
    def pixel(self, x, y):
        o = subprocess.run(["import", "-window", self.win, "-crop", "1x1+%d+%d" % (x, y), "-depth", "8", "rgb:-"], env=self.env, capture_output=True).stdout
        return tuple(o[:3])
    def alive(self): return self.p.poll() is None
    def close(self):
        self.p.terminate(); self.p.wait(10)
