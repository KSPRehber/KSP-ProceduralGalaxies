"""Flying plan step 6 in game: the exit tests (docs/flying-plan.md, "Exit" and "Step 6"; results in docs/flying-results.md).

    flyexit.py <case> [<case> ...]

Runs on a Blueshift install (`Root-1`: Blueshift 1.19.1, FireflyAPI, ModuleManager, stock time warp; KAB_KSP_DIR) with a dev
build of main (PGAgentBridge=true: the /fly4, /fly5, /fly6, /origin, /travel and /career routes). Saves, all fresh copies
made by the cases (never the owner's pgtest or pgrings):
  pgflyexit        from the install's pgfly (sandbox, real scale; L and G with vessels, the gap pair, the traveller), with
                   tools/ingame/craft/PG Blueshift Dock.craft (step 5a's test craft and a Clamp-O-Tron on top)
  pgflyexitcareer  from pgflycareer (career)
  pgflyexitold     from pgtravel, a save from before the moving root (fixed 1e13 m spots), two drifters planted in the old
                   layout; pgflyexitold2 from pgmigrate (older still)
Results: PG_TEST_OUT/<case>/flyexit.json and shots/; PG_TEST_OUT/shared.json holds what setup picked (stars, names).

Cases (one per exit item; drive, starhop, deepspace, jumpcruise and scenes go in that order in one session, each starting
where the last left the ship; repeat wants a fresh KSP for its memory readings):
  setup       copy pgfly to pgflyexit with the craft; load it; L in group 0 and G in group 1, each with a vessel, so no group
              is free and a destination stays unloaded until the approach (FD7); pick the stars: a near one (about 4 ly), a
              far one (about 1,000 ly), and two near the far one; the craft launched to a 700 km Kerbin orbit, saved
  drive       1. home -> the near star at 30 c, and home -> the far star (from the orbit save) at 300 c: unloaded at
              departure ("Point at target" leaves it unloaded), loaded on approach; the guard's worst step, where the ship
              stops against the SOI, real time
  starhop     2. from the far star to an unloaded neighbour by drive at 300 c, both about 1,000 ly from home
  fartrace    the 1,000 ly leg again with the guard's trace read throughout (each check's step against what was left)
  sharefar    the same approach at 300 c by the dev drive with the root 5 ly and then 1,000 ly away (diagnostic)
  deepspace   3. out of that system by drive, stopped 2 ly into deep space with the flight record kept (nothing loads);
              "Re-anchor here"; on by drive again past 1e16 m from the root and stopped; a copy of the ship 60 m away (the
              automatic re-anchor, FD18); the pair together at 1x and across rails warp; the copy turned and put 0.3 m from
              the docking port, stock docks them; the docked ship put 2 ly from a star again and undocked: the undock waits
              for a re-anchor, then runs
  packeddrift a copy 230 m away (packed: stock unpacks within 200 m) and one 60 m away, at 2 and 10.9 km/s about the
              root: the packed one drifts against the active ship (diagnostic for deepspace's first run)
  jumpcruise  4. the traveller P4T2-trav: home -> A (Jump), A -> B (Cruise), B -> the far star (Jump), the far star -> home
              (Jump): each by reload with the root moved first (P4's check_trip)
  scenes      5. the traveller jumps to the galactic centre (26,900 ly): the Space Center, the Tracking Station (focus home, then
              the centre), flight again, a main-menu reload: the anchor follows, no ship moves relative to its body, home
              ships keep their bodies (R22)
  career      6. pgflyexitcareer: the drive craft to the near star with bodies by Blueshift; the star's flyby record (World
              First, paid); a probe's orbit record in that system kept in PARKED when another system takes its group and
              back after; contracts after 30 days; asteroid and comet spawns and Sentinel's walk with the root at home and at
              the star
  migrate     7. pgflyexitold (pgtravel, drifters planted in the old layout) and pgflyexitold2 (pgmigrate) loaded: migrated
              (placementVersion), stars at their targets, drifters by their old star, home and L's vessels where they were
  repeat      8. in one session: 10 approach loads (dev drive at 30 c from 6e13 m, five stars 2.5-7 ly out in turn), 10 root
              moves ("Re-anchor here" 2 ly out), 10 plain flight reloads; Mono after a full GC every second one (P4 step 8)
  budgets     9. the guard and the course watch per frame with no star near (Kerbin orbit; a flight record to a star 4 ly
              away; a cruise in the gap with nothing on the course); root moves (reload times from every case); the Travel
              tab with nothing changing
  logscan     10. the whole KSP.log of the session: exceptions, NaN, PQS restarts, grouped; a copy kept in PG_TEST_OUT/logs
"""
import json, os, re, shutil, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
BASE = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out", "flyexit"))
os.makedirs(BASE, exist_ok=True)
os.environ["PG_TEST_OUT"] = BASE
sys.path.insert(0, HERE)
import p4step2 as s2   # noqa: E402
import p4step7 as s7   # noqa: E402  (career helpers; its import resets s2's results, use_case sets them again)
import fly5 as f5      # noqa: E402  (the Blueshift drive class and fly_to)

log, verdict, record, call, tp = s2.log, s2.verdict, s2.record, s2.call, s2.tp
ksp, pg = s2.ksp, s2.pg

SAVE, SOURCE = "pgflyexit", "pgfly"
CAREER, CAREER_SOURCE = "pgflyexitcareer", "pgflycareer"
OLD, OLD_SOURCE = "pgflyexitold", "pgtravel"
OLD2, OLD2_SOURCE = "pgflyexitold2", "pgmigrate"
CRAFT = SHIP = "PG Blueshift Dock"
PARTNER = "PG Dock Partner"
TRAVELLER = "P4T2-trav"
ORBIT_SAVE = "flyexit-orbit"
L, G = s2.L, s2.G
A = s2.S("420.0.0/1108")      # P4's A: 4.06 ly, 5 bodies (a moon to orbit)
B = s2.S("420.0.0/1546")      # P4's B: 5.19 ly; 7.89 ly from A (a 194-year cruise)
FAR = s2.S("404.0.0/235")     # step 1's star 1,000 ly out (GoldenCheck --layout)
LY = 9.4607304725808e15
C = 299792458.0
SOI = 4e12
APPROACH = 10 * SOI
CASES = [a for a in sys.argv[1:] if not a.startswith("--")]
SHARED_PATH = os.path.join(BASE, "shared.json")
SHARED = json.load(open(SHARED_PATH)) if os.path.exists(SHARED_PATH) else {}
KNOWN = ("PQ.GetRightmostCornerPQ", "PQS Kerbin: Restarted")   # S-1: stock's quad collapse after a test teleport
s2.SAVE = SAVE


def save_shared():
    json.dump(SHARED, open(SHARED_PATH, "w"), indent=1, default=str)


def use_case(name):
    """Results of `name` in PG_TEST_OUT/<name>/ (a fresh flyexit.json each run)."""
    out = os.path.join(BASE, name)
    os.makedirs(out + "/shots", exist_ok=True)
    s2.OUT = out
    s2.JSON = os.path.join(out, "flyexit.json")
    s2.R = {}
    f5.OUT = out
    f5.R = s2.R
    f5.s2.R = s2.R
    s2.guard = guard
    return out


def guard(name=None):
    st = ksp.state()
    if st.get("save") in s2.FORBIDDEN:
        raise SystemExit("Refusing: the loaded save is " + str(st.get("save")) + ".")
    ksp.guard_save([name or s2.SAVE])


def shot(name, wait=1.5):
    time.sleep(wait)
    try:
        ksp.screenshot(os.path.join(s2.OUT, "shots", name + ".png"), width=1024)
    except Exception as e:
        print("screenshot", name, "failed:", e, flush=True)


def mark(tag):
    return ksp.mark("flyexit-" + tag)


def errors(m):
    """(errors, known): exception, NaN and error lines since mark `m`, without stock's known PQS collapse (S-1)."""
    raw = s2.errors_since(m, limit=60)
    errs = [e for e in raw if ("Exception" in e or e.startswith("[EXC") or "NaN" in e or "Infinity" in e or ("PQS" in e and "Restarted" in e))
            and not any(k in e for k in KNOWN) and not e.startswith("UnityEngine.") and not e.startswith("ModuleManager.")]
    known = [e for e in raw if any(k in e for k in KNOWN)]
    return errs, known


def no_errors(key, m):
    errs, known = errors(m)
    if known:
        log(key + ".knownStock", known[:3])
    verdict(key + ".noExceptions", not [e for e in errs if not ("PQS" in e and "Restarted" in e)], errs[:6])
    verdict(key + ".noPqsRestarts", not [e for e in errs if "PQS" in e and "Restarted" in e], [e for e in errs if "PQS" in e][:3])
    return errs


def f4():
    return call("/fly4")


def fx():
    return f5.f5()


def ports():
    return call("/fly6/ports")


def origin():
    return call("/origin")


def wait(pred, timeout, every=1.0, fn=None):
    fn = fn or f4
    t0, last = time.time(), None
    while time.time() - t0 < timeout:
        try:
            last = fn()
            if pred(last):
                return last, round(time.time() - t0, 1)
        except Exception as e:
            last = {"error": str(e)}
        time.sleep(every)
    return last, None


def in_flight(st):
    return st.get("scene") == "FLIGHT" and (st.get("active") or {}).get("packed") is False


def reload_count(st=None):
    return ((st or f4()).get("reload") or {}).get("count", 0)


def wait_reload(r0, timeout=150):
    """Waits for a flight reload after count r0 and the ship off rails; (state, seconds) or (state, None)."""
    return wait(lambda s: reload_count(s) > r0 and in_flight(s), timeout)


def fly(name):
    for attempt in range(3):
        try:
            return s2.fly(name)
        except Exception as e:
            print("fly %s failed (%s); retrying" % (name, e), flush=True)
            time.sleep(10)
    return s2.fly(name)


def gc():
    pg("/gc", {}); time.sleep(1)
    m = pg("/gc", {}).get("memory") or {}
    return {k: round(m[k] / 1048576, 1) for k in ("monoUsed", "unityAllocated", "unityReserved", "privateBytes") if k in m}


def slope(points):
    if len(points) < 3:
        return None
    n = len(points)
    mx = sum(x for x, _ in points) / n
    my = sum(y for _, y in points) / n
    den = sum((x - mx) ** 2 for x, _ in points)
    return sum((x - mx) * (y - my) for x, y in points) / den if den else None


