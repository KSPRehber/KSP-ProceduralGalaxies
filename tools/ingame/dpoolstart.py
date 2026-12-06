"""Double pool, measurement 2 (docs/double-pool-plan.md §6): what group 1's 40 hidden slots cost at startup.
Launches KSP N times with the full pool (80 slots) and N times with group 0 only (PG_POOL_GROUPS=1), and from each
KSP.log reads the pool's injection time, the delay from PSystemSpawn's Awake to OnPSystemReady, its fix-up time and the
time from the log's first line to the main menu; then, at the main menu, Mono and Unity memory after a forced GC.
Kills KSP between runs (it must not be in use). Writes dpoolstart.json to PG_TEST_OUT (default
tools/ingame/out/dpoolstart). Usage: python3 dpoolstart.py [runs=3]
"""
import json, os, re, subprocess, sys, time
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out", "dpoolstart"))
os.makedirs(OUT, exist_ok=True)
sys.path.insert(0, HERE)
KAB = os.path.join(HERE, "..", "..", "..", "KSP-Agent-Bridge", "kabrun.py")
LOG = os.path.join(os.environ["KAB_KSP_DIR"], "KSP.log")
RUNS = int(sys.argv[1]) if len(sys.argv) > 1 else 3
MB = 1024 * 1024
R = {"full": [], "group0": []}

def stamp(line):
    m = re.search(r"\[(?:LOG|WRN|ERR|EXC) (\d+):(\d+):(\d+)\.(\d+)\]", line)
    return int(m.group(1)) * 3600 + int(m.group(2)) * 60 + int(m.group(3)) + int(m.group(4)) / 1000 if m else None

def parse():
    lines = open(LOG, encoding="utf-8", errors="replace").read().splitlines()
    first = next((stamp(l) for l in lines if stamp(l) is not None), None)
    out = {}
    for l in lines:
        m = re.search(r"Pool: injected (\d+) slot.* in ([\d.]+) ms", l)
        if m: out["slots"], out["injectMs"] = int(m.group(1)), float(m.group(2))
        m = re.search(r"Pool: OnPSystemReady (\d+) ms after PSystemSpawn Awake", l)
        if m: out["readyAfterAwakeMs"] = int(m.group(1))
        m = re.search(r"Pool: OnPSystemReady done in ([\d.]+) ms", l)
        if m: out["fixupMs"] = float(m.group(1))
        if "menuS" not in out and ("Scene Change : From LOADING to MAINMENU" in l or "MAINMENU" in l and "Scene" in l):
            t = stamp(l)
            if t is not None and first is not None: out["menuS"] = round(t - first, 1)
    return out

PROBE = """
import json, sys, time
sys.path.insert(0, %r)
from pgtest import ksp, pg
for _ in range(120):
    try:
        if ksp.state().get("scene") == "MAINMENU": break
    except Exception:
        pass
    time.sleep(3)
time.sleep(10)
pg("/gc", {}); time.sleep(1)
print(json.dumps(pg("/gc", {})["memory"]))
""" % HERE

def launch(env):
    """Kills KSP, launches it with env, waits for the main menu and returns its memory after a GC. The probe runs in its
    own process: each launch gets a new bridge address, and a client made for the last one cannot reach it."""
    subprocess.run([sys.executable, KAB, "kill"], capture_output=True)
    time.sleep(3)
    subprocess.run([sys.executable, KAB, "launch"], env=env, capture_output=True, timeout=600)
    out = subprocess.run([sys.executable, "-c", PROBE], capture_output=True, text=True, timeout=600)
    return json.loads(out.stdout.strip().splitlines()[-1])

for run in range(RUNS):
    for key, extra in (("full", {}), ("group0", {"PG_POOL_GROUPS": "1"})):
        env = dict(os.environ)
        env.pop("PG_POOL_GROUPS", None)
        env.update(extra)
        m = launch(env)
        row = parse()
        row.update({"monoMB": round(m["monoUsed"] / MB, 1), "unityAllocatedMB": round(m["unityAllocated"] / MB, 1),
                    "unityReservedMB": round(m["unityReserved"] / MB, 1)})
        R[key].append(row)
        json.dump(R, open(os.path.join(OUT, "dpoolstart.json"), "w"), indent=1)
        print(run, key, json.dumps(row), flush=True)
subprocess.run([sys.executable, KAB, "kill"], capture_output=True)
for key in R:
    rows = R[key]
    avg = {k: round(sum(r.get(k, 0) for r in rows) / len(rows), 1) for k in ("injectMs", "readyAfterAwakeMs", "fixupMs", "menuS", "monoMB", "unityAllocatedMB")}
    print("MEAN", key, json.dumps(avg), flush=True)
print("DONE", flush=True)
