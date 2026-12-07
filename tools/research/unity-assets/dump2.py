import sys
sys.path.insert(0, sys.argv[1])
from lib2 import *
ctx = Ctx(sys.argv[2], 'sharedassets9.assets'); sf = ctx.sf
pids = [int(x) for x in sys.argv[3].split(',')]
full = len(sys.argv) > 4 and sys.argv[4] == 'full'
def pm(m, ind):
    if m is None: print(ind + 'material None'); return
    print(ind + 'material %r shader=%r rq=%d kw=%r tags=%r' % (m['name'], m['shader'], m['rq'], m['keywords'], m['tags']))
    for k, t, sc, of in m['tex']:
        if t is not None or full: print(ind + '  tex %s = %s scale=%s off=%s' % (k, t, tuple(round(x,3) for x in sc), tuple(round(x,3) for x in of)))
    print(ind + '  floats ' + ', '.join('%s=%.5g' % (k, v) for k, v in m['floats']))
    print(ind + '  colors ' + ', '.join('%s=(%s)' % (k, ','.join('%.3g' % x for x in v)) for k, v in m['colors']))
def walk(f, gopid, depth):
    name, layer, comps = ctx.go(f, gopid)
    ind = '  ' * depth
    print(ind + 'GO %r layer=%d' % (name, layer))
    for c in comps:
        kind, f2, pid = ctx.comp_kind(f, c)
        if kind == 'Transform':
            t = ctx.tr(f2, pid)
            print(ind + '  Transform scale=%s pos=%s' % (tuple(round(x,4) for x in t['scale']), tuple(round(x,4) for x in t['pos'])))
            trchildren = t['children']
        elif kind == 'MeshFilter':
            r, off, cid = f2.reader(pid); r.pptr(); mp = r.pptr()
            print(ind + '  MeshFilter mesh=%s' % (ctx.mesh_info(f2, mp),))
        elif kind == 'MeshRenderer':
            mats = ctx.renderer_materials(f2, pid)
            print(ind + '  MeshRenderer %d material(s)' % len(mats))
            for mp in mats: pm(ctx.material(f2, mp), ind + '    ')
        elif kind == 'SphereCollider':
            r, off, cid = f2.reader(pid); r.pptr(); r.pptr(); trig = r.u8(); en = r.u8(); r.align(off); rad = r.f32(); ctr = r.fs(3)
            print(ind + '  SphereCollider radius=%.4g center=%s' % (rad, ctr))
        else:
            print(ind + '  ' + kind + ' (%s:%d)' % (os.path.basename(f2.path), pid))
    for ch in trchildren:
        f3, tp = ctx.env.resolve(f, ch)
        t = ctx.tr(f3, tp)
        f4, gp = ctx.env.resolve(f3, t['go'])
        walk(f4, gp, depth + 1)
for p in pids: walk(sf, p, 0); print()
