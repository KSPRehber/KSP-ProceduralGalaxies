"""Does landed frame time grow with each flight visit, and is it ours or stock's? (owner, 2026-12-06: "are we sure that
these issues do not happen on stock?"). Save pgdouble (dpool.py's helpers), our mod loaded.
Each visit, in turn: our lander on a generated planet (P4T-L-lander on PGSlot01: our ground shader, rocks, pebbles,
scatter) and a Prospector Rover on Kerbin's runway (launched once; none of our ground code runs on Kerbin). Each:
Tracking Station -> fly -> 10 s settle -> N s sample (/perf: frame, physics step, Update to LateUpdate) with the
per-method timer on (/perf/methods: which methods grow), then Mono and Unity memory after a GC.
Writes landdrift.json to PG_TEST_OUT (default tools/ingame/out/dpool). Usage: python3 landdrift.py [visits=4] [seconds=20]
"""
import json, os, sys, time
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import dpool as d   # noqa: E402

VISITS = int(sys.argv[1]) if len(sys.argv) > 1 else 4
SECONDS = float(sys.argv[2]) if len(sys.argv) > 2 else 20
OUT = os.path.join(d.OUT, "landdrift.json")
R = {"visits": VISITS, "seconds": SECONDS, "runs": []}

def save():
    json.dump(R, open(OUT, "w"), indent=1)

def visit_ts():
    """To the Tracking Station without saving: the launch saved the rover; positions need not be kept."""
    d.to_ts(save=False)

def fly_pid(pid):
    visit_ts()
    d.ksp.fly_vessel(pid); time.sleep(6)
    d.wait_unpacked(30)
    d.ksp.group("brakes", True)

d.ensure_save()
d.to_sc(save=True)
d.ksp.launch_craft("Prospector Rover", facility="SPH"); time.sleep(10)
d.ksp.group("brakes", True)
rover = (d.ksp.state().get("activeVessel") or {}).get("pid")
lander = (d.find_vessel(d.L_LANDER) or {}).get("pid")
R["kerbinRover"], R["lander"] = rover, lander
print("Kerbin rover", rover, "lander", lander, flush=True)
visit_ts()
st = d.call("/perf/methods", {"action": "start"})
print("timer: patched", st.get("patched"), flush=True)

for visit in range(1, VISITS + 1):
    for where in ("generated", "kerbin"):
        fly_pid(lander if where == "generated" else rover)
        time.sleep(10)
        d.call("/perf/methods", {"action": "reset"})
        s = d.sample(SECONDS, True)
        rep = d.call("/perf/methods", {"action": "report", "top": 12})
        m = d.mem_gc()
        a = d.active()
        row = {"visit": visit, "where": where, "vessel": a.get("name"), "body": a.get("mainBody"), "situation": a.get("situation"),
               "frameP50": (s.get("frames") or {}).get("p50Ms"), "updateP50": (s.get("update") or {}).get("p50Ms"),
               "physicsP50": (s.get("fixed") or {}).get("p50Ms"), "timedMsPerFrame": rep.get("timedMsPerFrame"), "memory": m,
               "top": [(r["method"], round(r["msPerFrame"], 3), round(r["callsPerFrame"], 1)) for r in rep.get("rows") or []]}
        R["runs"].append(row)
        save()
        print("visit %d %-9s %-18s %-9s frame %5.2f  update %5.2f  physics %4.2f  timed %5.2f ms; Mono %s MB" % (
            visit, where, (a.get("name") or "")[:18], a.get("mainBody"), row["frameP50"] or 0, row["updateP50"] or 0,
            row["physicsP50"] or 0, row["timedMsPerFrame"] or 0, m.get("monoUsed")), flush=True)
        print("    top: " + "; ".join("%s %.3f" % (n.split(".")[-2] + "." + n.split(".")[-1], ms) for n, ms, _ in row["top"][:6]), flush=True)
    visit_ts()
d.call("/perf/methods", {"action": "stop"})
print("DONE", flush=True)
