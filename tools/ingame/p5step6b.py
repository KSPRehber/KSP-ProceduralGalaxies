"""P5 step 6b in game: map focus and the hand-off with KSP's map view. KSP at the pgtest save or the main menu. Writes
p5step6b.json and screenshots to PG_TEST_OUT: a double-click into a system with planets and into a planetless one, Show
on map for a body (lock on the body, followed through time warp), and the hand-off out of and back into KSP's map view,
twice in the Tracking Station and once in flight map view at Kerbin, comparing the view direction on both sides."""
import json, math, os, sys, time
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out"))
os.makedirs(OUT + "/shots", exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg

R = {}

def log(key, value):
    R[key] = value
    print(key, json.dumps(value)[:500], flush=True)
    json.dump(R, open(OUT + "/p5step6b.json", "w"), indent=1)

def shot(name):
    ksp.screenshot(f"{OUT}/shots/s6b-{name}.png", width=1280)

def settle(t=60):
    time.sleep(0.5)
    s = None
    for _ in range(t * 2):
        s = pg("/gmap")
        if not s.get("open") or (not s.get("flying") and not s.get("workerBusy") and not s.get("pendingUploads")): return s
        time.sleep(0.5)
    return s

def brief(s):
    return {k: s.get(k) for k in ("open", "viewWidthLy", "systemView", "systemBodies", "systemLine", "lock", "selected")}

def angle(a, b):
    a = [float(x) for x in a.strip("[]").split(",")]
    b = [float(x) for x in b.strip("[]").split(",")]
    d = sum(x * y for x, y in zip(a, b)) / math.sqrt(sum(x * x for x in a) * sum(y * y for y in b))
    return math.degrees(math.acos(max(-1, min(1, d))))

def handoff(tag):
    out = pg("/gmap/handoff", {"direction": "out"}); time.sleep(3)
    a1 = angle(out["forwardBefore"], pg("/gmap/forward")["forward"])
    shot(f"{tag}-galaxy")
    inn = pg("/gmap/handoff", {"direction": "in"}); time.sleep(3)
    a2 = angle(inn["forwardBefore"], pg("/gmap/forward")["forward"])
    shot(f"{tag}-stock")
    log(f"handoff.{tag}", {"out": {k: out.get(k) for k in ("ok", "reason", "open", "viewWidthLy", "lock")}, "outAngleDeg": a1,
                           "in": {k: inn.get(k) for k in ("ok", "reason", "open", "mapView")}, "inAngleDeg": a2})

sc = ksp.state().get("scene")
if sc == "MAINMENU": ksp.load_save("pgtest", scene="TRACKSTATION"); time.sleep(6)
elif sc == "FLIGHT": ksp.change_scene("TRACKSTATION", save=False); time.sleep(6)
elif sc != "TRACKSTATION": ksp.change_scene("TRACKSTATION"); time.sleep(6)
ksp.guard_save(["pgtest"])

# A double-click into a system with planets (a star the picker finds near home), and into a planetless one.
pg("/gmap", {"action": "open"}); settle()
for name, view in (("planets", {"star": "G92678FBC1719A9CB/S420.0.-1/667", "width": 20, "pitchDeg": 70}),
                   ("none", {"star": "G92678FBC1719A9CB/S420.0.-1/1073", "width": 20, "pitchDeg": 70})):
    pg("/gmap/view", view); time.sleep(3)
    pg("/gmap/click", {}); time.sleep(0.3); pg("/gmap/click", {"double": "true"})
    time.sleep(2); settle(); time.sleep(2)
    log(f"into.{name}", brief(pg("/gmap")))
    shot(f"into-{name}")

# Show on map for a body: into its system and onto the body, locked; the lock holds through warp.
log("body.showOnMap", pg("/nav", {"showOnMap": "G92678FBC1719A9CB/S420.0.0/136/1"}).get("ok"))
time.sleep(2); settle(); time.sleep(2)
log("body", brief(pg("/gmap")))
ksp.warp(index=4); time.sleep(4); ksp.warp(index=0); time.sleep(2)
log("body.afterWarp", brief(pg("/gmap")))
shot("body-after-warp")
pg("/gmap", {"action": "close"}); time.sleep(2)

# The hand-off, twice in the Tracking Station (the second checks nothing is left over from the first), then in flight.
handoff("ts1")
handoff("ts2")
ksp.change_scene("SPACECENTER"); time.sleep(4)
ksp.launch_craft("Kerbal X", facility="VAB"); time.sleep(8)
pg("/map", {"on": "true"}); time.sleep(3)
handoff("flight")
pg("/map", {"on": "false"}); time.sleep(2)
print("DONE", flush=True)
