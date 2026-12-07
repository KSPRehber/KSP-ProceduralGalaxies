"""Map swap check (pgrings save): swapping systems in the Tracking Station leaves none of the parked bodies' orbit lines or
map icons on screen. Stock draws both in screen space and only the renderer's own LateUpdate takes them away, so a body
parked while its line was drawn used to leave it frozen there (owner, 2026-12-05: "double system visual glitch").
Loads S101 and S2 with the map camera on each star (as the star-look checks did), then the home system S144, and checks:
  lines   every parked slot's orbit line is off (GET /status);
  frozen  the home system shot from three angles shares almost no coloured pixels outside the star at the centre (a
          frozen line or icon keeps its pixels whatever the camera does; live orbits and the sky move).
Writes mapswap.json and shots to PG_TEST_OUT (default tools/ingame/out/mapswap). Usage: python3 mapswap.py
"""
import json, os, sys, time
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out", "mapswap"))
os.makedirs(OUT, exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg, status
from PIL import Image

SAVE, HOME = "pgrings", "G92678FBC1719A9CB/S420.0.0/144"
AWAY = ["G92678FBC1719A9CB/S420.0.0/101", "G92678FBC1719A9CB/S420.0.0/2"]
R = {}

def log(key, value):
    R[key] = value
    print(key, json.dumps(value, default=str)[:600], flush=True)
    json.dump(R, open(os.path.join(OUT, "mapswap.json"), "w"), indent=1, default=str)

def verdict(key, ok, detail=""):
    R.setdefault("verdicts", {})[key] = {"pass": bool(ok), "detail": str(detail)[:300]}
    print(("PASS " if ok else "FAIL ") + key + (": " + str(detail)[:250] if detail != "" else ""), flush=True)
    json.dump(R, open(os.path.join(OUT, "mapswap.json"), "w"), indent=1, default=str)

def star_camera(distance_m, pitch):
    s = status()
    star = s["slots"][0]
    return pg("/map-camera", {"body": star["bodyName"], "distanceRadii": distance_m / star["radius"], "pitchDeg": pitch, "headingDeg": 0})

def shared_coloured(paths):
    """Coloured pixels (orbit lines, icons) equal in every shot, inside the map area clear of KSP's UI and of the focused
    star at the centre (sampled every second pixel)."""
    ims = [Image.open(p).convert("HSV") for p in paths]
    w, h = ims[0].size
    sx, sy = w / 1280, h / 720
    n = 0
    for y in range(int(95 * sy), int(650 * sy), 2):
        for x in range(int(260 * sx), int(1180 * sx), 2):
            if ((x / sx - 640) ** 2 + (y / sy - 360) ** 2) < 150 ** 2: continue
            p = ims[0].getpixel((x, y))
            if p[1] <= 80 or p[2] <= 60: continue
            if all(abs(p[0] - q[0]) < 4 and abs(p[1] - q[1]) < 6 and abs(p[2] - q[2]) < 6 for q in (im.getpixel((x, y)) for im in ims[1:])):
                n += 1
    return n

if ksp.state().get("save") != SAVE:
    if ksp.state().get("scene") == "FLIGHT": ksp.change_scene("TRACKSTATION", save=False); time.sleep(5)
    ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(8)
ksp.guard_save([SAVE])
if ksp.state().get("scene") != "TRACKSTATION": ksp.change_scene("TRACKSTATION", save=False); time.sleep(6)

D = 2.53e9  # m, the view of the owner's screenshot: the inner planets and the far sides of the outer ones
pg("/materialize", {"star": HOME}); time.sleep(6)
star_camera(D, 25); time.sleep(3)
for i, away in enumerate(AWAY):
    pg("/materialize", {"star": away}); time.sleep(8)
    star_camera(D, 25); time.sleep(4)      # this system's lines and icons drawn
    ksp.screenshot(f"{OUT}/away{i}.png", width=1280)
pg("/materialize", {"star": HOME}); time.sleep(8)

s = status()
log("system", (s.get("galaxy") or {}).get("currentSystem"))
on = [r["slot"] for r in s.get("slots", []) if r.get("parked") and ((r.get("orbitLine") or {}).get("active"))]
parked = [r["slot"] for r in s.get("slots", []) if r.get("parked")]
log("parked", parked)
verdict("lines", parked and not on, "parked slots with their line on: %s" % on)

shots = []
for tag, pitch in (("top", 89), ("edge", 0.5), ("owner", 25)):
    star_camera(D, pitch); time.sleep(4)
    shots.append(f"{OUT}/{tag}.png")
    ksp.screenshot(shots[-1], width=1280)
shared = shared_coloured(shots)
verdict("frozen", shared < 40, "%d coloured pixels unchanged across the top, edge-on and 25 degree views" % shared)
star_camera(D, 25)
print("DONE", flush=True)
