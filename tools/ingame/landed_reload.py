"""P3 step 7 regression test: a landed vessel survives a main-menu reload on a fast-turning generated moon.

Before StockFixes/StoredQuadResync, the terrain colliders under a reloaded landed vessel sat up to ~20 m from the drawn
ground (stock's stored max-level quads do not turn with the body while the frame is inertial after a load), and the
vessel fell through the ground once physics resumed. Usage (KSP at the pgtest save or the main menu):

    python3 landed_reload.py [body display name] [on|off] [lat lon]

"off" turns the fix off for this session (dev route) to show the failure. Prints PASS or FAIL.
"""
import json, os, sys, threading, time
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out"))
os.makedirs(OUT, exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg, status, remove_test_vessels

SYSTEM = "G92678FBC1719A9CB/S420.0.0/136"
NAME = sys.argv[1] if len(sys.argv) > 1 else "PG 420.0.0-136 c I"  # 99.6 km moon, surface turning at 29 m/s
FIX = sys.argv[2] if len(sys.argv) > 2 else "on"
SPOT = (float(sys.argv[3]), float(sys.argv[4])) if len(sys.argv) > 4 else None  # default: a median-height spot (37.8° slope)
T0 = time.time()

def check():
    r = pg("/ground-check")
    r["t"] = round(time.time() - T0, 2)
    return r

def calm_landed(timeout=120):
    calm = 0
    for _ in range(timeout // 2):
        time.sleep(2)
        v = (status() or {}).get("activeVessel") or {}
        calm = calm + 1 if v.get("situation") == "LANDED" and v.get("packed") is False and (v.get("srfSpeed") or 1) < 0.1 else 0
        if calm >= 3: return v
    return None

if ksp.state().get("scene") == "MAINMENU": ksp.load_save("pgtest", scene="TRACKSTATION"); time.sleep(4)
ksp.guard_save(["pgtest"])
if ksp.state().get("scene") != "TRACKSTATION": ksp.change_scene("TRACKSTATION", save=True); time.sleep(3)
remove_test_vessels(SYSTEM)
ksp.change_scene("TRACKSTATION"); time.sleep(3)
print(pg("/materialize", {"star": SYSTEM}).get("message"))
print("fix", pg("/quad-resync", {"on": "true" if FIX == "on" else "false"}))
time.sleep(3)
ksp.change_scene("SPACECENTER"); time.sleep(3)
ksp.launch_craft("Bug-E Buggy", facility="SPH"); time.sleep(6)
pid = status()["activeVessel"]["pid"]
slot = [x["slot"] for x in status()["slots"] if not x.get("parked") and (x.get("displayName") or "").replace("^N", "") == NAME][0]
pts = [p for p in pg("/terrain-at", {"slot": slot, "grid": 30})["points"] if abs(p["lat"]) < 50 and p["biome"] != "Water"]
hs = sorted(p["fieldHeight"] for p in pts)
spot = [p for p in pts if abs(p["fieldHeight"] - hs[len(hs) // 2]) < 0.05 * (hs[-1] - hs[0] + 1)][0]
if SPOT: spot = {"lat": SPOT[0], "lon": SPOT[1]}
pg("/orbit-planet-slot", {"slot": slot}); time.sleep(6)
pg("/land-on-planet-slot", {"slot": slot, "lat": spot["lat"], "lon": spot["lon"], "height": 10})
ksp.group("brakes", True)
before = calm_landed()
print("landed", json.dumps({k: before.get(k) for k in ("altitude", "groundRay", "srfSpeed")} if before else None))
ksp.change_scene("TRACKSTATION", save=True); time.sleep(2)
ksp.change_scene("MAINMENU", save=True); time.sleep(2)
ksp.load_save("pgtest", scene="TRACKSTATION"); time.sleep(4)

mark = ksp.mark("landed-reload")
samples, stop = [], False
def poll():
    while not stop:
        try:
            if ksp.state().get("scene") == "FLIGHT": samples.append(check())
        except Exception: pass
        time.sleep(0.25)
th = threading.Thread(target=poll, daemon=True); th.start()
ksp.fly_vessel(pid)
time.sleep(15)
stop = True; th.join()

# A buggy that creeps downhill after the reload: are the brakes still holding? Cycle them and watch.
creep = None
v = (status() or {}).get("activeVessel") or {}
if v.get("situation") == "LANDED" and (v.get("srfSpeed") or 0) > 0.05:
    creep = {"before": round(v["srfSpeed"], 3)}
    ksp.group("brakes", False); time.sleep(1); ksp.group("brakes", True)
    time.sleep(20)
    v = (status() or {}).get("activeVessel") or {}
    creep["afterBrakeCycle"] = round(v.get("srfSpeed") or 0, 3)
    print("creep", json.dumps(creep))
crashed = "crashed through terrain" in ksp.log_since(mark)
offsets = [s["maxQuads"].get("storedOffsetM") for s in samples if s.get("maxQuads") and s["maxQuads"].get("count")]
unpacked = [s for s in samples if s.get("packed") is False]
ground = all(s.get("groundRay") is not None for s in unpacked[-10:]) if unpacked else False
final = samples[-1] if samples else {}
ok = not crashed and ground and final.get("situation") == "LANDED"
print(json.dumps({"fix": FIX, "worstStoredOffsetM": max(offsets) if offsets else None, "offsetAtUnpackM": unpacked[0]["maxQuads"].get("storedOffsetM") if unpacked else None,
                  "groundUnderVesselAfterUnpack": ground, "crashed": crashed, "final": {k: final.get(k) for k in ("situation", "altitude", "groundRay", "srfSpeed")},
                  "altitudeBefore": before.get("altitude") if before else None}))
json.dump(samples, open(os.path.join(OUT, f"landed-reload-{FIX}.json"), "w"), indent=1)
print("PASS" if ok else "FAIL")
