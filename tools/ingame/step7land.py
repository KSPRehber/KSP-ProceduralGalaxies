"""P3 step 7: landed round trips on six generated bodies (land, save, main menu, reload, F5/F9). KSP at pgtest or the main menu.
Usage: step7land.py [target index ...] (default: all six)."""
import json, os, sys, time
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out"))  # results and screenshots (git-ignored)
os.makedirs(OUT + "/shots", exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg, status, remove_test_vessels
from kab.client import Refused

SYS_A = "G92678FBC1719A9CB/S420.0.0/0"      # rocky world with air, 710 km (largest solid body)
SYS_B = "G92678FBC1719A9CB/S420.0.0/136"    # ocean world, ice world, moons
TARGETS = [  # (system, display name, kind of spot, label)
    (SYS_A, "PG 420.0.0-0 c", "mid", "rocky world with air (largest solid body)"),
    (SYS_B, "PG 420.0.0-136 c I", (-20, -150), "airless cratered moon (flat spot; surface turning at 29 m/s)"),
    (SYS_B, "PG 420.0.0-136 d", "mid", "ice world with air"),
    (SYS_B, "PG 420.0.0-136 b", "shore", "ocean world shore"),
    (SYS_B, "PG 420.0.0-136 b", "high", "ocean world highlands"),
    (SYS_B, "PG 420.0.0-136 g I", "high", "56 km icy moon, ridge (high relief, low gravity)"),
]
out = []

def leave(to):
    for _ in range(30):
        try:
            sc = ksp.state().get("scene")
            if sc == "MAINMENU": ksp.load_save("pgtest", scene=to); ksp.guard_save(["pgtest"]); time.sleep(4)
            elif sc == "FLIGHT": ksp.change_scene(to, save=True)
            elif sc != to: ksp.change_scene(to)
            return
        except Refused: time.sleep(2)
    raise SystemExit("could not leave flight")

def slot_of(name):
    for x in status()["slots"]:
        if not x.get("parked") and (x.get("displayName") or "").replace("^N", "") == name: return x["slot"]
    raise SystemExit("no slot shows " + name)

def spot(slot, kind):
    if isinstance(kind, tuple):
        p = pg("/terrain-at", {"slot": slot, "lat": kind[0], "lon": kind[1]})["points"][0]
        return p["lat"], p["lon"], p["fieldHeight"], p["biome"]
    pts = pg("/terrain-at", {"slot": slot, "grid": 30})["points"]
    mid = [p for p in pts if abs(p["lat"]) < 50 and p["biome"] not in ("Water",)]
    hs = sorted(p["fieldHeight"] for p in mid)
    if kind == "shore": c = [p for p in mid if 5 < p["fieldHeight"] < 120]
    elif kind == "high": c = [p for p in mid if p["fieldHeight"] >= hs[int(0.95 * (len(hs) - 1))]]
    else: c = [p for p in mid if abs(p["fieldHeight"] - hs[len(hs) // 2]) < 0.05 * (hs[-1] - hs[0] + 1)]
    p = c[0]
    return p["lat"], p["lon"], p["fieldHeight"], p["biome"]

def vstate(pid):
    v = status().get("activeVessel") or {}
    return {"sit": v.get("situation"), "alt": round(v.get("altitude") or 0, 2), "hFT": round(v.get("heightFromTerrain") or -1, 2),
            "parts": ksp.vessel(pid).get("partCount") if pid else None, "body": v.get("mainBody"), "packed": v.get("packed"),
            "srf": round(v.get("srfSpeed") or 0, 3)}

def settle(pid, timeout=120):
    """Waits until the vessel is unpacked, landed or splashed, and still (three readings 2 s apart under 10 cm/s)."""
    calm = 0
    st = vstate(pid)
    for i in range(timeout // 2):
        time.sleep(2)
        st = vstate(pid)
        calm = calm + 1 if st["sit"] in ("LANDED", "SPLASHED") and st["packed"] is False and st["srf"] < 0.1 else 0
        if calm >= 3: return st
    st["unsettled"] = True
    return st

ONLY = [int(a) for a in sys.argv[1:]]  # optional target indices
pg("/quad-resync", {"on": "true"})  # a landed_reload.py "off" run turns the fix off for the whole session
leave("TRACKSTATION")
for star in sorted({t[0] for i, t in enumerate(TARGETS) if not ONLY or i in ONLY}): remove_test_vessels(star)
leave("TRACKSTATION")
current = None
pid = None
for index, (system, name, kind, label) in enumerate(TARGETS):
    if ONLY and index not in ONLY: continue
    mark = ksp.mark("step7-" + label)
    if system != current:
        leave("TRACKSTATION")
        print("materialize", system, pg("/materialize", {"star": system}).get("message"), flush=True)
        current = system
        time.sleep(3)
        ksp.change_scene("SPACECENTER"); time.sleep(3)
        ksp.launch_craft("Bug-E Buggy", facility="SPH"); time.sleep(6)
        pid = status()["activeVessel"]["pid"]
    slot = slot_of(name)
    lat, lon, h, biome = spot(slot, kind)
    pg("/orbit-planet-slot", {"slot": slot}); time.sleep(6)
    pg("/land-on-planet-slot", {"slot": slot, "lat": lat, "lon": lon, "height": 10})
    try: ksp.group("brakes", True)
    except Exception: pass
    landed = settle(pid)
    # Save, main menu, reload, fly again.
    leave("TRACKSTATION"); time.sleep(2)
    ksp.change_scene("MAINMENU", save=True); time.sleep(2)
    ksp.load_save("pgtest", scene="TRACKSTATION"); time.sleep(4)
    ksp.fly_vessel(pid); reloaded = settle(pid)
    # Quicksave, quickload (through the Tracking Station: the bridge cannot quickload into flight).
    ksp.quicksave(); time.sleep(2)
    ksp.quickload(scene="TRACKSTATION"); time.sleep(4)
    ksp.fly_vessel(pid); quick = settle(pid)
    log = ksp.log_since(mark)
    bad = [l[:160] for l in log.splitlines() if "crashed" in l or "Exception" in l or "Restarted" in l or "Exploded" in l]
    reseated = [l.split("] ", 2)[-1][:120] for l in log.splitlines() if "stored quads re-seated" in l]
    res = {"target": label, "slot": slot, "spot": [lat, lon, round(h), biome], "landed": landed, "reloaded": reloaded, "quickloaded": quick,
           "reseated": reseated, "bad": bad[:4]}
    out.append(res); print(json.dumps(res), flush=True)
    ksp.screenshot(f"{OUT}/shots/step7-{index}-slot{slot}.png", width=1280)

json.dump({"landings": out}, open(OUT + "/step7-land-results.json", "w"), indent=1)
