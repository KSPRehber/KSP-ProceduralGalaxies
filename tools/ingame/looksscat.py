"""Looks phase C, Scatterer probes (Looks-Scatterer install, pgrings save; research 22 §9).

p2: generated skies. In the Tracking Station the slot entries stay off; in flight around PG 420.0.0-0 c the slot's
    Atmo node loads: the log shows the table generation; shots from orbit (day, terminator) and from the ground at noon.
p1: no slot configs. Load PG 420.0.0-144 (ringed giant) and PG 420.0.0-0 (a planet with air); read the ring material
    and queue after Scatterer's scene init; collect Scatterer errors and exceptions naming our slots; in flight around
    PG 420.0.0-0 c, shoot around the horizon for a stray Kerbol flare.
Writes looksscat.json and shots to PG_TEST_OUT (default tools/ingame/out/looksscat). Usage: python3 looksscat.py [p1 ...]
"""
import json, os, sys, time
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out", "looksscat"))
os.makedirs(OUT + "/shots", exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg, status

SAVE, HOME = "pgrings", "G92678FBC1719A9CB/S420.0.0/144"
S = lambda i: "G92678FBC1719A9CB/S420.0.0/" + str(i)
PARTS = set(sys.argv[1:]) or {"p1", "p2"}
R = {}

def log(key, value):
    R[key] = value
    print(key, json.dumps(value)[:900], flush=True)
    json.dump(R, open(os.path.join(OUT, "looksscat.json"), "w"), indent=1)

def shot(name):
    ksp.screenshot(f"{OUT}/shots/{name}.png", width=1280)

def scene(name, save=None):
    for attempt in range(10):
        try:
            return ksp.change_scene(name, save=save) if save is not None else ksp.change_scene(name)
        except Exception as e:
            if "busy" not in str(e) or attempt == 9: raise
            time.sleep(3)

def to_ts():
    sc = ksp.state().get("scene")
    if sc == "FLIGHT": scene("TRACKSTATION", save=True); time.sleep(5)
    elif sc != "TRACKSTATION": scene("TRACKSTATION"); time.sleep(5)

def materialize(star, settle=12):
    to_ts()
    m = pg("/materialize", {"star": star}).get("message")
    time.sleep(settle)
    return m

def scatterer_lines(mark):
    text = ksp.log_since(mark)
    keep = [l for l in text.splitlines() if ("[Scatterer]" in l or "Scatterer" in l) and ("PGSlot" in l or "rror" in l or "xception" in l)]
    exc = [l for l in text.splitlines() if "Exception" in l]
    return keep[:20], exc[:10]

if ksp.state().get("save") != SAVE:
    ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(8)
ksp.guard_save([SAVE])
to_ts()

if "p1" in PARTS:
    mark = ksp.mark("scat-p1")
    materialize(HOME)
    scene("SPACECENTER"); time.sleep(5); to_ts()  # a scene start with the ring present: Scatterer's Init runs
    rings = pg("/rings").get("rings")
    lines, exc = scatterer_lines(mark)
    log("p1.rings", {"rings": rings, "scatterer": lines, "exceptions": exc})
    for r in rings or []:
        pg("/map-camera", {"body": r["slot"], "distanceRadii": 6, "headingDeg": 35, "pitchDeg": 12, "sunRelative": "true"}); time.sleep(3)
        shot("p1-ring-" + r["slot"])

    mark = ksp.mark("scat-p1-flight")
    materialize(S(0))
    target = [s for s in status().get("slots", []) if not s.get("parked") and s.get("atmosphere") and not s.get("isStar")][0]
    scene("SPACECENTER"); time.sleep(4)
    ksp.launch_craft("Bug-E Buggy", facility="SPH"); time.sleep(6)
    pg("/orbit-planet-slot", {"slot": target["slot"]}); time.sleep(10)
    for hdg in (0, 90, 180, 270):
        pg("/flight-camera", {"headingDeg": hdg, "pitchDeg": 0, "distance": 25}); time.sleep(3)
        shot(f"p1-orbit-h{hdg}")
    lines, exc = scatterer_lines(mark)
    log("p1.flight", {"body": target.get("displayName"), "scatterer": lines, "exceptions": exc})
    scene("TRACKSTATION", save=True); time.sleep(5)

if "p2" in PARTS:
    materialize(S(0))
    c = pg("/clouds")
    target = [s for s in status().get("slots", []) if not s.get("parked") and s.get("atmosphere") and not s.get("isStar")][0]
    slot = target["slot"]
    pts = pg("/terrain-at", {"slot": slot, "grid": 12})["points"]
    spot = next(p for p in pts if abs(p["lat"]) < 40 and p["biome"] != "Water")
    for _ in range(5):
        r = pg("/noon-at", {"slot": slot, "lon": spot["lon"]}); time.sleep(1.5)
        if r.get("offDeg", 0) < 3 or r.get("tidallyLocked"): break
    log("p2.ts", {"scatterer": c.get("scatterer"), "body": target.get("displayName")})
    mark = ksp.mark("scat-p2")
    scene("SPACECENTER"); time.sleep(4)
    ksp.launch_craft("Bug-E Buggy", facility="SPH"); time.sleep(6)
    pg("/orbit-planet-slot", {"slot": slot})
    t0 = time.time()
    while time.time() - t0 < 180:  # the first visit builds the table
        time.sleep(5)
        text = ksp.log_since(mark)
        if "successful" in text.lower() and "atmo" in text.lower(): break
    gen = [l for l in ksp.log_since(mark).splitlines() if "[Scatterer]" in l and ("tmo" in l or "PGSlot" in l)]
    time.sleep(5)
    for hdg, pitch in ((0, -25), (90, -10), (180, -25), (270, -10)):
        pg("/flight-camera", {"headingDeg": hdg, "pitchDeg": pitch, "distance": 25}); time.sleep(4)
        shot(f"p2-orbit-h{hdg}")
    pg("/land-on-planet-slot", {"slot": slot, "lat": spot["lat"], "lon": spot["lon"], "height": 10})
    ksp.group("brakes", True); time.sleep(25)
    for hdg, pitch, dist in ((0, 8, 30), (120, 20, 40), (240, 4, 20)):
        pg("/flight-camera", {"headingDeg": hdg, "pitchDeg": pitch, "distance": dist}); time.sleep(4)
        shot(f"p2-ground-h{hdg}-p{pitch}")
    lines, exc = scatterer_lines(mark)
    v = (status() or {}).get("activeVessel") or {}
    log("p2.flight", {"generation": gen[:12], "scatterer": lines, "exceptions": exc, "situation": v.get("situation"),
                      "clouds": pg("/clouds").get("scatterer")})
    scene("TRACKSTATION", save=True); time.sleep(5)

materialize(HOME, settle=6)
log("end", {"system": (status().get("galaxy") or {}).get("currentSystem")})
print("DONE", flush=True)
