import sys
sys.path.insert(0, sys.argv[1])
from lib2 import *
ctx = Ctx(sys.argv[2], 'sharedassets9.assets'); sf = ctx.sf
def afg(pid):
    r, off = ctx.mb_body(sf, pid)
    d = {}
    d['mainCamera'] = r.pptr(); d['sunLight'] = r.pptr(); r.fs(3); r.fs(3)
    d['waveLength'] = tuple(round(x,4) for x in r.fs(4)); d['invWaveLength'] = tuple(round(x,3) for x in r.fs(4))
    for k in 'cameraHeight cameraHeight2 outerRadius outerRadius2 innerRadius innerRadius2 ESun Kr Km KrESun KmESun Kr4PI Km4PI scale scaleDepth scaleOverScaleDepth samples g g2 exposure camHeightUnderwater underwaterOpacityAltBase underwaterOpacityAltMult'.split():
        d[k] = round(r.f32(), 6)
    d['underwaterColorStart'] = tuple(round(x,3) for x in r.fs(4)); d['underwaterColorEnd'] = tuple(round(x,3) for x in r.fs(4))
    for k in 'lightDot dawnFactor underwaterDepth initialKrESun lerpKrESun'.split(): d[k] = round(r.f32(), 6)
    d['useKrESunLerp'] = r.u8(); r.align(off)
    d['oceanDepthRecip'] = r.f32(); d['pRadius'] = r.f32(); d['planet'] = r.pptr()
    d['doScale'] = r.u8(); r.align(off); d['scaleToApply'] = round(r.f32(), 6); d['DEBUG'] = r.u8()
    d['_end_ok'] = (r.p - off, sf.objects[pid][1])
    return d
def fader(pid):
    r, off = ctx.mb_body(sf, pid)
    cb = r.pptr(); fn = r.s(off); a = r.fs(4); rr = r.pptr()
    return dict(floatName=fn, fadeStart=a[0], fadeEnd=a[1], hqStart=a[2], hqEnd=a[3], end=(r.p-off, sf.objects[pid][1]))
def msd(pid):
    r, off = ctx.mb_body(sf, pid)
    t = r.pptr(); vn = r.s(off); return dict(target=t, valueName=vn, end=(r.p-off, sf.objects[pid][1]))
def mbgs(pid):
    r, off = ctx.mb_body(sf, pid)
    n = r.i32(); out = []
    for _ in range(n):
        idx = r.i32(); mats = [r.pptr() for _ in range(4)]
        out.append((idx, [ctx.material(sf, m)['name'] + ' / ' + str(ctx.material(sf, m)['shader']) if m[1] else None for m in mats]))
    upd = r.u8()
    return dict(swaps=out, updateWhenGameSettingsApplied=upd, end=(r.p-off, sf.objects[pid][1]))
def corona(pid):
    r, off = ctx.mb_body(sf, pid)
    cam = r.pptr(); rot = r.f32(); sp = r.i32(); ui = r.f32(); sx = r.f32(); sy = r.f32(); ss = r.f32()
    return dict(Rotation=rot, Speed=sp, updateInterval=ui, scaleLimitX=sx, scaleLimitY=sy, scaleSpeed=ss, end=(r.p-off, sf.objects[pid][1]))
def curve(r, off):
    n = r.i32(); ks = [tuple(round(x,3) for x in r.fs(3)) + (r.f32(), r.i32(), r.f32(), r.f32())[:0] for _ in range(n)]
    pre = r.i32(); post = r.i32(); rotord = r.i32(); return ks
def ssc(pid):
    r, off = ctx.mb_body(sf, pid)
    upt = r.u8(); r.align(off); sp = r.f32(); out = dict(usePlanetariumTime=upt, speedFactor=sp)
    for i in range(4):
        out['frequency%d' % i] = r.f32(); out['curve%d' % i] = curve(r, off)
    out['end'] = (r.p-off, sf.objects[pid][1]); return out
kind = sys.argv[3]
for p in sys.argv[4].split(','):
    print(p, globals()[kind](int(p)))
