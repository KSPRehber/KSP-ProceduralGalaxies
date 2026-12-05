"""Looks B5 step 4 in game (pgrings save): aerial fog on our ground shader against stock's donor terrain.
For each solid planet with air in the target systems: a rover at noon on a dry spot, the camera beside it and then 3 km and 15 km out, shots of our ground (Terrain Detail high/ultra) and of the donor (medium, stock's own fog), and
the mean colour of three horizontal strips (near ground, mid distance, far ground just under the horizon) in each shot,
so the two fogs can be compared by number as well as by eye. The player's Terrain Detail is restored.
Writes b5fog.json and shots to PG_TEST_OUT (default tools/ingame/out/b5fog). Usage: python3 b5fog.py [star ...]
"""
import json, os, sys, time
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out", "b5fog"))
os.makedirs(OUT + "/shots", exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg, status

SAVE, HOME = "pgrings", "G92678FBC1719A9CB/S420.0.0/144"
S = lambda i: "G92678FBC1719A9CB/S420.0.0/" + str(i)
STARS = sys.argv[1:] or [S(0), S(49), S(26)]   # air and clouds (looks EVE), the desert pair, nitrogen
# Views (name, pitch, camera distance m): beside the rover, then from 3 km and 15 km out so the ground runs out to tens
# of kilometres, where aerial fog shows.
VIEWS = [("ground", 3, 12), ("high", 12, 3000), ("air", 18, 15000)]
R = {}

def log(key, value):
    R[key] = value
    print(key, json.dumps(value)[:600], flush=True)
    json.dump(R, open(os.path.join(OUT, "b5fog.json"), "w"), indent=1)

def scene(name, save=None):
    for attempt in range(10):
        try:
            return ksp.change_scene(name, save=save) if save is not None else ksp.change_scene(name)
        except Exception as e:
            if "busy" not in str(e) or attempt == 9: raise
            time.sleep(3)

def strips(path):
    """Mean RGB of three bands of the frame: near (bottom fifth), mid (middle), far (just under the horizon line)."""
    try:
        from PIL import Image
    except ImportError:
        return None
    im = Image.open(path).convert("RGB")
    w, h = im.size
    def mean(y0, y1):
        px = list(im.crop((int(w * 0.2), int(h * y0), int(w * 0.8), int(h * y1))).getdata())
        return [round(sum(p[i] for p in px) / len(px), 1) for i in range(3)]
    return {"near": mean(0.80, 0.95), "mid": mean(0.55, 0.70), "far": mean(0.42, 0.50)}

def shot(name):
    path = f"{OUT}/shots/{name}.png"
    ksp.screenshot(path, width=1280)
    return strips(path)

if ksp.state().get("save") != SAVE:
    ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(8)
ksp.guard_save([SAVE])
if ksp.state().get("scene") == "FLIGHT": scene("TRACKSTATION", save=False); time.sleep(5)
elif ksp.state().get("scene") != "TRACKSTATION": scene("TRACKSTATION"); time.sleep(5)
quality = pg("/gpu").get("terrainQuality", 3)
log("ground", pg("/ground", {"on": "true"}))

for star in STARS:
    if ksp.state().get("scene") != "TRACKSTATION": scene("TRACKSTATION", save=False); time.sleep(5)
    pg("/materialize", {"star": star}); time.sleep(10)
    airy = [s for s in status().get("slots", []) if not s.get("parked") and not s.get("isStar") and s.get("atmosphere")
            and ((s.get("pqs") or {}).get("terrain") or {}).get("field") not in (None, "smooth")]
    for slot_row in airy[:2]:
        slot, name = slot_row["slot"], (slot_row.get("displayName") or "").replace("^N", "")
        tag = name.replace(" ", "_")
        pts = pg("/terrain-at", {"slot": slot, "grid": 14})["points"]
        dry = [p for p in pts if abs(p["lat"]) < 40 and p["biome"] not in ("Water", "Shores")]
        if not dry:
            log(tag, {"skipped": "no dry spot"}); continue
        spot = dry[len(dry) // 2]
        for _ in range(5):
            r = pg("/noon-at", {"slot": slot, "lon": spot["lon"]}); time.sleep(1.5)
            if r.get("offDeg", 0) < 3 or r.get("tidallyLocked"): break
        scene("SPACECENTER"); time.sleep(4)
        ksp.launch_craft("Bug-E Buggy", facility="SPH"); time.sleep(6)
        pg("/orbit-planet-slot", {"slot": slot}); time.sleep(6)
        pg("/land-on-planet-slot", {"slot": slot, "lat": spot["lat"], "lon": spot["lon"], "height": 10})
        ksp.group("brakes", True); time.sleep(22)
        rec = {"body": name, "atmosphereDepth": slot_row.get("atmosphereDepth"), "spot": spot}
        for label, level in (("ours", quality), ("donor", 1)):
            pg("/terrain-quality", {"level": level}); time.sleep(4)
            for view, pitch, dist in VIEWS:
                pg("/flight-camera", {"headingDeg": 40, "pitchDeg": pitch, "distance": dist}); time.sleep(4)
                rec[f"{label}-{view}"] = shot(f"{tag}-{label}-{view}")
        pg("/terrain-quality", {"level": quality}); time.sleep(3)
        mat = [s for s in pg("/terrain-probe")["slots"] if s["slot"] == slot]
        rec["material"] = mat[0].get("shader") if mat else None
        log(tag, rec)
        scene("TRACKSTATION", save=False); time.sleep(5)

pg("/terrain-quality", {"level": quality})
pg("/materialize", {"star": HOME}); time.sleep(4)
log("end", {"quality": pg("/gpu").get("terrainQuality"), "system": (status().get("galaxy") or {}).get("currentSystem")})
print("DONE", flush=True)
