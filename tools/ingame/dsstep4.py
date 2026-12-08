"""Deep-sky plan steps 0 and 4 in game: black holes, with and without Singularity (docs/deep-sky-plan.md), through
Dev/DeepSkyProbe.cs (/deepsky/blackholes, /deepsky/blackholes/settings, /deepsky/blackholes/old-look,
/deepsky/blackholes/recapture, /deepsky/singularity-config, /deepsky/memory) and the map, travel and P5 routes.

Install: Looks-Singularity (a copy of Almost-Stock with Singularity 0.994), or the same copy with Singularity's folder moved
out for `nosing`. Save: pgblackhole only, a copy of pgtravel that `setup` makes fresh. The script never loads pgtest or
pgrings and refuses to run while either is loaded.

Writes dsstep4.json and shots/ to PG_TEST_OUT (default tools/ingame/out/dsstep4). Each check prints PASS or FAIL; RECORD lines
are for a person to judge (the pictures).

Usage: python3 dsstep4.py <case> [<case> ...]
  setup    copies pgtravel to pgblackhole and loads it in the Tracking Station; Singularity found and ready
  look     D0.6 and the plain look: the black-hole system (PG 421.-1.1-378, 8.2 M_sun) in group 0, lensing off: its star
           as before the fix (a disk at the colour table's 1 000 K end) and now (black), colours read and pictured
  live     D0.1 and D0.2: lensing on. Group 0: attached when the camera is at the black hole (one object, one sphere, the
           body's mesh hidden), Singularity's own sky copy against ours (pictures), detached when the camera goes home and
           attached again when it comes back; a normal star loaded over it: nothing left (objects, spheres), the mesh shown,
           no exceptions over 300 frames. Group 1: the same black hole loaded there, attached at PGSlot40, the group unloaded:
           nothing left
  flight   the black hole loaded from the galaxy map in flight (home vessel): attached in map view at it, detached when
           another star is loaded over it; loaded again and the vessel put on a 2 000 km orbit of it: attached in flight
           (pictures from the flight camera and map view)
  cost     D0.3: frame time, Mono, render textures and the process's resident memory with Singularity and no black hole on
           screen, with one attached (cubemaps 2048, then 1024)
  disc     the accretion disc setting: on (a dim generated disc, picture), off again
  nosing   with Singularity's folder moved out of GameData: not present, the black look, no exceptions
Order: setup look live flight cost disc; nosing on its own install state.
"""
import json, os, re, shutil, subprocess, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
os.environ.setdefault("PG_TEST_OUT", os.path.join(HERE, "out", "dsstep4"))
sys.path.insert(0, HERE)
import p4step2 as s2   # noqa: E402

OUT = os.environ["PG_TEST_OUT"]
os.makedirs(OUT + "/shots", exist_ok=True)
s2.OUT = OUT
s2.JSON = os.path.join(OUT, "dsstep4.json")
s2.R = json.load(open(s2.JSON)) if os.path.exists(s2.JSON) else {}
log, verdict, record, call, tp, active = s2.log, s2.verdict, s2.record, s2.call, s2.tp, s2.active
ksp, status, pg = s2.ksp, s2.status, s2.pg
CASES = [a for a in sys.argv[1:] if not a.startswith("--")]

SOURCE, SAVE = "pgtravel", "pgblackhole"
BH = "G92678FBC1719A9CB/S421.-1.1/378"     # PG 421.-1.1-378: a black hole of 8.2 M_sun (docs/p5-plan.md), one icy planet
L, G = s2.L, s2.G
s2.SAVE = SAVE


def guard(name=SAVE):
    st = ksp.state()
    if not st.get("save") and os.path.isdir(os.path.join(ksp.root, "saves", name)):
        ksp.load_save(name, scene="TRACKSTATION"); time.sleep(8)    # a fresh launch sits at the main menu
        st = ksp.state()
    if st.get("save") in s2.FORBIDDEN:
        raise SystemExit("Refusing: the loaded save is " + str(st.get("save")) + ".")
    ksp.guard_save([name])


s2.guard = guard


def bh():
    return call("/deepsky/blackholes")


def sing():
    return bh().get("singularity") or {}


