"""P5 step 7c in game: loading a system into KSP from the galaxy map. Uses the pgrings save (see p5step7.py). Writes
p5step7c.json and screenshots to PG_TEST_OUT:
1. Tracking Station, no vessels in the loaded system: a double-click on another star loads it, and zooming in on one of
   its planets then hands over to KSP's map. Show on map loads too, and so does a double-click on a system's own star
   from inside the system.
2. A vessel in the loaded system: the map asks first, naming it; confirmed, the vessel is parked and the other system
   loads; loading the first again brings the vessel back.
3. Flight, the active vessel in the loaded system: the map only browses and says why."""
import sys
sys.exit("p5step7c.py is retired: since double pool step 4 a load asks no question and picks a slot group, and it ran on pgrings, which test scripts must not touch. Use dpool.py load map (save pgdouble) and tslist.py.")
import json, os, sys, time
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out"))
os.makedirs(OUT + "/shots", exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg

SAVE = "pgrings"
A = "G92678FBC1719A9CB/S420.0.-2/300"   # 3 planets, 1 moon
B = "G92678FBC1719A9CB/S420.0.0/144"    # the ringed giant's system
R = {}

def log(key, value):
    R[key] = value
    print(key, json.dumps(value)[:700], flush=True)
    json.dump(R, open(OUT + "/p5step7c.json", "w"), indent=1)

def shot(name):
    ksp.screenshot(f"{OUT}/shots/s7c-{name}.png", width=1280)

def settle(t=60):
    time.sleep(0.5)
    for _ in range(t * 2):
        s = pg("/gmap")
        if not s.get("open") or (not s.get("flying") and not s.get("workerBusy") and not s.get("pendingUploads")): return s
        time.sleep(0.5)
    return s

def current():
    return (pg("/status").get("galaxy") or {}).get("currentSystem")

def brief(s):
    return {k: s.get(k) for k in ("systemView", "systemLine", "systemNote", "load", "loadConfirm", "lock")}

def double_click(star):
    pg("/gmap/view", {"star": star, "width": 20, "pitchDeg": 70}); time.sleep(3)
    pg("/gmap/click", {}); time.sleep(0.3)
    return pg("/gmap/click", {"double": "true"})

def wait_loaded(star, timeout=60):
    t0 = time.time()
    while time.time() - t0 < timeout:
        if current() == star: return round(time.time() - t0, 1)
        time.sleep(0.5)
    return None

if ksp.state().get("scene") != "TRACKSTATION" or ksp.state().get("save") != SAVE:
    ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(6)
ksp.guard_save([SAVE])
start = current()
log("start", {"current": start, "vesselsToPark": None})
if start != B:
    log("setup", pg("/materialize", {"star": B}).get("message")); time.sleep(2)

# 1. Nothing to park: a double-click loads A; then a planet of A hands over to KSP's map.
pg("/gmap", {"action": "open"}); settle()
double_click(A)
took = wait_loaded(A)
settle(); time.sleep(3)
s = pg("/gmap")
log("load.A", {"seconds": took, "current": current(), **brief(s)})
shot("loaded-A")
bodies = pg("/gmap/view", {"bodyIndex": 0}).get("bodies") or []
def body_name(entry):
    return entry.split(" ", 1)[1].rsplit(" r=", 1)[0].replace(" (texture)", "")
planet = next((int(b.split(" ", 1)[0]) for b in bodies if body_name(b).endswith(" b")), None)
log("A.bodies", bodies[:6])
if planet is not None:
    pg("/gmap/view", {"bodyIndex": planet}); time.sleep(3); settle(); time.sleep(1)
    shot("A-planet-galaxy")
    r = pg("/gmap/handoff", {"direction": "in"}); time.sleep(3)
    log("A.handoff", {k: r.get(k) for k in ("ok", "reason", "stockTarget", "mapView")})
    shot("A-planet-ksp")

# 1b. Show on map loads too (owner: "auto loads on view on map"): B, then back to A by double-click on A's own star
# while zoomed into A (the star field has faded there; the system's star is picked instead).
pg("/gmap", {"action": "open"}); settle()
pg("/nav", {"showOnMap": B})
took = wait_loaded(B)
settle(); time.sleep(2)
log("showOnMap.B", {"seconds": took, "current": current(), **brief(pg("/gmap"))})
pg("/gmap/view", {"star": A, "width": 2e-5, "pitchDeg": 70}); time.sleep(4); settle(); time.sleep(1)
log("inside.A", brief(pg("/gmap")))
pg("/gmap/click", {}); time.sleep(0.3); pg("/gmap/click", {"double": "true"})
took = wait_loaded(A)
log("starClick.A", {"seconds": took, "current": current()})
pg("/gmap", {"action": "close"}); time.sleep(1)

# 2. A vessel in A: launch, put it in orbit of A's first planet slot, back to the Tracking Station with a save.
ksp.change_scene("SPACECENTER"); time.sleep(4)
ksp.launch_craft("Kerbal X", facility="VAB"); time.sleep(8)
log("vessel.orbit", pg("/orbit-planet-slot", {"slot": 1}).get("message")); time.sleep(4)
ksp.change_scene("TRACKSTATION", save=True); time.sleep(6)
pg("/gmap", {"action": "open"}); settle()
double_click(B); time.sleep(4); settle(); time.sleep(1)
s = pg("/gmap")
log("ask.B", {"current": current(), **brief(s)})
shot("ask-B")
pg("/gmap", {"action": "confirmLoad"})
took = wait_loaded(B)
settle(); time.sleep(2)
st = pg("/status").get("galaxy") or {}
log("load.B", {"seconds": took, "current": current(), "parkedCount": st.get("parkedCount"), **brief(pg("/gmap"))})
double_click(A); time.sleep(4); settle()
s = pg("/gmap")
log("ask.A", brief(s))  # B has no vessels: no question
took = wait_loaded(A)
time.sleep(2)
# Stock craft names are localization tags in the save: Kerbal X is "#autoLOC_501232".
kx = [v for v in ksp.vessels() if v.get("name") in ("Kerbal X", "#autoLOC_501232") and str(v.get("body", "")).startswith("PGSlot")]
log("load.A.again", {"seconds": took, "current": current(), "kerbalX": [{k: v.get(k) for k in ("name", "situation", "body", "pid")} for v in kx]})
pg("/gmap", {"action": "close"}); time.sleep(1)

# 3. Flight with the vessel in A: the map browses, but loading B is refused with the reason.
pid = next((v.get("pid") for v in kx if v.get("situation") == "ORBITING"), None)
if pid:
    ksp.fly_vessel(pid); time.sleep(8)
    pg("/map", {"on": "true"}); time.sleep(3)
    pg("/gmap/handoff", {"direction": "out"}); time.sleep(3)
    double_click(B); time.sleep(4); settle(); time.sleep(1)
    s = pg("/gmap")
    log("flight.B", {"current": current(), **brief(s)})
    shot("flight-B")
    pg("/gmap", {"action": "close"}); time.sleep(1)
    pg("/map", {"on": "false"}); time.sleep(2)
    ksp.change_scene("TRACKSTATION", save=False); time.sleep(6)
log("end", {"scene": ksp.state().get("scene"), "current": current()})
print("DONE", flush=True)