def note_reload(key):
    """The last flight reload's real time (start to the new flight scene), kept for the root-move budget."""
    st = f4()
    rl = st.get("reload") or {}
    SHARED.setdefault("reloads", []).append({"key": key, "seconds": rl.get("lastSeconds"), "why": rl.get("last"), "at": time.strftime("%H:%M:%S")})
    save_shared()
    return rl.get("lastSeconds")


def copy_save(src, dst, craft=False):
    st = ksp.state()
    if st.get("gameLoaded"):
        if st.get("scene") == "FLIGHT":
            s2.scene("TRACKSTATION", save=False); time.sleep(4)
        s2.scene("MAINMENU", save=False); time.sleep(4)
    saves = os.path.join(ksp.root, "saves")
    a, b = os.path.join(saves, src), os.path.join(saves, dst)
    if not os.path.isfile(os.path.join(a, "persistent.sfs")):
        raise SystemExit("No " + a)
    if dst in s2.FORBIDDEN:
        raise SystemExit("Refusing to write " + dst)
    if os.path.isdir(b):
        shutil.rmtree(b)
    shutil.copytree(a, b, ignore=shutil.ignore_patterns("*.kabbackup-*", "pg-before-trip*", "quicksave*", "Backup*", "p4-*", "p4s4-*", "pg-f9*",
                                                        "fly5-*", "flyexit-*"))
    if craft:
        os.makedirs(os.path.join(b, "Ships", "VAB"), exist_ok=True)
        shutil.copy(os.path.join(HERE, "craft", CRAFT + ".craft"), os.path.join(b, "Ships", "VAB", CRAFT + ".craft"))
    return b


def load(name, scene="SPACECENTER", file="persistent"):
    st = ksp.state()
    if st.get("save") in s2.FORBIDDEN:
        raise SystemExit("Refusing: the loaded save is " + str(st.get("save")) + ".")
    if st.get("scene") == "FLIGHT":
        # The bridge loads a save only outside flight; what the flight did is discarded (each case saves what it keeps).
        s2.scene("SPACECENTER", save=False)
        time.sleep(3)
    s2.SAVE = name
    ksp.load_save(name, scene=scene, file=file)
    time.sleep(8)
    guard(name)


def ensure(name=SAVE, scene="TRACKSTATION"):
    st = ksp.state()
    if not st.get("gameLoaded") or st.get("save") != name:
        if st.get("gameLoaded"):
            s2.scene("MAINMENU", save=st.get("scene") != "FLIGHT"); time.sleep(4)
        load(name, scene=scene)
    s2.SAVE = name
    guard(name)


def groups():
    return f4().get("groups") or []


def stars():
    return SHARED.get("stars") or {}


def vessel_rows():
    """Every vessel's body, situation and orbit (no debris, flags or space objects)."""
    out = {}
    for v in s2.state().get("vessels", []):
        if v.get("type") in ("Debris", "SpaceObject", "Flag"):
            continue
        out[v.get("pid")] = {k: v.get(k) for k in ("name", "mainBody", "star", "situation", "sma", "ecc")}
    return out


def moved(a, b):
    """Vessels whose body or situation changed, or whose orbit about their body changed (gap ships are compared by
    gap_diffs instead: their orbits about the root are rewritten by design)."""
    diffs = []
    for pid, x in a.items():
        y = b.get(pid)
        if y is None:
            diffs.append("%s (%s) gone" % (pid[:8], x.get("name")))
            continue
        # A gap ship's situation label follows its orbit about the root (ESCAPING far from it, ORBITING near), so only its
        # body is compared; its place is gap_diffs' job.
        if x.get("mainBody") != y.get("mainBody") or (x.get("situation") != y.get("situation") and x.get("mainBody") != "PGOrigin"):
            diffs.append("%s (%s): %s %s -> %s %s" % (pid[:8], x.get("name"), x.get("mainBody"), x.get("situation"), y.get("mainBody"), y.get("situation")))
            continue
        if x.get("mainBody") == "PGOrigin" or x.get("situation") in ("LANDED", "SPLASHED", "PRELAUNCH"):
            continue
        if isinstance(x.get("sma"), (int, float)) and isinstance(y.get("sma"), (int, float)) and abs(x["sma"] - y["sma"]) > 1e-6 * max(1.0, abs(x["sma"])):
            diffs.append("%s (%s) sma %s -> %s" % (pid[:8], x.get("name"), x["sma"], y["sma"]))
    return diffs


# ------------------------------------------------------------------ setup

def setup():
    copy_save(SOURCE, SAVE, craft=True)
    m = mark("setup")
    load(SAVE, scene="TRACKSTATION")
    st = f4()
    log("setup.groupsBefore", st.get("groups"))
    # L in group 0 and G in group 1 (each with vessels): no group is free, so "Point at target" does not load at once.
    for star, g in ((L, 0), (G, 1)):
        if (groups() + [None, None])[g] != star:
            r = call("/gmap/load", {"star": star, "group": g})
            log("setup.load%d" % g, r)
            wait(lambda s: (s.get("groups") or [None, None])[g] == star, 60)
            time.sleep(4)
    log("setup.groups", groups())
    # The stars: near and far ones from home, and two near the far one.
    near = call("/fly5/find", {"minLy": 3.5, "maxLy": 4.5, "max": 5}).get("stars") or []
    around = call("/fly6/find-around", {"star": FAR, "minLy": 2.5, "maxLy": 8, "max": 6})
    log("setup.find", {"near": near, "around": around})
    ar = around.get("stars") or []
    SHARED["stars"] = {"near": near[0]["id"] if near else None, "nearLy": near[0]["ly"] if near else None,
                       "far": FAR, "farLy": around.get("centreFromHomeLy"),
                       "hop": ar[0]["id"] if ar else None, "hopLy": ar[0]["ly"] if ar else None,
                       "beyond": ar[1]["id"] if len(ar) > 1 else None, "beyondLy": ar[1]["ly"] if len(ar) > 1 else None,
                       "A": A, "B": B}
    save_shared()
    log("setup.stars", SHARED["stars"])
    verdict("setup.stars", bool(near) and len(ar) >= 2 and 950 < (around.get("centreFromHomeLy") or 0) < 1100, SHARED["stars"])
    # A vessel in each group's system, so neither group is free (FD7); a probe orbiting G's first planet if G has none.
    s2.to_sc(save=True)
    ksp.launch_craft(CRAFT, facility="VAB"); time.sleep(8)
    st, took = wait(lambda s: in_flight(s) and (s.get("active") or {}).get("name") == SHIP, 120)
    verdict("setup.launched", took is not None, st.get("active"))
    rp = call("/fly4/replaces", {"star": SHARED["stars"]["near"]})
    log("setup.replacesNear", rp)
    if rp.get("free"):
        s2.to_sc(save=True)
        ksp.launch_craft("Bug-E Buggy", facility="SPH"); time.sleep(8)
        pg("/orbit-planet-slot", {"slot": 41}); time.sleep(6)
        tp("rename", {"name": "PG6-G-probe"})
        s2.to_ts(save=True)
        fly(SHIP)
        rp = call("/fly4/replaces", {"star": SHARED["stars"]["near"]})
        log("setup.replacesNear2", rp)
    verdict("setup.noGroupFree", rp.get("free") is False, rp)
    # The craft to a 700 km Kerbin orbit, its drive ready, saved.
    f5.teleport_orbit()
    p = f5.D.prepare()
    st = fx()
    a = st.get("active") or {}
    verdict("setup.inOrbit", in_flight(st) and a.get("mainBody") == "Kerbin" and abs((a.get("altitude") or 0) - 7e5) < 2e4, a)
    verdict("setup.driveReady", p.get("ok") and (st.get("drive") or {}).get("engaged") is False, {"prepare": p, "drive": st.get("drive")})
    ksp.save(ORBIT_SAVE)
    ksp.save("persistent")
    shot("setup-orbit")
    no_errors("setup", m)


def back_to_orbit():
    """The setup's orbit save again: the craft in a 700 km Kerbin orbit, the root at home, L and G loaded."""
    st = ksp.state()
    if st.get("gameLoaded") and st.get("scene") != "SPACECENTER":
        s2.scene("SPACECENTER", save=False); time.sleep(3)
    load(SAVE, scene="SPACECENTER", file=ORBIT_SAVE)
    fly(SHIP)
    wait(in_flight, 90)
    time.sleep(2)


# ------------------------------------------------------------------ 1, 2: drive legs

class TracePoll:
    """Reads the guard's trace (/fly4 "trace": the first 300 lines after a reset and the latest 100) every 0.3 s in a
    thread and keeps every line once, so a whole approach's checks are kept (fly5's fly_to resets the measures between
    the approach and the SOI stop). steps() gives each check's step against what was left at the check before."""

    LINE = re.compile(r"UT ([0-9.]+) real ([0-9.]+): d ([0-9.E+-]+) speed ([0-9.E+-]+) .*?rate#(\d+) rate ([0-9.E+-]+) frame ([0-9.]+) -> (\w+) left ([0-9.E+-]+|NaN)")

    def __init__(self):
        import threading
        from kab import Instance
        self.k = Instance()
        self.lines, self.seen, self.stop_ = [], set(), False
        self.t = threading.Thread(target=self.run, daemon=True)

    def run(self):
        while not self.stop_:
            try:
                for ln in ((self.k.ext("pg", "/fly4") or {}).get("guard") or {}).get("trace") or []:
                    if ln not in self.seen:
                        self.seen.add(ln)
                        self.lines.append(ln)
            except Exception:
                pass
            time.sleep(0.3)

    def __enter__(self):
        self.t.start()
        return self

    def __exit__(self, *a):
        self.stop_ = True
        self.t.join(5)

    def steps(self):
        rows = []
        for ln in self.lines:
            m = self.LINE.search(ln)
            if m:
                rows.append((float(m.group(1)), float(m.group(2)), float(m.group(3)), float(m.group(4)), int(m.group(5)), float(m.group(6)),
                             float(m.group(7)), m.group(8), float(m.group(9)) if m.group(9) != "NaN" else float("nan"), ln))
        rows.sort(key=lambda r: (r[0], r[1]))
        out = []
        for a, b in zip(rows, rows[1:]):
            if b[0] > a[0] and a[8] > 0 and (b[0] - a[0]) / max(a[5], 1e-9) < 1.5 * max(a[6], 0.02) + 0.05:
                out.append({"share": abs(a[2] - b[2]) / a[8], "utStep": b[0] - a[0], "rateBefore": a[5], "rateAfter": b[5],
                            "frameStep": (b[0] - a[0]) / max(a[5], 1e-9), "leftBefore": a[8], "stage": a[7], "before": a[9][:200], "after": b[9][:200]})
        return out


