import sys
sys.path.insert(0, sys.argv[1])
from lib2 import *
ctx = Ctx(sys.argv[2], 'sharedassets9.assets'); sf = ctx.sf
want = set(sys.argv[3].split(','))
for pid, (o, s, cid, si) in sf.objects.items():
    if cid != 21: continue
    r, off, _ = sf.reader(pid)
    if r.s(off) not in want: continue
    m = ctx.material(sf, (0, pid))
    print(m['name'], m['shader'])
    for k, t, sc, of in m['tex']: print('  tex', k, t, sc)
    print('  floats', ', '.join('%s=%.4g' % kv for kv in m['floats']))
    print('  colors', ', '.join('%s=(%s)' % (k, ','.join('%.3g' % x for x in v)) for k, v in m['colors']))