def star(slot, d=None):
    for s in (d or bh()).get("stars") or []:
        if s.get("slot") == slot:
            return s
    return {}


def entry(slot, d=None):
    for e in ((d or bh()).get("singularity") or {}).get("slots") or []:
        if e.get("slot") == slot:
            return e
    return {}


def settings(**kw):
    return call("/deepsky/blackholes/settings", {k: ("true" if v else "false") if isinstance(v, bool) else v for k, v in kw.items()})


def camera(body, radii=8, heading=30, pitch=20):
    return call("/map-camera", {"body": body, "distanceRadii": radii, "headingDeg": heading, "pitchDeg": pitch})


def shot(name, wait=1.5):
    time.sleep(wait)
    s2.shot(name)


def wait_for(pred, timeout=20, step=0.5):
    t0, d = time.time(), {}
    while time.time() - t0 < timeout:
        d = bh()
        if pred(d):
            return d, True
        time.sleep(step)
    return d, False


def rgb(s):
    try:
        return [float(x) for x in s.split(",")[:3]]
    except Exception:
        return None


def errs_check(key, mark):
    e = s2.errors_since(mark)
    ex = s2.exceptions(e)
    verdict(key, not ex, ex[:4] if ex else "0 exception lines")
    return e


def materialize(star_id, group=0, settle=10):
    s2.to_ts()
    m = pg("/materialize", {"star": star_id, "group": group})
    time.sleep(settle)
    return m


def system_in(group):
    for g in (s2.galaxy().get("groups") or []):
        if g.get("group") == group:
            return g.get("system")
    return None


def our_pid():
    root = os.path.realpath(ksp.root)
    for line in subprocess.run(["pgrep", "-x", "KSP_x64.exe"], capture_output=True, text=True).stdout.split():
        try:
            if os.path.realpath(os.readlink("/proc/%s/cwd" % line)) == root:
                return int(line)
        except OSError:
            pass
    return None


def rss_mb():
    pid = our_pid()
    if pid is None:
        return None
    for line in open("/proc/%d/status" % pid):
        if line.startswith("VmRSS:"):
            return int(line.split()[1]) / 1024
    return None


def frametime(seconds=5):
    time.sleep(seconds)
    return call("/p5/frametime")


# ------------------------------------------------------------------ cases

def setup():
    if ksp.state().get("save") == SAVE:
        s2.scene("MAINMENU", save=False); time.sleep(5)
    src, dst = os.path.join(ksp.root, "saves", SOURCE), os.path.join(ksp.root, "saves", SAVE)
    if os.path.isdir(dst):
        shutil.rmtree(dst)
    shutil.copytree(src, dst, ignore=shutil.ignore_patterns("Backup", "*.loadmeta"))
    ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(8)
    guard()
    s = sing()
    log("setup", {"save": ksp.state().get("save"), "groups": s2.galaxy().get("groups"), "singularity": s})
    verdict("setup.present", s.get("present") is True and s.get("active") is True and not s.get("failure"), s)
    d, ok = wait_for(lambda d: (d.get("singularity") or {}).get("ready"), timeout=30)
    verdict("setup.ready", ok, "Singularity's scene init done (sky copy and scene buffer made)")
    vs = [(v.get("name"), v.get("mainBody"), v.get("situation")) for v in s2.state().get("vessels", [])]
    log("setup.vessels", vs)


