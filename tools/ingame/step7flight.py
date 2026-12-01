"""P3 step 7 flight checks. KSP at the pgtest save or the main menu.

1. Atmosphere of a generated rocky world (system A, 121.6 kPa, 82 km deep): a decaying orbit at 70 km (drag acts), one
   orbit at 45 km, then the vessel set at 25, 10 and 2 km with no ground speed (an orbit that low burns a rover up).
   Each sample compares the air the vessel feels with the stored spec's curves (/atmo-check).
2. A generated gas giant (system B): orbit at one radius up, check the vessel's body and orbit, and show the map view.
"""
import json, os, sys, time
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out"))
os.makedirs(OUT + "/shots", exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg, status

SYS_A = "G92678FBC1719A9CB/S420.0.0/0"    # rocky world "c" with air
SYS_B = "G92678FBC1719A9CB/S420.0.0/136"  # has gas giants

def to_tracking_station():
    sc = ksp.state().get("scene")
    if sc == "MAINMENU": ksp.load_save("pgtest", scene="TRACKSTATION"); time.sleep(4)
    elif sc != "TRACKSTATION": ksp.change_scene("TRACKSTATION", save=False); time.sleep(3)
    ksp.guard_save(["pgtest"])

def fly_new_buggy(system):
    to_tracking_station()
    print("materialize", pg("/materialize", {"star": system}).get("message"), flush=True)
    time.sleep(3)
    ksp.change_scene("SPACECENTER"); time.sleep(3)
    ksp.launch_craft("Bug-E Buggy", facility="SPH"); time.sleep(6)

def slot_named(name):
    return [x for x in status()["slots"] if not x.get("parked") and (x.get("displayName") or "").replace("^N", "") == name][0]

def sample(phase):
    # A paused game (the Escape menu) freezes the vessel's air readings: wait, and say so if it stays paused.
    for _ in range(30):
        if not ksp.state().get("paused"): break
        time.sleep(1)
    r = pg("/atmo-check")
    r["paused"] = bool(ksp.state().get("paused"))
    r["phase"] = phase
    if r.get("ok"):
        sp = r["specPressureKPa"]
        r["pressureRelError"] = (r["vesselPressureKPa"] - sp) / sp if sp else None
    return r

# 1. Atmosphere
fly_new_buggy(SYS_A)
rocky = slot_named("PG 420.0.0-0 c")["slot"]
atmo = []
pg("/orbit-planet-slot", {"slot": rocky, "altitude": 70000}); time.sleep(3)
for _ in range(10):
    atmo.append(sample("orbit 70 km (decaying)")); time.sleep(2.5)
pg("/orbit-planet-slot", {"slot": rocky, "altitude": 45000}); time.sleep(2)
atmo.append(sample("orbit 45 km"))
for alt in (25000, 10000, 2000):
    pg("/land-on-planet-slot", {"slot": rocky, "lat": -20, "lon": 40, "height": alt}); time.sleep(2)
    atmo.append(sample(f"set at {alt // 1000} km"))
for a in atmo:
    if a.get("ok"):
        print(f'{a["phase"]:24} alt {a["altitude"]:8.0f}  P {a["vesselPressureKPa"]:.5g} kPa (curve {a["specPressureKPa"]:.5g}, {a["pressureRelError"]:+.1e})'
              f'  T {a["vesselAirTemperatureK"]:.1f} K (base {a["specBaseTemperatureK"]:.1f}, body {a["bodyBaseTemperatureK"]:.1f})  v {a["speed"]:.0f} m/s', flush=True)
    else:
        print(a["phase"], a, flush=True)

# 2. A gas giant and the map view
fly_new_buggy(SYS_B)
giants = [x for x in status()["slots"] if 12 <= x["slot"] <= 19 and not x.get("parked")]
giant = None
if giants:
    g = giants[0]
    pg("/orbit-planet-slot", {"slot": g["slot"], "altitude": g["radius"]}); time.sleep(5)
    v = status().get("activeVessel") or {}
    pg("/map", {"on": "true"}); time.sleep(4)
    ksp.screenshot(f"{OUT}/shots/step7-giant-map.png", width=1280)
    pg("/map", {"on": "false"}); time.sleep(3)
    ksp.screenshot(f"{OUT}/shots/step7-giant-flight.png", width=1280)
    giant = {"slot": g["slot"], "name": g.get("displayName"), "radius": g["radius"], "vesselBody": v.get("mainBody"),
             "situation": v.get("situation"), "sma": v.get("sma"), "smaOverRadius": (v.get("sma") or 0) / g["radius"], "ecc": v.get("ecc")}
print("GIANT", json.dumps(giant), flush=True)
json.dump({"atmosphere": atmo, "giant": giant}, open(OUT + "/step7-flight-results.json", "w"), indent=1)
