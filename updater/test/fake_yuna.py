"""A Yuna on a USB/IP server: her serial console and card while she runs, the STM32H743's USB loader in update mode.
Needs a USB/IP client on the same computer (Windows: usbip-win2). The loader follows ST's AN3156 and is strict: a flash word
written twice, a write that is not whole flash words, mass erase, read unprotect or any write to bank 2 is recorded in .errors."""
import collections, socket, struct, threading, time

FF = b'\xff'
def u16s(s): b = s.encode('utf-16le'); return bytes([len(b) + 2, 3]) + b
def fat16(files):                                   # a 16 MB card, 4 sectors a cluster
    fat = bytearray(64 * 512); struct.pack_into('<HH', fat, 0, 0xFFF8, 0xFFFF)
    root = bytearray(32 * 512); data = bytearray(); root[0:12] = b'YUNA       \x08'; c = 2
    for i, (n, d) in enumerate(files.items()):
        k = max(1, -(-len(d) // 2048)); e = 32 * (i + 1); root[e:e + 11] = n; root[e + 11] = 0x20; struct.pack_into('<HI', root, e + 26, c, len(d))
        for j in range(k): struct.pack_into('<H', fat, 2 * (c + j), 0xFFFF if j == k - 1 else c + j + 1)
        data += d.ljust(k * 2048, b'\0'); c += k
    boot = bytearray(512); boot[0:11] = b'\xeb\x3c\x90MSDOS5.0'
    struct.pack_into('<HBHBHHBHHHII', boot, 11, 512, 4, 1, 2, 512, 32768, 0xF8, 64, 63, 255, 0, 0)
    boot[36:62] = struct.pack('<BBBI', 0x80, 0, 0x29, 0x12345678) + b'YUNA       FAT16   '; boot[510:512] = b'\x55\xaa'
    return bytearray((bytes(boot) + bytes(fat) * 2 + bytes(root) + bytes(data)).ljust(32768 * 512, b'\0'))

class Yuna:
    def __init__(self, firmware, port=3240, card=True):
        self.flash = bytearray(FF * 0x200000); self.flash[:len(firmware)] = firmware
        self.disk = fat16({b'YUNA    UPD': b'newer', b'IDLE    BIN': b'x' * 5000}) if card else None
        self.errors = []; self.writes = 0; self.erases = 0; self.die_after = None; self.protected = False; self.deaf = False; self.slow = 0; self.log = []
        self.mode = None; self.sock = None; self.lock = threading.RLock(); self.loader_serial = '200364500000'
        s = socket.socket(); s.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1); s.bind(('127.0.0.1', port)); s.listen(5); self.srv = s
        threading.Thread(target=self.serve, daemon=True).start()

    # ── cable, button, power ──
    def plug(self, boot=False):
        self.unplug(); time.sleep(.5); self.start('dfu' if boot else 'run')
    def start(self, mode):
        if mode == 'run' and self.name() is None: self.log.append('does not start'); return
        self.reset(); self.mode = mode; self.log.append(mode)
    def unplug(self):
        self.mode = None; s, self.sock = self.sock, None
        if s:
            try: s.shutdown(2)
            except OSError: pass
            s.close()
    def name(self):
        sp, pc = struct.unpack('<II', self.flash[:8])
        if not (0x20000000 < sp <= 0x20020000 and 0x08000000 < pc < 0x080E0000): return None
        f = bytes(self.flash[:0xE0000])
        return ('Juna (yuna_voice + String lights + menu' + (' + Babble)' if b'VOWEL picks dialect' in f else ')')) if b'Clocked chord' in f else 'yuna_voice'
    def reset(self):
        self.dfu, self.status, self.ptr, self.job = 2, 0, 0x08000000, None
        self.tx = bytearray(); self.reads = collections.deque(); self.dtr = False
        self.msc_in = bytearray(); self.msc_reads = collections.deque(); self.msc_out = None; self.sense = (0, 0); self.busy_until = time.time() + 1

    # ── descriptors ──
    def device(self):
        if self.mode == 'dfu': return struct.pack('<BBHBBBBHHHBBBB', 18, 1, 0x100, 0, 0, 0, 64, 0x0483, 0xDF11, 0x0200, 1, 2, 3, 1)
        return struct.pack('<BBHBBBBHHHBBBB', 18, 1, 0x200, 0xEF, 2, 1, 64, 0xCAFE, 0x4D44, 0x0090, 1, 2, 3, 1)
    def config(self):
        if self.mode == 'dfu':
            b = b''.join(bytes([9, 4, 0, a, 0, 0xFE, 1, 2, 4 + a]) for a in range(2)) + bytes([9, 0x21, 0x0B, 0xFF, 0, 0, 4, 0x1A, 1]); n = 1
        else:
            b = bytes([8, 11, 0, 2, 2, 2, 0, 0, 9, 4, 0, 0, 1, 2, 2, 0, 4, 5, 0x24, 0, 0x20, 1, 5, 0x24, 1, 0, 1, 4, 0x24, 2, 6, 5, 0x24, 6, 0, 1,
                       7, 5, 0x81, 3, 8, 0, 16, 9, 4, 1, 0, 2, 10, 0, 0, 0, 7, 5, 2, 2, 64, 0, 0, 7, 5, 0x82, 2, 64, 0, 0,
                       9, 4, 2, 0, 2, 8, 6, 0x50, 5, 7, 5, 3, 2, 64, 0, 0, 7, 5, 0x83, 2, 64, 0, 0]); n = 3
        return struct.pack('<BBHBBBBB', 9, 2, 9 + len(b), n, 1, 0, 0x80, 50)[:9] + b
    def string(self, i):
        if i == 0: return bytes([4, 3, 9, 4])
        if self.mode == 'dfu': t = [0, 'STMicroelectronics', 'DFU in FS Mode', self.loader_serial, '@Internal Flash   /0x08000000/16*128Kg', '@Option Bytes   /0x5200201C/01*128 e']
        else: t = [0, 'Living Music Machines', 'Yuna', '001A00233431511737323934', 'Yuna serial', 'Yuna card']
        return u16s(t[i]) if i < len(t) else None

    # ── endpoint 0: returns bytes, or None to stall ──
    def control(self, setup, data):
        t, rq, v, ix, n = struct.unpack('<BBHHH', setup)
        if t == 0x80 and rq == 6:
            r = {1: self.device, 2: self.config, 3: lambda: self.string(v & 255)}.get(v >> 8, lambda: None)()
            return r and r[:n]
        if t & 0x60 == 0:
            return {0: b'\0\0', 8: b'\1', 10: b'\0'}.get(rq, b'') if t & 0x80 else b''
        if self.mode == 'dfu': return self.loader(t, rq, v, n, data)
        if t == 0xA1 and rq == 0x21: return struct.pack('<IBBB', 115200, 0, 0, 8)
        if t == 0x21 and rq == 0x22:
            up = v & 1 and not self.dtr; self.dtr = bool(v & 1)
            if up and not self.deaf: self.say(f'\r\n{self.name()} v1.0.0 (Dec 28 2026 01:00:00)  rev 4.x  UID 001A00233431511737323934\r\nflash: running bank 1\r\n'); self.keys()
        if t == 0xA1 and rq == 0xFE: return b'\0'
        return b''
    def keys(self): self.say('\r\nkeys: h help | z LCD SPI 50 / 25 / 12.5 MHz | b reboot into DFU | r reset | t PERF clock sync on/off\r\n')
    def say(self, s): self.tx += s.encode(); self.pump()

    # ── the ST loader ──
    def fail(self, code): self.dfu, self.status = 10, code; return None
    def loader(self, t, rq, v, n, data):
        if rq == 3:
            if self.dfu == 3: self.dfu = 4
            elif self.dfu == 4:
                self.dfu = 5; j, self.job = self.job, None
                if j and j() == 'gone': return 'gone'
            elif self.dfu == 6:
                self.log.append('leave'); threading.Timer(.3, self.restart).start(); return bytes([0, 1, 0, 0, 7, 0])
            return bytes([self.status, 2, 0, 0, self.dfu, 0])
        if rq == 4: self.dfu, self.status = 2, 0; return b''
        if rq == 6: self.dfu = 2 if self.dfu != 10 else 10; return b''
        if rq == 5: return bytes([self.dfu])
        if rq == 2:
            if self.dfu not in (2, 9): return self.fail(15)
            if self.protected: return self.fail(11)
            a = self.ptr + (v - 2) * 1024 - 0x08000000; self.dfu = 9; time.sleep(self.slow)
            return bytes(self.flash[a:a + n])
        if rq == 1:
            if self.dfu not in (2, 5): return self.fail(15)
            if n == 0: self.dfu = 6; return b''
            self.dfu = 3; d = bytes(data)
            if v == 0: self.job = lambda: self.command(d)
            else: at = self.ptr + (v - 2) * 1024; self.job = lambda: self.program(at, d)
            return b''
        return self.fail(15)
    def command(self, d):
        if len(d) != 5 or d[0] not in (0x21, 0x41): self.errors.append('command ' + d.hex()); return
        a = struct.unpack('<I', d[1:])[0]
        if d[0] == 0x21: self.ptr = a; return
        if a >= 0x08100000 or a & 0x1FFFF: self.errors.append(f'erase {a:x}')
        self.erases += 1; self.flash[a - 0x08000000:a - 0x08000000 + 0x20000] = FF * 0x20000
    def program(self, at, d):
        if self.die_after is not None and self.writes >= self.die_after:
            threading.Thread(target=self.unplug).start(); return 'gone'
        self.writes += 1; o = at - 0x08000000
        if at % 32 or len(d) % 32 or at >= 0x08100000: self.errors.append(f'write {at:x} {len(d)}')
        if self.flash[o:o + len(d)] != FF * len(d): self.errors.append(f'written twice {at:x}')
        self.flash[o:o + len(d)] = d
    def restart(self): self.unplug(); time.sleep(1); self.start('run')
    def to_dfu(self): self.log.append('b'); self.unplug(); time.sleep(1); self.start('dfu')

    # ── the card ──
    def scsi(self, cb):
        op = cb[0]
        if op == 0x12: return bytes([0, 0x80, 2, 2, 31, 0, 0, 0]) + b'LMM     Yuna card       0.9 ' if not cb[1] & 1 else None
        if op == 0x03: k, a = self.sense; self.sense = (0, 0); return bytes([0x70, 0, k, 0, 0, 0, 0, 10, 0, 0, 0, 0, a, 0, 0, 0, 0, 0])
        if op in (0x1A, 0x5A): return bytes([3, 0, 0, 0]) if op == 0x1A else bytes([0, 6, 0, 0, 0, 0, 0, 0])
        if op in (0x1E, 0x1B, 0x35, 0x2F): return b''
        if self.disk is None or time.time() < self.busy_until: self.sense = (2, 0x3A if self.disk is None else 4); return None
        if op == 0x00: return b''
        if op == 0x25: return struct.pack('>II', len(self.disk) // 512 - 1, 512)
        if op == 0x23: return struct.pack('>IIBBH', 8, len(self.disk) // 512, 2, 0, 512)
        lba, n = struct.unpack('>I', cb[2:6])[0] * 512, struct.unpack('>H', cb[7:9])[0] * 512
        if op == 0x28: return bytes(self.disk[lba:lba + n])
        self.sense = (5, 0x20); return None
    def msc_write(self, d):
        if self.msc_out:
            tag, at, left, end = self.msc_out; self.disk[at:at + len(d)] = d; left -= len(d); self.msc_out = (tag, at + len(d), left, end)
            if left <= 0: self.msc_out = None; self.msc_in += b'USBS' + tag + bytes(5)
        elif d[:4] == b'USBC':
            tag, n, flags, cb = d[4:8], struct.unpack('<I', d[8:12])[0], d[12], d[15:31]
            if cb[0] == 0x2A and self.disk: self.msc_out = (tag, struct.unpack('>I', cb[2:6])[0] * 512, n, 0)
            else:
                r = self.scsi(cb); body = (r or b'')[:n]
                if flags & 0x80 and n: body = body.ljust(n, b'\0')
                self.msc_in += body + b'USBS' + tag + struct.pack('<IB', 0, 1 if r is None else 0)
                self.cuts = getattr(self, 'cuts', []); self.cuts.append(len(body))
        self.pump()

    # ── USB/IP ──
    def pump(self):
        with self.lock:
            while self.tx and self.reads:
                q, n = self.reads.popleft(); d = bytes(self.tx[:min(n, 512)]); del self.tx[:len(d)]; self.reply(q, d)
            while self.msc_in and self.msc_reads:       # data and status are separate transfers
                q, n = self.msc_reads.popleft(); at = len(self.msc_in)
                if getattr(self, 'cuts', None):
                    c = self.cuts[0]
                    if c == 0: self.cuts.pop(0); c = 13
                    else: self.cuts[0] = c - min(c, n)
                    at = c
                d = bytes(self.msc_in[:min(n, at)]); del self.msc_in[:len(d)]; self.reply(q, d)
    def reply(self, seq, data=b'', status=0, sent=None):
        s = self.sock
        if s:
            try: s.sendall(struct.pack('>IIIIIiIIIIQ', 3, seq, 0, 0, 0, status, len(data) if sent is None else sent, 0, 0, 0, 0)[:48] + data)
            except OSError: pass
    def take(self, s, n):
        b = b''
        while len(b) < n:
            d = s.recv(n - len(b))
            if not d: raise OSError('closed')
            b += d
        return b
    def about(self):
        d = self.device(); cls = d[4:7]; vid, pid, bcd = struct.unpack('<HHH', d[8:14])
        return b'/sys/fake/1-1'.ljust(256, b'\0') + b'1-1'.ljust(32, b'\0') + struct.pack('>IIIHHH', 1, 2, 2, vid, pid, bcd) + cls + bytes([1, 1, 1 if self.mode == 'dfu' else 3])
    def serve(self):
        while True:
            s, _ = self.srv.accept(); s.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
            threading.Thread(target=self.client, args=(s,), daemon=True).start()
    def client(self, s):
        try:
            ver, op, _ = struct.unpack('>HHI', self.take(s, 8))
            if op == 0x8005: s.sendall(struct.pack('>HHII', ver, 5, 0, 1 if self.mode else 0) + ((self.about() + bytes(4 * (1 if self.mode == 'dfu' else 3))) if self.mode else b'')); s.close(); return
            self.take(s, 32)
            if not self.mode or self.sock: s.sendall(struct.pack('>HHI', ver, 3, 1)); s.close(); return
            self.sock = s; s.sendall(struct.pack('>HHI', ver, 3, 0) + self.about())
            while True:
                h = self.take(s, 48); cmd, seq, _, din, ep = struct.unpack('>IIIII', h[:20])
                if cmd == 2:
                    victim = struct.unpack('>I', h[20:24])[0]
                    with self.lock:
                        hit = False
                        for q in (self.reads, self.msc_reads):
                            for e in list(q):
                                if e[0] == victim: q.remove(e); hit = True
                    s.sendall(struct.pack('>IIIIIi', 4, seq, 0, 0, 0, -104 if hit else 0) + bytes(24)); continue
                n = struct.unpack('>I', h[24:28])[0]; data = b'' if din else self.take(s, n)
                with self.lock:
                    if ep == 0:
                        r = self.control(h[40:48], data)
                        if r == 'gone': raise OSError('gone')
                        if r is None: self.reply(seq, status=-32)
                        elif din: self.reply(seq, r)
                        else: self.reply(seq, sent=n)
                    elif ep == 2 and din: self.reads.append((seq, n)); self.pump()
                    elif ep == 3 and din: self.msc_reads.append((seq, n)); self.pump()
                    elif ep == 2:
                        self.reply(seq, sent=n)
                        for k in data.decode('latin1'):
                            if self.deaf: continue
                            if k == 'b': self.say('rebooting into DFU\r\n'); threading.Timer(.15, self.to_dfu).start()
                            elif k == 'h': self.keys()
                            else: self.errors.append('key ' + k)
                    elif ep == 3: self.reply(seq, sent=n); self.msc_write(data)
        except OSError: pass
        finally:
            if self.sock is s: self.sock = None
            s.close()
