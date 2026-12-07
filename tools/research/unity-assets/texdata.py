import sys
sys.path.insert(0, sys.argv[1])
from lib2 import *
ctx = Ctx(sys.argv[2], 'sharedassets9.assets'); sf = ctx.sf
want = set(sys.argv[3].split(','))
for pid, (o, s, cid, si) in sf.objects.items():
    if cid != 28: continue
    r, off, _ = sf.reader(pid)
    name = r.s(off)
    if name not in want: continue
    r.i32(); r.u8(); r.align(off)
    w = r.i32(); h = r.i32(); size = r.i32(); fmt = r.i32(); mips = r.i32(); rd = r.u8(); ign = r.u8(); stm = r.u8(); r.align(off)
    prio = r.i32(); ic = r.i32(); dim = r.i32(); ts = (r.i32(), r.i32(), r.f32(), r.i32(), r.i32(), r.i32()); lmf = r.i32(); cs = r.i32()
    n = r.i32(); inline = bytes(r.b[r.p:r.p+n]); r.p += n; r.align(off)
    so = r.u32(); ss = r.u32(); sp = r.s(off)
    print(name, pid, w, h, fmt, 'mips', mips, 'readable', rd, 'filter/aniso/bias/wrapUVW', ts, 'colorSpace', cs, 'inline', n, 'stream', so, ss, sp)
    if w == 2 and fmt == 4:
        data = inline if n else open(os.path.join(sys.argv[2], os.path.basename(sp)), 'rb').read()[0:0]
        if not n:
            with open(os.path.join(sys.argv[2], os.path.basename(sp)), 'rb') as fh: fh.seek(so); data = fh.read(w*h*4)
        rows = []
        for y in range(0, h, 256):
            a = data[(y*w)*4:(y*w)*4+8]
            rows.append((y, tuple(a[0:4]), tuple(a[4:8])))
        for row in rows: print('   y=%4d px0=%s px1=%s' % row)
