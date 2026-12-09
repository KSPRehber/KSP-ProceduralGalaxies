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
  gee      B-1: free fall at 2 000 km and 50 000 km from the black hole reads < 0.1 g, stock clears the save, the orbit
           survives a quicksave and reload; thrust still reads and still blocks the save (when the vessel has an engine)
  thrust   B-1: a Kerbal X with a pilot on a 50 000 km orbit: ~0 g coasting and clear to save; its thrust still reads and
           still blocks the save
  camera   B-2: after a re-skin under the camera, close views (3 and 8 radii) in group 1 while group 0 holds a system, in
           flight map view and in the Tracking Station after flight; pictures of the lensing and the disc in flight
  gmap     B-3: black-hole markers on the galaxy map, a click on one selects it
  sphere   B-5: the owner's views with the old disc image (before), ours (after) and no disc
Order: setup look live flight cost disc; nosing on its own install state; then gee camera gmap sphere.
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
    disc_png = os.path.join(ksp.root, "GameData", "ProceduralGalaxies", "PluginData", "BlackHoles", "disc-v2.png")  # versioned since B-5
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


# ------------------------------------------------------------------ fixes B-1, B-2, B-3, B-5 (deep-sky plan, step 4 open problems)

def gee_state():
    return call("/deepsky/gee")


def cam_state():
    c = call("/deepsky/camera")
    c.pop("pivotChain", None)
    return c


def orbit_of(a):
    return (a.get("sma"), a.get("ecc"))


def gee():
    """B-1: free fall near the black hole reads ~0 g and stock lets the game be saved; the orbit survives a save and reload;
    thrust still reads as thrust and still blocks the save."""
    guard()
    s2.to_ts()
    if system_in(1) is not None:
        call("/gmap/unload", {"group": 1}); time.sleep(4)
    if system_in(0) != BH:
        materialize(BH, 0)
    home = [v for v in s2.state().get("vessels", []) if v.get("mainBody") == "Kerbin" and v.get("situation") == "ORBITING"]
    verdict("gee.vessel", bool(home), [v.get("name") for v in home][:4])
    if not home:
        return
    name = home[0]["name"]
    s2.fly(name)
    mark = ksp.mark("ds4-gee")
    slot = "PGSlot00"
    for alt in (2000000, 50000000):
        km = alt // 1000
        log("gee.%d.teleport" % km, tp("teleport", {"shape": "circular", "body": slot, "altitudeM": alt}).get("message"))
        s2.wait_unpacked(30); time.sleep(3)
        samples = []
        for _ in range(12):
            samples.append(gee_state()); time.sleep(0.5)
        g = max(x.get("geeForce", 99) for x in samples)
        last = samples[-1]
        log("gee.%d.samples" % km, [(round(x.get("geeForce", -1), 5), round(x.get("geeForceImmediate", -1), 5), x.get("clearToSave")) for x in samples])
        verdict("gee.%d.freeFall" % km, g < 0.1 and last.get("body") == slot,
                "max geeForce %.5f over 6 s around %s (gravity %.0f m/s², period %.1f s); fix applied %s times" %
                (g, last.get("body"), last.get("gravity", 0), last.get("period", 0), last.get("fixApplied")))
        verdict("gee.%d.clearToSave" % km, last.get("clearToSave") == "CLEAR", last.get("clearToSave"))
        before = orbit_of(active())
        try:
            sv, saved = ksp.quicksave("bh-%dkm" % km), True     # the bridge saves only when stock is clear to save
        except Exception as e:
            sv, saved = "%s: %s" % (type(e).__name__, e), False
        verdict("gee.%d.saved" % km, saved, sv)
        if not saved:
            continue
        ksp.quickload("bh-%dkm" % km, scene="TRACKSTATION"); time.sleep(8)
        s2.fly(name); time.sleep(3)
        after = orbit_of(active())
        same = before[0] and after[0] and abs(after[0] - before[0]) <= 1e-6 * abs(before[0]) and abs((after[1] or 0) - (before[1] or 0)) < 1e-6
        verdict("gee.%d.orbitKept" % km, bool(same), "sma %s -> %s, ecc %s -> %s" % (before[0], after[0], before[1], after[1]))
    # Thrust still counts (and still blocks the save), if the vessel has an engine to fire.
    ksp.act("actions/control", {"throttle": 1, "stage": True})
    time.sleep(3)
    t = gee_state()
    ksp.act("actions/control", {"throttle": 0}); time.sleep(1)
    if t.get("geeForce", 0) > 0.1:
        verdict("gee.thrustCounts", t.get("clearToSave") == "NOT_UNDER_ACCELERATION", "under thrust %.3f g: %s" % (t.get("geeForce"), t.get("clearToSave")))
    else:
        record("gee.thrustCounts", "no thrust reading (%.4f g): the vessel has no engine to fire; skipped" % t.get("geeForce", 0))
    errs_check("gee.noExceptions", mark)
    ksp.change_scene("TRACKSTATION", save=False); time.sleep(8)


