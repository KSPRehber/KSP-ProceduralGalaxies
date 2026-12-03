"""P5 step 9 in game: lava glow. pgrings save, PG 420.0.0-31 loaded (b is a tidally locked lava world in slot 1).
Writes p5step9.json and screenshots to PG_TEST_OUT: KSP's map from the night, day and side; a rover at the midnight
point (glow close up), the glow state there (overlay quads, the terrain fade KSP writes); then the vessel lifted to
orbits from low to high to watch the hand-over between the close-up and the far glow; frame times."""
import json, os, sys, time
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out"))
os.makedirs(OUT + "/shots", exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg

SAVE, STAR, SLOT, BODY = "pgrings", "G92678FBC1719A9CB/S420.0.0/31", 1, "PGSlot01"
R = {}
def log(key, value):
    R[key] = value
    print(key, json.dumps(value)[:600], flush=True)
    json.dump(R, open(OUT + "/p5step9.json", "w"), indent=1)
def shot(name):
    ksp.screenshot(f"{OUT}/shots/s9-{name}.png", width=1280)
def glow():
    g = pg("/glow")
    s = next((x for x in g.get("slots", []) if x["slot"] == BODY), {})
    return {"altitude": g.get("altitude"), **s}
def frames(seconds=5):
    time.sleep(seconds)
    f = ksp.state().get("frames") or {}
    return {k: round(f.get(k, 0), 2) for k in ("meanMs", "p95Ms", "p99Ms", "maxMs")}

if ksp.state().get("save") != SAVE or ksp.state().get("scene") != "TRACKSTATION":
    if ksp.state().get("scene") == "FLIGHT": ksp.change_scene("TRACKSTATION", save=False); time.sleep(6)
    if ksp.state().get("save") != SAVE: ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(6)
ksp.guard_save([SAVE])
if (pg("/status").get("galaxy") or {}).get("currentSystem") != STAR:
    log("setup", pg("/materialize", {"star": STAR}).get("message")); time.sleep(8)
for name, h in (("night", 180), ("day", 0), ("side", 90)):
    pg("/map-camera", {"body": BODY, "distanceRadii": 4, "headingDeg": h, "pitchDeg": 10, "sunRelative": "true"}); time.sleep(3)
    shot("map-" + name)
g = glow()
log("far", g)

ksp.change_scene("SPACECENTER"); time.sleep(4)
ksp.launch_craft("Bug-E Buggy", facility="SPH"); time.sleep(6)
# The nearest glowing lava to midnight (lava channels cover a few per cent of the surface), a little off it.
spot = pg("/glow-spot", {"slot": SLOT, "lat": g.get("midnightLat", 0), "lon": g.get("midnightLon", 0), "radiusDeg": 25, "min": 0.6})
log("spot", spot)
lat, lon = (spot["lat"] + 0.02, spot["lon"]) if spot.get("ok") else (g.get("midnightLat", 0), g.get("midnightLon", 0))
log("land", pg("/land-on-planet-slot", {"slot": SLOT, "lat": round(lat, 4), "lon": round(lon, 4), "height": 3}).get("message"))
time.sleep(28)
log("ground", glow())
log("frames.ground", frames())
for hdg, pitch, dist in ((0, 10, 30), (120, 25, 120), (240, 60, 900)):
    pg("/flight-camera", {"headingDeg": hdg, "pitchDeg": pitch, "distance": dist}); time.sleep(3)
    shot(f"ground-h{hdg}")
# Up through the hand-over from terrain to scaled space (equatorial orbits, crossing midnight).
for alt in (20_000, 80_000, 250_000, 800_000):
    # Over the night side: the orbit starts at the midnight longitude (equatorial; mean anomaly from longitude 0).
    pg("/orbit-planet-slot", {"slot": SLOT, "altitude": alt, "meanAnomalyDeg": round(lon, 1)}); time.sleep(10)
    log(f"orbit.{alt // 1000}km", glow())
    for p in (-60, 60):  # one of these looks down at the planet
        pg("/flight-camera", {"headingDeg": 0, "pitchDeg": p, "distance": 50}); time.sleep(3)
        shot(f"orbit-{alt // 1000}km-p{p}")
ksp.change_scene("TRACKSTATION", save=False); time.sleep(6)
log("end", {"scene": ksp.state().get("scene")})
print("DONE", flush=True)
