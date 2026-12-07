"""P3 step 7: materialize 100 systems in the Tracking Station and check each against its spec. Writes p3soak-results.json."""
import json, os, re, sys, time
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out"))  # results and screenshots (git-ignored)
os.makedirs(OUT + "/shots", exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg
stars = json.load(open(HERE + "/soak-stars.json"))
limit = int(sys.argv[1]) if len(sys.argv) > 1 else len(stars)
out = sys.argv[2] if len(sys.argv) > 2 else "p3soak-results.json"
results = []
if ksp.state().get("scene") == "MAINMENU":
    ksp.load_save("pgtest", scene="TRACKSTATION"); time.sleep(5)
ksp.guard_save(["pgtest"])
if ksp.state().get("scene") != "TRACKSTATION": ksp.change_scene("TRACKSTATION"); time.sleep(4)
mem0 = ksp.memory(True)
for k, st in enumerate(stars[:limit]):
    mark = ksp.mark(f"soak-{k}")
    t0 = time.time()
    r = pg("/materialize", {"star": st["star"]})
    wall = time.time() - t0
    v = {}
    for _ in range(40):
        v = pg("/verify-applied")
        if v.get("ok") and v.get("textured", 0) >= v.get("solids", 0) and v.get("biomePixels", 0) >= v.get("solids", 0): break
        time.sleep(0.5)
    texWait = time.time() - t0
    log = ksp.log_since(mark)
    applied = re.findall(r"applied to (\d+) slots in (\d+) ms", log)
    bad = [l[:200] for l in log.splitlines() if "Exception" in l or "Restarted" in l or ("[ERR" in l and "ProceduralGalaxies" in l)]
    res = {"i": k, "star": st["star"], "tag": st["tag"], "class": st["class"], "bodiesPlanned": st["bodies"], "msg": r.get("message") or r.get("reason"),
           "applyMs": int(applied[-1][1]) if applied else None, "slots": int(applied[-1][0]) if applied else None, "wallS": round(wall, 2),
           "texturesS": round(texWait, 2), "solids": v.get("solids"), "textured": v.get("textured"), "biomePixels": v.get("biomePixels"), "problems": v.get("problems", ["verify failed: " + str(v.get("reason"))])[:5],
           "errors": bad[:5]}
    if k % 10 == 9:
        m = ksp.memory(True)
        res["memory"] = {kk: m.get(kk) for kk in ("monoUsedMB", "unityAllocatedMB", "monoUsed", "unityAllocated", "totalAllocated") if kk in m} or m
    results.append(res)
    print(json.dumps(res), flush=True)
json.dump({"memoryStart": mem0, "results": results}, open(OUT + "/" + out, "w"), indent=1)
ok = [x for x in results if not x["problems"] and not x["errors"] and x["msg"] and x["msg"].startswith("Materialized") and x["biomePixels"] == x["solids"] and x["textured"] == x["solids"]]
apply = sorted(x["applyMs"] for x in results if x["applyMs"] is not None)
print(f"SUMMARY {len(ok)}/{len(results)} clean; apply ms median {apply[len(apply)//2] if apply else None}, p99 {apply[int(0.99*(len(apply)-1))] if apply else None}, max {apply[-1] if apply else None}")
fgk = sorted(x["applyMs"] for x in results if x["applyMs"] is not None and x["class"] in ("F", "G", "K"))
print(f"FGK apply ms median {fgk[len(fgk)//2] if fgk else None}, p99 {fgk[int(0.99*(len(fgk)-1))] if fgk else None}, max {fgk[-1] if fgk else None}")
