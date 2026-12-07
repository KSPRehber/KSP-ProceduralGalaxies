"""Double pool step 6: frame time with a second loaded system, dormant groups on against off (Pool/DormantGroups.cs).
In flight in group 0 (L), in orbit and landed: group 1 empty; group 1 loaded with the largest generated system and
dormancy off; loaded with dormancy on; empty again (drift). Each state: frame interval, physics step and Update-to-
LateUpdate time over N seconds (/perf, Dev/DpoolProbe.cs). Save pgdouble (dpool.py's helpers). Writes dpoolab.json to
PG_TEST_OUT (default tools/ingame/out/dpool). Usage: python3 dpoolab.py [seconds=30] [star=420.0.0/717]
"""
import json, os, sys, time
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import dpool as d   # noqa: E402

SECONDS = float(sys.argv[1]) if len(sys.argv) > 1 else 30
STAR = d.S(sys.argv[2]) if len(sys.argv) > 2 else d.S("420.0.0/717")
OUT = os.path.join(d.OUT, "dpoolab.json")
R = {"seconds": SECONDS, "star": STAR, "runs": {}}
STATES = (("empty", None, True), ("loadedAwake", STAR, False), ("loadedDormant", STAR, True), ("empty2", None, True))

def save():
    json.dump(R, open(OUT, "w"), indent=1)

d.ensure_save()
for state, star, dormant in STATES:
    d.set_group1(star)
    d.call("/dormant", {"enabled": "true" if dormant else "false"})
    for situation, vessel in (("orbit", d.L_ORBIT), ("landed", d.L_LANDER)):
        a = d.fly(vessel)
        if situation == "landed":
            a = d.calm_landed() or a
        time.sleep(12)
        dm = d.call("/dormant")
        d.mem_gc()
        s = d.sample(SECONDS, True)
        row = {k: {q: (s.get(k) or {}).get(q) for q in ("p50Ms", "p95Ms")} for k in ("frames", "fixed", "update")}
        row["dormant"] = dm
        R["runs"][state + "." + situation] = row
        save()
        print("%-14s %-7s frame %5.2f/%5.2f  physics %4.2f/%4.2f  update %4.2f/%4.2f ms (p50/p95); dormant %s, asleep %s" % (
            state, situation, row["frames"]["p50Ms"] or 0, row["frames"]["p95Ms"] or 0, row["fixed"]["p50Ms"] or 0,
            row["fixed"]["p95Ms"] or 0, row["update"]["p50Ms"] or 0, row["update"]["p95Ms"] or 0, dm.get("dormant"), dm.get("asleep")), flush=True)
    d.to_ts(save=True)
d.call("/dormant", {"enabled": "true"})
print("DONE", flush=True)
