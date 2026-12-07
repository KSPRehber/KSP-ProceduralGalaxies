"""P5 step 6 in game: navigation and the system on the map. KSP at the pgtest save or the main menu. Writes p5step6.json
and screenshots to PG_TEST_OUT: a pick in the sky, a pick on the map, setting a travel destination and keeping it across a
reload, the system view (home from stock orbits, the current system from the pool's, a generated one from the worker),
the orbit convention against KSP, constellations and region labels. The save's own destination is put back at the end."""
import json, os, sys, time
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out"))
os.makedirs(OUT + "/shots", exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg

R = {}

def log(key, value):
    R[key] = value
    print(key, json.dumps(value)[:700], flush=True)
    json.dump(R, open(OUT + "/p5step6.json", "w"), indent=1)

def shot(name):
    ksp.screenshot(f"{OUT}/shots/s6-{name}.png", width=1280)

def settle(timeout=90):
    time.sleep(0.5)
    s = None
    for _ in range(timeout * 2):
        s = pg("/gmap")
        if not s.get("open") or (not s.get("workerBusy") and not s.get("pendingUploads")): return s
        time.sleep(0.5)
    return s

sc = ksp.state().get("scene")
if sc == "MAINMENU": ksp.load_save("pgtest", scene="TRACKSTATION"); time.sleep(6)
elif sc == "FLIGHT": ksp.change_scene("TRACKSTATION", save=False); time.sleep(5)
elif sc != "TRACKSTATION": ksp.change_scene("TRACKSTATION"); time.sleep(5)
ksp.guard_save(["pgtest"])
owner_destination = pg("/nav").get("destination")
log("start", {"ownerDestination": owner_destination, "current": pg("/gmap").get("cannotOpen")})
pg("/gmap", {"action": "close"})

# 1. A pick in the sky: click a grid of screen points until one lands on a star (the navigator stays closed).
w, h = 1920, 1080
picked = None
for gy in range(80, h, 90):
    for gx in range(260, w, 90):
        r = pg("/sky-click", {"x": gx, "y": gy})
        if r.get("picked"):
            picked = (gx, gy, r)
            break
    if picked: break
log("sky.pick", {"at": picked[:2] if picked else None, "selected": picked[2].get("selected") if picked else None,
                 "from": picked[2].get("selectedFrom") if picked else None, "navigatorOpen": picked[2].get("navigatorOpen") if picked else None})

# 2. A pick on the map: click where the picker (checked against brute force) finds a drawn star.
pg("/gmap", {"action": "open"}); settle()
pg("/gmap/view", {"home": "true", "width": 60, "pitchDeg": 90, "headingDeg": 0}); settle(); time.sleep(1)
sample = pg("/gmap/pick-check", {"count": 40}).get("sample") or {}
star = sample.get("id")
if star: pg("/gmap/click", {"x": sample["x"], "y": sample["y"]}); time.sleep(1)
log("map.pick", {"selected": pg("/nav").get("selected"), "expected": star, "navigatorOpen": pg("/nav").get("navigatorOpen")})
shot("map-pick")

# 3. A destination, kept across a reload (the scene change saves; the main menu and load read it back).
dest = "G92678FBC1719A9CB/S423.2.0/7"
log("destination.set", pg("/nav", {"destination": dest}))
pg("/gmap/view", {"home": "true", "width": 900, "pitchDeg": 60}); settle(); time.sleep(1)
shot("route")
pg("/gmap", {"action": "close"})
ksp.change_scene("SPACECENTER"); time.sleep(4)
ksp.change_scene("MAINMENU", save=False); time.sleep(4)
ksp.load_save("pgtest", scene="TRACKSTATION"); time.sleep(6)
log("destination.afterReload", {"destination": pg("/nav").get("destination"), "expected": dest})

# 4. The system on the map: home (stock orbits), the current system (the pool's KSP orbits), a generated one (worker).
pg("/gmap", {"action": "open"}); settle()
for name, view in (("home", {"home": "true", "width": 3e-5, "pitchDeg": 55}), ("home-kerbin", None),
                   ("current", {"current": "true", "width": 3e-4, "pitchDeg": 55}), ("generated", {"star": dest, "width": 3e-4, "pitchDeg": 55})):
    if view is None: continue
    pg("/gmap/view", view); time.sleep(4); s = settle(); time.sleep(1)
    log(f"system.{name}", {k: s.get(k) for k in ("systemView", "systemBodies", "viewWidthLy")})
    shot(f"system-{name}")
log("system.check", pg("/gmap/system-check"))

# 5. Constellations and region labels.
pg("/gmap/view", {"home": "true", "width": 1200, "pitchDeg": 50, "constellations": "true"})
for _ in range(60):
    if pg("/gmap").get("constellations"): break
    time.sleep(1)
time.sleep(2)
log("constellations", pg("/gmap").get("constellations"))
shot("constellations")
pg("/gmap/view", {"home": "true", "width": 120000, "pitchDeg": 90, "constellations": "false"}); time.sleep(3)
shot("regions")
pg("/gmap", {"action": "close"})

# The save's own destination back.
if owner_destination: pg("/nav", {"destination": owner_destination})
else: pg("/nav", {"clear": "true"})
log("end", {"destination": pg("/nav").get("destination")})
print("DONE", flush=True)