def leg(key, star, speed_c=30.0, leg_timeout=1800, expect_unloaded=True):
    """One drive leg by Blueshift with fly5's fly_to (point, the drive, top warp, the approach load and root move, the SOI
    stop, in), with the exit's checks around it: the star unloaded at departure and loaded on approach, the guard's worst
    steps, where the ship stopped against the SOI, the real time."""
    m = mark(key)
    st0 = f4()
    rp = call("/fly4/replaces", {"star": star})
    call("/nav", {"destination": star})
    a = call("/fly5/aim", {"star": star, "snap": "true"})
    st = fx()
    r0 = (st.get("record") or {})
    log(key + ".departure", {"groups": st0.get("groups"), "anchor": st0.get("anchor"), "replaces": rp, "aim": a, "record": r0})
    (verdict if expect_unloaded else (lambda k, ok, d="": log(k, {"pass": bool(ok), "detail": d})))(key + ".unloadedAtDeparture", r0.get("star") == star and r0.get("loaded") is False and "loads when the vessel gets near" in str(a.get("done")),
            {"loaded": r0.get("loaded"), "done": a.get("done"), "groups": st0.get("groups")})
    reloads0 = reload_count()
    f5.D.speed_c = speed_c
    t0 = time.time()
    tr = TracePoll()
    try:
        with tr:
            out = f5.fly_to(key, star, None, leg_timeout=leg_timeout)
    finally:
        f5.D.speed_c = 30.0
    steps = tr.steps()
    worst = sorted(steps, key=lambda x: -x["share"])[:6]
    log(key + ".traceSteps", {"lines": len(tr.lines), "steps": len(steps), "over": [x for x in steps if x["share"] > 0.1], "worst": worst})
    os.makedirs(os.path.join(s2.OUT, "trace"), exist_ok=True)
    open(os.path.join(s2.OUT, "trace", key + ".txt"), "w").write("\n".join(tr.lines))
    total = round(time.time() - t0, 1)
    note_reload(key + " approach")
    st = fx()
    rec = st.get("record") or {}
    appr = s2.R.get(key + ".approach") or {}
    g = appr.get("guard") or {}
    events = g.get("events") or []
    stop = out.get("stop") or {}
    summary = {
        "star": star, "speedC": speed_c, "toGapS": out.get("toGapS"), "approachRealS": out.get("legRealS"), "legTotalRealS": total,
        "throttleSeconds": g.get("throttleSeconds"), "worstShareApproach": out.get("worstShareApproach"), "dropToLoadS": out.get("dropToLoadS"),
        "stopOutsideSoiM": stop.get("outsideM"), "worstShareSoiStop": stop.get("worstShare"), "inS": (out.get("in") or {}).get("took"),
        "reloads": reload_count() - reloads0, "reloadSeconds": (f4().get("reload") or {}).get("lastSeconds"), "guardEvents": events,
        "afterLoad": out.get("afterLoad"), "card": (out.get("cardBefore") or {}).get("lines") or out.get("cardBefore"),
    }
    log(key + ".summary", summary)
    # fly5's stopAtSoiEdge bound (5e10 m) was set at 30 c. The guard's own bound: it leaves 5x for 1x when a 5x step
    # (0.1 s of travel) passes a tenth of what is left, and Blueshift drops out at 1x by itself (R18), so the ship stops
    # within one second of travel at drive speed outside the SOI: 9e9 m at 30 c, 9e10 m at 300 c.
    d_out = stop.get("outsideM")
    verdict(key + ".stopOutsideSoiByRule", isinstance(d_out, (int, float)) and 0 < d_out <= 1.02 * speed_c * C * 1.0,
            "%.3g m outside the SOI; the rule's bound at %g c: %.3g m" % (d_out or -1, speed_c, speed_c * C))
    verdict(key + ".loadedOnApproach", rec.get("loaded") is not False and reload_count() > reloads0,
            "loaded %s, reloads %d" % (rec.get("loaded"), reload_count() - reloads0))
    verdict(key + ".worstStep", (out.get("worstShareApproach") or 1) <= 0.1001 and (stop.get("worstShare") or 1) <= 0.1001,
            "approach %s, SOI stop %s (a tenth of what is left)" % (out.get("worstShareApproach"), stop.get("worstShare")))
    return out, summary


def drive():
    use_case("drive")
    st = stars()
    m = mark("drive")
    back_to_orbit()
    leg("near", st["near"], 30.0, 1800)
    shot("near-arrived")
    back_to_orbit()
    leg("far", st["far"], 300.0, 3000)
    o = origin()
    log("far.origin", {k: o.get(k) for k in ("anchorText", "stars")})
    verdict("far.anchorOnFar", st["far"] in (o.get("anchorText") or ""), o.get("anchorText"))
    shot("far-arrived")
    ksp.save("persistent")
    ksp.save("flyexit-far")
    no_errors("drive", m)


def fartrace():
    """The 1,000 ly leg again (home -> the far star at 300 c from the orbit save) with the guard's trace read throughout:
    the first run's worst step was 0.116 of what was left. Saves nothing."""
    use_case("fartrace")
    st = stars()
    m = mark("fartrace")
    back_to_orbit()
    leg("fartrace", st["far"], 300.0, 3000)
    no_errors("fartrace", m)


def starhop():
    use_case("starhop")
    st = stars()
    m = mark("starhop")
    s = fx()
    if not in_flight(s) or (s.get("active") or {}).get("name") != SHIP:
        load(SAVE, scene="SPACECENTER", file="flyexit-far")
        fly(SHIP)
    a = (fx().get("active") or {})
    log("starhop.start", {"active": a, "anchor": origin().get("anchorText")})
    out, summary = leg("starhop", st["hop"], 300.0, 1800)
    o = origin()
    verdict("starhop.anchorOnHop", st["hop"] in (o.get("anchorText") or ""), o.get("anchorText"))
    verdict("starhop.farFromHome", (st.get("farLy") or 0) > 900 and (st.get("hopLy") or 0) < 10, "far %s ly from home, hop %s ly from it" % (st.get("farLy"), st.get("hopLy")))
    ksp.save("persistent")
    ksp.save("flyexit-hop")
    shot("starhop-arrived")
    no_errors("starhop", m)


def share_probe(key, star, dist, speed_c=300.0):
    """The dev drive at `speed_c` toward `star` from `dist` out, top warp, the guard's trace read throughout: each
    check's step against what was left at the check before (FD22: under a tenth)."""
    call("/fly4/drive", {"on": "false"})
    f5.warp(0)
    call("/fly4/reset", {})
    call("/fly4/record", {"star": star})
    # Some sideways speed: a ship placed at rest 1e19 m from the root is on a degenerate orbit about it (R16).
    p = call("/fly4/place", {"star": star, "distanceM": dist, "lateralMps": 2000})
    wait(in_flight, 60)
    time.sleep(2)
    p2 = call("/fly4/place", {"star": star, "distanceM": dist, "lateralMps": 2000})
    log(key + ".place", {"first": p, "again": p2})
    p = p2
    time.sleep(2)
    r0 = reload_count()
    tr = TracePoll()
    with tr:
        d = call("/fly4/drive", {"on": "true", "star": star, "speedC": speed_c, "aimOffsetM": 2e11})
        f5.warp(7)
        st, took = wait(lambda s: reload_count(s) > r0 and in_flight(s), 240)
        time.sleep(2)
    steps = tr.steps()
    worst = sorted(steps, key=lambda x: -x["share"])[:5]
    g = (fx().get("guard") or {})
    out = {"place": {k: p.get(k) for k in ("fromStarM", "fromRootM")}, "drive": d.get("ok", d.get("reason")), "took": took,
           "lines": len(tr.lines), "steps": len(steps), "over": len([x for x in steps if x["share"] > 0.1]),
           "worstShareGuard": g.get("worstShare"), "worst": worst}
    log(key, out)
    os.makedirs(os.path.join(s2.OUT, "trace"), exist_ok=True)
    open(os.path.join(s2.OUT, "trace", key + ".txt"), "w").write("\n".join(tr.lines))
    return out


def sharefar():
    """Why the 1,000 ly leg's worst step was 0.116 of what was left and the 4 ly hop's 0.09996: the same approach at
    300 c with the root 5 ly away and then 1,000 ly away."""
    use_case("sharefar")
    st = stars()
    m = mark("sharefar")
    s = fx()
    if not in_flight(s):
        load(SAVE, scene="SPACECENTER", file="flyexit-hop")
        fly(SHIP)
        wait(in_flight, 90)
    a = share_probe("share.rootNear", st["beyond"], 3e15)
    b = share_probe("share.rootFar", st["near"], 3e15)
    verdict("share.rootNear", (a.get("worstShareGuard") or 1) <= 0.1001, "%s from %s m out, the root %s m away" % (a.get("worstShareGuard"), (a.get("place") or {}).get("fromStarM"), (a.get("place") or {}).get("fromRootM")))
    verdict("share.rootFar", (b.get("worstShareGuard") or 1) <= 0.1001, "%s from %s m out, the root %s m away" % (b.get("worstShareGuard"), (b.get("place") or {}).get("fromStarM"), (b.get("place") or {}).get("fromRootM")))
    call("/fly4/drive", {"on": "false"})
    no_errors("sharefar", m)


# ------------------------------------------------------------------ 3: deep space

