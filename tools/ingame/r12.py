"""R12: ships in the gap near L keep their state relative to L across Jump trips home <-> L (by reload).

Runs with the bridge env of an install (KAB_KSP_DIR etc.) and PG_TEST_OUT. Cases: copy, trip2.
Env: R12_SAVE (default r12fly), R12_SRC (the save to copy, default smokefly), R12_ROUNDS (round trips, default 1).
Each trip's gapCarried check (p4step2.check_trip) compares every gap ship's state relative to its star before and after,
moved on in a straight line over the skip."""
import os, shutil, sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import fly2  # noqa: E402

s2 = fly2.s2
log, verdict = s2.log, s2.verdict
R = s2.R
SAND = os.environ.get("R12_SAVE", "r12fly")
L = s2.L
ROUNDS = int(os.environ.get("R12_ROUNDS", "1"))
fly2.SAVE = SAND
s2.SAVE = SAND
fly2.ensure.__defaults__ = (SAND,)


def copy():
    saves = fly2.saves_dir()
    src = os.environ.get("R12_SRC", "smokefly")
    d = os.path.join(saves, SAND)
    if os.path.isdir(d):
        shutil.rmtree(d)
    shutil.copytree(os.path.join(saves, src), d, ignore=shutil.ignore_patterns("Backup*"))
    log("copy", {"from": src, "to": SAND})


def trip2():
    fly2.ensure(SAND)
    s2.to_ts(save=True)
    s2.pin_group0()
    try:
        if s2.current() != L:
            s2.gmap_load(L)
        pid = s2.start_position()
        log("trip2.start", {"traveller": pid, "current": s2.current(), "gap": s2.gap_rows()})
        for n in range(ROUNDS):
            s2.check_trip("r%d.homeToL" % (n + 1), L, "Insert", "reload")
            s2.check_trip("r%d.LToHome" % (n + 1), "kerbol", "Insert", "reload")
    finally:
        s2.unpin()
    s2.to_ts(save=True)


FUNCS = {"copy": copy, "trip2": trip2}

if __name__ == "__main__":
    for c in [a for a in sys.argv[1:] if not a.startswith("--")]:
        print("=== case", c, flush=True)
        try:
            FUNCS[c]()
        except Exception as e:
            import traceback
            traceback.print_exc()
            verdict(c + ".ran", False, "%s: %s" % (type(e).__name__, e))
        s2.save_results()
    v = R.get("verdicts", {})
    p = sum(1 for x in v.values() if x.get("pass"))
    print("DONE; %d PASS, %d FAIL: %s" % (p, len(v) - p, [k for k, x in v.items() if not x.get("pass")]), flush=True)
