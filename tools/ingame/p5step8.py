"""P5 step 8 in game: rocks on generated planets. pgrings save, PG 420.0.0-144 loaded. A rover is set down on a solid
planet slot; the script reads the scatter state (quads, objects, rocks, build time), takes screenshots around the
rover, measures frame time with scatter on and off and at half density, and checks the setting toggles live. Writes
p5step8.json and screenshots to PG_TEST_OUT."""
import json, os, sys, time
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out"))
os.makedirs(OUT + "/shots", exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg

SAVE, B = "pgrings", "G92678FBC1719A9CB/S420.0.0/144"
SLOT = int(sys.argv[1]) if len(sys.argv) > 1 else 1
R = {}

def log(key, value):
    R[key] = value
    print(key, json.dumps(value)[:600], flush=True)
    json.dump(R, open(OUT + "/p5step8.json", "w"), indent=1)

def shot(name):
    ksp.screenshot(f"{OUT}/shots/s8-{name}.png", width=1280)

def scatter():
    s = pg("/scatter")
    slot = next((x for x in s.get("slots", []) if x["slot"] == f"PGSlot{SLOT:02d}"), None)
    return {"on": s.get("on"), "factor": s.get("factor"), **({k: slot.get(k) for k in ("asset", "style", "quads", "pending", "objects", "rocks", "buildMs")} if slot else {})}

def frames(seconds=4):
    time.sleep(seconds)
    f = ksp.state().get("frames") or {}
    return {k: round(f.get(k, 0), 2) for k in ("meanMs", "p95Ms", "p99Ms", "maxMs")}

if ksp.state().get("save") != SAVE:
    ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(6)
ksp.guard_save([SAVE])
if (pg("/status").get("galaxy") or {}).get("currentSystem") != B:
    if ksp.state().get("scene") != "TRACKSTATION": ksp.change_scene("TRACKSTATION", save=False); time.sleep(6)
    log("setup", pg("/materialize", {"star": B}).get("message")); time.sleep(2)

ksp.change_scene("SPACECENTER"); time.sleep(4)
ksp.launch_craft("Bug-E Buggy", facility="SPH"); time.sleep(6)
log("land", pg("/land-on-planet-slot", {"slot": SLOT, "lat": 7, "lon": 113, "height": 3}).get("message"))  # daylight on PG 420.0.0-144 b
time.sleep(25)
pg("/scatter", {"on": "true", "factor": "1"}); time.sleep(8)
log("scatter.on", scatter())
pg("/flight-camera", {"headingDeg": 120, "pitchDeg": 18, "distance": 60})
log("frames.on", frames(6))  # before any screenshot: they stall a frame
for hdg, pitch, dist in ((0, 12, 25), (120, 18, 60), (240, 8, 15)):
    pg("/flight-camera", {"headingDeg": hdg, "pitchDeg": pitch, "distance": dist}); time.sleep(2)
    shot(f"rover-h{hdg}")
pg("/flight-camera", {"headingDeg": 120, "pitchDeg": 18, "distance": 60})
pg("/scatter", {"on": "false"}); time.sleep(2)
log("scatter.off", scatter())
log("frames.off", frames(6))
shot("off")
pg("/scatter", {"on": "true", "factor": "0.5"}); time.sleep(8)
log("scatter.half", scatter())
log("frames.half", frames(6))
pg("/scatter", {"on": "true", "factor": "1"}); time.sleep(8)
log("scatter.back", scatter())
pg("/flight-camera", {"headingDeg": 60, "pitchDeg": 45, "distance": 600}); time.sleep(4)
shot("above")
ksp.change_scene("TRACKSTATION", save=False); time.sleep(6)
log("end", {"scene": ksp.state().get("scene")})
print("DONE", flush=True)