def drive_out(key, star, min_from_root, timeout=600):
    """The drive on toward `star` out of where the ship is, top warp until the ship is `min_from_root` from the root, then
    warp 1x and the throttle closed: a stop in deep space. Returns the state after the stop."""
    call("/nav", {"destination": star})
    call("/fly5/aim", {"star": star, "snap": "true"})
    f5.D.prepare()
    f5.D.start(2.0)
    f5.warp(4)
    st, took = wait(lambda s: (s.get("active") or {}).get("mainBody") == "PGOrigin", 600, fn=fx)
    log(key + ".inGap", {"took": took, "active": st.get("active")})
    f5.warp(7)
    st, took = wait(lambda s: ((s.get("active") or {}).get("fromRootM") or 0) > min_from_root, timeout, every=0.5)
    f5.warp(0)
    f5.D.release()
    time.sleep(1)
    st2, _ = wait(lambda s: not ((s.get("drive") or {}).get("engaged")) and (s.get("warp") or {}).get("index") == 0, 30, fn=fx)
    time.sleep(3)
    st = f4()
    log(key + ".stopped", {"took": took, "active": st.get("active"), "drive": st2.get("drive"), "guard": st2.get("guard"), "record": st2.get("record")})
    return st, took


def deepspace():
    use_case("deepspace")
    st0 = stars()
    m = mark("deepspace")
    load(SAVE, scene="SPACECENTER", file="flyexit-hop")
    fly(SHIP)
    wait(in_flight, 90)
    time.sleep(2)
    # A star 8-12 ly from the hop star to drive toward: the stops below (2 ly out, then 1.6 ly further) stay far short of it.
    fa = call("/fly6/find-around", {"star": st0["hop"], "minLy": 8, "maxLy": 12, "max": 1})
    target = ((fa.get("stars") or [{}])[0]).get("id") or st0["beyond"]
    log("deepspace.target", fa)
    # 1. Out of the hop star's system toward another star, stopped 2 ly out: the flight record stays, nothing loads.
    r0 = reload_count()
    st, took = drive_out("stop", target, 2 * LY)
    verdict("stop.inDeepSpace", took is not None and (st.get("active") or {}).get("inGap") is True, (st.get("active") or {}).get("fromRootM"))
    time.sleep(10)
    s = fx()
    st = f4()
    rec = s.get("record") or {}
    log("stop.after10s", {"record": rec, "guard": s.get("guard"), "reloads": reload_count(st) - r0, "flyLoading": st.get("flyLoading")})
    # "Point at target" loads the star at once when a slot group is free (FD7), so it may be loaded already; the stop
    # itself loads nothing and moves no root.
    verdict("stop.nothingLoads", reload_count(st) == r0 and not (st.get("flyLoading") or {}).get("pending") and rec.get("rootOn") is not True,
            {"reloads": reload_count(st) - r0, "flyLoading": st.get("flyLoading"), "recordLoaded": rec.get("loaded"), "stage": (s.get("guard") or {}).get("stage")})
    verdict("stop.recordKept", rec.get("star") == target, rec)
    verdict("stop.slow", ((st.get("active") or {}).get("speedMps") or 9e99) < 1e6, (st.get("active") or {}).get("speedMps"))
    # 2. "Re-anchor here".
    near0 = st.get("nearShown") or {}
    ut0 = st.get("ut")
    time.sleep(2)
    st_b = f4()
    near0b, ut0b = st_b.get("nearShown") or {}, st_b.get("ut")
    verdict("reanchor.offered", (st.get("reanchor") or {}).get("offered") is True, st.get("reanchor"))
    f5.ui(open="true"); time.sleep(2.5)
    u = f5.ui()
    caps = [b.get("caption") for b in u.get("buttons") or []]
    verdict("reanchor.button", "Re-anchor here" in caps, caps)
    shot("reanchor-1-card")
    r0 = reload_count()
    f5.ui(click="Re-anchor here")
    st, took = wait_reload(r0, 120)
    time.sleep(3)
    st = f4()
    secs = note_reload("re-anchor here")
    a = st.get("active") or {}
    near1 = st.get("nearShown") or {}
    ut1 = st.get("ut")
    d0, d1 = near0b.get("distanceM") or 0, near1.get("distanceM") or 0
    # The ship flies on (its own km/s) while the reload runs: the distance it should have now, from its rate before.
    rate = ((near0b.get("distanceM") or 0) - (near0.get("distanceM") or 0)) / ((ut0b or 0) - (ut0 or 0)) if ut0b and ut0 and ut0b > ut0 else 0.0
    want = d0 + rate * ((ut1 or 0) - (ut0b or 0))
    log("reanchor.after", {"took": took, "seconds": secs, "anchor": st.get("anchor"), "fromRootM": a.get("fromRootM"), "near0": near0, "near0b": near0b, "near1": near1,
                           "ut": [ut0, ut0b, ut1], "rateMps": rate, "predictedM": want, "offM": d1 - want})
    verdict("reanchor.rootOnShip", took is not None and st.get("anchorStar") is None and 0.5e13 < (a.get("fromRootM") or 0) < 1.5e13,
            {"anchor": st.get("anchor"), "fromRootM": a.get("fromRootM")})
    # Step 4 (fly4 deepspace, near home): 28-160 m. The ship's place about the root there is held to its step (4 m at 1.9e16 m).
    verdict("reanchor.placeKept", near0.get("id") == near1.get("id") and abs(d1 - want) < 200,
            "%.1f m off the distance the ship's motion predicts (%.1f m/s for %.2f s) at %.4g m from %s" % (
                d1 - want, rate, (ut1 or 0) - (ut0b or 0), d1, near1.get("body")))
    f5.ui(open="false")
    # 3. On by drive again past 1e16 m from the root (now on the ship), stopped; a second ship 200 m away: automatic re-anchor.
    st, took = drive_out("away", target, 1.5e16)
    verdict("away.farFromRoot", ((st.get("active") or {}).get("fromRootM") or 0) > 1e16 and (st.get("reanchor") or {}).get("offered") is True,
            {"fromRootM": (st.get("active") or {}).get("fromRootM"), "reanchor": st.get("reanchor")})
    n_parts = ports().get("parts")
    r0 = reload_count()
    # 60 m: inside stock's 200 m unpack range, so both ships fly off rails (docking needs that). A first run at 200 m left
    # the copy packed at 200.5 m (just outside), see pair.packedDrift below.
    sp = call("/fly4/spawn-copy", {"dx": 60, "name": PARTNER})
    log("pair.spawn", sp)
    st, took = wait_reload(r0, 120)
    time.sleep(6)
    st = f4()
    note_reload("automatic re-anchor")
    log("pair.auto", {"took": took, "reanchor": st.get("reanchor"), "anchor": st.get("anchor"), "fromRootM": (st.get("active") or {}).get("fromRootM")})
    verdict("pair.autoReanchor", took is not None and "vessel near" in str((st.get("reanchor") or {}).get("lastWhy")) and st.get("anchorStar") is None,
            st.get("reanchor"))
    p1 = call("/fly4/pair", {"name": PARTNER})
    pt1 = ports()
    time.sleep(10)
    p2 = call("/fly4/pair", {"name": PARTNER})
    f5.warp(2); time.sleep(6)
    f5.warp(0); time.sleep(8)
    p3 = call("/fly4/pair", {"name": PARTNER})
    pt3 = ports()
    log("pair.readings", {"p1": p1, "p2": p2, "p3": p3, "ports1": pt1, "ports3": pt3})
    ok = all(p.get("ok") for p in (p1, p2, p3))
    verdict("pair.bothLoaded", ok and p1.get("loaded") and p3.get("loaded") and not p3.get("packed"), {"p1": p1.get("loaded"), "p3": (p3.get("loaded"), p3.get("packed"))})
    # R17: the re-anchor carries both ships from orbits about a root 1.5e16 m away: metres between them may change.
    verdict("pair.distance", ok and abs((p1.get("worldM") or 0) - 60) < 15, "%.3f m after the re-anchor (spawned 60 m)" % (p1.get("worldM") or -1))
    d12 = abs((p2.get("worldM") or 0) - (p1.get("worldM") or 0))
    d13 = abs((p3.get("worldM") or 0) - (p1.get("worldM") or 0))
    verdict("pair.steady", ok and d12 < 0.01 and d13 < 0.01, "drift %.4g m in 10 s at 1x, %.4g m across 10x rails and back" % (d12, d13))
    near = {x.get("name"): x for x in pt3.get("loadedNear") or []}
    verdict("pair.noBreakup", pt1.get("parts") == pt3.get("parts") == n_parts and (near.get(PARTNER) or {}).get("parts") == n_parts,
            {"active": (pt1.get("parts"), pt3.get("parts")), "partner": near.get(PARTNER)})
    shot("pair-1")
    # 4. Docking through the routes: the partner turned and put 0.3 m from the port, closing at 5 cm/s; stock docks them.
    pose = call("/fly6/dock-pose", {"name": PARTNER, "gapM": 0.3, "closingMps": 0.05})
    log("dock.pose", pose)
    st, took = wait(lambda s: s.get("parts") == 2 * n_parts and any(str(p.get("state")).startswith("Docked") for p in s.get("ports") or []), 60, every=0.5, fn=ports)
    log("dock.after", {"took": took, "ports": st})
    verdict("dock.docked", took is not None, {"parts": st.get("parts"), "ports": st.get("ports"), "pose": pose})
    if took is not None:
        time.sleep(5)
        a0 = f4().get("active") or {}
        f5.warp(2); time.sleep(6)
        f5.warp(0); time.sleep(8)
        st = ports()
        a1 = f4().get("active") or {}
        verdict("dock.heldAcrossWarp", st.get("parts") == 2 * n_parts and any(str(p.get("state")).startswith("Docked") for p in st.get("ports") or []),
                {"parts": st.get("parts"), "speed": (a0.get("speedMps"), a1.get("speedMps"))})
        shot("dock-1-docked")
        # 5. The docked ship 2 ly from a star again (far from the root), then undocked: the undock waits for a re-anchor.
        p = call("/fly4/place", {"star": target, "distanceM": 2 * LY, "lateralMps": 2000})
        log("undock.place", p)
        wait(in_flight, 60)
        time.sleep(4)
        st = f4()
        verdict("undock.farFromRoot", (st.get("reanchor") or {}).get("offered") is True, {"fromRootM": (st.get("active") or {}).get("fromRootM")})
        r0 = reload_count()
        u = call("/fly6/undock", {})
        log("undock.call", u)
        verdict("undock.held", u.get("ok") and u.get("held") is True and u.get("partsNow") == 2 * n_parts, u)
        st, took = wait_reload(r0, 120)
        note_reload("re-anchor before undock")
        st2, took2 = wait(lambda s: s.get("parts") == n_parts and s.get("lastHeld"), 40, every=1.0, fn=ports)
        time.sleep(4)
        st2 = ports()
        st = f4()
        log("undock.after", {"took": took, "ports": st2, "anchor": st.get("anchor"), "fromRootM": (st.get("active") or {}).get("fromRootM")})
        verdict("undock.reanchoredFirst", took is not None and st.get("anchorStar") is None and ((st.get("active") or {}).get("fromRootM") or 0) < 1.5e13,
                {"anchor": st.get("anchor"), "fromRootM": (st.get("active") or {}).get("fromRootM")})
        near = {x.get("name"): x for x in st2.get("loadedNear") or []}
        verdict("undock.ran", st2.get("parts") == n_parts and "run after the re-anchor" in str(st2.get("lastHeld")) and len(near) >= 1,
                {"parts": st2.get("parts"), "lastHeld": st2.get("lastHeld"), "near": near})
        shot("undock-1")
    ksp.save("persistent")
    no_errors("deepspace", m)


