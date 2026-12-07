"""Looks B6 in game, terrain version 4 (save pgland, a copy of pgtravel): landing round trips on the landforms version 4
adds, a mesa top, a rift floor and a vent field. For each target: load its system, check the body's surface is version 4
with the landform placed and that the target spot lies in the landform's biome (stock's biome lookup too), put a rover
down at noon on it, wait until it settles (LANDED, ground ray steady), shoot it from 6, 40 and 400 m and from orbit
height, then quicksave and load that quicksave (stock F5/F9, the landed reload, without writing the save) and check it is
still LANDED within a metre and in the same biome.

The spot is the landform's own probe point from /status (the one in the wanted biome nearest the planned spot); the
planned latitude and longitude below come from the Core (KspMapper surfaces, version 4) and are used if no probe matches.
Writes b6landforms4.json and shots to PG_TEST_OUT (default tools/ingame/out/b6landforms4).

Before the first run (KSP closed or at the main menu, never while pgtravel is loaded):
    cp -r "$KAB_KSP_DIR/saves/pgtravel" "$KAB_KSP_DIR/saves/pgland"
Usage: python3 b6landforms4.py [tag ...]   (tags: mesa rift vents vents-airless; none = the first three)
"""
import json, math, os, sys, time
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out", "b6landforms4"))
os.makedirs(OUT + "/shots", exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg, status

SAVE = "pgland"
S = lambda i: "G92678FBC1719A9CB/S420.0.0/" + str(i)
# (tag, star, body display name, lat, lon, biome, what). pgtravel parks vessels in S420.0.0/2 (version 2) and /136 and
# S417.0.0/0 (version 1), so their ground is pinned: none of these targets is in them.
TARGETS = [
    ("mesa", S(6), "PG 420.0.0-6 b", -24.79, 161.19, "Mesas",
     "mesa top; desert world, 1.06 g, 13.7 kPa; mesas 336 m tall, 3 terraces"),
    ("rift", S(6), "PG 420.0.0-6 b", -13.41, 123.79, "Rift Floor",
     "rift floor; same body; rift 410 km long, floor 33.6 km wide, 5 segments"),
    ("vents", S(8), "Jeivon", -42.45, 9.23, "Vent Fields",
     "fracture trough in a vent field; ice world, 0.33 g, 6 kPa; 3 fractures 199 km long, dark fans"),
    ("vents-airless", S(18), "PG 420.0.0-18 d I", -74.02, 115.02, "Vent Fields",
     "vent field near the south pole of a small airless tiger-stripe moon, 0.02 g, bright fallout (optional)"),
]
DEFAULT = ("mesa", "rift", "vents")
WANT = set(sys.argv[1:]) or set(DEFAULT)
R = {}

def log(key, value):
    R[key] = value
    print(key, json.dumps(value, default=str)[:700], flush=True)
    json.dump(R, open(os.path.join(OUT, "b6landforms4.json"), "w"), indent=1, default=str)

def verdict(key, ok, detail=""):
    R.setdefault("verdicts", {})[key] = {"pass": bool(ok), "detail": str(detail)[:300]}
    print(("PASS " if ok else "FAIL ") + key + (": " + str(detail)[:250] if detail != "" else ""), flush=True)
    json.dump(R, open(os.path.join(OUT, "b6landforms4.json"), "w"), indent=1, default=str)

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
        row = {k: g.get(k) for k in ("situation", "packed", "groundRay", "altitude", "terrainAlt")}
        v = status().get("activeVessel") or {}
        row["lat"], row["lon"] = v.get("latitude"), v.get("longitude")
        out.append(row)
        time.sleep(gap)
    return out

def angle(lat1, lon1, lat2, lon2):
    a, b = math.radians(lat1), math.radians(lat2)
    c = math.sin(a) * math.sin(b) + math.cos(a) * math.cos(b) * math.cos(math.radians(lon2 - lon1))
    return math.degrees(math.acos(max(-1.0, min(1.0, c))))

def biome_at(slot, lat, lon):
    pts = (pg("/terrain-at", {"slot": slot, "lat": lat, "lon": lon}).get("points") or [{}])
    return pts[0]

if ksp.state().get("save") != SAVE:
    if ksp.state().get("scene") == "FLIGHT": scene("TRACKSTATION", save=False); time.sleep(5)
    ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(8)
ksp.guard_save([SAVE])
if ksp.state().get("scene") == "FLIGHT": scene("TRACKSTATION", save=False); time.sleep(5)

for tag, star, name, lat, lon, biome, what in TARGETS:
    if tag not in WANT: continue
    if ksp.state().get("scene") != "TRACKSTATION": scene("TRACKSTATION", save=False); time.sleep(5)
    pg("/materialize", {"star": star}); time.sleep(10)
    rows = [s for s in status().get("slots", []) if not s.get("parked") and (s.get("displayName") or "").replace("^N", "") == name]
    if not rows:
        verdict(tag + ".found", False, "body not loaded"); continue
    row = rows[0]
    terrain = ((row.get("pqs") or {}).get("terrain") or {})
    verdict(tag + ".version4", terrain.get("version") == 4 and biome in (terrain.get("biomes") or ""),
            "surface version %s, biomes %s, landforms %s" % (terrain.get("version"), terrain.get("biomes"), terrain.get("landforms")))
    # The landform's own probe in the wanted biome, nearest the planned spot.
    probes = [p for p in terrain.get("featureProbes") or [] if p.get("biome") == biome]
    if probes:
        best = min(probes, key=lambda p: angle(lat, lon, p["lat"], p["lon"]))
        if angle(lat, lon, best["lat"], best["lon"]) < 3.0: lat, lon = best["lat"], best["lon"]
    slot = row["slot"]
    spot = biome_at(slot, lat, lon)
    verdict(tag + ".spot", spot.get("biome") == biome and spot.get("stockBiome") == biome and
            abs((spot.get("stockAltitude") or 0) - (spot.get("fieldHeight") or 1e9)) < 1.0,
            "lat %.3f lon %.3f: %s / stock %s, height %s (stock %s)" % (lat, lon, spot.get("biome"), spot.get("stockBiome"),
                                                                        spot.get("fieldHeight"), spot.get("stockAltitude")))
    for _ in range(5):
        r = pg("/noon-at", {"slot": slot, "lon": lon}); time.sleep(1.5)
        if r.get("offDeg", 0) < 3 or r.get("tidallyLocked"): break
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
    at = biome_at(slot, before[-1].get("lat"), before[-1].get("lon")) if before[-1].get("lat") is not None else {}
    verdict(tag + ".biome", at.get("stockBiome") == biome, "landed in %s (field %s)" % (at.get("stockBiome"), at.get("biome")))
    for d, p in ((6, 20), (40, 15), (400, 18), (20000, 35)):
        pg("/flight-camera", {"headingDeg": 40, "pitchDeg": p, "distance": d}); time.sleep(4)
        ksp.screenshot(f"{OUT}/shots/{tag}-{d}m.png", width=1280)
    alt0 = before[-1].get("altitude")
    # The landed reload: stock F5 and F9 (travel probe routes), so pgland's persistent save is never written.
    pg("/travel/probe/quicksave", {"name": "b6v4-" + tag}); time.sleep(3)
    pg("/travel/probe/f9", {"name": "b6v4-" + tag})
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
    at1 = biome_at(slot, after[-1].get("lat"), after[-1].get("lon")) if after[-1].get("lat") is not None else {}
    verdict(tag + ".reloadBiome", at1.get("stockBiome") == biome, "after the reload in %s" % at1.get("stockBiome"))
    log(tag, {"body": name, "what": what, "lat": lat, "lon": lon, "spot": spot, "landedAt": at, "terrain": terrain,
              "before": before[-3:], "after": after[-3:]})
    scene("TRACKSTATION", save=False); time.sleep(5)

if ksp.state().get("scene") != "TRACKSTATION": scene("TRACKSTATION", save=False); time.sleep(5)
fails = [k for k, v in R.get("verdicts", {}).items() if not v["pass"]]
log("end", {"system": (status().get("galaxy") or {}).get("currentSystem"), "fails": fails})
print("DONE", len(R.get("verdicts", {})) - len(fails), "of", len(R.get("verdicts", {})), "passed", flush=True)