def look():
    guard()
    mark = ksp.mark("ds4-look")
    settings(lensing=False)
    log("look.materialize", materialize(BH, 0))
    verdict("look.loaded", system_in(0) == BH, "group 0 shows " + str(system_in(0)))
    camera("PGSlot00", radii=6)
    after = {}
    for old in (True, False):
        d = call("/deepsky/blackholes/old-look", {"on": "true" if old else "false"})
        st = star("PGSlot00", d)
        after["old" if old else "now"] = st
        shot("look-%s" % ("before-fix" if old else "now"), wait=2)
    log("look.stars", after)
    before, now = after["old"], after["now"]
    c0, c1 = rgb((before.get("colours") or {}).get("_EmitColor0", "")), rgb((now.get("colours") or {}).get("_EmitColor0", ""))
    verdict("look.kind", now.get("kind") == "BlackHole" and now.get("radiusM", 0) > 0, "%s, radius %s m" % (now.get("kind"), now.get("radiusM")))
    verdict("look.beforeWasRed", c0 is not None and c0[0] > 0.05 and c0[0] >= c0[1] >= c0[2], "before the fix _EmitColor0 = %s" % c0)
    verdict("look.nowBlack", c1 is not None and max(c1) < 1e-3 and all(max(rgb(v) or [1]) < 1e-3 for k, v in (now.get("colours") or {}).items() if k != "_Color"),
            "now %s" % now.get("colours"))
    verdict("look.noCorona", all(not c.get("enabled") or (c.get("vertexTint") in (None, "0,0,0")) for c in now.get("coronas") or []), now.get("coronas"))
    verdict("look.meshShown", now.get("meshShown") is True, "without lensing the black body is drawn")
    record("look", "shots/look-before-fix.png (the old red disk) and shots/look-now.png (black)")
    settings(lensing=True)
    errs_check("look.noExceptions", mark)


def live():
    guard()
    if system_in(0) != BH:
        materialize(BH, 0)
    settings(lensing=True, autoCapture=True)
    # Group 0: attached when the camera is at the black hole.
    mark = ksp.mark("ds4-live-g0")
    camera("PGSlot00", radii=6)
    d, ok = wait_for(lambda d: entry("PGSlot00", d).get("attached"), timeout=20)
    s = d.get("singularity") or {}
    e = entry("PGSlot00", d)
    log("live.g0", s)
    verdict("live.g0.attached", ok and s.get("loadedObjects") == 1 and s.get("spheres") == 1, "objects %s, spheres %s" % (s.get("loadedObjects"), s.get("spheres")))
    verdict("live.g0.gravity", e.get("gravity") is not None and abs(e["gravity"] - (e["radiusM"] / 30000.0) ** 2) < 1e-6,
            "gravity %s for radius %s m (enclosing %s scaled units)" % (e.get("gravity"), e.get("radiusM"), e.get("enclosingScaled")))
    verdict("live.g0.meshHidden", e.get("scaledMeshShown") is False, "Singularity hides the body's mesh")
    time.sleep(2)
    verdict("live.g0.captured", (sing().get("captures") or 0) >= 1, "captures %s, last %.1f ms" % (sing().get("captures"), sing().get("lastCaptureMs") or 0))
    for r in (40, 12, 4):
        camera("PGSlot00", radii=r, heading=30, pitch=15)
        shot("live-g0-%dR" % r, wait=2.5)
    # D0.2: Singularity's own copy of the sky (a fresh scene, where it captures again and we do not), then ours. Ours is
    # rendered into Singularity's own cubemap, so its copy can only be seen before our first capture in a scene.
    settings(autoCapture=False)
    s2.scene("SPACECENTER"); time.sleep(4)
    s2.scene("TRACKSTATION"); time.sleep(8)
    camera("PGSlot00", radii=12, heading=30, pitch=15)
    d, _ = wait_for(lambda d: entry("PGSlot00", d).get("attached"), timeout=30)
    before = sing().get("captures")
    shot("d02-singularity-own-copy", wait=4)
    call("/deepsky/blackholes/recapture", {})
    time.sleep(1)
    verdict("live.d02.recaptured", (sing().get("captures") or 0) > (before or 0), "captures %s -> %s, %.1f ms" % (before, sing().get("captures"), sing().get("lastCaptureMs") or 0))
    shot("d02-our-copy", wait=3)
    settings(autoCapture=True)
    record("live.d02", "shots/d02-singularity-own-copy.png against shots/d02-our-copy.png: ours should bend our stars and band")
    # Camera home: detached; back: attached again.
    camera("Kerbin", radii=6)
    d, ok = wait_for(lambda d: not entry("PGSlot00", d).get("attached") and (d.get("singularity") or {}).get("spheres") == 0, timeout=20)
    verdict("live.g0.detachedAway", ok and (d.get("singularity") or {}).get("loadedObjects") == 0,
            "camera at Kerbin: objects %s, spheres %s" % ((d.get("singularity") or {}).get("loadedObjects"), (d.get("singularity") or {}).get("spheres")))
    camera("PGSlot00", radii=8)
    d, ok = wait_for(lambda d: entry("PGSlot00", d).get("attached"), timeout=20)
    verdict("live.g0.attachedAgain", ok and (d.get("singularity") or {}).get("spheres") == 1, d.get("singularity"))
    # A normal star over it.
    materialize(L, 0)
    camera("PGSlot00", radii=8)
    time.sleep(6)   # about 300 frames and more
    d = bh()
    s = d.get("singularity") or {}
    verdict("live.g0.removed", not s.get("slots") and s.get("loadedObjects") == 0 and s.get("spheres") == 0,
            "after L: slots %s, objects %s, spheres %s" % (s.get("slots"), s.get("loadedObjects"), s.get("spheres")))
    verdict("live.g0.meshBack", star("PGSlot00", d).get("meshShown") is True and star("PGSlot00", d).get("kind") != "BlackHole",
            star("PGSlot00", d))
    shot("live-g0-normal-star-after", wait=1)
    errs_check("live.g0.noExceptions", mark)
    # Group 1.
    mark = ksp.mark("ds4-live-g1")
    log("live.g1.materialize", materialize(BH, 1))
    verdict("live.g1.loaded", system_in(1) == BH, "group 1 shows " + str(system_in(1)))
    camera("PGSlot40", radii=8)
    d, ok = wait_for(lambda d: entry("PGSlot40", d).get("attached"), timeout=20)
    s = d.get("singularity") or {}
    verdict("live.g1.attached", ok and s.get("loadedObjects") == 1 and s.get("spheres") == 1 and entry("PGSlot40", d).get("scaledMeshShown") is False, s)
    shot("live-g1-8R", wait=2.5)
    record("live.g1", "with group 0 holding a system the map camera does not get close to group 1's black hole (finding B-2)")
    call("/gmap/unload", {"group": 1})
    time.sleep(6)
    s = sing()
    verdict("live.g1.unloaded", not s.get("slots") and s.get("loadedObjects") == 0 and s.get("spheres") == 0, s)
    errs_check("live.g1.noExceptions", mark)


