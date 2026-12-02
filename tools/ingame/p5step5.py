"""P5 step 5 in game: the galaxy map. KSP at the pgtest save or the main menu. Writes p5step5.json and screenshots to
PG_TEST_OUT: opening in the Tracking Station, the zoom from the whole galaxy to single stars (frame time per step),
tilted views, picking against brute force, far out and near the core, locks and cleanup on a scene change, the Space
Center, flight (leaving and returning to stock map view), and memory across open/close cycles."""
import json, os, sys, time
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out"))
os.makedirs(OUT + "/shots", exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg

R = {}
ONLY = os.environ.get("PG_ONLY", "")  # comma-separated section names, empty = all

def want(section):
    return not ONLY or section in ONLY.split(",")

def log(key, value):
    R[key] = value
    print(key, json.dumps(value)[:600], flush=True)
    json.dump(R, open(OUT + "/p5step5.json", "w"), indent=1)

def shot(name):
    ksp.screenshot(f"{OUT}/shots/s5-{name}.png", width=1280)

def mem():
    m = ksp.memory(True)
    return {k: m.get(k) for k in ("monoUsed", "unityAllocated")}

def gmap(body=None):
    return pg("/gmap", body)

def settle(timeout=90):
    """Waits until the worker has answered the latest request and the uploads are done."""
    s = None
    time.sleep(0.4)
    for _ in range(timeout * 2):
        s = gmap()
        if s.get("open") and not s.get("workerBusy") and s.get("imageReady") and not s.get("pendingUploads"): return s
        time.sleep(0.5)
    return s

def brief(s):
    return {k: s.get(k) for k in ("viewWidthLy", "pitchDeg", "chunks", "stars", "resolvedSectors", "maxUploadMs", "workerFailure")} | \
           {"frame": (s.get("lastFrame") or {}).get("timings"), "radiusLy": (s.get("lastFrame") or {}).get("radiusLy")}

def locks():
    return gmap().get("locks") or ""

def to_scene(name):
    sc = ksp.state().get("scene")
    if sc == name: return
    if sc == "MAINMENU": ksp.load_save("pgtest", scene=name)
    elif sc == "FLIGHT": ksp.change_scene(name, save=False)
    else: ksp.change_scene(name)
    time.sleep(5)

if ksp.state().get("scene") == "MAINMENU": ksp.load_save("pgtest", scene="TRACKSTATION"); time.sleep(5)
ksp.guard_save(["pgtest"])
to_scene("TRACKSTATION")
log("mem.before", mem())

if want("ts"):
    # Open in the Tracking Station: the whole galaxy, top-down, then tilted.
    log("open", {k: v for k, v in gmap({"action": "open"}).items() if k in ("ok", "open", "reason", "suspended", "locks", "cannotOpen")})
    log("open.settled", brief(settle()))
    shot("galaxy")
    pg("/gmap/view", {"pitchDeg": 35, "headingDeg": 20}); time.sleep(2); shot("galaxy-tilted")
    pg("/gmap/view", {"pitchDeg": 90, "headingDeg": 0}); time.sleep(1)

    # Zoom from the whole galaxy to single stars around home, frame time at each step.
    zoom = {}
    for w in (120000, 40000, 16000, 6000, 2000, 800, 400, 150, 40, 8, 1, 0.1, 0.01):
        pg("/gmap/view", {"home": "true", "width": w})
        s = settle()
        ft = pg("/p5/frametime")
        zoom[str(w)] = brief(s) | {"frameMs": ft.get("meanMs"), "p95Ms": ft.get("p95Ms"), "maxMs": ft.get("maxMs")}
        print("zoom", w, json.dumps(zoom[str(w)])[:300], flush=True)
        if w in (40000, 6000, 2000, 400, 40, 1): shot(f"home-{w}")
    log("zoom", zoom)

    # A fly-in, as the double-click does: frame time while moving.
    pg("/gmap/view", {"home": "true", "width": 120000}); settle()
    pg("/gmap/view", {"home": "true", "width": 20, "fly": "true"}); time.sleep(0.2)
    log("flyin.frametime", pg("/p5/frametime")); settle()

    # Tilted near home, picking against brute force, a click selection.
    pg("/gmap/view", {"home": "true", "width": 200, "pitchDeg": 40, "headingDeg": 30}); settle(); time.sleep(1)
    shot("home-200-tilted")
    log("pickcheck.tilted", pg("/gmap/pick-check", {"count": 100}))
    pg("/gmap/view", {"pitchDeg": 90, "headingDeg": 0}); settle()
    log("pickcheck.topdown", pg("/gmap/pick-check", {"count": 100}))

    # Far out (59 000 ly from the centre) and near the core.
    for name, sector in (("rim", "921,0,0"), ("core", "31,0,0")):
        pg("/gmap/view", {"sector": sector, "width": 200, "pitchDeg": 60}); s = settle()
        log(f"{name}.200", brief(s)); shot(f"{name}-200")
        log(f"{name}.pickcheck", pg("/gmap/pick-check", {"count": 50}))
        pg("/gmap/view", {"width": 0.5}); s = settle(); log(f"{name}.0.5", brief(s))

    # A scene change with the map open: the lock must not survive it.
    pg("/gmap/view", {"home": "true", "width": 400, "pitchDeg": 90}); settle()
    log("mem.open", mem())
    ksp.change_scene("SPACECENTER"); time.sleep(5)
    log("afterSceneChange", {"open": gmap().get("open"), "lockLeft": "PG_GalaxyMap" in locks()})
    log("mem.closed", mem())

if want("ksc"):
    to_scene("SPACECENTER")
    log("ksc.open", {k: v for k, v in gmap({"action": "open"}).items() if k in ("ok", "open", "reason", "suspended", "locks")})
    settle(); shot("ksc-open")
    gmap({"action": "close"}); time.sleep(1)
    log("ksc.closed", {"open": gmap().get("open"), "lockLeft": "PG_GalaxyMap" in locks()})

if want("flight"):
    to_scene("SPACECENTER")
    ksp.launch_craft("Kerbal X", facility="VAB"); time.sleep(8)
    pg("/map", {"on": "true"}); time.sleep(3)
    log("flight.open", {k: v for k, v in gmap({"action": "open"}).items() if k in ("ok", "open", "reason", "suspended", "leftMapView", "locks")})
    settle(); shot("flight-open")
    log("flight.frametime", pg("/p5/frametime"))
    gmap({"action": "close"}); time.sleep(3)
    log("flight.closed", {"open": gmap().get("open"), "lockLeft": "PG_GalaxyMap" in locks(),
                          "mapViewBack": pg("/p5/map-host").get("mapView")})
    shot("flight-closed")

if want("cycles"):
    to_scene("TRACKSTATION")
    before = mem()
    for i in range(20):
        gmap({"action": "open"}); pg("/gmap/view", {"home": "true", "width": 300}); settle()
        gmap({"action": "close"}); time.sleep(0.5)
    time.sleep(3)
    log("cycles", {"before": before, "after": mem(), "lockLeft": "PG_GalaxyMap" in locks()})

print("DONE", flush=True)