def packeddrift():
    """deepspace run 2's finding: a copy 200.5 m away (packed: stock unpacks within 200 m) drifted 0.05 m/s against the
    active ship while their orbits' velocities agreed to 3e-10 m/s. Here: a copy 230 m away (packed) and one 60 m away
    (off rails), the ship 2 ly from a star at 2 km/s and at 10.9 km/s about the root (1e13 m from it after a re-anchor)."""
    use_case("packeddrift")
    st0 = stars()
    m = mark("packeddrift")
    load(SAVE, scene="SPACECENTER")
    fly(SHIP)
    wait(in_flight, 90)
    out = {}
    for speed in (2000.0, 10900.0):
        for dx in (230.0, 60.0):
            key = "drift.%d.%d" % (speed, dx)
            call("/fly4/place", {"star": A, "distanceM": 2 * LY, "lateralMps": speed})
            wait(in_flight, 60); time.sleep(2)
            call("/fly4/place", {"star": A, "distanceM": 2 * LY, "lateralMps": speed})
            time.sleep(1)
            r0 = reload_count()
            call("/fly4/reanchor", {"why": "flyexit packeddrift"})
            wait_reload(r0, 120); time.sleep(3)
            name = "PG Drift %d %d" % (speed, dx)
            sp = call("/fly4/spawn-copy", {"dx": dx, "name": name})
            time.sleep(4)
            rows = []
            for t in (0, 10, 20):
                if t:
                    time.sleep(10)
                p = call("/fly4/pair", {"name": name})
                rows.append({k: p.get(k) for k in ("worldM", "orbitM", "relVelMps", "packed", "activePacked", "fromRootM")})
            a = f4().get("active") or {}
            drift = [abs((rows[i]["worldM"] or 0) - (rows[0]["worldM"] or 0)) for i in (1, 2)]
            out[key] = {"spawn": sp.get("ok", sp.get("reason")), "speedMps": a.get("speedMps"), "rows": rows, "driftM": drift}
            log(key, out[key])
    verdict("drift.offRailsSteady", all(max(v["driftM"]) < 0.01 for k, v in out.items() if k.endswith(".60")),
            {k: v["driftM"] for k, v in out.items()})
    record("drift.packed", "; ".join("%s: %s m over 10 and 20 s (packed %s)" % (k, [round(d, 4) for d in v["driftM"]], v["rows"][0]["packed"]) for k, v in out.items()))
    no_errors("packeddrift", m)


# ------------------------------------------------------------------ 4: Jump and Cruise

def trip(key, star, how="Jump"):
    """One trip with P4's checks (check_trip, by reload with the root moved first); the kind as the plan says."""
    s2.clear_nodes()
    t = s2.plan(star, how=how)
    chk = t.get("check") or {}
    kind = chk.get("kind")
    log(key + ".pre", {"kind": kind, "canStart": chk.get("canStart"), "reasons": chk.get("reasons")})
    r = s2.check_trip(key, star, kind, "reload", how=how)
    # A trip reloads through the travel transaction, not FlightReload: its own time (start to the arrival, the load in it).
    last = (s2.R.get(key) or {}).get("last") or {}
    if isinstance(last.get("totalMs"), (int, float)):
        SHARED.setdefault("reloads", []).append({"key": key + " trip", "seconds": last["totalMs"] / 1000.0, "loadSeconds": (last.get("loadMs") or 0) / 1000.0,
                                                 "why": "trip " + str(last.get("kind")), "at": time.strftime("%H:%M:%S")})
        save_shared()
    o = origin()
    want = "2147483647" if star == "kerbol" else star
    verdict(key + ".anchor", want in (o.get("anchorText") or ""), o.get("anchorText"))
    return r


def at_home_orbit():
    pid, where = s2.find(TRAVELLER)
    if where and where.startswith("parked:"):
        # The traveller's system (G in pgfly) left KSP during the drive legs: load it again so the traveller is in flight.
        log("traveller.parked", where)
        s2.materialize(where.split(":", 1)[1])
    fly(TRAVELLER)
    a = s2.active()
    if a.get("star") != "Sun" or a.get("mainBody") != "Kerbin":
        trip("pre.home", "kerbol")
        fly(TRAVELLER)
    s2.kerbin_orbit()


def jumpcruise():
    use_case("jumpcruise")
    st = stars()
    ensure(SAVE)
    m = mark("jumpcruise")
    at_home_orbit()
    s2.pin_group0()
    try:
        trip("homeToA.jump", A)
        # Cruise needs the ship to be leaving its star: an escape hyperbola from A's star first (P4 step 3's setup).
        esc = tp("teleport", {"shape": "escape", "radiusM": 2e10, "periapsisM": 1.5e10, "vInfMps": 8000, "inclinationDeg": 30, "watchS": 5})
        log("AToB.escape", esc.get("escape") or esc.get("message") or esc.get("reason"))
        s2.wait_unpacked(30)
        trip("AToB.cruise", B, how="Cruise")
        trip("BToFar.jump", st["far"])
        trip("farToHome.jump", "kerbol")
    finally:
        s2.unpin()
    s2.kerbin_orbit()
    s2.to_ts(save=True)
    no_errors("jumpcruise", m)


# ------------------------------------------------------------------ 5: scenes far from home

HOME_ORBITERS = (("PG6 Gilly Edge", "Gilly", None), ("PG6 Kerbin Low", "Kerbin", 100000.0))


def plant_home_orbiters():
    """R22's case: a Gilly orbiter 6 km inside Gilly's SOI edge and a low Kerbin orbiter, kept at home while the player is
    at the galactic centre. Launched from step 6's craft under their own names and put on circular orbits."""
    have = {v.get("name") for v in s2.state().get("vessels", [])}
    vab = os.path.join(ksp.root, "saves", SAVE, "Ships", "VAB")
    os.makedirs(vab, exist_ok=True)
    text = open(os.path.join(HERE, "craft", CRAFT + ".craft")).read()
    out = {}
    for name, body, alt in HOME_ORBITERS:
        if name in have:
            continue
        open(os.path.join(vab, name + ".craft"), "w").write(text.replace("ship = " + CRAFT, "ship = " + name, 1))
        s2.to_sc(save=True); time.sleep(3)
        ksp.launch_craft(name, facility="VAB"); time.sleep(8)
        wait(lambda x: in_flight(x) and (x.get("active") or {}).get("name") == name, 120)
        shape = {"shape": "circular", "body": body, "watchS": 5}
        if alt is None:
            shape["radiusM"] = 126123.27 - 6000.0      # Gilly's SOI 126,123 m (stock)
        else:
            shape["altitudeM"] = alt
        out[name] = tp("teleport", shape).get("message")
        s2.wait_unpacked(30); time.sleep(2)
    s2.to_ts(save=True)
    log("scenes.homeOrbiters", out)
    return out


def home_orbiter_bodies():
    rows = {v.get("name"): v.get("mainBody") for v in s2.state().get("vessels", [])}
    return {name: rows.get(name) for name, _, _ in HOME_ORBITERS}


