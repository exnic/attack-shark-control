#!/usr/bin/env python3
"""Simulated Attack Shark mice for the Linux app, made with the kernel's uhid interface (run as root).

fake_mouse.py x3pro|x6|x11|shared [state.json]
Commands on stdin: "tap N" / "down N" / "up" (keyboard usage on the mouse's keyboard interface), "sleep", "wake", "quit".
Every write is checked like the real protocol would and logged to the state file.
"""
import json, os, select, struct, sys, time

VENDOR = bytes.fromhex("06ffff0902a101090215002 6ff00750895 40b102c0".replace(" ", ""))
KEYBOARD = bytes.fromhex("05010906a101850305071 9e029e7150025017501950881021900 29ff26ff0075089506810 0c0".replace(" ", ""))


class Uhid:
    def __init__(self, name, vid, pid, rd):
        self.fd = os.open("/dev/uhid", os.O_RDWR | os.O_NONBLOCK)
        body = struct.pack("<128s64s64sHHIIII", name.encode(), b"", b"", len(rd), 3, vid, pid, 0, 0) + rd.ljust(4096, b"\0")
        os.write(self.fd, struct.pack("<I", 11) + body)

    def send(self, data):
        os.write(self.fd, struct.pack("<IH", 12, len(data)) + data.ljust(4096, b"\0"))

    def handle(self, dev):
        try:
            ev = os.read(self.fd, 4380)
        except BlockingIOError:
            return
        kind = struct.unpack_from("<I", ev)[0]
        if kind == 9:
            rid, num, _ = struct.unpack_from("<IBB", ev, 4)
            try:
                data, err = dev.get(num), 0
            except Exception as e:
                dev.fail(e); data, err = b"", 5
            os.write(self.fd, struct.pack("<IIHH", 10, rid, err, len(data)) + data.ljust(4096, b"\0"))
        elif kind == 13:
            rid, num, _, size = struct.unpack_from("<IBBH", ev, 4)
            err = 0
            try:
                dev.set(bytes(ev[12:12 + size]))
            except Exception as e:
                dev.fail(e); err = 5
            os.write(self.fd, struct.pack("<IIH", 14, rid, err))


class Base:
    writes, errors, asleep = None, None, False

    def __init__(self):
        self.writes, self.errors = [], []

    def fail(self, e):
        self.errors.append(repr(e))

    def tick(self):
        pass


class X3Pro(Base):
    """Id 1660 behind the 2.4G receiver."""
    def __init__(self):
        super().__init__()
        h = bytes.fromhex
        self.opt = bytearray(h("d30000000000002c0084010000000cff010000000000000003030407000000000000000000000000140000001400000000006464000000000000000000000000"))
        self.dpi = bytearray(h("d40002060000002b200340068c0af8110e1f906500000000200340068c0af8110e1f906500000000ff0000 00ff000000ff00ffffffff00ff00ffff00ffffffff".replace(" ", "")))
        self.btn = bytearray(h("0100f0000100f1000100f2000300e9000300ea000a05000014000000").ljust(64, b"\0"))
        self.reply, self.pending, self.armed = bytes(64), bytes(64), False
        self.ports = [Uhid("Fake X3 Pro Keyboard", 0x3151, 0x402D, KEYBOARD), Uhid("Fake X3 Pro", 0x3151, 0x402D, VENDOR)]
        self.keyboard = self.ports[0]

    def set(self, r):
        if len(r) != 65 or r[0]:
            raise ValueError("report size %d" % len(r))
        p = r[1:]
        if not self.armed:
            if p[0] == 0xF6: return
            if p[0] == 0xFE: self.armed = True; return
            if p[0] == 0xF7: self.reply = bytes([0 if self.asleep else 1, 0, 66]) + bytes(61); return
            if p[0] == 0xFC: self.reply = self.pending; return
            raise ValueError("raw command to the receiver %02X" % p[0])
        self.armed = False
        if self.asleep: return
        if p[7] != 255 - sum(p[:7]) & 255: raise ValueError("checksum")
        self.pending = self.command(p)

    def command(self, p):
        if p[0] == 0x8F: return bytes([0x8F]) + struct.pack("<I", 1660) + bytes(59)
        if p[0] == 0xD3: return bytes(self.opt)
        if p[0] == 0xD4: return bytes(self.dpi)
        if p[0] == 0xD0: return bytes(self.btn)
        self.writes.append(p.hex())
        if p[0] == 0x53: self.opt[8:] = p[8:]
        elif p[0] == 0x54: self.dpi[2:7] = p[2:7]; self.dpi[8:] = p[8:]
        elif p[0] == 0x50: self.btn[4 * p[2]:4 * p[2] + 4] = p[8:12]
        else: raise ValueError("DANGEROUS command %02X" % p[0])
        return bytes(64)

    def get(self, num):
        return b"\0" + self.reply


