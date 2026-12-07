"""Texture plan step 5: what the 2 x 2 scaled maps cost on a system load. In the Tracking Station (save pgland, nothing
saved), each system is loaded with the scaled maps at one sample a texel and at 2 x 2 (POST /tex/far {subsamples}),
another system in between so the load is a real one; the time from the load call until the texture queue is empty
(GET /split-load: running, waiting, finished), the worker times from Player.log, and the frame times meanwhile.

Writes texloadtime.json to PG_TEST_OUT (default tools/ingame/out/texloadtime). Usage: python3 texloadtime.py [rounds]
"""
import json, os, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out", "texloadtime"))
os.makedirs(OUT, exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg  # noqa: E402

SAVE = "pgland"
S = lambda i: "G92678FBC1719A9CB/S420.0.0/" + str(i)
SYSTEMS = (S(6), S(31))
OTHER = S(8)
ROUNDS = int(sys.argv[1]) if len(sys.argv) > 1 else 2
PLAYER_LOG = os.path.join(os.environ.get("KAB_COMPAT_DATA", ""), "pfx/drive_c/users/steamuser/AppData/LocalLow/Squad/Kerbal Space Program/Player.log")
R = {"runs": []}


def save():
    json.dump(R, open(os.path.join(OUT, "texloadtime.json"), "w"), indent=1, default=str)


def queue():
    s = pg("/split-load") or {}
    t = s.get("textures") or {}
    q = {k: t.get(k) for k in ("running", "waiting", "finished")}
    q["loading"] = 1 if s.get("busy") else 0  # a split load holds the texture jobs until it ends
    return q


def busy(q):
    return any((q.get(k) or 0) > 0 for k in ("running", "waiting", "finished", "loading"))


def log_since(offset):
    if not os.path.exists(PLAYER_LOG): return []
    with open(PLAYER_LOG, "rb") as f:
        f.seek(offset)
        text = f.read().decode("utf-8", "replace")
    return [l.strip()[l.find("Looks"):] for l in text.splitlines() if "Looks " in l and "built in" in l]


if ksp.state().get("save") != SAVE:
    if ksp.state().get("scene") == "FLIGHT": ksp.change_scene("TRACKSTATION", save=False); time.sleep(5)
    ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(8)
ksp.guard_save([SAVE])
if ksp.state().get("scene") != "TRACKSTATION": ksp.change_scene("TRACKSTATION", save=False); time.sleep(5)
print("split-load", json.dumps(pg("/split-load"))[:400], flush=True)

for rnd in range(ROUNDS):
    for star in SYSTEMS:
        for ss in (1, 2):
            pg("/materialize", {"star": OTHER}); time.sleep(4)
            while busy(queue()): time.sleep(0.5)
            pg("/tex/far", {"subsamples": ss, "closeUpSubsamples": ss})
            mark = os.path.getsize(PLAYER_LOG) if os.path.exists(PLAYER_LOG) else 0
            pg("/perf/start", {})
            t0 = time.time()
            pg("/materialize", {"star": star})
            time.sleep(0.5)
            while busy(queue()) and time.time() - t0 < 120: time.sleep(0.25)
            dt = time.time() - t0
            perf = pg("/perf/stop", {})
            lines = log_since(mark)
            workers = []
            for l in lines:
                try: workers.append(float(l.split("built in ")[1].split(" ms")[0]))
                except Exception: pass
            run = {"round": rnd, "star": star, "subsamples": ss, "texturesDoneS": round(dt, 2), "jobs": len(workers),
                   "workerMsSum": round(sum(workers)), "workerMsMax": max(workers) if workers else None,
                   "frames": {k: (perf.get("frames") or {}).get(k) for k in ("count", "meanMs", "p95Ms", "maxMs", "over50", "over100")},
                   "gc": perf.get("gcCollections"), "log": lines}
            R["runs"].append(run)
            save()
            print(star, "ss", ss, "textures done in", run["texturesDoneS"], "s,", run["jobs"], "jobs, worker sum", run["workerMsSum"], "ms, frames",
                  run["frames"], flush=True)

pg("/tex/far", {"subsamples": 2, "closeUpSubsamples": 2})
print("DONE", flush=True)
