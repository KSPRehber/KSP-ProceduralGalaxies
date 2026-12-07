"""Looks B5 step 0 probes (docs/research/24-ground-detail.md §5.1), pgrings save:
P1 GPU capabilities and baseline frame times (donor terrain) at 2, 20, 200 and 2 000 m from a landed rover, frame cap off;
P2 the probe shader in the slot's high/ultra materials, a quality round trip (0, then the player's) shows donor then probe;
P3 KSP float planet coordinates vs our wrapped coordinates under a 1 m and a 0.25 m checker at 2 m, on the largest solid
   planet of PG 420.0.0-2;
P4 the fade value KSP writes at the ground and in orbit, with the probe's dither fade.
Writes b5probe.json and shots to PG_TEST_OUT (default tools/ingame/out/b5probe). Restores quality, frame cap and materials.
"""
import json, os, sys, time
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out", "b5probe"))
os.makedirs(OUT + "/shots", exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg, status

SAVE, HOME, STAR = "pgrings", "G92678FBC1719A9CB/S420.0.0/144", "G92678FBC1719A9CB/S420.0.0/2"
R = {}

def log(key, value):
    R[key] = value
    print(key, json.dumps(value)[:700], flush=True)
    json.dump(R, open(os.path.join(OUT, "b5probe.json"), "w"), indent=1)

def shot(name):
    ksp.screenshot(f"{OUT}/shots/{name}.png", width=1280)

def scene(name, save=None):
    for attempt in range(10):
        try:
            return ksp.change_scene(name, save=save) if save is not None else ksp.change_scene(name)
        except Exception as e:
            if "busy" not in str(e) or attempt == 9: raise
            time.sleep(3)

def frames(seconds=4):
    time.sleep(seconds)
    f = ksp.state().get("frames") or {}
    return {k: round(f.get(k, 0), 2) for k in ("meanMs", "p95Ms", "p99Ms")}

def cam(dist, pitch=12, hdg=40):
    pg("/flight-camera", {"headingDeg": hdg, "pitchDeg": pitch, "distance": dist}); time.sleep(3)

if ksp.state().get("save") != SAVE:
    ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(8)
ksp.guard_save([SAVE])
if ksp.state().get("scene") != "TRACKSTATION": scene("TRACKSTATION"); time.sleep(5)
gpu = pg("/gpu")
log("gpu", gpu)
ORIGINAL = {"quality": gpu.get("terrainQuality", 3), "fps": gpu.get("targetFrameRate", 120), "vsync": gpu.get("vSync", 1)}
pg("/materialize", {"star": STAR}); time.sleep(10)

# The largest solid, dry planet of the system.
solid = [s for s in status().get("slots", []) if not s.get("parked") and not s.get("isStar")
         and ((s.get("pqs") or {}).get("terrain") or {}).get("field") not in (None, "smooth")
         and "Water" not in (((s.get("pqs") or {}).get("terrain") or {}).get("biomes") or "")]
target = max(solid, key=lambda s: s.get("radius") or 0)
slot = target["slot"]
pts = pg("/terrain-at", {"slot": slot, "grid": 12})["points"]
spot = next(p for p in pts if abs(p["lat"]) < 40)
for _ in range(5):
    r = pg("/noon-at", {"slot": slot, "lon": spot["lon"]}); time.sleep(1.5)
    if r.get("offDeg", 0) < 3 or r.get("tidallyLocked"): break
log("target", {"body": target.get("displayName"), "slot": slot, "radiusKm": round(target["radius"] / 1000), "spot": spot})

scene("SPACECENTER"); time.sleep(4)
ksp.launch_craft("Bug-E Buggy", facility="SPH"); time.sleep(6)
pg("/orbit-planet-slot", {"slot": slot}); time.sleep(6)
pg("/land-on-planet-slot", {"slot": slot, "lat": spot["lat"], "lon": spot["lon"], "height": 10})
ksp.group("brakes", True); time.sleep(25)
pg("/frame-cap", {"fps": -1})

# P1: baseline on the donor material.
base = {}
for d in (2, 20, 200, 2000):
    cam(d, pitch=25 if d > 100 else 12)
    base[str(d)] = frames(4)
    shot(f"p1-donor-{d}m")
log("p1.donor", {"frames": base, "material": pg("/terrain-probe")})

# P2: the probe in place, then a quality round trip.
log("p2.on", pg("/terrain-probe", {"slot": slot, "on": "true", "mode": 1, "tile": 1, "fade": 1}))
time.sleep(4)
probe = {}
for d in (2, 20, 200, 2000):
    cam(d, pitch=25 if d > 100 else 12)
    probe[str(d)] = frames(4)
    shot(f"p2-probe-{d}m")
log("p2.frames", probe)
cam(20)
for mode in (2, 3, 4, 5):  # unlit debug views: wrapped coords, KSP coords, normal, vertex colour
    pg("/terrain-probe", {"slot": slot, "on": "true", "mode": mode, "tile": 1, "fade": 0}); time.sleep(2)
    shot(f"p2-debug-mode{mode}")
pg("/terrain-probe", {"slot": slot, "on": "true", "mode": 1, "tile": 1, "fade": 1})
q0 = pg("/terrain-quality", {"level": 0}); time.sleep(4); cam(20); shot("p2-quality0")
q2 = pg("/terrain-quality", {"level": ORIGINAL["quality"]}); time.sleep(4); cam(20); shot("p2-quality-back")
log("p2.quality", {"q0": [s["shader"] for s in q0["slots"] if s["slot"] == slot], "q2": [s["shader"] for s in q2["slots"] if s["slot"] == slot]})

# P3: float staircase vs wrapped coordinates, 2 m from the rover.
for mode in (0, 1):
    for tile in (1, 0.25):
        pg("/terrain-probe", {"slot": slot, "on": "true", "mode": mode, "tile": tile})
        cam(2, pitch=35); time.sleep(1)
        shot(f"p3-mode{mode}-tile{tile}")

# P4: fade values at the ground and in orbit, with the dither fade on.
pg("/terrain-probe", {"slot": slot, "on": "true", "mode": 1, "tile": 50, "fade": 1})
ground = [s for s in pg("/terrain-probe")["slots"] if s["slot"] == slot][0]
pg("/orbit-planet-slot", {"slot": slot}); time.sleep(10)
cam(30, pitch=-30); shot("p4-orbit")
orbit = [s for s in pg("/terrain-probe")["slots"] if s["slot"] == slot][0]
v = (status() or {}).get("activeVessel") or {}
log("p4.fade", {"ground": ground.get("planetOpacity"), "orbit": orbit.get("planetOpacity"), "orbitAltitude": v.get("altitude")})

# Clean up: probe off, the player's frame cap, vsync and terrain quality back, test vessel dropped with the scene change.
pg("/terrain-probe", {"slot": slot, "on": "false"})
pg("/frame-cap", {"fps": ORIGINAL["fps"], "vsync": ORIGINAL["vsync"]})
pg("/terrain-quality", {"level": ORIGINAL["quality"]})
scene("TRACKSTATION", save=False); time.sleep(5)
pg("/materialize", {"star": HOME}); time.sleep(4)
log("end", {"system": (status().get("galaxy") or {}).get("currentSystem")})
print("DONE", flush=True)
