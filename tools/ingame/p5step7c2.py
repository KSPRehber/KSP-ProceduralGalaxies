"""P5 step 7c follow-up: the parts p5step7c.py could not show. pgrings save, Tracking Station, the loaded system holding
vessels (after p5step7c.py). Zoomed into another system, a double-click on that system's own star asks to load it (the
star field has faded there, so the star is picked from the system view); the HUD's Load into KSP button asks too; moving
on to a third star drops the question."""
import sys
sys.exit("p5step7c2.py is retired: since double pool step 4 a load asks no question and picks a slot group, and it ran on pgrings, which test scripts must not touch. Use dpool.py load map (save pgdouble) and tslist.py.")
import json, os, sys, time
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out"))
os.makedirs(OUT + "/shots", exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg

B = "G92678FBC1719A9CB/S420.0.0/144"
C = "G92678FBC1719A9CB/S420.0.-1/667"  # bright, with planets (the picker finds it; p5step6b.py)
R = {}
def log(key, value):
    R[key] = value
    print(key, json.dumps(value)[:500], flush=True)
    json.dump(R, open(OUT + "/p5step7c2.json", "w"), indent=1)
def brief():
    s = pg("/gmap")
    return {k: s.get(k) for k in ("systemView", "systemNote", "load", "loadConfirm", "viewWidthLy")}
def settle(t=30):
    time.sleep(0.5)
    for _ in range(t * 2):
        s = pg("/gmap")
        if not s.get("flying") and not s.get("workerBusy") and not s.get("pendingUploads"): return
        time.sleep(0.5)

if ksp.state().get("scene") != "TRACKSTATION": ksp.change_scene("TRACKSTATION", save=False); time.sleep(6)
ksp.guard_save(["pgrings"])
log("current", (pg("/status").get("galaxy") or {}).get("currentSystem"))
pg("/gmap", {"action": "open"}); settle()
pg("/gmap/view", {"star": B, "width": 2e-5, "pitchDeg": 70}); time.sleep(5); settle(); time.sleep(1)
log("insideB", brief())
pg("/gmap/click", {}); time.sleep(0.3); pg("/gmap/click", {"double": "true"}); time.sleep(4)
log("starDoubleClick", brief())
ksp.screenshot(OUT + "/shots/s7c2-ask.png", width=1280)
pg("/gmap", {"action": "cancelLoad"}); time.sleep(1)
pg("/gmap", {"action": "loadShown"}); time.sleep(4)
log("loadButton", brief())
pg("/gmap/view", {"star": C, "width": 20, "pitchDeg": 70}); time.sleep(3)
pg("/gmap/click", {}); time.sleep(0.3)
log("singleClickOnC", brief())
pg("/gmap/click", {"double": "true"}); time.sleep(4)
log("doubleClickOnC", brief())
pg("/gmap", {"action": "cancelLoad"})
pg("/gmap", {"action": "close"})
print("DONE", flush=True)
