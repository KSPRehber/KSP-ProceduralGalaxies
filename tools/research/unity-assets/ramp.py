import sys
sys.path.insert(0, sys.argv[1])
from lib2 import *
ctx = Ctx(sys.argv[2], 'sharedassets9.assets'); sf = ctx.sf
def dxt1_block(b):
    c0 = b[0] | b[1] << 8; c1 = b[2] | b[3] << 8
    def rgb(c): return ((c >> 11 & 31) * 255 // 31, (c >> 5 & 63) * 255 // 63, (c & 31) * 255 // 31)
    return rgb(c0), rgb(c1)
for pid, (o, s, cid, si) in sf.objects.items():
    if cid != 28: continue
    r, off, _ = sf.reader(pid); name = r.s(off)
    if name not in sys.argv[3].split(','): continue
    r.i32(); r.u8(); r.align(off)
    w = r.i32(); h = r.i32(); size = r.i32(); fmt = r.i32(); mips = r.i32(); r.u8(); r.u8(); r.u8(); r.align(off)
    r.i32(); r.i32(); r.i32(); r.fs(6); r.i32(); r.i32()
    n = r.i32(); inline = bytes(r.b[r.p:r.p+n]); r.p += n; r.align(off); so = r.u32(); ss = r.u32(); sp = r.s(off)
    if n: data = inline
    else:
        with open(os.path.join(sys.argv[2], os.path.basename(sp)), 'rb') as fh: fh.seek(so); data = fh.read(ss)
    print(name, w, h, fmt)
    if fmt == 3:
        for y in range(h):
            print('  row', y, [tuple(data[(y*w+x)*3:(y*w+x)*3+3]) for x in range(0, w, w//8)] + [tuple(data[(y*w+w-1)*3:(y*w+w-1)*3+3])])
    if fmt == 10:
        bw = w // 4
        for by in (0, h//4 - 1):
            print('  blockrow', by, [dxt1_block(data[(by*bw+bx)*8:(by*bw+bx)*8+8])[0] for bx in range(0, bw, bw//8)])
