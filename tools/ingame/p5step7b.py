"""P5 step 7b in game: sharper planet textures close up, and the galaxy map's note on systems KSP has not loaded. Uses
the pgrings save (see p5step7.py). Writes p5step7b.json and screenshots to PG_TEST_OUT:
- KSP's map in the Tracking Station: the gas giant and a solid planet close up (the 4096-wide colour map comes in) and
  far away again (it goes);
- the galaxy map: a body filling the view (2048, then 4096 wide), and back out;
- the note under the system line for a system KSP has not loaded, and none for the current system."""
import json, os, sys, time
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out"))
os.makedirs(OUT + "/shots", exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg

SAVE, GIANT = "pgrings", "PGSlot16"
LY = 9.4607304725808e15
R = {}

def log(key, value):
    R[key] = value
    print(key, json.dumps(value)[:600], flush=True)
    json.dump(R, open(OUT + "/p5step7b.json", "w"), indent=1)

def shot(name):
    ksp.screenshot(f"{OUT}/shots/s7b-{name}.png", width=1920)

def settle(t=60):
    time.sleep(0.5)
    for _ in range(t * 2):
        s = pg("/gmap")
        if not s.get("open") or (not s.get("flying") and not s.get("workerBusy") and not s.get("pendingUploads")): return s
        time.sleep(0.5)
    return s

def wait_for(get, want, timeout=40):
    t0 = time.time()
    while time.time() - t0 < timeout:
        v = get()
        if want(v): return v, round(time.time() - t0, 1)
        time.sleep(0.5)
    return get(), None

if ksp.state().get("scene") != "TRACKSTATION" or ksp.state().get("save") != SAVE:
    ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(6)
ksp.guard_save([SAVE])
pg("/gmap", {"action": "close"}); time.sleep(1)
# The checks below use PG 420.0.0-144 (the ringed giant's system); other tests may have loaded another.
B = "G92678FBC1719A9CB/S420.0.0/144"
if (pg("/status").get("galaxy") or {}).get("currentSystem") != B:
    log("setup", pg("/materialize", {"star": B}).get("message")); time.sleep(2)

# 1. KSP's map: the giant, then a solid planet, close up and far.
solid = None
for body, name in ((GIANT, "giant"), ("PGSlot01", "solid")):
    r = pg("/map-camera", {"body": body, "distanceRadii": 1.6, "headingDeg": 30, "pitchDeg": 10, "sunRelative": "true"})
    if not r.get("ok"):
        log(f"ksp.{name}", r); continue
    time.sleep(0.6)
    shot(f"ksp-{name}-before")
    status, took = wait_for(lambda: pg("/rings").get("closeUp"), lambda v: v is not None and v.startswith(body))
    time.sleep(1)
    shot(f"ksp-{name}-close")
    pg("/map-camera", {"body": body, "distanceRadii": 40, "headingDeg": 30, "pitchDeg": 10, "sunRelative": "true"})
    gone, took_out = wait_for(lambda: pg("/rings").get("closeUp"), lambda v: v is None, 10)
    log(f"ksp.{name}", {"closeUp": status, "secondsToCloseUp": took, "afterZoomOut": gone, "secondsToDrop": took_out})

# 2. The galaxy map: the ringed giant and a solid planet of the current system filling the view.
pg("/gmap", {"action": "open"}); settle()
pg("/gmap/view", {"current": "true", "width": 3e-4, "pitchDeg": 30}); time.sleep(4); settle()
bodies = pg("/gmap/view", {"bodyIndex": 0}).get("bodies") or []
def index_of(prefix):
    return next((int(b.split(" ", 1)[0]) for b in bodies if b.split(" ", 1)[1].startswith(prefix)), None)
for name, prefix in (("giant", "PG 420.0.0-144 j"), ("solid", "PG 420.0.0-144 b")):
    i = index_of(prefix)
    if i is None: continue
    pg("/gmap/view", {"bodyIndex": i}); time.sleep(3); settle()
    # Entries end with " r=<km>km". 12 radii across: about 160 px radius (a 2048-wide map for a solid body, whose
    # everyday map is 512); 3.5 radii across: about 550 px (4096 wide for either).
    radius_km = float(next(b for b in bodies if b.startswith(f"{i} ")).rsplit(" r=", 1)[1][:-2])
    steps = {}
    for across, want in (((12, " 2048"), (3.5, " 4096")) if name == "solid" else ((3.5, " 4096"),)):
        pg("/gmap/view", {"width": across * radius_km * 1000 / LY, "headingDeg": 40, "pitchDeg": 15})
        status, took = wait_for(lambda: pg("/gmap").get("closeUp"), lambda v, w=want: v is not None and v.endswith(w), 60)
        steps[want.strip()] = {"closeUp": status, "seconds": took}
        time.sleep(1)
        shot(f"gmap-{name}-{want.strip()}")
    width = pg("/gmap").get("viewWidthLy") or 0
    pg("/gmap/view", {"width": width * 30}); time.sleep(2)
    log(f"gmap.{name}", {"steps": steps, "afterZoomOut": pg("/gmap").get("closeUp"), "open": pg("/gmap").get("open")})

# 3. The note: none for the current system, one for a system KSP has not loaded.
pg("/gmap/view", {"current": "true", "width": 3e-4, "pitchDeg": 30}); time.sleep(4); settle()
log("note.current", {k: pg("/gmap").get(k) for k in ("systemLine", "systemNote")})
pg("/gmap/view", {"star": "G92678FBC1719A9CB/S420.0.-2/300", "width": 3e-4, "pitchDeg": 30}); time.sleep(5); settle(); time.sleep(2)
log("note.other", {k: pg("/gmap").get(k) for k in ("systemLine", "systemNote")})
shot("note-other")
pg("/gmap", {"action": "close"})
print("DONE", flush=True)