def flight():
    """In flight: the black hole loaded by the galaxy map's loader into group 0 (group 1 empty: a black hole in group 1 is
    not drawn up close while group 0 holds a system, see dsstep4 findings), attached in map view at it, detached when
    another star is loaded over it; loaded again and the vessel put on a 50 000 km orbit (stock refuses to save on a
    2 000 km one: 49 824 g read in free fall): attached in flight, pictures from map view."""
    guard()
    s2.to_ts()
    if system_in(1) is not None:
        call("/gmap/unload", {"group": 1}); time.sleep(4)
    if system_in(0) != L:
        materialize(L, 0)
    home = [v for v in s2.state().get("vessels", []) if v.get("mainBody") == "Kerbin" and v.get("situation") == "ORBITING"]
    verdict("flight.vessel", bool(home), [v.get("name") for v in home])
    if not home:
        return
    s2.fly(home[0]["name"])
    mark = ksp.mark("ds4-flight")
    log("flight.mapLoad", call("/gmap/load", {"star": BH, "group": 0})); time.sleep(4)
    verdict("flight.loaded", system_in(0) == BH, "group 0 shows %s" % system_in(0))
    slot = "PGSlot00"
    call("/map", {"on": "true"}); time.sleep(3)
    camera(slot, radii=8)
    d, ok = wait_for(lambda d: entry(slot, d).get("attached"), timeout=20)
    verdict("flight.mapAttached", ok and (d.get("singularity") or {}).get("spheres") == 1, d.get("singularity"))
    shot("flight-map-bh-8R", wait=3)
    call("/map", {"on": "false"}); time.sleep(2)
    log("flight.mapLoadOther", call("/gmap/load", {"star": G, "group": 0})); time.sleep(4)
    s = sing()
    verdict("flight.replaced", system_in(0) == G and not s.get("slots") and s.get("spheres") == 0 and s.get("loadedObjects") == 0, s)
    log("flight.mapLoadAgain", call("/gmap/load", {"star": BH, "group": 0})); time.sleep(4)
    log("flight.teleport", tp("teleport", {"shape": "circular", "body": slot, "altitudeM": 50000000}).get("message"))
    s2.wait_unpacked(30); time.sleep(4)
    a = active()
    g = (s2.state().get("active") or {}).get("geeForce")
    verdict("flight.orbit", a.get("mainBody") == slot, "around %s, %s, geeForce %s" % (a.get("mainBody"), a.get("situation"), g))
    d, ok = wait_for(lambda d: entry(slot, d).get("attached"), timeout=20)
    verdict("flight.attached", ok, d.get("singularity"))
    log("flight.frametime", call("/p5/frametime"))
    call("/map", {"on": "true"}); time.sleep(3)
    for r in (3, 12):
        camera(slot, radii=r, heading=60, pitch=20)
        shot("flight-50000km-map-%dR" % r, wait=3)
    call("/map", {"on": "false"}); time.sleep(2)
    errs_check("flight.noExceptions", mark)
    record("flight", "shots/flight-map-bh-8R.png and flight-50000km-map-*.png: the lensing in flight map view")
    ksp.change_scene("TRACKSTATION", save=False); time.sleep(8)


