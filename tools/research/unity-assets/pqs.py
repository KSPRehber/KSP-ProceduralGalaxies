import sys, collections
sys.path.insert(0, sys.argv[1])
from lib2 import *
ctx = Ctx(sys.argv[2], 'sharedassets9.assets'); sf = ctx.sf
def walk(f, gopid, depth, acc):
    name, layer, comps = ctx.go(f, gopid)
    kinds = []
    ch = []
    for c in comps:
        k, f2, pid = ctx.comp_kind(f, c)
        if k == 'Transform': ch = ctx.tr(f2, pid)['children']
        else: kinds.append(k.replace('MB:', ''))
    if 'PQS' in kinds and depth > 0: acc.append(('  ' * depth) + 'CHILD PQS GO %r' % name)
    for k in kinds:
        if k != 'PQS' or depth == 0: acc.append(('  ' * depth) + k + ('' if depth == 0 else ' @' + name))
    for c in ch:
        f3, tp = ctx.env.resolve(f, c); t = ctx.tr(f3, tp); f4, gp = ctx.env.resolve(f3, t['go']); walk(f4, gp, depth + 1, acc)
for spec in sys.argv[3].split(','):
    nm, pid = spec.split(':'); acc = []
    walk(sf, int(pid), 0, acc)
    mods = collections.Counter(a.strip().split(' @')[0] for a in acc if not a.strip().startswith('CHILD'))
    childs = [a.strip() for a in acc if a.strip().startswith('CHILD')]
    print(nm, 'children-PQS:', childs, '| mods:', ', '.join('%s%s' % (k, '' if v == 1 else 'x%d' % v) for k, v in sorted(mods.items()) if k not in ('PQS',)))
