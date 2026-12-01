"""P5 step 1 in game: donor terrain materials per kind, fog ramps, the settings round trip and leaks; plus the sky drift
check (probe A2). KSP at the pgtest save or the main menu. Writes p5step1.json and screenshots to PG_TEST_OUT."""
import json, os, sys, time
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out"))
os.makedirs(OUT + "/shots", exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg, status, remove_test_vessels

SYS_A = "G92678FBC1719A9CB/S420.0.0/0"
SYS_B = "G92678FBC1719A9CB/S420.0.0/136"
TARGETS = [  # (display name, lat, lon, label)
    ("PG 420.0.0-136 c I", -20, -150, "airless-moon"),
    ("PG 420.0.0-136 d", -45, 69, "ice-world-air"),
    ("PG 420.0.0-136 b", -45, -147, "ocean-world"),
    ("PG 420.0.0-136 g I", -45, -141, "icy-moon"),
]
R = {}

def log(key, value):
    R[key] = value
    print(key, json.dumps(value)[:700], flush=True)
    json.dump(R, open(OUT + "/p5step1.json", "w"), indent=1)

def shot(name):
    ksp.screenshot(f"{OUT}/shots/s1-{name}.png", width=1280)

def to_ts():
    sc = ksp.state().get("scene")
    if sc == "MAINMENU": ksp.load_save("pgtest", scene="TRACKSTATION"); time.sleep(4)
    elif sc != "TRACKSTATION": ksp.change_scene("TRACKSTATION", save=sc == "FLIGHT"); time.sleep(3)
    ksp.guard_save(["pgtest"])

def slot_of(name):
    return [x for x in status()["slots"] if not x.get("parked") and (x.get("displayName") or "").replace("^N", "") == name][0]["slot"]

def daylight(minimum=15):
    """Warps until the scene star is at least `minimum` degrees above the horizon (screenshots need light)."""
    e = None
    for _ in range(120):
        e = pg("/p5/sky").get("sunElevationDeg")
        if e is not None and e > minimum: break
        ksp.warp(index=5); time.sleep(1.5); ksp.warp(index=0); time.sleep(1.5)
    return e

VIEWS_ONLY = "views" in sys.argv[1:]

# Materials after materializing, and across swaps (leaks)
to_ts()
remove_test_vessels(SYS_B)
to_ts()
if not VIEWS_ONLY:
    log("count.start", pg("/p5/material-count"))
    for i, star in enumerate([SYS_A, SYS_B, SYS_A, SYS_B, SYS_A, SYS_B]):
        pg("/materialize", {"star": star}); time.sleep(2)
    log("count.after6swaps", pg("/p5/material-count"))
    for _ in range(4):
        pg("/materialize", {"star": SYS_A}); time.sleep(1); pg("/materialize", {"star": SYS_B}); time.sleep(1)
    log("count.after14swaps", pg("/p5/material-count"))
else:
    pg("/materialize", {"star": SYS_B}); time.sleep(2)

# Ground views on four kinds
ksp.change_scene("SPACECENTER"); time.sleep(3)
ksp.launch_craft("Bug-E Buggy", facility="SPH"); time.sleep(6)
for name, lat, lon, label in TARGETS:
    slot = slot_of(name)
    log(f"{label}.material", pg("/p5/pqs-material", {"slot": slot}))
    pg("/orbit-planet-slot", {"slot": slot}); time.sleep(5)
    pg("/land-on-planet-slot", {"slot": slot, "lat": lat, "lon": lon, "height": 10})
    ksp.group("brakes", True); time.sleep(20)
    log(f"{label}.sunElevation", daylight())
    for dist in (50, 1000, 10000):
        pg("/p5/flight-camera", {"distance": dist, "pitch": 20}); time.sleep(4); shot(f"{label}-{dist}")

if VIEWS_ONLY:
    print("DONE", flush=True); sys.exit(0)

# Probe A2: sky directions stored once in cube space stay on far bodies through warp and frame switches
pg("/p5/sky-markers", {})
log("sky.t0", pg("/p5/sky"))
ksp.warp(index=4); time.sleep(8); ksp.warp(index=0); time.sleep(3)
log("sky.afterWarp", pg("/p5/sky"))
slot = slot_of("PG 420.0.0-136 g I")
pg("/orbit-planet-slot", {"slot": slot, "altitude": 200000}); time.sleep(6)
log("sky.orbitInertial", pg("/p5/sky"))
ksp.warp(index=3); time.sleep(6); ksp.warp(index=0); time.sleep(3)
log("sky.orbitAfterWarp", pg("/p5/sky"))

# G9: terrain quality 3 -> 0 -> 3 in the Settings scene (stock re-clones from our materials; giants swap material)
to_ts()
log("count.beforeSettings", pg("/p5/material-count"))
ksp.change_scene("MAINMENU", save=True); time.sleep(3)
try:
    ksp.change_scene("SETTINGS"); time.sleep(3)
    log("settings.q0", pg("/p5/terrain-quality", {"quality": 0}))
    ksp.change_scene("MAINMENU"); time.sleep(2)
    ksp.load_save("pgtest", scene="TRACKSTATION"); time.sleep(5)
    log("count.atQuality0", pg("/p5/material-count"))
    ksp.change_scene("MAINMENU", save=True); time.sleep(3)
    ksp.change_scene("SETTINGS"); time.sleep(3)
    log("settings.q3", pg("/p5/terrain-quality", {"quality": 3}))
    ksp.change_scene("MAINMENU"); time.sleep(2)
except Exception as e:
    log("settings.error", str(e))
ksp.load_save("pgtest", scene="TRACKSTATION"); time.sleep(5)
log("count.afterSettings", pg("/p5/material-count"))
print("DONE", flush=True)
