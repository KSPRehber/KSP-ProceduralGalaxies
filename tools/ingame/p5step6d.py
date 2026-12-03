"""P5 step 6d in game: zooming in on a planet of a system KSP has loaded hands over to KSP's map focused on that planet, and
every hand-off keeps the picture's roll as well as its direction (zoomed in on a system, the galaxy map orbits the
system's north as KSP's map does). KSP at the pgtest save or the main menu. Writes p5step6d.json and screenshots to
PG_TEST_OUT: the hand-off out of and back into KSP's map in the Tracking Station, the roll following the zoom, a planet
of home and of the current system handed to KSP's map, and the hand-off in flight. Angles compare the view direction and
the screen's up before and after each hand-off (both in KSP world axes); both should be near 0."""
import json, math, os, sys, time
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out"))
os.makedirs(OUT + "/shots", exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg

R = {}

def log(key, value):
    R[key] = value
    print(key, json.dumps(value)[:600], flush=True)
    json.dump(R, open(OUT + "/p5step6d.json", "w"), indent=1)

def shot(name):
    ksp.screenshot(f"{OUT}/shots/s6d-{name}.png", width=1280)

def settle(t=60):
    time.sleep(0.5)
    s = None
    for _ in range(t * 2):
        s = pg("/gmap")
        if not s.get("open") or (not s.get("flying") and not s.get("workerBusy") and not s.get("pendingUploads")): return s
        time.sleep(0.5)
    return s

def vec(s):
    return [float(x) for x in s.strip("[]()").split(",")]

def angle(a, b):
    a, b = vec(a), vec(b)
    d = sum(x * y for x, y in zip(a, b)) / math.sqrt(sum(x * x for x in a) * sum(y * y for y in b))
    return round(math.degrees(math.acos(max(-1, min(1, d)))), 3)

def axes():
    r = pg("/gmap/forward")
    return r["forward"], r["up"]

def brief(s):
    return {k: s.get(k) for k in ("open", "viewWidthLy", "systemView", "lock", "headingDeg", "pitchDeg", "rollDeg")}

def handoff(tag, direction):
    shot(f"{tag}-before")
    r = pg("/gmap/handoff", {"direction": direction}); time.sleep(3)
    f, u = axes()
    log(f"handoff.{tag}", {"ok": r.get("ok"), "reason": r.get("reason"), "stockTarget": r.get("stockTarget"),
                           "rollDeg": pg("/gmap").get("rollDeg"), "forwardAngleDeg": angle(r["forwardBefore"], f),
                           "upAngleDeg": angle(r["upBefore"], u)})
    shot(f"{tag}-after")

def body_index(bodies, name):
    # Entries read "3 Kerbin (texture)": index, name, whether its texture is in.
    for b in bodies or []:
        parts = str(b).split(" ")
        if len(parts) > 1 and parts[1] == name: return int(parts[0])
    return None

sc = ksp.state().get("scene")
if sc == "MAINMENU": ksp.load_save("pgtest", scene="TRACKSTATION"); time.sleep(6)
elif sc == "FLIGHT": ksp.change_scene("TRACKSTATION", save=False); time.sleep(6)
elif sc != "TRACKSTATION": ksp.change_scene("TRACKSTATION"); time.sleep(6)
ksp.guard_save(["pgtest"])
owner_destination = pg("/nav").get("destination")
pg("/gmap", {"action": "close"}); time.sleep(1)

# 1. Out of KSP's map and back, in the Tracking Station.
handoff("ts-out", "out")
handoff("ts-in", "in")

# 2. The roll follows the zoom, keeping the view direction: home's north at system scale, galactic north far out.
pg("/gmap", {"action": "open"}); settle()
pg("/gmap/view", {"home": "true", "width": 3e-5, "pitchDeg": 50, "headingDeg": 20}); time.sleep(3); settle(); time.sleep(1)
f0, _ = axes()
log("roll.system", brief(pg("/gmap")))
shot("roll-system")
pg("/gmap/view", {"width": 1.0}); time.sleep(2)
f1, _ = axes()
log("roll.out", dict(brief(pg("/gmap")), forwardAngleDeg=angle(f0, f1)))
shot("roll-out")
pg("/gmap/view", {"width": 3e-5}); time.sleep(3); settle(); time.sleep(1)
f2, _ = axes()
log("roll.backIn", dict(brief(pg("/gmap")), forwardAngleDeg=angle(f0, f2)))

# 3. A planet of home handed to KSP's map: lock on Kerbin, zoom in past its framing width.
r = pg("/gmap/view", {"home": "true", "width": 3e-5, "pitchDeg": 40, "headingDeg": 30}); time.sleep(3); settle()
bodies = pg("/gmap/view", {"bodyIndex": 0}).get("bodies")
k = body_index(bodies, "Kerbin")
log("home.bodies", {"count": len(bodies or []), "kerbin": k, "sample": (bodies or [])[:4]})
if k is not None:
    pg("/gmap/view", {"bodyIndex": k}); time.sleep(3); settle(); time.sleep(2)
    log("home.locked", brief(pg("/gmap")))
    handoff("kerbin", "in")

# 4. A planet of the current system.
pg("/gmap", {"action": "open"}); settle()
pg("/gmap/view", {"current": "true", "width": 3e-4, "pitchDeg": 45, "headingDeg": 200}); time.sleep(4); settle(); time.sleep(1)
r = pg("/gmap/view", {"bodyIndex": 1}); time.sleep(3); settle(); time.sleep(2)
log("current.locked", dict(brief(pg("/gmap")), bodies=len(r.get("bodies") or [])))
handoff("current", "in")

# 5. In flight map view at Kerbin.
ksp.change_scene("SPACECENTER"); time.sleep(4)
ksp.launch_craft("Kerbal X", facility="VAB"); time.sleep(8)
pg("/map", {"on": "true"}); time.sleep(3)
handoff("flight-out", "out")
handoff("flight-in", "in")
pg("/map", {"on": "false"}); time.sleep(2)

ksp.change_scene("TRACKSTATION", save=False); time.sleep(6)
if owner_destination: pg("/nav", {"destination": owner_destination})
log("end", {"destination": pg("/nav").get("destination"), "expected": owner_destination})
print("DONE", flush=True)
