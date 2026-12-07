"""P5 step 4 in game: the generated sky. KSP at the pgtest save or the main menu. Writes p5step4.json and screenshots to
PG_TEST_OUT: the home sky at the Space Center (day and night), the Tracking Station, a foreign system from orbit and in map
view, constellations, the stock background option, timings, frame time and memory."""
import json, os, sys, time
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out"))
os.makedirs(OUT + "/shots", exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg, status

SYS_B = "G92678FBC1719A9CB/S420.0.0/136"
SYS_A = "G92678FBC1719A9CB/S420.0.0/0"
R = {}

def log(key, value):
    R[key] = value
    print(key, json.dumps(value)[:500], flush=True)
    json.dump(R, open(OUT + "/p5step4.json", "w"), indent=1)

def shot(name):
    ksp.screenshot(f"{OUT}/shots/s4-{name}.png", width=1280)

def wait_ready(view, timeout=120):
    s = None
    for _ in range(timeout):
        s = pg("/p5/sky-status")
        if s.get(view, {}).get("ready"): return s
        if s.get(view, {}).get("failure"): return s
        time.sleep(1)
    return s

def mem():
    m = ksp.memory(True)
    return {k: m.get(k) for k in ("monoUsed", "unityAllocated")}

sc = ksp.state().get("scene")
if sc == "MAINMENU": ksp.load_save("pgtest", scene="SPACECENTER"); time.sleep(4)
elif sc != "SPACECENTER": ksp.change_scene("SPACECENTER"); time.sleep(4)
ksp.guard_save(["pgtest"])
log("mem.start", mem())

# Home sky at the Space Center
log("home.status", wait_ready("home"))
log("mem.home", mem())
log("ksc.sky", {k: v for k, v in pg("/p5/sky").items() if k in ("faceColor", "dayTimeFade", "atmosFade")})
shot("ksc")
# No night check here: the stock fade at the Space Center stayed black (dayTimeFade frozen at 464) through three game days
# of warp, and the sky copies the stock fade, so the Space Center shows no stars with or without the mod.
log("ksc.frametime.sky", pg("/p5/frametime"))
pg("/p5/sky-settings", {"enabled": "false"}); time.sleep(4)
log("ksc.frametime.stock", pg("/p5/frametime"))
pg("/p5/sky-settings", {"enabled": "true"}); time.sleep(2)

# Tracking Station: home, then a foreign system
ksp.change_scene("TRACKSTATION"); time.sleep(4)
shot("ts-home")
log("ts.materialize", pg("/materialize", {"star": SYS_B}).get("message"))
log("foreign.status", wait_ready("foreign"))
log("mem.foreign", mem())
pg("/probe-focus", {"body": "PGSlot00"}); time.sleep(3)
log("ts.foreign.status", {k: pg("/p5/sky-status").get(k) for k in ("shown", "stockFacesHidden", "fade")})
shot("ts-foreign")

# Flight around a foreign planet
ksp.change_scene("SPACECENTER"); time.sleep(3)
ksp.launch_craft("Bug-E Buggy", facility="SPH"); time.sleep(6)
slots = [x for x in status()["slots"] if not x.get("parked") and 12 <= x["slot"] <= 19]
target = slots[0]["slot"] if slots else 10
pg("/orbit-planet-slot", {"slot": target, "altitude": (slots[0]["radius"] * 1.5) if slots else -1}); time.sleep(6)
log("flight.status", {k: pg("/p5/sky-status").get(k) for k in ("shown", "stockFacesHidden", "fade")})
for heading, pitch in ((0, 10), (120, 30), (240, -20)):
    pg("/p5/flight-camera", {"distance": 30, "heading": heading, "pitch": pitch}); time.sleep(2)
    shot(f"flight-{heading}")
log("flight.frametime", pg("/p5/frametime"))
pg("/p5/sky-settings", {"constellations": "true"}); time.sleep(2); shot("flight-constellations")
pg("/p5/sky-settings", {"constellations": "false", "stockBackground": "true"}); time.sleep(2); shot("flight-stockbackground")
pg("/p5/sky-settings", {"stockBackground": "false"}); time.sleep(1)
pg("/map", {"on": "true"}); time.sleep(4); shot("map-foreign")
log("map.status", {k: pg("/p5/sky-status").get(k) for k in ("shown", "stockFacesHidden", "fade")})
pg("/map", {"on": "false"}); time.sleep(2)

# Orbit lines of the foreign system (map view, focused on the giant)
pg("/map", {"on": "true"}); time.sleep(3)
pg("/probe-focus", {"body": "PGSlot12"}); time.sleep(5)
log("orbitLines", {x["slot"]: x.get("orbitLine") for x in status()["slots"] if not x.get("parked")})
shot("map-giant-orbits")
pg("/probe-focus", {"body": "PGSlot00"}); time.sleep(4)
shot("map-star-orbits")
pg("/map", {"on": "false"}); time.sleep(2)

# Another system: the foreign sky is rebuilt
ksp.change_scene("TRACKSTATION", save=False); time.sleep(4)
log("ts.materializeA", pg("/materialize", {"star": SYS_A}).get("message"))
log("foreignA.status", wait_ready("foreign"))
time.sleep(5)
log("mem.end", mem())
print("DONE", flush=True)