def cost():
    guard()
    s2.to_ts()
    if system_in(1) is not None:
        call("/gmap/unload", {"group": 1}); time.sleep(4)
    if system_in(0) != BH:
        materialize(BH, 0)
    out = {}
    for res in (2048, 1024):
        call("/deepsky/singularity-config", {"galaxyCubemapResolution": res, "objectCubemapResolution": res})
        s2.scene("SPACECENTER"); time.sleep(4)
        s2.scene("TRACKSTATION"); time.sleep(8)
        camera("Kerbin", radii=6)
        wait_for(lambda d: (d.get("singularity") or {}).get("spheres") == 0, timeout=20)
        off = {"frame": frametime(6), "memory": call("/deepsky/memory"), "rssMb": rss_mb(), "sing": sing()}
        camera("PGSlot00", radii=10)
        wait_for(lambda d: entry("PGSlot00", d).get("attached"), timeout=20)
        on = {"frame": frametime(6), "memory": call("/deepsky/memory"), "rssMb": rss_mb(), "sing": sing()}
        out[res] = {"noBlackHoleOnScreen": off, "blackHoleOnScreen": on}
        log("cost.%d" % res, {k: {"frame": v["frame"], "rssMb": v["rssMb"], "rtMb": v["memory"].get("renderTextureMb"),
                                  "cubeMb": v["memory"].get("cubemapMb"), "monoMb": v["memory"].get("monoUsedMb"),
                                  "objectRes": v["sing"].get("objectCubemapResolution")} for k, v in out[res].items()})
        verdict("cost.%d.resolution" % res, on["sing"].get("objectCubemapResolution") == res and on["sing"].get("galaxyCubemapResolution") == res,
                "Singularity's resolutions %s / %s" % (on["sing"].get("galaxyCubemapResolution"), on["sing"].get("objectCubemapResolution")))
        rt = (on["memory"].get("renderTextureMb") or 0) - (off["memory"].get("renderTextureMb") or 0)
        record("cost.%d" % res, "render textures +%.0f MB with the black hole attached; RSS %s -> %s MB" % (rt, off["rssMb"], on["rssMb"]))
    call("/deepsky/singularity-config", {"galaxyCubemapResolution": 2048, "objectCubemapResolution": 2048})


def disc():
    guard()
    s2.to_ts()
    if system_in(1) is not None:
        call("/gmap/unload", {"group": 1}); time.sleep(4)
    if system_in(0) != BH:
        materialize(BH, 0)
    mark = ksp.mark("ds4-disc")
    settings(discs=True)
    camera("PGSlot00", radii=14, heading=30, pitch=12)
    d, ok = wait_for(lambda d: entry("PGSlot00", d).get("attached"), timeout=20)
    verdict("disc.attached", ok, d.get("singularity"))
    disc_png = os.path.join(ksp.root, "GameData", "ProceduralGalaxies", "PluginData", "BlackHoles", "disc.png")
    verdict("disc.image", os.path.isfile(disc_png), disc_png)
    for r, p in ((14, 12), (30, 25)):
        camera("PGSlot00", radii=r, heading=30, pitch=p)
        shot("disc-%dR" % r, wait=3)
    settings(discs=False)
    camera("PGSlot00", radii=14, heading=30, pitch=12)
    wait_for(lambda d: entry("PGSlot00", d).get("attached"), timeout=20)
    shot("disc-off-14R", wait=3)
    errs_check("disc.noExceptions", mark)
    record("disc", "shots/disc-*.png: a dim disc with the setting on, none off")