def scenes():
    use_case("scenes")
    ensure(SAVE)
    m = mark("scenes")
    plant_home_orbiters()
    hb = [("start", home_orbiter_bodies())]
    centre = call("/centre")
    cid = centre.get("id")
    log("centre", centre)
    at_home_orbit()
    s2.pin_group0()
    try:
        trip("homeToCentre.jump", cid)
    finally:
        s2.unpin()
    st = f4()
    a = st.get("active") or {}
    # A steady orbit about the black hole (R15: the jump arrives near-parabolic), off rails.
    t = tp("teleport", {"shape": "circular", "body": a.get("mainBody"), "radiusM": 1e12, "watchS": 5})
    s2.wait_unpacked(30)
    time.sleep(3)
    o = origin()
    me = o.get("active") or {}
    log("centre.orbit", {"teleport": t.get("message") or t.get("reason"), "origin": {k: o.get(k) for k in ("anchorText", "active")}})
    ly_from_home = next(((s.get("fromKerbolM") or 0) / LY for s in o.get("stars") or [] if s.get("system") == cid), None)
    verdict("centre.far", cid in (o.get("anchorText") or "") and (ly_from_home or 0) > 26000, "anchor %s; Kerbol %.0f ly from the root" % (o.get("anchorText"), ly_from_home or 0))
    base = vessel_rows()
    hb.append(("flight at the centre", home_orbiter_bodies()))
    ship = s2.active()
    pid = ship.get("pid")
    seq = []
    # The Space Center: the root goes home; no ship moves relative to its body.
    s2.to_sc(save=True); time.sleep(4)
    seq.append(("SPACECENTER", origin().get("anchorText")))
    shot("sc")
    # The Tracking Station: focus home, then the centre.
    s2.to_ts(save=True); time.sleep(4)
    for body in ("Kerbin", a.get("mainBody")):
        try:
            pg("/map-camera", {"body": body, "distanceRadii": 8})
        except Exception as e:
            print("focus", body, e, flush=True)
        time.sleep(4)
        seq.append(("TS " + str(body), origin().get("anchorText")))
        shot("ts-" + str(body))
    after_ts = vessel_rows()
    hb.append(("TS on the centre", home_orbiter_bodies()))
    # Flight again at the centre.
    fly(TRAVELLER)
    time.sleep(3)
    o_f = origin()
    seq.append(("FLIGHT", o_f.get("anchorText")))
    shot("flight-centre")
    ship_f = s2.active()
    # A main-menu reload with the player there.
    s2.to_ts(save=True); time.sleep(3)
    saved_anchor = origin().get("anchor")
    s2.scene("MAINMENU", save=True); time.sleep(5)
    load(SAVE, scene="TRACKSTATION")
    o_m = origin()
    seq.append(("MENU->TS", o_m.get("anchorText")))
    fly(TRAVELLER)
    time.sleep(3)
    o_m2 = origin()
    seq.append(("MENU->FLIGHT", o_m2.get("anchorText")))
    ship_m = s2.active()
    after = vessel_rows()
    hb.append(("flight after the menu reload", home_orbiter_bodies()))
    log("scenes.sequence", seq)
    verdict("scenes.scHome", "2147483647" in (seq[0][1] or ""), seq[0])
    verdict("scenes.tsFollows", "2147483647" in (seq[1][1] or "") and cid in (seq[2][1] or ""), seq[1:3])
    verdict("scenes.flightAtCentre", cid in (o_f.get("anchorText") or "") and cid in (o_m2.get("anchorText") or ""), (o_f.get("anchorText"), o_m2.get("anchorText")))
    verdict("scenes.menuAnchor", o_m.get("anchor") == saved_anchor, "%s (saved %s)" % (o_m.get("anchorText"), saved_anchor))
    def orbit_same(x, y):
        return x.get("mainBody") == y.get("mainBody") and abs((x.get("sma") or 0) - (y.get("sma") or 1)) <= 1e-6 * abs(x.get("sma") or 1)
    verdict("scenes.shipKept", orbit_same(ship, ship_f) and orbit_same(ship, ship_m),
            {k: (x.get("mainBody"), x.get("sma"), x.get("ecc")) for k, x in (("before", ship), ("flight", ship_f), ("menu", ship_m))})
    d1, d2 = moved(base, after_ts), moved(base, after)
    verdict("scenes.noShipMoved", not d1 and not d2, {"afterTs": d1[:4], "afterMenu": d2[:4]})
    home = [v for v in base.values() if v.get("star") == "Sun" and v.get("mainBody") not in ("Sun", "PGOrigin")]
    log("scenes.homeOrbiterBodies", hb)
    want = {name: body for name, body, _ in HOME_ORBITERS}
    verdict("scenes.homeBodiesKept", home and not [d for d in d1 + d2 if any(h.get("name") and h["name"] in d for h in home)]
            and all(b_ == want for _, b_ in hb), {"homeVessels": [h.get("name") for h in home], "orbiters": hb})
    o = origin()
    rows = [s for s in o.get("stars") or [] if s.get("system")]
    bad = [(s["name"], s.get("offTargetM"), s.get("driftAllowanceM")) for s in rows if not isinstance(s.get("offTargetM"), (int, float)) or s["offTargetM"] > (s.get("driftAllowanceM") or 1.0)]
    verdict("scenes.starsPlaced", rows and not bad, bad or len(rows))
    no_errors("scenes", m)
    # Home again for the cases after.
    s2.pin_group0()
    try:
        trip("centreToHome.jump", "kerbol")
    finally:
        s2.unpin()
    s2.kerbin_orbit()
    s2.to_ts(save=True)
    hb.append(("TS after the jump home", home_orbiter_bodies()))
    verdict("scenes.homeOrbitersAfterHome", hb[-1][1] == want, hb[-1])


# ------------------------------------------------------------------ 6: career

def career():
    use_case("career")
    st = stars()
    copy_save(CAREER_SOURCE, CAREER, craft=True)
    s7.SAVE = CAREER
    m = mark("career")
    load(CAREER, scene="SPACECENTER")
    w = tp("world")
    verdict("career.isCareer", w.get("mode") == "CAREER", w.get("mode"))
    o = origin()
    verdict("career.scAnchorHome", "2147483647" in (o.get("anchorText") or ""), o.get("anchorText"))
    # Both groups busy (a vessel in each) is not needed here: the flyby is the point. The star with bodies (A).
    star = A
    f0 = s7.funds()
    r = None
    try:
        r = ksp.launch_craft(CRAFT, facility="VAB")
    except Exception as e:
        log("career.launch", "failed: %s" % e)
    time.sleep(8)
    s, took = wait(lambda x: in_flight(x) and (x.get("active") or {}).get("name") == SHIP, 120)
    log("career.launch", {"result": r, "took": took, "funds": (f0, s7.funds())})
    verdict("career.launched", took is not None, (s.get("active") or {}).get("name"))
    if took is None:
        return
    f5.teleport_orbit()
    p = f5.D.prepare()
    log("career.prepare", p)
    ksp.save("persistent")
    p0 = s7.progress()
    star_tree0 = None
    f1 = s7.funds()
    out, summary = leg("career", star, 30.0, 1800, expect_unloaded=False)
    time.sleep(5)
    p1 = s7.progress()
    slot = (fx().get("active") or {}).get("mainBody")
    t1 = s7.tree(p1, slot)
    f2 = s7.funds()
    log("career.flyby", {"slot": slot, "tree": t1, "funds": (f1, f2), "last": p1.get("last")})
    verdict("career.starFlyby", t1.get("flyby") in ("reached", "complete") and t1.get("bodyTree") and t1.get("inTree"), t1)
    verdict("career.starPaid", (f2 or 0) > (f1 or 0), "funds %s -> %s" % (f1, f2))
    s7.consistent("career.atStar", p1)
    ksp.save("persistent")
    # A probe's orbit in A's system (a World First, paid): kept in PARKED when another system takes A's group, back after.
    s2.to_ts(save=True)
    grp = next((i for i, x in enumerate(groups()) if x == star), None)
    body = s7.first_planet(grp) if grp is not None else None
    log("career.firstPlanet", {"group": grp, "body": body})
    if body:
        o2 = s7.orbit_probe("PG6-C-orbit", body["slot"])
        p2 = s7.progress()
        t2 = s7.tree(p2, body["internalName"])
        verdict("career.orbitRecord", t2.get("orbitVessel") == "PG6-C-orbit", t2)
        verdict("career.orbitPaid", (o2["fundsAfter"] or 0) > (o2["fundsBefore"] or 0), "funds %s -> %s" % (o2["fundsBefore"], o2["fundsAfter"]))
        s2.to_ts(save=True)
        other = B if star != B else st["near"]
        s7.materialize(other, grp)
        p3 = s7.progress()
        kept = s7.record_of(p3, star, body["live"])
        verdict("career.recordParked", (kept or {}).get("orbitVessel") == "PG6-C-orbit", kept)
        s7.materialize(star, grp)
        p4 = s7.progress()
        sl = s7.slot_showing(body["live"])
        back = s7.tree(p4, sl["internalName"]) if sl else {}
        verdict("career.recordBack", back.get("orbitVessel") == "PG6-C-orbit", back)
        star_back = s7.tree(p4, slot)
        verdict("career.flybyKept", star_back.get("flyby") in ("reached", "complete"), star_back)
        s7.consistent("career.back", p4)
    # Asteroids, comets and Sentinel with the root at home (Space Center) and on A (Tracking Station focus).
    for where in ("home", "A"):
        m2 = mark("career-" + where)
        if where == "home":
            s2.to_sc(save=True); time.sleep(4)
        else:
            s2.to_ts(save=True); time.sleep(3)
            fly(SHIP); time.sleep(3)
            s2.to_ts(save=True); time.sleep(3)
            pg("/map-camera", {"body": slot, "distanceRadii": 8}); time.sleep(4)
        o = origin()
        log("career.%s.anchor" % where, o.get("anchorText"))
        for kind in ("asteroid", "comet"):
            r = call("/career/spawn", {"kind": kind})
            log("career.%s.%s" % (where, kind), r)
            verdict("career.%s.%s" % (where, kind), r.get("ok") and bool(r.get("added")), r.get("added") or r.get("reason"))
        snt = call("/career/sentinel", {"smas": "1e10,5e10,1e11,1.5e11,2e11,1e12,3e12,1e13"})
        log("career.%s.sentinel" % where, snt)
        verdict("career.%s.sentinel" % where, snt.get("ok") and snt.get("threw") == 0 and snt.get("checked", 0) >= 8,
                "checked %s SMAs, %s vessels, threw %s" % (snt.get("checked"), snt.get("vessels"), snt.get("threw")))
        time.sleep(8)
        no_errors("career." + where, m2)
    # Contracts (p4step7's check: L in group 0, G in group 1, 30 days at the Space Center).
    s2.SAVE = CAREER
    s7.contracts()
    ksp.save("persistent")
    no_errors("career", m)


# ------------------------------------------------------------------ 7: an old save

DRIFTERS = {"P4T-p013": ({"SMA": "16000000000000", "MNA": "0"}, "PGSlot00", 6e12),
            "P4T2-trav": ({"SMA": "5000000000000", "MNA": "3.141592653589793"}, "Sun", 5e12)}


def plant_drifters(path):
    """Two drifters in the old layout (Kerbol the root, L's star 1e13 m out at mean anomaly 0, epoch 0), as fly2's migrate."""
    t = open(path).read()
    done = []
    for name, (vals, _, _) in DRIFTERS.items():
        i = t.find("\n\t\t\tname = " + name + "\n")
        if i < 0:
            continue
        j = t.find("ORBIT\n", i)
        k = t.find("}", j)
        new = t[j:k]
        for key, v in dict({"REF": "0", "ECC": "0", "INC": "0", "LPE": "0", "LAN": "0", "EPH": "0"}, **vals).items():
            new = re.sub(r"(\n\t*%s = )\S+" % key, lambda mm: mm.group(1) + v, new)
        t = t[:j] + new + t[k:]
        done.append(name)
    open(path, "w").write(t)
    return done


def saved_orbits(save):
    """From the save file: each vessel's name, REF, SMA and situation (before the load migrates it)."""
    root = s2.parse_cfg(open(os.path.join(ksp.root, "saves", save, "persistent.sfs"), encoding="utf-8", errors="replace").read())
    game = (s2.children(root, "GAME") or [root])[0]
    fs = (s2.children(game, "FLIGHTSTATE") or [None])[0]
    out = {}
    for v in s2.children(fs, "VESSEL") if fs else []:
        o = (s2.children(v, "ORBIT") or [None])[0]
        out[s2.value(v, "pid")] = {"name": s2.value(v, "name"), "ref": s2.value(o, "REF") if o else None,
                                   "sma": float(s2.value(o, "SMA")) if o and s2.value(o, "SMA") else None, "sit": s2.value(v, "sit"), "type": s2.value(v, "type")}
    return out


