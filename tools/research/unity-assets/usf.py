"""Minimal reader for Unity 2019.4 serialized files (format version 21, no type tree). Own code, read-only."""
import mmap, struct, os

class R:
    def __init__(self, buf, pos):
        self.b = buf; self.p = pos
    def u8(self):
        v = self.b[self.p]; self.p += 1; return v
    def i16(self):
        v = struct.unpack_from('<h', self.b, self.p)[0]; self.p += 2; return v
    def u16(self):
        v = struct.unpack_from('<H', self.b, self.p)[0]; self.p += 2; return v
    def i32(self):
        v = struct.unpack_from('<i', self.b, self.p)[0]; self.p += 4; return v
    def u32(self):
        v = struct.unpack_from('<I', self.b, self.p)[0]; self.p += 4; return v
    def i64(self):
        v = struct.unpack_from('<q', self.b, self.p)[0]; self.p += 8; return v
    def f32(self):
        v = struct.unpack_from('<f', self.b, self.p)[0]; self.p += 4; return v
    def fs(self, n):
        v = struct.unpack_from('<%df' % n, self.b, self.p); self.p += 4 * n; return v
    def align(self, rel=0):
        self.p = rel + ((self.p - rel + 3) & ~3)
    def cstr(self):
        e = self.b.find(b'\0', self.p); s = bytes(self.b[self.p:e]).decode('utf-8', 'replace'); self.p = e + 1; return s
    def s(self, rel):
        n = self.i32()
        if n < 0 or n > 10_000_000: raise ValueError('bad string len %d at %d' % (n, self.p))
        v = bytes(self.b[self.p:self.p + n]).decode('utf-8', 'replace'); self.p += n; self.align(rel); return v
    def pptr(self):
        return (self.i32(), self.i64())

class SFile:
    def __init__(self, path):
        self.path = path
        self.f = open(path, 'rb')
        self.b = mmap.mmap(self.f.fileno(), 0, access=mmap.ACCESS_READ)
        msize, fsize, ver, doff = struct.unpack_from('>IIII', self.b, 0)
        assert ver == 21, ver
        self.data_offset = doff
        r = R(self.b, 20)
        self.unity = r.cstr(); self.platform = r.i32(); tt = r.u8(); assert tt == 0
        ntypes = r.i32(); self.types = []
        for _ in range(ntypes):
            cid = r.i32(); stripped = r.u8(); sidx = r.i16()
            if cid == 114: r.p += 16
            r.p += 16
            self.types.append((cid, sidx))
        nobj = r.i32(); self.objects = {}
        for _ in range(nobj):
            r.align(0); pid = r.i64(); start = r.u32(); size = r.u32(); tidx = r.i32()
            self.objects[pid] = (doff + start, size, self.types[tidx][0], self.types[tidx][1])
        nscripts = r.i32(); self.scripts = []
        for _ in range(nscripts):
            fi = r.i32(); r.align(0); lid = r.i64(); self.scripts.append((fi, lid))
        next_ = r.i32(); self.externals = []
        for _ in range(next_):
            r.cstr(); r.p += 16; r.i32(); self.externals.append(r.cstr())

    def reader(self, pid):
        off, size, cid, sidx = self.objects[pid]
        return R(self.b, off), off, cid

class Env:
    def __init__(self, folder):
        self.folder = folder; self.files = {}
    def get(self, name):
        base = os.path.basename(name)
        if base not in self.files:
            p = os.path.join(self.folder, base)
            if not os.path.exists(p): p = os.path.join(self.folder, 'Resources', base)
            if not os.path.exists(p): return None
            self.files[base] = SFile(p)
        return self.files[base]
    def resolve(self, sf, pptr):
        fid, pid = pptr
        if pid == 0: return None, None
        if fid == 0: f = sf
        else: f = self.get(sf.externals[fid - 1])
        if f is None or pid not in f.objects: return f, None
        return f, pid
