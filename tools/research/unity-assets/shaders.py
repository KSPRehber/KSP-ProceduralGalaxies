import sys, re
sys.path.insert(0, sys.argv[1])
from lib2 import *
ctx = Ctx(sys.argv[2], 'sharedassets9.assets'); sf = ctx.sf
TYPES = {0:'Color',1:'Vector',2:'Float',3:'Range',4:'Texture'}
def props(f, pid):
    r, off, cid = f.reader(pid)
    nm = r.s(off)
    n = r.i32(); out = []
    for _ in range(n):
        name = r.s(off); desc = r.s(off); na = r.i32(); attrs = [r.s(off) for _ in range(na)]
        t = r.i32(); flags = r.u32(); dv = r.fs(4); dt = r.s(off); dim = r.i32()
        out.append((name, desc, TYPES.get(t, t), dv if t != 4 else dt))
    size = f.objects[pid][1]
    blob = bytes(f.b[off:off+size])
    # parsed-form name: look for strings that look like shader paths
    names = set(m.group(1).decode() for m in re.finditer(rb'\x00\x00\x00([A-Z][A-Za-z0-9 ()_\-]+/[A-Za-z0-9 ()_\-/]+)\x00', blob))
    return nm, out, names, size
# materials of interest: find by name
want = set(sys.argv[3].split(','))
seen = set()
for pid, (o, s, cid, si) in sf.objects.items():
    if cid != 21: continue
    r, off, _ = sf.reader(pid)
    name = r.s(off)
    if name not in want: continue
    sh = r.pptr()
    f2, spid = ctx.env.resolve(sf, sh)
    key = (f2.path if f2 else None, spid)
    print('material', name, 'shader pptr', sh, '->', os.path.basename(f2.path) if f2 else None, spid)
    if spid is None or key in seen: continue
    seen.add(key)
    nm, pr, names, size = props(f2, spid)
    print('  shader m_Name=%r size=%d candidate names=%s' % (nm, size, sorted(names)[:6]))
    for p in pr: print('   ', p)
