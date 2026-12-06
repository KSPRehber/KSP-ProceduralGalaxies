"""Double pool step 6: where a loaded second system's frame time goes. Times every Unity message method (Update,
LateUpdate, FixedUpdate, OnGUI, render callbacks) of our assembly and KSP's (POST/GET /perf/methods, Dev/MethodTimer.cs)
in flight in group 0, with group 1 empty, loaded with the largest generated system, and empty again (to see drift), in
orbit and landed, and prints the methods whose time per frame changed most. Save pgdouble (dpool.py's helpers).
Writes dpoolprof.json to PG_TEST_OUT (default tools/ingame/out/dpool). Usage: python3 dpoolprof.py [seconds=20] [star=420.0.0/717]
"""
import json, os, sys, time
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import dpool as d   # noqa: E402  (helpers only; its cases run under __main__)

SECONDS = float(sys.argv[1]) if len(sys.argv) > 1 else 20
STAR = d.S(sys.argv[2]) if len(sys.argv) > 2 else d.S("420.0.0/717")
OUT = os.path.join(d.OUT, "dpoolprof.json")
R = {"seconds": SECONDS, "star": STAR, "runs": {}}

def save():
    json.dump(R, open(OUT, "w"), indent=1)

def by_method(rep):
    return {r["method"]: r for r in rep.get("rows") or []}

d.ensure_save()
d.to_ts()
st = d.call("/perf/methods", {"action": "start"})
print("patched", st.get("patched"), "skipped", st.get("skipped"), "in %.0f ms" % (st.get("patchMs") or 0), flush=True)
for state, star in (("empty", None), ("loaded", STAR), ("empty2", None)):
    d.set_group1(star)
    for situation, vessel in (("orbit", d.L_ORBIT), ("landed", d.L_LANDER)):
        a = d.fly(vessel)
        if situation == "landed":
            a = d.calm_landed() or a
        time.sleep(10)
        d.call("/perf/methods", {"action": "reset"})
        time.sleep(SECONDS)
        rep = d.call("/perf/methods", {"action": "report", "top": 400})
        f = d.ksp.frames()
        key = state + "." + situation
        R["runs"][key] = {"timedMsPerFrame": rep.get("timedMsPerFrame"), "frames": rep.get("frames"),
                          "bridge": {k: f.get(k) for k in ("p50Ms", "p95Ms", "fps")}, "rows": rep.get("rows")}
        save()
        print(key, "timed %.2f ms/frame over %d frames; frame p50 %.2f ms" % (rep.get("timedMsPerFrame") or 0, rep.get("frames") or 0,
                                                                              f.get("p50Ms") or 0), flush=True)
    d.to_ts(save=True)
d.call("/perf/methods", {"action": "stop"})

for situation in ("orbit", "landed"):
    e1, ld, e2 = (by_method(R["runs"][s + "." + situation]) for s in ("empty", "loaded", "empty2"))
    names = set(e1) | set(ld) | set(e2)
    ms = lambda t, n: (t.get(n) or {}).get("msPerFrame") or 0.0
    rows = sorted(((ms(ld, n) - (ms(e1, n) + ms(e2, n)) / 2, n) for n in names), reverse=True)
    R["delta." + situation] = [{"method": n, "deltaMs": round(dm, 4), "empty": round(ms(e1, n), 4), "loaded": round(ms(ld, n), 4),
                                "empty2": round(ms(e2, n), 4), "callsLoaded": (ld.get(n) or {}).get("callsPerFrame"),
                                "callsEmpty": (e1.get(n) or {}).get("callsPerFrame")} for dm, n in rows[:40]]
    save()
    tot = [R["runs"][s + "." + situation]["timedMsPerFrame"] or 0 for s in ("empty", "loaded", "empty2")]
    print("\n== %s: timed ms/frame empty %.2f, loaded %.2f, empty again %.2f" % (situation, *tot))
    print("%-70s %8s %8s %8s %8s %7s %7s" % ("method", "delta", "empty", "loaded", "empty2", "callsL", "callsE"))
    for r in R["delta." + situation][:25]:
        print("%-70s %8.3f %8.3f %8.3f %8.3f %7s %7s" % (r["method"][-70:], r["deltaMs"], r["empty"], r["loaded"], r["empty2"],
                                                        "%.1f" % (r["callsLoaded"] or 0), "%.1f" % (r["callsEmpty"] or 0)))
print("DONE", flush=True)
