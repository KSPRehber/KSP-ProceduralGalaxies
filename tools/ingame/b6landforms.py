"""Looks B6 in game (pgrings save): landing round trips on the landforms SurfaceGenerator version 3 switches on.
For each target: load its system, check the body's surface is version 3 with the landform placed, put a rover down at
noon on it, wait until it settles (LANDED, ground ray steady), shoot it from 6, 40 and 400 m, then quicksave and load
that quicksave (stock F9: the landed reload, without writing the save) and check it is still LANDED within a metre.
Writes b6landforms.json and shots to PG_TEST_OUT (default tools/ingame/out/b6landforms). Usage: python3 b6landforms.py [tag ...]
"""
import json, os, sys, time
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out", "b6landforms"))
os.makedirs(OUT + "/shots", exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg, status

SAVE, HOME = "pgrings", "G92678FBC1719A9CB/S420.0.0/144"
S = lambda i: "G92678FBC1719A9CB/S420.0.0/" + str(i)
TARGETS = [  # (tag, star, body display name, lat, lon, what) from TerrainPreview --landforms (docs/looks-plan.md B6)
    ("dunes", S(101), "PG 420.0.0-101 b", 1.2, -64.2, "crescent dunes"),
    # (PG 420.0.0-136 g V has one too, but pgrings parks vessels in that system, so its ground is pinned to version 1.)
    ("crater", S(2), "PG 420.0.0-2 e I", 84.6, -166.2, "rayed crater, r 4.5 km, near the north pole"),
    ("lavalake", S(2), "PG 420.0.0-2 c", -28.2, -100.4, "caldera lava lake, r 3.5 km"),
]
WANT = set(sys.argv[1:])
R = {}

def log(key, value):
    R[key] = value
    print(key, json.dumps(value, default=str)[:700], flush=True)
    json.dump(R, open(os.path.join(OUT, "b6landforms.json"), "w"), indent=1, default=str)

def verdict(key, ok, detail=""):
    R.setdefault("verdicts", {})[key] = {"pass": bool(ok), "detail": str(detail)[:300]}
    print(("PASS " if ok else "FAIL ") + key + (": " + str(detail)[:250] if detail != "" else ""), flush=True)

def scene(name, save=None):
    for attempt in range(10):
        try:
            return ksp.change_scene(name, save=save) if save is not None else ksp.change_scene(name)
        except Exception as e:
            if "busy" not in str(e) or attempt == 9: raise
            time.sleep(3)

def ground(n=10, gap=1.5):
    out = []
    for _ in range(n):
        g = pg("/ground-check")
        out.append({k: g.get(k) for k in ("situation", "packed", "groundRay", "altitude", "terrainAlt", "lat", "lon")})
        time.sleep(gap)
    return out

if ksp.state().get("save") != SAVE:
    if ksp.state().get("scene") == "FLIGHT": scene("TRACKSTATION", save=False); time.sleep(5)
    ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(8)
ksp.guard_save([SAVE])
if ksp.state().get("scene") == "FLIGHT": scene("TRACKSTATION", save=False); time.sleep(5)

for tag, star, name, lat, lon, what in TARGETS:
    if WANT and tag not in WANT: continue
    if ksp.state().get("scene") != "TRACKSTATION": scene("TRACKSTATION", save=False); time.sleep(5)
    pg("/materialize", {"star": star}); time.sleep(10)
    rows = [s for s in status().get("slots", []) if not s.get("parked") and (s.get("displayName") or "").replace("^N", "") == name]
    if not rows:
        verdict(tag + ".found", False, "body not loaded"); continue
    row = rows[0]
    terrain = ((row.get("pqs") or {}).get("terrain") or {})
    verdict(tag + ".version3", terrain.get("version") == 3, "surface version %s, landforms %s" % (terrain.get("version"), terrain.get("landforms")))
    slot = row["slot"]
    for _ in range(5):
        r = pg("/noon-at", {"slot": slot, "lon": lon}); time.sleep(1.5)
        if r.get("offDeg", 0) < 3 or r.get("tidallyLocked"): break
    at = pg("/terrain-at", {"slot": slot, "lat": lat, "lon": lon})
    scene("SPACECENTER"); time.sleep(4)
    ksp.launch_craft("Bug-E Buggy", facility="SPH"); time.sleep(6)
    pg("/orbit-planet-slot", {"slot": slot}); time.sleep(6)
    pg("/land-on-planet-slot", {"slot": slot, "lat": lat, "lon": lon, "height": 10})
    ksp.group("brakes", True); time.sleep(25)
    before = ground()
    rays = [g["groundRay"] for g in before if g.get("groundRay") is not None and g.get("packed") is False]
    landed = before[-1].get("situation") == "LANDED"
    verdict(tag + ".landed", landed and rays and max(rays) - min(rays) < 0.1,
            "%s, ground ray spread %s m" % (before[-1].get("situation"), (max(rays) - min(rays)) if rays else None))
    for d, p in ((6, 20), (40, 15), (400, 18)):
        pg("/flight-camera", {"headingDeg": 40, "pitchDeg": p, "distance": d}); time.sleep(4)
        ksp.screenshot(f"{OUT}/shots/{tag}-{d}m.png", width=1280)
    alt0 = before[-1].get("altitude")
    # The landed reload: stock F5 and F9 (travel probe routes), so pgrings' persistent save is never written.
    pg("/travel/probe/quicksave", {"name": "b6-" + tag}); time.sleep(3)
    pg("/travel/probe/f9", {"name": "b6-" + tag})
    t0 = time.time()
    while time.time() - t0 < 120:
        time.sleep(3)
        try:
            if ksp.state().get("scene") == "FLIGHT" and (pg("/travel/probe/state").get("busy") is None): break
        except Exception:
            pass
    time.sleep(15)
    after = ground(6)
    alt1 = after[-1].get("altitude")
    verdict(tag + ".reload", after[-1].get("situation") == "LANDED" and alt0 is not None and alt1 is not None and abs(alt1 - alt0) < 1.0,
            "%s, altitude %s -> %s" % (after[-1].get("situation"), alt0, alt1))
    log(tag, {"body": name, "what": what, "lat": lat, "lon": lon, "terrainAt": at, "terrain": terrain, "before": before[-3:], "after": after[-3:]})
    scene("TRACKSTATION", save=False); time.sleep(5)

if ksp.state().get("scene") != "TRACKSTATION": scene("TRACKSTATION", save=False); time.sleep(5)
pg("/materialize", {"star": HOME}); time.sleep(4)
log("end", {"system": (status().get("galaxy") or {}).get("currentSystem")})
print("DONE", flush=True)