class Xenta(Base):
    """1D57 mice: numbered reports, and a status message that names the model."""
    def __init__(self, model, sensor, keys):
        super().__init__()
        self.model, self.granted, self.next = model, None, 0
        def seal(b, last):
            b = bytearray(b); b[last + 1:last + 3] = struct.pack(">H", sum(b[3:last + 1]) & 0xFFFF); return b
        self.r = {0x0C: bytes.fromhex("0c0a0101fe01fe000000"), 4: seal(bytes.fromhex(sensor), 49), 5: seal(bytes.fromhex("050f015003a800ff0001040000") , 10), 6: bytes.fromhex("06090101fe00000000")}
        if keys: self.r[8] = seal(bytes.fromhex(keys), 56)
        rd = bytes.fromhex("050a0900a1018503150026ff00750809009504810 2c0".replace(" ", "")) + bytes.fromhex("050b0900a101")
        for i in (4, 5, 6, 8, 0x0C, 0xA0): rd += bytes([0x85, i, 0x15, 0, 0x26, 0xFF, 0, 0x75, 8, 0x09, 0, 0x95, 63, 0xB1, 2])
        self.ports = [Uhid("Fake 1D57 mouse", 0x1D57, 0xFA60, rd + b"\xc0")]

    def set(self, r):
        if r[0] == 0xA0:
            self.granted = r[1] if {4: 0x38, 5: 0x0F, 6: 9, 8: 0x3B, 0x0C: 0x0A}.get(r[1]) == r[2] and r[1] in self.r else None
            return
        self.writes.append(r.hex())
        last = {4: 49, 5: 10, 8: 56}.get(r[0])
        if r[0] not in (4, 5, 6, 8): raise ValueError("DANGEROUS report %02X" % r[0])
        if last and struct.pack(">H", sum(r[3:last + 1]) & 0xFFFF) != r[last + 1:last + 3]: raise ValueError("checksum %02X" % r[0])
        self.r[r[0]] = bytes(r)

    def get(self, num):
        if num == 0xA0: return bytes([0xA0, 1 if self.granted else 0]).ljust(64, b"\0")
        if num != self.granted: return bytes([num, 0x77]).ljust(64, b"\0")
        self.granted = None
        return bytes(self.r[num]).ljust(64, b"\0")

    def tick(self):
        if not self.asleep and time.time() > self.next:
            self.next = time.time() + 1; self.ports[0].send(bytes([3, self.model, 0x40, 0, 7]))


X6 = "0438010000 3f00010f171f3f6f0700000000000000020000 02ff000000ff000000ffffff0000ffffff00ffff4000ffffff010000".replace(" ", "")
X11 = "043801000 13f2020122538 4b75810000000000000001000002ff000000ff000000ffffff0000ffffff00ffff4000ffffff020000".replace(" ", "")
X11_KEYS = "083b01" + "020000030000040000010000060000050000" + "3c00000d0000" + "010000" * 8 + "0a0000090000" + "0000"


def main():
    kind = sys.argv[1]
    dev = X3Pro() if kind == "x3pro" else Xenta(0x85, X6, None) if kind == "x6" else Xenta(0x55, X11, X11_KEYS) if kind == "x11" else Xenta(0x10, X6, None)
    log = sys.argv[2] if len(sys.argv) > 2 else None
    print("ready", flush=True)
    typed = b""
    while True:
        ready = select.select([p.fd for p in dev.ports] + [sys.stdin], [], [], 0.2)[0]
        for p in dev.ports:
            if p.fd in ready: p.handle(dev)
        dev.tick()
        if sys.stdin in ready:
            got = os.read(0, 4096)   # not readline: it would keep further lines in its own buffer, where select can't see them
            if not got: return
            typed += got
        while b"\n" in typed:
            line, typed = typed.split(b"\n", 1)
            w = line.decode().split()
            if w[0] == "quit": return
            if w[0] in ("sleep", "wake"): dev.asleep = w[0] == "sleep"
            if w[0] in ("tap", "down"): dev.keyboard.send(bytes([3, 0, int(w[1]), 0, 0, 0, 0, 0]))
            if w[0] == "tap": time.sleep(0.02)
            if w[0] in ("tap", "up"): dev.keyboard.send(bytes([3, 0, 0, 0, 0, 0, 0, 0]))
            if w[0] == "tap": time.sleep(0.02)
        if log:
            with open(log + ".new", "w") as f: json.dump({"writes": dev.writes, "errors": dev.errors}, f)
            os.replace(log + ".new", log)


main()
