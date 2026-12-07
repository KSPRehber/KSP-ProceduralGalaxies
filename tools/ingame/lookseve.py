"""Looks phase C, EVE Redux probes (Looks-EVE install, pgrings save; research 21 §9).

V1: load systems with air; EVE gets one generated layer per slot with air (GET /clouds "eve"), our own layers are off;
    each clouded body is shot in KSP's map. Setup time is recorded.
V2: swap A -> B -> A; the log must show no exceptions from EVE or the PQS after the swaps.
Flight: a rover put in a low orbit of a clouded planet, then landed on it at noon, looks at the cloud shell from orbit
    and up at it from the ground.
Ends with pgrings on PG 420.0.0-144. Writes lookseve.json and shots to PG_TEST_OUT (default tools/ingame/out/lookseve).
Usage: python3 lookseve.py [v1 v2 flight]
"""
import json, os, sys, time
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out", "lookseve"))
os.makedirs(OUT + "/shots", exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg, status

SAVE, HOME = "pgrings", "G92678FBC1719A9CB/S420.0.0/144"
S = lambda i: "G92678FBC1719A9CB/S420.0.0/" + str(i)
PARTS = set(sys.argv[1:]) or {"v1", "v2", "flight"}
R = {}

def log(key, value):
    R[key] = value
    print(key, json.dumps(value)[:800], flush=True)
    json.dump(R, open(os.path.join(OUT, "lookseve.json"), "w"), indent=1)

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

def materialize(star, settle=15):
    to_ts()
    m = pg("/materialize", {"star": star}).get("message")
    time.sleep(settle)
    return m

def air_slots():
    return [s for s in status().get("slots", []) if not s.get("parked") and s.get("atmosphere") and not s.get("isStar")
            and ((s.get("pqs") or {}).get("terrain") or {}).get("field") not in (None, "smooth")]

def errors_since(mark):
    text = ksp.log_since(mark)
    return [l for l in text.splitlines() if "Exception" in l or "Unable to apply node" in l][:12]

if ksp.state().get("save") != SAVE:
    ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(8)
ksp.guard_save([SAVE])
to_ts()

if "v1" in PARTS:
    for star in (S(643), S(0), S(2)):
        tag = star.split("/")[-1]
        mark = ksp.mark("eve-v1-" + tag)
        msg = materialize(star)
        c = pg("/clouds")
        slots = air_slots()
        log("v1." + tag, {"message": msg, "eve": c.get("eve"), "ownLayers": len(c.get("layers") or []),
                          "airSlots": [s["internalName"] for s in slots], "errors": errors_since(mark)})
        for s in slots:
            pg("/map-camera", {"body": s["bodyName"], "distanceRadii": 2.6, "headingDeg": 35, "pitchDeg": 15, "sunRelative": "true"})
            time.sleep(3)
            shot(f"v1-{tag}-{s['internalName']}")

if "v2" in PARTS:
    mark = ksp.mark("eve-v2")
    for star in (S(643), S(0), S(643)):
        materialize(star, settle=10)
    c = pg("/clouds")
    log("v2", {"eve": c.get("eve"), "errors": errors_since(mark)})

if "flight" in PARTS:
    # PG 420.0.0-0 b ... any slot of S420.0.0/0 with air and solid ground; scattered clouds.
    materialize(S(0), settle=10)
    target = air_slots()[0]
    slot = target["slot"]
    pts = pg("/terrain-at", {"slot": slot, "grid": 12})["points"]
    spot = next(p for p in pts if abs(p["lat"]) < 40 and p["biome"] != "Water")
    for _ in range(5):
        r = pg("/noon-at", {"slot": slot, "lon": spot["lon"]}); time.sleep(1.5)
        if r.get("offDeg", 0) < 3 or r.get("tidallyLocked"): break
    scene("SPACECENTER"); time.sleep(4)
    ksp.launch_craft("Bug-E Buggy", facility="SPH"); time.sleep(6)
    pg("/orbit-planet-slot", {"slot": slot}); time.sleep(8)
    for hdg, pitch, dist in ((0, -20, 30), (180, 10, 30)):
        pg("/flight-camera", {"headingDeg": hdg, "pitchDeg": pitch, "distance": dist}); time.sleep(4)
        shot(f"flight-orbit-h{hdg}")
    mark = ksp.mark("eve-flight")
    pg("/land-on-planet-slot", {"slot": slot, "lat": spot["lat"], "lon": spot["lon"], "height": 10})
    ksp.group("brakes", True); time.sleep(25)
    for hdg, pitch, dist in ((0, 60, 15), (120, 30, 40), (0, -6, 12), (180, -6, 12)):
        pg("/flight-camera", {"headingDeg": hdg, "pitchDeg": pitch, "distance": dist}); time.sleep(4)
        shot(f"flight-ground-h{hdg}-p{pitch}")
    # Up among the clouds: a few seconds at 6 km while it falls, then set down again.
    pg("/land-on-planet-slot", {"slot": slot, "lat": spot["lat"], "lon": spot["lon"], "height": 6000}); time.sleep(3)
    for hdg, pitch, dist in ((0, -3, 20), (120, 10, 20), (240, 25, 30)):
        pg("/flight-camera", {"headingDeg": hdg, "pitchDeg": pitch, "distance": dist}); time.sleep(2)
        shot(f"flight-6km-h{hdg}-p{pitch}")
    pg("/land-on-planet-slot", {"slot": slot, "lat": spot["lat"], "lon": spot["lon"], "height": 10})
    ksp.group("brakes", True); time.sleep(15)
    v = (status() or {}).get("activeVessel") or {}
    log("flight", {"body": target.get("displayName"), "spot": spot, "situation": v.get("situation"), "errors": errors_since(mark)})
    scene("TRACKSTATION", save=True); time.sleep(5)

materialize(HOME, settle=6)
log("end", {"system": (status().get("galaxy") or {}).get("currentSystem")})
print("DONE", flush=True)
