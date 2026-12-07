"""P3 step 7 memory budget: 20 swaps between two large systems (Tracking Station), memory after GC at the start and every 5."""
import json, os, sys, time
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out"))  # results and screenshots (git-ignored)
os.makedirs(OUT + "/shots", exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg
A, B = "G92678FBC1719A9CB/S438.3.0/716", "G92678FBC1719A9CB/S447.-3.0/426"  # two 31-slot systems
def wait_tex():
    for _ in range(40):
        v = pg("/verify-applied")
        if v.get("ok") and v["textured"] >= v["solids"] and v["biomePixels"] >= v["solids"]: return v
        time.sleep(0.5)
    return v
def mem(): m = ksp.memory(True); return {k: m.get(k) for k in ("monoUsed", "unityAllocated")}
pg("/materialize", {"star": A}); wait_tex(); pg("/materialize", {"star": B}); wait_tex(); time.sleep(2)
rows = [("start", mem())]
for i in range(20):
    pg("/materialize", {"star": A if i % 2 == 0 else B}); v = wait_tex()
    if v.get("problems"): print("PROBLEMS", i, v["problems"][:3])
    if i % 5 == 4: time.sleep(2); rows.append((i + 1, mem()))
for r in rows: print(r)
s, e = rows[0][1], rows[-1][1]
print("DELTA MB mono", (e["monoUsed"] - s["monoUsed"]) / 2**20, "unity", (e["unityAllocated"] - s["unityAllocated"]) / 2**20, "per round trip unity", (e["unityAllocated"] - s["unityAllocated"]) / 2**20 / 10)
