"""P5 step 0 probes in game (docs/p5-plan.md; research 18 §8, 19 §8, 20 §7). KSP at the pgtest save or the main menu.

Covers groups A (sky), B (map host, without drawing), C (Mono timings, upload, star-quad cost) and D (terrain materials,
with screenshots). Writes p5step0.json and screenshots to PG_TEST_OUT.
"""
import json, os, sys, time
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out"))
os.makedirs(OUT + "/shots", exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg, status, remove_test_vessels

SYSTEM = "G92678FBC1719A9CB/S420.0.0/136"
MOON = "PG 420.0.0-136 c I"   # airless, cratered, 99.6 km, a Duna clone
R = {}

def log(key, value):
    R[key] = value
    print(key, json.dumps(value)[:600], flush=True)
    json.dump(R, open(OUT + "/p5step0.json", "w"), indent=1)

def shot(name):
    ksp.screenshot(f"{OUT}/shots/p5-{name}.png", width=1280)

def frametime(settle=3):
    time.sleep(settle)
    return pg("/p5/frametime")

def map_host_cycle(tag):
    log(f"{tag}.mapHost.enter", pg("/p5/map-host", {"action": "enter"}))
    time.sleep(1.5)
    log(f"{tag}.mapHost.after1s", pg("/p5/map-host"))
    shot(f"{tag}-maphost")
    log(f"{tag}.mapHost.exit", pg("/p5/map-host", {"action": "exit"}))
    t0 = time.time()
    for i in range(20):
        pg("/p5/map-host", {"action": "enter"}); time.sleep(0.25)
        pg("/p5/map-host", {"action": "exit"}); time.sleep(0.25)
    log(f"{tag}.mapHost.cycle20", {"seconds": round(time.time() - t0, 1), "state": pg("/p5/map-host"), "frametime": frametime(2)})

# --- Tracking Station and Space Center -------------------------------------------------------------------------
if ksp.state().get("scene") == "MAINMENU": ksp.load_save("pgtest", scene="TRACKSTATION"); time.sleep(4)
ksp.guard_save(["pgtest"])
remove_test_vessels(SYSTEM)
ksp.change_scene("TRACKSTATION"); time.sleep(3)
log("ts.materialize", pg("/materialize", {"star": SYSTEM}).get("message")); time.sleep(3)
log("ts.cameras", pg("/p5/cameras"))
log("ts.sky", pg("/p5/sky"))
map_host_cycle("ts")

ksp.change_scene("SPACECENTER"); time.sleep(4)
log("ksc.cameras", pg("/p5/cameras"))
log("ksc.sky", pg("/p5/sky"))
map_host_cycle("ksc")

# C: Mono timings (worker) and the upload path
log("timing.start", pg("/p5/mono-timing", {"radius": 256, "radius2": 512, "mag": 6.5}))
for _ in range(120):
    r = pg("/p5/mono-timing", {"result": "true"})
    if not r.get("running"): break
    time.sleep(2)
log("timing.result", r)

# --- Flight on the airless moon ----------------------------------------------------------------------------------
ksp.launch_craft("Bug-E Buggy", facility="SPH"); time.sleep(6)
slot = [x for x in status()["slots"] if not x.get("parked") and (x.get("displayName") or "").replace("^N", "") == MOON][0]["slot"]
pg("/orbit-planet-slot", {"slot": slot}); time.sleep(6)
log("orbit.sky", pg("/p5/sky"))
pg("/land-on-planet-slot", {"slot": slot, "lat": -20, "lon": -150, "height": 10})
ksp.group("brakes", True); time.sleep(25)
log("ground.cameras", pg("/p5/cameras"))
log("ground.sky", pg("/p5/sky"))
pg("/p5/flight-camera", {"distance": 40, "pitch": 15}); time.sleep(2)
shot("ground-sky")

# A2 through time warp
ksp.warp(index=4); time.sleep(6)
log("ground.sky.warp1000", pg("/p5/sky"))
ksp.warp(index=0); time.sleep(3)

# Map view and the map host from flight (B4)
pg("/map", {"on": "true"}); time.sleep(3)
log("map.cameras", pg("/p5/cameras"))
log("map.sky", pg("/p5/sky"))
map_host_cycle("flightmap")
log("map.afterHost", {"mapView": pg("/p5/map-host").get("mapView")})
pg("/map", {"on": "false"}); time.sleep(3)

# A4: swap the cube's faces, unload, list the galaxy textures
log("sky.swap.before", pg("/p5/sky-swap", {"on": "false"}))
log("sky.swap.on", pg("/p5/sky-swap", {"on": "true", "unload": "true"}))
time.sleep(3); shot("ground-sky-swapped")
log("sky.swap.off", pg("/p5/sky-swap", {"on": "false", "unload": "true"}))

# C6: star-quad cost
log("quads.none", frametime(4))
for n in (20000, 200000):
    log(f"quads.{n}", pg("/p5/sky-quads", {"count": n, "pixels": 2}))
    log(f"quads.{n}.frametime", frametime(5))
    shot(f"ground-quads-{n}")
pg("/p5/sky-quads", {"count": 0})

# D: terrain materials on the moon (G4 report, G3 aerial, G1 donors, G2 combine)
log("pqs.report", pg("/p5/pqs-material", {"slot": slot}))
for dist in (50, 1000, 10000):
    pg("/p5/flight-camera", {"distance": dist, "pitch": 25}); time.sleep(4); shot(f"terrain-template-{dist}")
log("pqs.aerialOff", pg("/p5/pqs-material", {"slot": slot, "aerial": "off"}))
pg("/p5/flight-camera", {"distance": 10000, "pitch": 25}); time.sleep(3); shot("terrain-aerialoff-10000")
for donor in ("Mun", "Vall"):
    log(f"pqs.donor.{donor}", pg("/p5/pqs-material", {"slot": slot, "donor": donor, "aerial": "off"}))
    time.sleep(6)
    for dist in (50, 1000):
        pg("/p5/flight-camera", {"distance": dist, "pitch": 25}); time.sleep(4); shot(f"terrain-{donor}-{dist}")
log("pqs.fillGrey", pg("/p5/pqs-material", {"slot": slot, "fill": "grey"}))
pg("/p5/flight-camera", {"distance": 50, "pitch": 25}); time.sleep(4); shot("terrain-grey-50")
log("pqs.fillWhite", pg("/p5/pqs-material", {"slot": slot, "fill": "white", "set": "_tintColor=1,1,1,0"}))
time.sleep(3); shot("terrain-white-tint0-50")
log("pqs.tint1", pg("/p5/pqs-material", {"slot": slot, "set": "_tintColor=1,1,1,1"}))
time.sleep(3); shot("terrain-white-tint1-50")
log("pqs.restore", pg("/p5/pqs-material", {"slot": slot, "restore": "true"}))
time.sleep(5); shot("terrain-restored-50")

json.dump(R, open(OUT + "/p5step0.json", "w"), indent=1)
print("DONE", flush=True)
