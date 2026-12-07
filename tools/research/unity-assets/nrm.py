import sys
sys.path.insert(0, sys.argv[1])
from lib2 import *
ctx = Ctx(sys.argv[2], 'sharedassets9.assets'); sf = ctx.sf
def c565(c): return ((c >> 11 & 31) * 255 // 31, (c >> 5 & 63) * 255 // 63, (c & 31) * 255 // 31)
for pid, (o, s, cid, si) in sf.objects.items():
    if cid != 28: continue
    r, off, _ = sf.reader(pid); name = r.s(off)
    if name not in sys.argv[3].split(','): continue
    r.i32(); r.u8(); r.align(off)
    w = r.i32(); h = r.i32(); size = r.i32(); fmt = r.i32(); mips = r.i32(); r.u8(); r.u8(); r.u8(); r.align(off)
    r.i32(); r.i32(); r.i32(); r.fs(6); r.i32(); r.i32()
    n = r.i32(); r.p += n; r.align(off); so = r.u32(); ss = r.u32(); sp = r.s(off)
    with open(os.path.join(sys.argv[2], os.path.basename(sp)), 'rb') as fh: fh.seek(so); data = fh.read(min(ss, 4*1024*1024))
    bw = w // 4; samples = []
    import random
    rnd = random.Random(1)
    for _ in range(12):
        bx = rnd.randrange(bw); by = rnd.randrange(h // 4); i = (by * bw + bx) * 16
        if i + 16 > len(data): continue
        a0, a1 = data[i], data[i+1]
        c0 = data[i+8] | data[i+9] << 8; c1 = data[i+10] | data[i+11] << 8
        samples.append(('a', a0, a1, 'c0', c565(c0), 'c1', c565(c1)))
    print(name, w, h, fmt)
    for s_ in samples[:8]: print('   ', s_)
