"""Checks after the owner's playtest (2026-12-03), pgrings save, Tracking Station: KSP's map shows generated bodies
with their icon only (no Ap, Pe, AN, DN on every orbit), the generated system's star has no orbit line around Kerbol,
and a black hole selected on the galaxy map is labelled as one. Then the galaxy-map close-ups of step 7b (part 2 of
p5step7b.py). Screenshots to PG_TEST_OUT."""
import json, os, sys, time
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out"))
os.makedirs(OUT + "/shots", exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg

R = {}
def log(key, value):
    R[key] = value
    print(key, json.dumps(value)[:600], flush=True)
    json.dump(R, open(OUT + "/p5step7fix.json", "w"), indent=1)
def shot(name):
    ksp.screenshot(f"{OUT}/shots/fix-{name}.png", width=1280)

if ksp.state().get("scene") != "TRACKSTATION": ksp.change_scene("TRACKSTATION", save=False); time.sleep(6)
ksp.guard_save(["pgrings"])
pg("/gmap", {"action": "close"}); time.sleep(1)
# KSP's map: the loaded system's planets, then its star zoomed far out (the line around Kerbol is gone).
pg("/map-camera", {"body": "PGSlot00", "distanceRadii": 60000, "headingDeg": 30, "pitchDeg": 35}); time.sleep(3)
shot("ksp-system")
pg("/map-camera", {"body": "PGSlot00", "distanceRadii": 3e6, "headingDeg": 30, "pitchDeg": 35}); time.sleep(3)
shot("ksp-star-far")
# The galaxy map: the black hole of the owner's screenshot.
pg("/gmap", {"action": "open"}); time.sleep(3)
pg("/nav", {"select": "G92678FBC1719A9CB/S421.-1.1/378"})
pg("/gmap/view", {"star": "G92678FBC1719A9CB/S421.-1.1/378", "width": 26.5, "pitchDeg": 60}); time.sleep(6)
log("blackhole", {k: pg("/gmap").get(k) for k in ("selected", "systemLine", "systemNote")})
shot("blackhole")
pg("/gmap", {"action": "close"}); time.sleep(1)
print("DONE", flush=True)
