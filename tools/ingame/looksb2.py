"""Looks phase B2/B3 in game (pgrings save): surface styles and terrain features.

Part 1: five systems that hold every style and feature type. Each is loaded; each solid body's terrain info (style,
terrain version, features, biomes) is recorded and the body is shot in KSP's map.
Part 2: the version pin. pgrings has vessels parked in PG 420.0.0-136 since before B2 (no surfaceVersion in the save),
so that system must load at terrain version 1, Classic, and its vessels come back.
Part 3: a rover lands in a summit caldera and on a canyon floor (PG 420.0.0-49, at noon), with shots around it and from
high above, then goes through a main-menu reload on the canyon floor: it must still be LANDED on ground.
Ends with pgrings back on PG 420.0.0-144. Writes looksb2.json and shots to PG_TEST_OUT (default tools/ingame/out/looksb2).
Usage: python3 looksb2.py [part ...]   (parts 1 2 3; default all)
"""
import json, os, sys, threading, time
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out", "looksb2"))
os.makedirs(OUT + "/shots", exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg, status

SAVE, HOME = "pgrings", "G92678FBC1719A9CB/S420.0.0/144"
S = lambda i: "G92678FBC1719A9CB/S420.0.0/" + str(i)
SYSTEMS = [S(2), S(49), S(26), S(37), S(643)]
PARTS = set(sys.argv[1:]) or {"1", "2", "3"}
R = {}
JSON = os.path.join(OUT, "looksb2.json")
if os.path.exists(JSON): R = json.load(open(JSON))

def log(key, value):
    R[key] = value
    print(key, json.dumps(value)[:700], flush=True)
    json.dump(R, open(JSON, "w"), indent=1)

def shot(name):
    ksp.screenshot(f"{OUT}/shots/{name}.png", width=1280)

def clean(n): return (n or "").replace("^N", "")

def solid_slots():
    out = []
    for s in status().get("slots", []):
        t = (s.get("pqs") or {}).get("terrain") or {}
        if s.get("parked") or not t or t.get("field") in (None, "smooth"): continue
        s["terrain"] = t
        out.append(s)
    return out

def scene(name, save=None):
    """Scene change that waits out the bridge's "game busy" replies (a load still settling)."""
    for attempt in range(10):
        try:
            return ksp.change_scene(name, save=save) if save is not None else ksp.change_scene(name)
        except Exception as e:
            if "busy" not in str(e) or attempt == 9: raise
            time.sleep(3)

def noon(slot, lon):
    """Jumps the clock until `lon` is near noon (one jump per call; the bodies turn on the next frame)."""
    r = {}
    for _ in range(5):
        r = pg("/noon-at", {"slot": slot, "lon": lon})
        time.sleep(1.5)
        if not r.get("ok") or r.get("offDeg", 0) < 3 or r.get("tidallyLocked"): break
    return r

def to_ts():
    sc = ksp.state().get("scene")
    if sc == "FLIGHT": scene("TRACKSTATION", save=True); time.sleep(5)
    elif sc != "TRACKSTATION": scene("TRACKSTATION"); time.sleep(5)

def materialize(star, settle=12):
    to_ts()
    m = pg("/materialize", {"star": star}).get("message")
    time.sleep(settle)
    return m

def calm_landed(timeout=120):
    calm = 0
    for _ in range(timeout // 2):
        time.sleep(2)
        v = (status() or {}).get("activeVessel") or {}
        calm = calm + 1 if v.get("situation") == "LANDED" and v.get("packed") is False and (v.get("srfSpeed") or 1) < 0.2 else 0
        if calm >= 3: return v
    return (status() or {}).get("activeVessel")

if ksp.state().get("save") != SAVE:
    if ksp.state().get("scene") == "FLIGHT": ksp.change_scene("TRACKSTATION", save=False); time.sleep(5)
    ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(6)
ksp.guard_save([SAVE])
to_ts()

# ---- Part 1: styles and features from orbit ----
if "1" in PARTS:
    for star in SYSTEMS:
        tag = star.split("/")[-1]
        msg = materialize(star)
        bodies = []
        for s in solid_slots():
            t = s["terrain"]
            name = clean(s.get("displayName"))
            bodies.append({"slot": s["slot"], "name": name, "style": t.get("style"), "version": t.get("version"),
                           "features": t.get("features"), "biomes": t.get("biomes"), "probes": len(t.get("featureProbes") or [])})
            pg("/map-camera", {"body": s["bodyName"], "distanceRadii": 3.0, "headingDeg": 35, "pitchDeg": 18, "sunRelative": "true"})
            time.sleep(2.5)
            shot(f"p1-{tag}-{s['internalName']}-{t.get('style')}")
        log("p1." + tag, {"message": msg, "bodies": bodies})

# ---- Part 2: a system parked before B2 keeps terrain version 1 ----
if "2" in PARTS:
    before = status().get("galaxy") or {}
    parked136 = [p for p in (before.get("parked") or []) if "/S420.0.0/136" in json.dumps(p)]
    msg = materialize(S(136))
    after = status().get("galaxy") or {}
    versions = sorted({(s["terrain"].get("version"), s["terrain"].get("style")) for s in solid_slots()})
    log("p2", {"parkedBefore": before.get("parkedCount"), "parked136Before": len(parked136), "message": msg,
               "parkedAfter": after.get("parkedCount"), "terrainVersions": versions,
               "ok": all(v == 1 and st == "Classic" for v, st in versions) and len(versions) > 0})

# ---- Part 3: land in a caldera and in a canyon, reload on the canyon floor ----
if "3" in PARTS:
    def land(star, body_name, probe_index, label, wide):
        materialize(star, settle=8)
        s = next(x for x in solid_slots() if clean(x.get("displayName")) == body_name)
        p = s["terrain"]["featureProbes"][probe_index]
        nr = noon(s["slot"], p["lon"])
        scene("SPACECENTER"); time.sleep(4)
        ksp.launch_craft("Bug-E Buggy", facility="SPH"); time.sleep(6)
        pid = status()["activeVessel"]["pid"]
        pg("/orbit-planet-slot", {"slot": s["slot"]}); time.sleep(6)
        pg("/land-on-planet-slot", {"slot": s["slot"], "lat": p["lat"], "lon": p["lon"], "height": 10})
        ksp.group("brakes", True)
        v = calm_landed()
        rec = {"body": body_name, "probe": p, "noonOffDeg": nr.get("offDeg"), "tidallyLocked": nr.get("tidallyLocked"), "pid": pid,
               "landed": {k: (v or {}).get(k) for k in ("situation", "altitude", "groundRay", "srfSpeed", "biome")}}
        for hdg, pitch, dist in ((0, 12, 40), (120, 18, 120), (240, 10, 60)):
            pg("/flight-camera", {"headingDeg": hdg, "pitchDeg": pitch, "distance": dist}); time.sleep(3)
            shot(f"p3-{label}-h{hdg}-d{dist}")
        for dist, pitch in wide:
            pg("/flight-camera", {"headingDeg": 60, "pitchDeg": pitch, "distance": dist}); time.sleep(5)
            shot(f"p3-{label}-wide-{dist}")
        return rec

    # PG 420.0.0-49 e: iron-red with three volcanoes; probe 0 = the first volcano's caldera floor.
    log("p3.caldera", land(S(49), "PG 420.0.0-49 e", 0, "caldera", ((2000, 25), (12000, 35), (40000, 40))))
    scene("TRACKSTATION", save=True); time.sleep(5)
    # PG 420.0.0-49 b: one volcano (probes 0-1), then the canyon system's troughs (probe 2 = the main trough's centre).
    rec = land(S(49), "PG 420.0.0-49 b", 2, "canyon", ((1500, 15), (8000, 30), (30000, 40)))
    log("p3.canyon", rec)

    # Landed round trip through the main menu on the canyon floor.
    pid = rec["pid"]
    scene("TRACKSTATION", save=True); time.sleep(3)
    scene("MAINMENU", save=True); time.sleep(3)
    ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(5)
    mark = ksp.mark("looksb2-reload")
    samples, stop = [], False
    def poll():
        while not stop:
            try:
                if ksp.state().get("scene") == "FLIGHT": samples.append(pg("/ground-check"))
            except Exception: pass
            time.sleep(0.5)
    th = threading.Thread(target=poll, daemon=True); th.start()
    ksp.fly_vessel(pid)
    time.sleep(20)
    stop = True; th.join()
    v = (status() or {}).get("activeVessel") or {}
    crashed = "crashed through terrain" in ksp.log_since(mark)
    unpacked = [s for s in samples if s.get("packed") is False]
    ground = all(s.get("groundRay") is not None for s in unpacked[-10:]) if unpacked else False
    log("p3.reload", {"crashed": crashed, "groundUnderVessel": ground, "situation": v.get("situation"), "altitude": v.get("altitude"),
                      "altitudeBefore": rec["landed"].get("altitude"), "srfSpeed": v.get("srfSpeed"),
                      "ok": not crashed and ground and v.get("situation") == "LANDED"})
    shot("p3-canyon-after-reload")
    scene("TRACKSTATION", save=True); time.sleep(5)

materialize(HOME, settle=6)
log("end", {"system": (status().get("galaxy") or {}).get("currentSystem")})
print("DONE", flush=True)