def migrate():
    use_case("migrate")
    m = mark("migrate")
    copy_save(OLD_SOURCE, OLD)
    path = os.path.join(ksp.root, "saves", OLD, "persistent.sfs")
    text = open(path).read()
    verdict("old.isOld", "placementVersion" not in text and "PGOrigin" not in text, "no layout in the file")
    planted = plant_drifters(path)
    before = saved_orbits(OLD)
    log("old.planted", planted)
    load(OLD, scene="TRACKSTATION")
    o = origin()
    log("old.origin", {k: o.get(k) for k in ("anchorText", "migrated", "last", "gap")})
    verdict("old.anchorHome", "2147483647" in (o.get("anchorText") or ""), o.get("anchorText"))
    rows = [s for s in o.get("stars") or [] if s.get("system")]
    bad = [(s["name"], s.get("offTargetM")) for s in rows if not isinstance(s.get("offTargetM"), (int, float)) or s["offTargetM"] > (s.get("driftAllowanceM") or 1.0)]
    verdict("old.starsPlaced", rows and not bad, bad or {s["name"]: s.get("fromRootM") for s in rows})
    gap = {g["name"]: g for g in o.get("gap") or []}
    res = {}
    for name in planted:
        want_star, want_d = DRIFTERS[name][1], DRIFTERS[name][2]
        g = gap.get(name) or {}
        res[name] = (g.get("nearestStar"), g.get("nearestStarM"), want_star, want_d)
    verdict("old.driftersByTheirStar", planted and all(r[0] == r[2] and isinstance(r[1], (int, float)) and abs(r[1] - r[3]) < 0.05 * r[3] for r in res.values()), res)
    verdict("old.migratedCount", o.get("migrated") == len(planted), "migrated %s, planted %d" % (o.get("migrated"), len(planted)))
    # Every other vessel keeps its body and its orbit about it (L's move with L; home's untouched).
    live = {v.get("pid"): v for v in s2.state().get("vessels", [])}
    stock = (s2.status() or {}).get("stockBodyCount") or 17
    diffs, n = [], 0
    for pid, b in before.items():
        if b["name"] in planted or b["type"] in ("SpaceObject", "Debris", "Flag"):
            continue
        v = live.get(pid)
        if v is None:
            continue   # parked (another group's system)
        n += 1
        if b["sit"] in ("LANDED", "SPLASHED", "PRELAUNCH") or b["sma"] is None:
            continue
        if abs((v.get("sma") or 0) - b["sma"]) > 1e-6 * abs(b["sma"]):
            diffs.append("%s: sma %s -> %s (REF %s, now %s)" % (b["name"], b["sma"], v.get("sma"), b["ref"], v.get("mainBody")))
    verdict("old.orbitsKept", n > 5 and not diffs, "%d vessels compared; %s" % (n, diffs[:4]))
    # Saved again: the layout in the file.
    s2.to_sc(save=True); time.sleep(3)
    ksp.save("persistent"); time.sleep(2)
    text = open(path).read()
    verdict("old.layoutSaved", "placementVersion" in text, "placementVersion in the saved file")
    # Flown: L's orbiter with the root on L.
    lv = [v for v in s2.state().get("vessels", []) if v.get("star") == "PGSlot00" and v.get("situation") == "ORBITING" and v.get("type") not in ("Debris", "SpaceObject")]
    if lv:
        fly(lv[0]["name"])
        time.sleep(4)
        o = origin()
        a = s2.active()
        verdict("old.flyInL", L in (o.get("anchorText") or "") and abs((a.get("sma") or 0) - (lv[0].get("sma") or 1)) < 1e-6 * abs(lv[0].get("sma") or 1),
                {"anchor": o.get("anchorText"), "sma": (lv[0].get("sma"), a.get("sma"))})
        s2.to_ts(save=True)
    shot("old-ts")
    no_errors("old", m)
    # The older save (pgmigrate): loads, migrates, saves the layout.
    m2 = mark("old2")
    s2.scene("MAINMENU", save=True); time.sleep(4)
    copy_save(OLD2_SOURCE, OLD2)
    path2 = os.path.join(ksp.root, "saves", OLD2, "persistent.sfs")
    verdict("old2.isOld", "placementVersion" not in open(path2).read(), "no layout in the file")
    load(OLD2, scene="TRACKSTATION")
    o = origin()
    log("old2.origin", {k: o.get(k) for k in ("anchorText", "migrated", "last")})
    rows = [s for s in o.get("stars") or [] if s.get("system")]
    bad = [(s["name"], s.get("offTargetM")) for s in rows if not isinstance(s.get("offTargetM"), (int, float)) or s["offTargetM"] > (s.get("driftAllowanceM") or 1.0)]
    verdict("old2.starsPlaced", not bad, bad or {s["name"]: s.get("fromRootM") for s in rows})
    s2.to_sc(save=True); time.sleep(3)
    ksp.save("persistent"); time.sleep(2)
    verdict("old2.layoutSaved", "placementVersion" in open(path2).read(), "placementVersion in the saved file")
    no_errors("old2", m2)
    s2.scene("MAINMENU", save=True); time.sleep(4)


# ------------------------------------------------------------------ 8: repetition and memory

def approach_load(key, star):
    """One approach load: a flight record to `star` (unloaded, or loaded with the root elsewhere), the ship 6e13 m out
    with the dev drive at 30 c toward it under top warp: the guard stops it at the approach radius, loads the star if
    needed and moves the root there by reload."""
    call("/fly4/drive", {"on": "false"})
    f5.warp(0)
    call("/fly4/reset", {})
    call("/fly4/record", {"star": star})
    p = call("/fly4/place", {"star": star, "distanceM": 6e13, "lateralMps": 2000})
    wait(in_flight, 60)
    time.sleep(2)
    # Again from the gap: the first place out of a star's system reads the ship's start from its world position (sharefar).
    p = call("/fly4/place", {"star": star, "distanceM": 6e13, "lateralMps": 2000})
    time.sleep(1)
    r0 = reload_count()
    d = call("/fly4/drive", {"on": "true", "star": star, "speedC": 30, "aimOffsetM": 2e11})
    f5.warp(7)
    t0 = time.time()
    st, took = wait(lambda s: reload_count(s) > r0 and in_flight(s), 240)
    time.sleep(3)
    secs = note_reload(key)
    s = fx()
    rec = s.get("record") or {}
    out = {"place": p.get("fromStarM"), "drive": d.get("ok", d.get("reason")), "took": took, "reloadSeconds": secs, "rootOn": rec.get("rootOn"),
           "worst": (s.get("guard") or {}).get("worstShare"), "wall": round(time.time() - t0, 1)}
    log(key, out)
    return out, took is not None and rec.get("rootOn") is True


def repeat():
    use_case("repeat")
    st = stars()
    m = mark("repeat")
    ensure(SAVE, scene="SPACECENTER")
    fly(SHIP)
    wait(in_flight, 60)
    x, y = A, B
    # Five stars 2.5-7 ly from home in turn: with two slot groups, each is out of KSP again by its next turn, so every
    # approach loads a system as well as moving the root.
    ring = [r["id"] for r in (call("/fly5/find", {"minLy": 2.5, "maxLy": 7, "max": 5}).get("stars") or [])]
    log("repeat.stars", ring)
    mem = [{"after": 0, "what": "start", **gc()}]
    loads, loaded_before = [], []
    for i in range(1, 11):
        star = ring[(i - 1) % len(ring)]
        call("/fly4/record", {"star": star})
        loaded_before.append((fx().get("record") or {}).get("loaded"))
        out, ok = approach_load("load.%02d" % i, star)
        loads.append(ok)
        if i % 2 == 0:
            mem.append({"after": i, "what": "loads", **gc()})
            log("repeat.memory", mem)
    call("/fly4/drive", {"on": "false"})
    f5.warp(0)
    moves = []
    for j in range(1, 11):
        star = x if j % 2 else y
        p = call("/fly4/place", {"star": star, "distanceM": 2 * LY, "lateralMps": 2000})
        wait(in_flight, 60)
        time.sleep(2)
        p = call("/fly4/place", {"star": star, "distanceM": 2 * LY, "lateralMps": 2000})
        time.sleep(1)
        r0 = reload_count()
        rr = call("/fly4/reanchor", {"why": "flyexit repeat"})
        st2, took = wait_reload(r0, 120)
        time.sleep(2)
        secs = note_reload("re-anchor %02d" % j)
        a = (f4().get("active") or {})
        moves.append(took is not None and (a.get("fromRootM") or 9e99) < 1.5e13)
        log("move.%02d" % j, {"place": p.get("fromRootM"), "reanchor": rr, "took": took, "seconds": secs, "fromRootM": a.get("fromRootM")})
        if j % 2 == 0:
            mem.append({"after": 10 + j, "what": "moves", **gc()})
            log("repeat.memory", mem)
    base = [{"after": 0, **gc()}]
    for k in range(1, 11):
        r0 = reload_count()
        call("/fly4/reload", {"why": "flyexit baseline"})
        wait_reload(r0, 120)
        time.sleep(2)
        note_reload("plain reload %02d" % k)
        if k % 2 == 0:
            base.append({"after": k, **gc()})
    log("repeat.baseline", base)
    mono_l = [(x_["after"], x_["monoUsed"]) for x_ in mem if x_.get("what") in ("start", "loads") and "monoUsed" in x_]
    mono_m = [(x_["after"], x_["monoUsed"]) for x_ in mem if x_.get("what") in ("moves",) and "monoUsed" in x_]
    mono_m = [(mem[5]["after"], mem[5]["monoUsed"])] + mono_m if len(mem) > 5 else mono_m
    mono_b = [(x_["after"], x_["monoUsed"]) for x_ in base if "monoUsed" in x_]
    per_load, per_move, per_reload = slope(mono_l), slope(mono_m), slope(mono_b)
    summary = {"memory": mem, "baseline": base, "perLoadMB": per_load, "perMoveMB": per_move, "perPlainReloadMB": per_reload,
               "unityAllocated": [x_.get("unityAllocated") for x_ in mem], "reloads": SHARED.get("reloads", [])[-30:]}
    log("repeat.summary", summary)
    record("repeat.memory", "Mono after GC: loads %s, moves %s, plain reloads %s; per approach load %s MB, per root move %s MB, per plain reload %s MB (P4-1: 12.3 MB per reload trip)" % (
        [v for _, v in mono_l], [v for _, v in mono_m], [v for _, v in mono_b], per_load and round(per_load, 1), per_move and round(per_move, 1), per_reload and round(per_reload, 1)))
    verdict("repeat.allLoads", all(loads) and len(loads) == 10, {"rootOnStar": loads, "starLoadedBefore": loaded_before})
    verdict("repeat.allMoves", all(moves) and len(moves) == 10, moves)
    # Reported against P4-1 (known, not fixed here): the verdict is that growth stays within P4-1's known rate.
    verdict("repeat.memoryWithinP4-1", all(v is not None and v <= 12.3 + 5 for v in (per_load, per_move)),
            "per approach load %s MB, per root move %s MB, per plain reload %s MB" % (per_load, per_move, per_reload))
    no_errors("repeat", m)


