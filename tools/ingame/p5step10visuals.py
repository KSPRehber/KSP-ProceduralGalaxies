"""P5 step 10, visuals for the owner's taste review (pgrings save). Five systems that together hold every body kind:
PG 420.0.0-71 (rocky, ice, moons, icy moons, gas giant with rings, ice giant, mini-Neptune), -31 (lava), -133 (ocean),
-373 (a hot Jupiter: its generated rings are dropped), -144 (a gas giant with icy bands). Each body is shot in KSP's
map in the Tracking Station, lit three-quarters from the front. Screenshots go to PG_TEST_OUT/review (default
tools/ingame/out/p5review), named system-slot-name; p5step10visuals.json lists them with each body's role."""
import json, os, sys, time
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out", "p5review"))
os.makedirs(OUT, exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg

SAVE = "pgrings"
SYSTEMS = ["G92678FBC1719A9CB/S420.0.0/71", "G92678FBC1719A9CB/S420.0.0/31", "G92678FBC1719A9CB/S420.0.0/133",
           "G92678FBC1719A9CB/S420.0.0/373", "G92678FBC1719A9CB/S420.0.0/144"]
R = {"shots": []}

if ksp.state().get("scene") == "FLIGHT": ksp.change_scene("TRACKSTATION", save=False); time.sleep(6)
if ksp.state().get("save") != SAVE: ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(6)
ksp.guard_save([SAVE])
for star in SYSTEMS:
    msg = pg("/materialize", {"star": star}).get("message")
    time.sleep(10)  # scaled textures and close-ups settle
    tag = star.split("/")[-1]
    slots = [s for s in pg("/status").get("slots", []) if not s.get("parked")]
    for s in slots:
        name = (s.get("displayName") or "").replace("^N", "")
        dist = 1.8 if s.get("isStar") else 3.4
        pg("/map-camera", {"body": s["bodyName"], "distanceRadii": dist, "headingDeg": 35, "pitchDeg": 18, "sunRelative": "true"})
        time.sleep(2.5)
        file = f"{tag}-{s['internalName']}-{name.replace(' ', '_')}.png"
        ksp.screenshot(os.path.join(OUT, file), width=1280)
        R["shots"].append({"system": star, "slot": s["internalName"], "role": s.get("role"), "name": name, "file": file,
                           "atmosphere": s.get("atmosphere"), "radius": s.get("radius")})
        print(file, flush=True)
    R[tag] = msg
    json.dump(R, open(os.path.join(OUT, "p5step10visuals.json"), "w"), indent=1)
print("DONE", len(R["shots"]), flush=True)
