"""P5 step 10, the sky: 50 materialized systems in a row (pgrings save), each sky's build and upload times and the
largest main-thread upload frame, memory after a GC every 10; then the home sky after a reload, and a pick in the sky.
Writes p5step10sky.json to PG_TEST_OUT."""
import json, os, sys, time
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out"))
os.makedirs(OUT, exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg

SAVE = "pgrings"
# The first 50 systems with planets in sector 420.0.0 (GoldenCheck --system 92678FBC1719A9CB 420.0.0 0 220).
STARS = ['G92678FBC1719A9CB/S420.0.0/0', 'G92678FBC1719A9CB/S420.0.0/1', 'G92678FBC1719A9CB/S420.0.0/2', 'G92678FBC1719A9CB/S420.0.0/3', 'G92678FBC1719A9CB/S420.0.0/4', 'G92678FBC1719A9CB/S420.0.0/6', 'G92678FBC1719A9CB/S420.0.0/8', 'G92678FBC1719A9CB/S420.0.0/9', 'G92678FBC1719A9CB/S420.0.0/11', 'G92678FBC1719A9CB/S420.0.0/12', 'G92678FBC1719A9CB/S420.0.0/13', 'G92678FBC1719A9CB/S420.0.0/14', 'G92678FBC1719A9CB/S420.0.0/15', 'G92678FBC1719A9CB/S420.0.0/16', 'G92678FBC1719A9CB/S420.0.0/17', 'G92678FBC1719A9CB/S420.0.0/18', 'G92678FBC1719A9CB/S420.0.0/19', 'G92678FBC1719A9CB/S420.0.0/20', 'G92678FBC1719A9CB/S420.0.0/21', 'G92678FBC1719A9CB/S420.0.0/22', 'G92678FBC1719A9CB/S420.0.0/23', 'G92678FBC1719A9CB/S420.0.0/24', 'G92678FBC1719A9CB/S420.0.0/25', 'G92678FBC1719A9CB/S420.0.0/26', 'G92678FBC1719A9CB/S420.0.0/27', 'G92678FBC1719A9CB/S420.0.0/28', 'G92678FBC1719A9CB/S420.0.0/29', 'G92678FBC1719A9CB/S420.0.0/30', 'G92678FBC1719A9CB/S420.0.0/31', 'G92678FBC1719A9CB/S420.0.0/32', 'G92678FBC1719A9CB/S420.0.0/34', 'G92678FBC1719A9CB/S420.0.0/35', 'G92678FBC1719A9CB/S420.0.0/36', 'G92678FBC1719A9CB/S420.0.0/37', 'G92678FBC1719A9CB/S420.0.0/38', 'G92678FBC1719A9CB/S420.0.0/39', 'G92678FBC1719A9CB/S420.0.0/41', 'G92678FBC1719A9CB/S420.0.0/42', 'G92678FBC1719A9CB/S420.0.0/43', 'G92678FBC1719A9CB/S420.0.0/44', 'G92678FBC1719A9CB/S420.0.0/45', 'G92678FBC1719A9CB/S420.0.0/46', 'G92678FBC1719A9CB/S420.0.0/47', 'G92678FBC1719A9CB/S420.0.0/48', 'G92678FBC1719A9CB/S420.0.0/49', 'G92678FBC1719A9CB/S420.0.0/50', 'G92678FBC1719A9CB/S420.0.0/52', 'G92678FBC1719A9CB/S420.0.0/53', 'G92678FBC1719A9CB/S420.0.0/54', 'G92678FBC1719A9CB/S420.0.0/55']
R = {"systems": []}
def save():
    json.dump(R, open(OUT + "/p5step10sky.json", "w"), indent=1)
def log(key, value):
    R[key] = value
    print(key, json.dumps(value)[:400], flush=True)
    save()

if ksp.state().get("scene") == "FLIGHT": ksp.change_scene("TRACKSTATION", save=False); time.sleep(6)
if ksp.state().get("save") != SAVE: ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(6)
if ksp.state().get("scene") != "TRACKSTATION": ksp.change_scene("TRACKSTATION"); time.sleep(6)
ksp.guard_save([SAVE])
log("start", {"memory": pg("/gc", {}).get("memory")})
for n, star in enumerate(STARS, 1):
    t0 = time.time()
    msg = pg("/materialize", {"star": star}).get("message")
    st = {}
    for _ in range(240):
        st = (pg("/p5/sky-status").get("foreign") or {})
        if st.get("want") == star and st.get("ready") and not st.get("building") and not st.get("pending"): break
        time.sleep(0.25)
    row = {"n": n, "star": star, "ok": st.get("want") == star and st.get("ready"), "readyS": round(time.time() - t0, 2),
           "buildMs": round(st.get("buildMs") or 0), "uploadMs": round(st.get("uploadMs") or 0, 1),
           "uploadMaxMs": round(st.get("uploadMaxMs") or 0, 2), "stars": st.get("stars"), "materialize": msg}
    R["systems"].append(row)
    print(json.dumps(row), flush=True)
    if n % 10 == 0: log(f"memory.{n}", pg("/gc", {}).get("memory"))
    save()
rows = R["systems"]
log("summary", {"ok": sum(1 for r in rows if r["ok"]), "of": len(rows),
                "buildMsMax": max(r["buildMs"] for r in rows), "buildMsMean": round(sum(r["buildMs"] for r in rows) / len(rows)),
                "uploadMaxMsMax": max(r["uploadMaxMs"] for r in rows), "readySMax": max(r["readyS"] for r in rows)})

# The home sky after a reload, then a pick in the sky.
ksp.change_scene("SPACECENTER"); time.sleep(4)
ksp.change_scene("MAINMENU", save=False); time.sleep(4)
ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(8)
s = pg("/p5/sky-status")
log("reload", {"shown": s.get("shown"), "home": {k: (s.get("home") or {}).get(k) for k in ("ready", "stars", "failure")},
               "foreign": {k: (s.get("foreign") or {}).get(k) for k in ("want", "ready", "failure")}})
picked = None
for gy in range(80, 1080, 90):
    for gx in range(260, 1920, 90):
        r = pg("/sky-click", {"x": gx, "y": gy})
        if r.get("picked"): picked = {"at": [gx, gy], "selected": r.get("selected")}; break
    if picked: break
log("skyPick", picked)
print("DONE", flush=True)
