import sys
from usf import *

TEXFMT = {1:'Alpha8',3:'RGB24',4:'RGBA32',5:'ARGB32',7:'RGB565',10:'DXT1',12:'DXT5',13:'RGBA4444',14:'BGRA32',24:'BC6H',25:'BC7',26:'BC4',27:'BC5',28:'DXT1Crunched',29:'DXT5Crunched',63:'R8',9:'R16',62:'RG16',17:'RGBAHalf',20:'RGBAFloat'}

class Ctx:
    def __init__(self, folder, main):
        self.env = Env(folder); self.sf = self.env.get(main)
        self._script_cache = {}
    def go(self, f, pid):
        r, off, cid = f.reader(pid); assert cid == 1
        n = r.i32(); comps = [r.pptr() for _ in range(n)]
        layer = r.u32(); name = r.s(off); return name, layer, comps
    def tr(self, f, pid):
        r, off, cid = f.reader(pid)
        goptr = r.pptr(); rot = r.fs(4); pos = r.fs(3); scale = r.fs(3)
        n = r.i32(); ch = [r.pptr() for _ in range(n)]; father = r.pptr()
        return dict(go=goptr, rot=rot, pos=pos, scale=scale, children=ch, father=father)
    def script_name(self, f, pid):
        r, off, cid = f.reader(pid)
        r.pptr(); r.u8(); r.align(off); sp = r.pptr()
        sfile, spid = self.env.resolve(f, sp)
        if spid is None: return '?'
        key = (sfile.path, spid)
        if key not in self._script_cache:
            rr, o2, c2 = sfile.reader(spid)
            nm = rr.s(o2); rr.i32(); rr.p += 16; cls = rr.s(o2); ns = rr.s(o2); asm = rr.s(o2)
            self._script_cache[key] = (ns + '.' if ns else '') + cls
        return self._script_cache[key]
    def mb_body(self, f, pid):
        """returns reader positioned after the MonoBehaviour header"""
        r, off, cid = f.reader(pid)
        r.pptr(); r.u8(); r.align(off); r.pptr(); r.s(off)
        return r, off
    def comp_kind(self, f, pptr):
        f2, pid = self.env.resolve(f, pptr)
        if pid is None: return None, None, None
        cid = f2.objects[pid][2]
        if cid == 114: return 'MB:' + self.script_name(f2, pid), f2, pid
        return {4:'Transform',33:'MeshFilter',23:'MeshRenderer',135:'SphereCollider',64:'MeshCollider',65:'BoxCollider',198:'ParticleSystem',199:'ParticleSystemRenderer',212:'SpriteRenderer',108:'Light',20:'Camera',95:'Animator',111:'Animation'}.get(cid, 'cls%d' % cid), f2, pid
    def name_of(self, f, pptr):
        f2, pid = self.env.resolve(f, pptr)
        if pid is None: return None
        r, off, cid = f2.reader(pid)
        try: return r.s(off)
        except Exception: return '?'
    def texture(self, f, pptr):
        f2, pid = self.env.resolve(f, pptr)
        if pid is None: return None
        r, off, cid = f2.reader(pid)
        if cid != 28: return ('cls%d' % cid, self.name_of(f, pptr))
        name = r.s(off); r.i32(); r.u8(); r.align(off)
        w = r.i32(); h = r.i32(); size = r.i32(); fmt = r.i32(); mips = r.i32(); readable = r.u8()
        return '%s %dx%d %s mips=%d%s' % (name, w, h, TEXFMT.get(fmt, fmt), mips, ' readable' if readable else '')
    def shader_name(self, f, pptr):
        f2, pid = self.env.resolve(f, pptr)
        if pid is None: return None
        r, off, cid = f2.reader(pid)
        nm = r.s(off)
        if nm: return nm
        import re
        size = f2.objects[pid][1]
        blob = bytes(f2.b[off:off + min(size, 400000)])
        m = re.search(rb'((?:Terrain|KSP|Legacy Shaders|Unlit|Particles|Hidden|Standard|Scaled|Sky|Custom|EVE)[ -~]{2,80})', blob)
        return m.group(1).decode() if m else '?'
    def material(self, f, pptr):
        f2, pid = self.env.resolve(f, pptr)
        if pid is None: return None
        r, off, cid = f2.reader(pid)
        name = r.s(off); sh = r.pptr(); kw = r.s(off); r.u32(); r.u8(); r.u8(); r.align(off); rq = r.i32()
        n = r.i32(); tags = [(r.s(off), r.s(off)) for _ in range(n)]
        n = r.i32(); dis = [r.s(off) for _ in range(n)]
        n = r.i32(); tex = []
        for _ in range(n):
            k = r.s(off); tp = r.pptr(); sc = r.fs(2); of = r.fs(2)
            tex.append((k, self.texture(f2, tp), sc, of))
        n = r.i32(); floats = [(r.s(off), r.f32()) for _ in range(n)]
        n = r.i32(); cols = [(r.s(off), r.fs(4)) for _ in range(n)]
        return dict(name=name, shader=self.shader_name(f2, sh), keywords=kw, rq=rq, tags=tags, tex=tex, floats=floats, colors=cols)
    def renderer_materials(self, f, pid):
        r, off, cid = f.reader(pid)
        r.pptr(); r.u8(); r.u8(); r.u8(); r.u8(); r.u8(); r.u8(); r.u8(); r.u8(); r.align(off)
        r.u32(); r.i32(); r.u16(); r.u16(); r.fs(4); r.fs(4)
        n = r.i32(); return [r.pptr() for _ in range(n)]
    def mesh_info(self, f, pptr):
        f2, pid = self.env.resolve(f, pptr)
        if pid is None: return None
        r, off, cid = f2.reader(pid)
        name = r.s(off); n = r.i32(); subs = []
        for _ in range(n):
            fb = r.u32(); ic = r.u32(); topo = r.i32(); bv = r.u32(); fv = r.u32(); vc = r.u32(); c = r.fs(3); e = r.fs(3)
            subs.append(dict(indexCount=ic, vertexCount=vc, center=c, extent=e))
        return name, subs, '%s:%d' % (os.path.basename(f2.path), pid)