# ------------------------------------------------------------------ 9: budgets

def timed(key, seconds, names=("ApproachGuard", "CourseWatch", "WarpDriveWatch", "ReanchorWatch", "CruiseView", "TravelPanel", "StarTargetMarker")):
    call("/perf/methods", {"action": "reset"})
    time.sleep(seconds)
    r = call("/perf/methods", {"action": "report", "top": 400})
    rows = [x for x in r.get("methods") or r.get("rows") or [] if any(n in str(x.get("method") or x.get("name")) for n in names)]
    log(key, {"frames": r.get("frames"), "rows": rows})
    return r, rows


def ms_per_frame(rows, name):
    return sum(float(x.get("msPerFrame") or 0) for x in rows if name in str(x.get("method") or x.get("name")))


def budgets():
    use_case("budgets")
    st = stars()
    m = mark("budgets")
    ensure(SAVE, scene="SPACECENTER")
    fly(SHIP)
    wait(in_flight, 60)
    s = fx()
    if (s.get("active") or {}).get("mainBody") != "Kerbin":
        f5.teleport_orbit()
    call("/fly4/drive", {"on": "false"})
    call("/fly4/record", {"clear": "true"})
    call("/nav", {"clear": "true"})
    start = call("/perf/methods", {"action": "start", "assemblies": "ProceduralGalaxies"})
    log("budgets.timerStart", {k: start.get(k) for k in ("ok", "patched", "skipped", "patchMs")})
    time.sleep(3)
    _, idle = timed("budgets.guard.kerbinNoRecord", 20)
    call("/fly4/record", {"star": st["near"]})
    time.sleep(2)
    _, rec_far = timed("budgets.guard.recordFar", 20)
    g_idle, g_far = ms_per_frame(idle, "ApproachGuard"), ms_per_frame(rec_far, "ApproachGuard")
    c_idle = ms_per_frame(idle, "CourseWatch")
    verdict("budgets.guardIdle", g_idle < 0.01 and g_far < 0.01 and c_idle < 0.01,
            "ApproachGuard %.4f ms per frame with no record, %.4f ms with a record 4 ly away; CourseWatch %.4f ms" % (g_idle, g_far, c_idle))
    # A cruise in the gap with nothing on the course: the drive at 30 c away from every star, top warp.
    call("/fly4/record", {"clear": "true"})
    call("/fly4/place", {"star": "home", "distanceM": 6e12})
    wait(in_flight, 60)
    time.sleep(2)
    o = call("/fly4/drive", {"on": "true", "star": st["far"], "speedC": 30, "aimOffsetM": 0})
    call("/fly4/record", {"clear": "true"})
    f5.warp(6)
    time.sleep(3)
    _, cruise = timed("budgets.guard.cruiseNothingNear", 15)
    f5.warp(0)
    call("/fly4/drive", {"on": "false"})
    g_cr, c_cr = ms_per_frame(cruise, "ApproachGuard"), ms_per_frame(cruise, "CourseWatch")
    record("budgets.cruise", "cruise in the gap at 10,000x, nothing on the course: ApproachGuard %.4f ms, CourseWatch %.4f ms per frame (%s)" % (g_cr, c_cr, o.get("ok", o.get("reason"))))
    verdict("budgets.guardCruise", g_cr < 0.05 and c_cr < 0.05, "ApproachGuard %.4f ms, CourseWatch %.4f ms per frame" % (g_cr, c_cr))
    call("/perf/methods", {"action": "stop"})
    # The Travel tab while nothing changes (P4 step 8's measure): a destination set, then none, then closed.
    f5.teleport_orbit()
    call("/nav", {"destination": st["near"]})
    s7.ui(open="true", mode="jump")
    time.sleep(5)
    with_dest = tab_cost("budgets.tab.destination", 20)
    call("/nav", {"clear": "true"})
    time.sleep(5)
    no_dest = tab_cost("budgets.tab.picks", 10)
    s7.ui(open="false")
    time.sleep(1)
    closed = tab_cost("budgets.tab.closed", 5)
    verdict("budgets.tab.noRebuild", with_dest["rebuilds"] == 0 and no_dest["rebuilds"] == 0,
            "rebuilds in 20 s with a destination (drive card shown): %s; in 10 s with the picks: %s" % (with_dest["rebuilds"], no_dest["rebuilds"]))
    verdict("budgets.tab.pollCheap", (with_dest["pollMsMean"] or 1) < 0.5 and (no_dest["pollMsMean"] or 1) < 0.1,
            "Poll per frame: %.4f ms mean with a destination (max %.2f ms, the check %.2f ms), %.4f ms with the picks" % (
                with_dest["pollMsMean"] or -1, with_dest["pollMsMax"] or -1, with_dest["checkMsMax"] or -1, no_dest["pollMsMean"] or -1))
    verdict("budgets.tab.closedIdle", closed["polls"] == 0, "%s polls while closed" % closed["polls"])
    # Root moves: every flight reload this run recorded (approach loads, re-anchors, trips), start to the new flight scene.
    rl = [r for r in SHARED.get("reloads", []) if isinstance(r.get("seconds"), (int, float))]
    root_moves = [r for r in rl if "plain reload" not in r["key"]]
    worst = max((r["seconds"] for r in root_moves), default=None)
    log("budgets.rootMoves", {"count": len(root_moves), "seconds": [round(r["seconds"], 2) for r in root_moves], "worst": worst,
                              "median": sorted(r["seconds"] for r in root_moves)[len(root_moves) // 2] if root_moves else None})
    verdict("budgets.rootMoveUnder4s", root_moves and worst < 4.0, "%d root moves, worst %.2f s, keys %s" % (
        len(root_moves), worst or -1, [(r["key"], round(r["seconds"], 2)) for r in root_moves if r["seconds"] >= 4.0][:8]))
    no_errors("budgets", m)


def tab_cost(key, seconds):
    s7.ui(resetStats="true")
    time.sleep(seconds)
    p = s7.ui().get("panel") or {}
    polls = p.get("polls") or 0
    r = {"seconds": seconds, "rebuilds": p.get("rebuilds"), "polls": polls, "pollMsMean": (p.get("pollMsTotal") or 0) / polls if polls else None,
         "pollMsMax": p.get("pollMsMax"), "checkMs": p.get("checkMs"), "checkMsMax": p.get("checkMsMax")}
    log(key, r)
    return r


# ------------------------------------------------------------------ 10: the session's log

def logscan():
    use_case("logscan")
    path = ksp.log_path
    text = open(path, encoding="utf-8", errors="replace").read()
    os.makedirs(os.path.join(BASE, "logs"), exist_ok=True)
    keep = os.path.join(BASE, "logs", "KSP-%s.log" % time.strftime("%Y%m%d-%H%M%S"))
    shutil.copy(path, keep)
    lines = text.splitlines()
    counts, first = {}, {}
    for i, line in enumerate(lines):
        if not (line.startswith("[EXC") or "Exception" in line or "NaN" in line or ("PQS" in line and "Restarted" in line) or line.startswith("[ERR")):
            continue
        k = re.sub(r"\d+(\.\d+)?", "#", line.strip())[:160]
        counts[k] = counts.get(k, 0) + 1
        first.setdefault(k, i + 1)
    rows = sorted(counts.items(), key=lambda kv: -kv[1])
    exc = [(k, n, first[k]) for k, n in rows if "Exception" in k or k.startswith("[EXC")]
    other = [(k, n, first[k]) for k, n in rows if not ("Exception" in k or k.startswith("[EXC"))]
    log("logscan", {"log": keep, "lines": len(lines), "exceptions": exc[:40], "other": other[:40]})
    print("kept", keep, flush=True)


FUNCS = {"setup": setup, "drive": drive, "starhop": starhop, "sharefar": sharefar, "fartrace": fartrace, "packeddrift": packeddrift, "deepspace": deepspace, "jumpcruise": jumpcruise, "scenes": scenes,
         "career": career, "migrate": migrate, "repeat": repeat, "budgets": budgets, "logscan": logscan}

if __name__ == "__main__":
    if not CASES or any(c not in FUNCS for c in CASES):
        print(__doc__)
        sys.exit(2)
    st = ksp.state()
    if st.get("save") in s2.FORBIDDEN:
        raise SystemExit("Refusing to run: the loaded save is " + str(st.get("save")) + ".")
    total = {}
    for c in CASES:
        print("=== case", c, flush=True)
        use_case(c)
        t0 = time.time()
        try:
            FUNCS[c]()
        except SystemExit:
            raise
        except Exception as e:
            import traceback
            traceback.print_exc()
            verdict(c + ".ran", False, "%s: %s" % (type(e).__name__, e))
        s2.R.setdefault("timings", {})[c] = round(time.time() - t0, 1)
        s2.save_results()
        v = s2.R.get("verdicts", {})
        bad = [k for k, x in v.items() if not x.get("pass")]
        total[c] = (len(v) - len(bad), bad)
        print("CASE %s: %d PASS, %d FAIL%s" % (c, len(v) - len(bad), len(bad), (": " + ", ".join(bad)) if bad else ""), flush=True)
    print("DONE", json.dumps({c: [p, len(b)] for c, (p, b) in total.items()}), flush=True)