def thrust():
    """B-1, the other side: a Kerbal X with a pilot on a 50 000 km orbit of the black hole reads ~0 g coasting and is clear
    to save; under full throttle it reads its thrust and stock refuses the save, as without the fix."""
    guard()
    s2.to_ts()
    if system_in(0) != BH:
        materialize(BH, 0)
    s2.to_sc()
    crew = s2.ensure_crew(1)
    s2.launch("Kerbal X", facility="VAB", crew=crew)
    mark = ksp.mark("ds4-thrust")
    log("thrust.teleport", tp("teleport", {"shape": "circular", "body": "PGSlot00", "altitudeM": 50000000}).get("message"))
    s2.wait_unpacked(30); time.sleep(4)
    c = gee_state()
    verdict("thrust.coast", c.get("geeForce", 9) < 0.1 and c.get("clearToSave") == "CLEAR", "%.5f g, %s" % (c.get("geeForce", -1), c.get("clearToSave")))
    ksp.act("actions/control", {"throttle": 1, "stage": True}); time.sleep(3)
    t = gee_state()
    ksp.act("actions/control", {"throttle": 0}); time.sleep(1)
    verdict("thrust.counts", t.get("geeForce", 0) > 0.1 and t.get("clearToSave") == "NOT_UNDER_ACCELERATION",
            "under thrust %.3f g: %s" % (t.get("geeForce", 0), t.get("clearToSave")))
    errs_check("thrust.noExceptions", mark)
    ksp.change_scene("TRACKSTATION", save=False); time.sleep(8)


def camera_fix():
    """B-2: a re-skin under the map camera no longer leaves the camera far out: close views of the black hole in group 0,
    in group 1 while group 0 holds a system, in flight map view and in the Tracking Station after flight."""
    guard()
    s2.to_ts()
    mark = ksp.mark("ds4-camera")
    if system_in(1) is not None:
        call("/gmap/unload", {"group": 1}); time.sleep(4)
    if system_in(0) != BH:
        materialize(BH, 0)
    camera("PGSlot00", radii=8); time.sleep(3)
    c = cam_state()
    verdict("camera.g0", abs(c.get("camToTarget", 0) - c.get("distance", -1)) < 0.01 * c.get("distance", 1), c)
    materialize(L, 0)        # re-skins PGSlot00 from the black hole to L's star under the camera (the old fault)
    materialize(BH, 1)
    for r in (8, 3):
        camera("PGSlot40", radii=r); time.sleep(4)
        c = cam_state()
        want = r * 10000 / 6000.0
        verdict("camera.g1.%dR" % r, abs(c.get("camToTarget", 0) - want) < 0.02 * want,
                "asked %.2f, camera %.2f scaled units from it; pivot corrections %s" % (want, c.get("camToTarget", 0), c.get("pivotCorrections")))
    shot("camera-ts-g1-3R", wait=1)
    home = [v for v in s2.state().get("vessels", []) if v.get("mainBody") == "Kerbin" and v.get("situation") == "ORBITING"]
    s2.fly(home[0]["name"])
    call("/map", {"on": "true"}); time.sleep(3)
    for r, p in ((8, 15), (3, 10)):
        camera("PGSlot40", radii=r, heading=30, pitch=p)
        d, ok = wait_for(lambda d: entry("PGSlot40", d).get("attached"), timeout=20)
        time.sleep(3)
        c = cam_state()
        want = r * 10000 / 6000.0
        verdict("camera.flight.%dR" % r, ok and abs(c.get("camToTarget", 0) - want) < 0.02 * want, "camera %.2f (asked %.2f), attached %s" % (c.get("camToTarget", 0), want, ok))
        shot("camera-flight-map-%dR" % r, wait=1)
    settings(discs=True); time.sleep(2)
    for r, p in ((14, 3), (14, 30), (30, 30)):
        camera("PGSlot40", radii=r, heading=30, pitch=p)
        wait_for(lambda d: entry("PGSlot40", d).get("attached"), timeout=20)
        shot("camera-flight-disc-%dR-p%d" % (r, p), wait=3)
    settings(discs=False)
    call("/map", {"on": "false"}); time.sleep(2)
    ksp.change_scene("TRACKSTATION", save=False); time.sleep(8)
    camera("PGSlot40", radii=3); time.sleep(4)
    c = cam_state()
    want = 3 * 10000 / 6000.0
    verdict("camera.tsAfterFlight", abs(c.get("camToTarget", 0) - want) < 0.02 * want, "camera %.2f (asked %.2f)" % (c.get("camToTarget", 0), want))
    shot("camera-ts-after-flight-3R", wait=1)
    errs_check("camera.noExceptions", mark)
    record("camera", "shots/camera-flight-map-*.png (lensing in flight map view), camera-flight-disc-*.png (the disc close up)")


