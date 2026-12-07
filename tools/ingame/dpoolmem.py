"""Double pool step 0 (docs/double-pool-plan.md §6, measurement 1): what one live generated system costs, with today's code.
In the Tracking Station of save "pgdouble" (a copy of pgtravel's persistent save, made when missing), alternate an
empty system (star 5 of sector 420.0.0, a brown dwarf with no bodies) with systems of the census sizes in that sector:
the median (3 bodies), p90 (10), p99 (19) and the largest (29). After each load: wait for textures, force a GC (twice),
read Mono used, Unity allocated and reserved, and private bytes (GET /status via POST /gc). The cost of a system is
loaded minus the empty system just before it; the empty system after it shows whether everything was released.
Writes dpoolmem.json to PG_TEST_OUT (default tools/ingame/out/dpoolmem). Usage: python3 dpoolmem.py [rounds=2]
"""
import json, os, shutil, sys, time
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out", "dpoolmem"))
os.makedirs(OUT, exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg, status

SAVE = "pgdouble"
S = lambda i: "G92678FBC1719A9CB/S420.0.0/" + str(i)
EMPTY = S(5)
SYSTEMS = [("median, 3 bodies", S(794)), ("p90, 10 bodies", S(1062)), ("p99, 19 bodies", S(1190)), ("largest, 29 bodies", S(717))]
ROUNDS = int(sys.argv[1]) if len(sys.argv) > 1 else 2
MB = 1024 * 1024
R = {"systems": {}}

def save():
    json.dump(R, open(os.path.join(OUT, "dpoolmem.json"), "w"), indent=1)

def measure():
    pg("/gc", {}); time.sleep(1)
    m = pg("/gc", {})["memory"]
    return {k: round(m[k] / MB, 1) for k in ("monoUsed", "unityAllocated", "unityReserved", "privateBytes") if k in m}

def load(star, wait):
    t = time.time()
    r = pg("/materialize", {"star": star})
    took = time.time() - t
    if not r.get("ok", True): raise RuntimeError(str(r))
    time.sleep(wait)
    return round(took, 2)

saves = os.path.join(os.environ["KAB_KSP_DIR"], "saves")
if not os.path.isdir(os.path.join(saves, SAVE)):
    os.makedirs(os.path.join(saves, SAVE))
    shutil.copy(os.path.join(saves, "pgtravel", "persistent.sfs"), os.path.join(saves, SAVE, "persistent.sfs"))
if ksp.state().get("save") != SAVE:
    if ksp.state().get("scene") == "FLIGHT": ksp.change_scene("TRACKSTATION", save=False); time.sleep(5)
    ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(10)
ksp.guard_save([SAVE])
if ksp.state().get("scene") != "TRACKSTATION": ksp.change_scene("TRACKSTATION", save=False); time.sleep(6)

for rnd in range(ROUNDS):
    for name, star in SYSTEMS:
        load(EMPTY, 6)
        before = measure()
        took = load(star, 12)
        loaded = measure()
        load(EMPTY, 6)
        after = measure()
        row = {"loadS": took, "before": before, "loaded": loaded, "after": after,
               "costMB": {k: round(loaded[k] - before[k], 1) for k in loaded},
               "leftMB": {k: round(after[k] - before[k], 1) for k in after}}
        R["systems"].setdefault(name, []).append(row)
        save()
        print(rnd, name, "load %.2f s" % took, "cost", json.dumps(row["costMB"]), "left", json.dumps(row["leftMB"]), flush=True)
print("DONE", flush=True)