def nosing():
    guard()
    s2.to_ts()
    mark = ksp.mark("ds4-nosing")
    s = sing()
    verdict("nosing.absent", s.get("present") is False and s.get("spheres") == 0, s)
    if system_in(0) != BH:
        materialize(BH, 0)
    camera("PGSlot00", radii=6)
    time.sleep(3)
    st = star("PGSlot00")
    c = rgb((st.get("colours") or {}).get("_EmitColor0", ""))
    verdict("nosing.black", st.get("kind") == "BlackHole" and c is not None and max(c) < 1e-3 and st.get("meshShown") is True, st)
    shot("nosing-black-6R", wait=2)
    materialize(L, 0)
    time.sleep(3)
    errs_check("nosing.noExceptions", mark)


def flightdiag():
    """Why the black hole the vessel orbits is not drawn in flight map view; and stock's save gate at each orbit."""
    guard()
    s2.to_ts()
    if system_in(1) != BH:
        if system_in(0) != L:
            materialize(L, 0)
        materialize(BH, 1)
    home = [v for v in s2.state().get("vessels", []) if v.get("mainBody") == "Kerbin" and v.get("situation") == "ORBITING"]
    s2.fly(home[0]["name"])
    for alt in (2000000, 50000000):
        log("diag.%d.teleport" % alt, tp("teleport", {"shape": "circular", "body": "PGSlot40", "altitudeM": alt}).get("message"))
        s2.wait_unpacked(30); time.sleep(4)
        a = active()
        g = (s2.state().get("active") or {}).get("geeForce")
        call("/map", {"on": "true"}); time.sleep(3)
        camera("PGSlot40", radii=3, heading=60, pitch=20)
        time.sleep(3)
        d = bh()
        log("diag.%d" % alt, {"orbitBody": a.get("mainBody"), "sma": a.get("sma"), "geeForce": g, "star": star("PGSlot40", d),
                              "singularity": entry("PGSlot40", d)})
        shot("diag-%dkm-map-3R" % (alt // 1000), wait=1)
        call("/map", {"on": "false"}); time.sleep(2)
        record("diag.%d" % alt, "geeForce %s; PGSlot40 visible=%s camDistance=%s" % (g, star("PGSlot40", d).get("visible"), star("PGSlot40", d).get("camDistance")))
    ksp.change_scene("TRACKSTATION", save=False); time.sleep(8)
    # Is the black hole still drawn in the Tracking Station after the flight (and after one more scene)?
    for tag in ("after-flight", "after-reload"):
        if tag == "after-reload":
            s2.scene("SPACECENTER"); time.sleep(4)
            s2.scene("TRACKSTATION"); time.sleep(8)
        camera("PGSlot40", radii=6, heading=30, pitch=15)
        time.sleep(4)
        d = bh()
        log("diag.%s" % tag, {"star": star("PGSlot40", d), "singularity": entry("PGSlot40", d)})
        shot("diag-%s-ts-6R" % tag, wait=1)


FUNCS = {"setup": setup, "look": look, "live": live, "flight": flight, "cost": cost, "disc": disc, "nosing": nosing, "flightdiag": flightdiag}

if __name__ == "__main__":
    for c in CASES:
        if c not in FUNCS:
            raise SystemExit("unknown case " + c)
    for c in CASES:
        t0 = time.time()
        try:
            FUNCS[c]()
        except SystemExit:
            raise
        except Exception as e:
            verdict(c + ".ran", False, "%s: %s" % (type(e).__name__, e))
        log("timing." + c, round(time.time() - t0, 1))
    v = s2.R.get("verdicts", {})
    fails = [k for k, x in v.items() if not x["pass"]]
    print("DONE; %d PASS, %d FAIL%s" % (len(v) - len(fails), len(fails), (": " + ", ".join(fails)) if fails else ""), flush=True)
