"""Looks B5 steps 2-3 in game (pgrings save): our ground shader on generated planets of several surface styles.
For each target: load the system, put a rover down at noon on a dry spot, shoot our ground at 3, 15 and 60 m, then the
stock donor (Terrain Detail medium) at 15 m, with frame times for both; the player's Terrain Detail is restored.
Writes b5ground.json and shots to PG_TEST_OUT (default tools/ingame/out/b5ground). Usage: python3 b5ground.py [name ...]
"""
import json, os, sys, time
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out", "b5ground"))
os.makedirs(OUT + "/shots", exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg, status

SAVE, HOME = "pgrings", "G92678FBC1719A9CB/S420.0.0/144"
S = lambda i: "G92678FBC1719A9CB/S420.0.0/" + str(i)
TARGETS = [  # (tag, star, body display name)
    ("sulfur", S(2), "PG 420.0.0-2 b"),
    ("ironred", S(49), "PG 420.0.0-49 b"),
    ("desert", S(49), "PG 420.0.0-49 c"),
    ("nitrogen", S(26), "Krokailas c"),
    ("carbon", S(37), "PG 420.0.0-37 b"),
    ("classic", S(0), "PG 420.0.0-0 c"),
]
WANT = set(sys.argv[1:])
R = {}

def log(key, value):
    R[key] = value
    print(key, json.dumps(value)[:500], flush=True)
    json.dump(R, open(os.path.join(OUT, "b5ground.json"), "w"), indent=1)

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
    return round(f.get("meanMs", 0), 2)

def cam(dist, pitch=15, hdg=40):
    pg("/flight-camera", {"headingDeg": hdg, "pitchDeg": pitch, "distance": dist}); time.sleep(3)

if ksp.state().get("save") != SAVE:
    ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(8)
ksp.guard_save([SAVE])
if ksp.state().get("scene") == "FLIGHT": scene("TRACKSTATION", save=False); time.sleep(5)
elif ksp.state().get("scene") != "TRACKSTATION": scene("TRACKSTATION"); time.sleep(5)
gpu = pg("/gpu")
quality = gpu.get("terrainQuality", 3)
log("ground", pg("/ground", {"on": "true"}))

for tag, star, name in TARGETS:
    if WANT and tag not in WANT: continue
    if ksp.state().get("scene") != "TRACKSTATION": scene("TRACKSTATION", save=False); time.sleep(5)
    pg("/materialize", {"star": star}); time.sleep(10)
    slots = [s for s in status().get("slots", []) if not s.get("parked") and (s.get("displayName") or "").replace("^N", "") == name]
    if not slots:
        log(tag, {"error": "body not found"}); continue
    slot = slots[0]["slot"]
    pts = pg("/terrain-at", {"slot": slot, "grid": 14})["points"]
    dry = [p for p in pts if abs(p["lat"]) < 40 and p["biome"] not in ("Water",)]
    spot = dry[len(dry) // 3] if dry else pts[0]
    for _ in range(5):
        r = pg("/noon-at", {"slot": slot, "lon": spot["lon"]}); time.sleep(1.5)
        if r.get("offDeg", 0) < 3 or r.get("tidallyLocked"): break
    scene("SPACECENTER"); time.sleep(4)
    ksp.launch_craft("Bug-E Buggy", facility="SPH"); time.sleep(6)
    pg("/orbit-planet-slot", {"slot": slot}); time.sleep(6)
    pg("/land-on-planet-slot", {"slot": slot, "lat": spot["lat"], "lon": spot["lon"], "height": 10})
    ksp.group("brakes", True); time.sleep(22)
    mat = [s for s in pg("/terrain-probe")["slots"] if s["slot"] == slot]
    for d, p in ((3, 25), (15, 15), (60, 12)):
        cam(d, p)
        shot(f"{tag}-ours-{d}m")
    cam(15)
    ours = frames()
    pg("/terrain-quality", {"level": 1}); time.sleep(3); cam(15)
    shot(f"{tag}-donor-15m")
    donor = frames()
    pg("/terrain-quality", {"level": quality}); time.sleep(3)
    log(tag, {"body": name, "spot": spot, "material": mat[0]["shader"] if mat else None, "msOurs": ours, "msDonor": donor,
              "ground": pg("/ground", {})})
    scene("TRACKSTATION", save=False); time.sleep(5)

pg("/terrain-quality", {"level": quality})
pg("/materialize", {"star": HOME}); time.sleep(4)
log("end", {"quality": pg("/gpu").get("terrainQuality")})
print("DONE", flush=True)