def gmap_fix():
    """B-3: black holes are marked on the galaxy map and can be clicked."""
    guard()
    s2.to_ts()
    mark = ksp.mark("ds4-gmap")
    call("/gmap", {"action": "open"}); time.sleep(3)
    call("/gmap/view", {"star": BH, "width": 20, "headingDeg": 30, "pitchDeg": 25}); time.sleep(6)
    g = call("/gmap")
    marks = g.get("blackHoles") or []
    ours = [m for m in marks if m.get("id") == BH]
    verdict("gmap.markers", (g.get("blackHoleMarkers") or 0) > 0 and bool(ours), "%s markers; nearest %s" % (g.get("blackHoleMarkers"), marks[:3]))
    shot("gmap-blackhole-20ly", wait=1)
    if ours:
        call("/nav", {"clear": "true"}); time.sleep(1)
        call("/gmap/click", {"x": ours[0]["x"], "y": ours[0]["y"]}); time.sleep(2)
        n = call("/nav")
        verdict("gmap.click", n.get("selected") == BH, "selected %s" % n.get("selected"))
        shot("gmap-blackhole-selected", wait=1)
    for width in (100, 400):
        call("/gmap/view", {"star": BH, "width": width}); time.sleep(6)
        g = call("/gmap")
        n = g.get("blackHoleMarkers") or 0
        verdict("gmap.%dly" % width, n < 48 if width <= 120 else n == 0, "%s markers at %d ly" % (n, width))
        shot("gmap-blackholes-%dly" % width, wait=1)
    call("/gmap", {"action": "close"}); time.sleep(2)
    errs_check("gmap.noExceptions", mark)


def sphere():
    """B-5: no visible edge of the lensing sphere and no band in the disc plane: the views of the owner's screenshot with the
    old disc image (before), ours (after) and no disc; the inside of the sphere against the same sky without lensing."""
    guard()
    s2.to_ts()
    if system_in(1) != BH:
        if system_in(0) != L:
            materialize(L, 0)
        materialize(BH, 1)
    mark = ksp.mark("ds4-sphere")
    old = "ProceduralGalaxies/PluginData/BlackHoles/disc.png"
    have_old = os.path.isfile(os.path.join(ksp.root, "GameData", old))
    for r, p in ((20, 3), (20, 30), (35, 3)):
        tag = "%dR-p%d" % (r, p)
        views = [("after", True, "ours"), ("off", False, "ours")] + ([("before", True, old)] if have_old else [])
        for name, discs, path in views:
            settings(discs=discs, discPath=path); time.sleep(2)
            camera("PGSlot40", radii=r, heading=30, pitch=p)
            wait_for(lambda d: entry("PGSlot40", d).get("attached"), timeout=20)
            shot("sphere-%s-%s" % (name, tag), wait=3)
    settings(discs=False, discPath="ours")
    s = sing()
    verdict("sphere.discImage", (s.get("discPath") or "").endswith("disc-v2.png"), s.get("discPath"))
    errs_check("sphere.noExceptions", mark)
    record("sphere", "shots/sphere-before-*.png (old disc image: a band across the sphere), sphere-after-*.png (none), sphere-off-*.png")


FUNCS = {"setup": setup, "look": look, "live": live, "flight": flight, "cost": cost, "disc": disc, "nosing": nosing, "flightdiag": flightdiag,
         "gee": gee, "thrust": thrust, "camera": camera_fix, "gmap": gmap_fix, "sphere": sphere}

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
