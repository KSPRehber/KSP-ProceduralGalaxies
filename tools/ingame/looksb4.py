"""Looks phase B4 in game (pgrings save): the mod's own cloud layer. One system per cloud kind: PG 420.0.0-643
(wet, archipelago), -2 (deck), -9 (haze), -16 (wisps), -0 (scattered). Each is loaded; the layers are read from
/clouds and each clouded body is shot in KSP's map from two sides. Ends on PG 420.0.0-144. Writes looksb4.json and
shots to PG_TEST_OUT (default tools/ingame/out/looksb4)."""
import json, os, sys, time
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out", "looksb4"))
os.makedirs(OUT + "/shots", exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg, status

SAVE, HOME = "pgrings", "G92678FBC1719A9CB/S420.0.0/144"
SYSTEMS = ["G92678FBC1719A9CB/S420.0.0/" + str(i) for i in (643, 2, 9, 16, 0)]
R = {}

def log(key, value):
    R[key] = value
    print(key, json.dumps(value)[:700], flush=True)
    json.dump(R, open(os.path.join(OUT, "looksb4.json"), "w"), indent=1)

if ksp.state().get("save") != SAVE:
    if ksp.state().get("scene") == "FLIGHT": ksp.change_scene("TRACKSTATION", save=False); time.sleep(5)
    ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(6)
ksp.guard_save([SAVE])
if ksp.state().get("scene") != "TRACKSTATION": ksp.change_scene("TRACKSTATION"); time.sleep(5)

for star in SYSTEMS:
    tag = star.split("/")[-1]
    msg = pg("/materialize", {"star": star}).get("message")
    time.sleep(14)
    c = pg("/clouds")
    log("clouds." + tag, {"message": msg, "layers": c.get("layers")})
    for layer in c.get("layers") or []:
        for hdg in (35, 200):
            pg("/map-camera", {"body": layer["slot"], "distanceRadii": 2.6, "headingDeg": hdg, "pitchDeg": 15, "sunRelative": "true"})
            time.sleep(3)
            ksp.screenshot(f"{OUT}/shots/{tag}-{layer['slot']}-{layer['kind']}-h{hdg}.png", width=1280)
pg("/materialize", {"star": HOME}); time.sleep(4)
log("end", {"system": (status().get("galaxy") or {}).get("currentSystem")})
print("DONE", flush=True)
