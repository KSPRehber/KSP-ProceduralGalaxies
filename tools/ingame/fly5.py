"""Flying plan step 5a in game (docs/flying-plan.md): Blueshift's warp engine, guarded by the mod.

Runs on its own install (KAB_KSP_DIR, e.g. Root-1) with Blueshift 1.19.1 and a dev build of branch flying-step5 (the /fly5
routes). Save: pgfly5, a fresh copy of the install's pgfly made by `setup`, with tools/ingame/craft/PG Blueshift Test.craft
in its Ships/VAB. Never the owner's saves.

The test craft (a probe core, a battery, Blueshift's S1 warp core and two S1 coils) makes about 1.8 c (R21); the test raises
Blueshift's interstellar multiplier in memory (POST /fly5/multiplier; Blueshift's settings file is not changed and reads it
again at each scene load, so each leg sets it again) so it cruises at 30 c in interstellar space, and turns on
stock's infinite propellant and electricity (Blueshift honours both), so no tanks are needed for 100 ly.

Cases, in order (each starts where the one before left the ship):
  setup      copy pgfly to pgfly5 with the craft, load it, find the test stars (about 3.5 ly and 100 ly from home)
  detect     the adapter bound at the main menu; the drive card and the gate row on the launch pad
  orbit      the craft launched and put in a 700 km Kerbin orbit (the S1 core needs one Kerbin radius of altitude)
  near       to the star about 3.5 ly away at 30 c: "Point at target", throttle up, top warp; the guard loads the star at
             the approach radius, the root moves; the drive again: stopped at the SOI edge with warp at 1×; the drive again:
             the ship flies in at 1× (FlyingIn), arrival
  savereload the drive engaged and cruising (course locked under warp): a save, then that save loaded straight into
             flight (POST /fly5/quickload, stock's F9) and into the Tracking Station (R20): each time the ship has its own
             velocity back (as saved), not 30 c
  starhop    from that star to an unloaded one with the drive engaged
  far        from orbit at home again (the reload of the orbit save) to the star about 100 ly away at 30 c
  jump       a Jump refused with the drive on ("Warp drive off" row), allowed after "Disengage" (last: at 1x the drive
             moves the ship by position, which near a planet can take it below the warp altitude)
Step 5 fixes (2026-12-10):
  notarget   R19: from the orbit save, the drive engaged pointing at an unloaded star with no target and no flight record:
             the guard finds the star on the course, loads it at the approach radius, then stops the drive at its SOI edge
             with a plain line saying why; the drive again: in
  insystem   R26: right after that fly-in, throttle up: Blueshift's zone for the star is its SOI, so the drive stays at
             in-system speed and the ship stays in the system; then the crossing times at that speed under top warp
             (inward from the edge to a tenth of the SOI, outward back to the gap)
  anomalies  R24: several scene loads with Blueshift's anomaly check run each time: no NaN-orbit warnings, no anomaly on a
             parked pool slot (its orbit draw sampled), anomalies about live bodies kept across a scene change
  (R25, the cruise given back in the Tracking Station, is savereload's tsRoundTrip: saved in the gap, about 1e-3 m/s.)
Results in PG_TEST_OUT (fly5.json, shots/).
"""
import json, os, shutil, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out", "fly5"))
os.makedirs(OUT + "/shots", exist_ok=True)
os.environ["PG_TEST_OUT"] = OUT
sys.path.insert(0, HERE)
import p4step2 as s2   # noqa: E402

s2.OUT = OUT
s2.JSON = os.path.join(OUT, "fly5.json")
s2.R = json.load(open(s2.JSON)) if os.path.exists(s2.JSON) else {}
log, verdict, call = s2.log, s2.verdict, s2.call
ksp, pg = s2.ksp, s2.pg
R = s2.R

SAVE, SOURCE = "pgfly5", "pgfly"
s2.SAVE = SAVE
CRAFT = "PG Blueshift Test"
SHIP = CRAFT
LY = 9.4607304725808e15
C = 299792458.0
SOI = 4e12
CASES = [a for a in sys.argv[1:] if not a.startswith("--")]
ORBIT_SAVE = "fly5-orbit"


def guard(name=None):
    st = ksp.state()
    if st.get("save") in s2.FORBIDDEN:
        raise SystemExit("Refusing: the loaded save is " + str(st.get("save")) + ".")
    ksp.guard_save([name or SAVE])


s2.guard = guard


def f5():
    return call("/fly5")


def f4():
    return call("/fly4")


def shot(name, wait=1.5):
    time.sleep(wait)
    path = os.path.join(OUT, "shots", name + ".png")
    try:
        ksp.screenshot(path, width=1024)
    except Exception as e:
        print("screenshot", name, "failed:", e, flush=True)
    return path


def mark(tag):
    return ksp.mark("fly5-" + tag)


KNOWN = ("PQ.GetRightmostCornerPQ", "PQS Kerbin: Restarted")


def no_errors(key, m):
    raw = s2.errors_since(m)
    errs = [e for e in raw if ("Exception" in e or e.startswith("[EXC") or e.startswith("[ERR") or "NaN" in e or "Infinity" in e)
            and not any(k in e for k in KNOWN) and not e.startswith("UnityEngine.") and not e.startswith("ModuleManager.")]
    known = [e for e in raw if any(k in e for k in KNOWN)]
    if known:
        log(key + ".knownStockPqs", known[:2])
    verdict(key + ".noExceptions", not errs, errs[:5])
    return errs


def wait(pred, timeout, every=1.0, fn=None):
    fn = fn or f5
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


def ui(**body):
    return call("/travel/ui", body or None, method="POST" if body else None)


def drive(st):
    return st.get("drive") or {}


def rec(st):
    return st.get("record") or {}


def gstage(st):
    return (st.get("guard") or {}).get("stage")


def warp(index):
    return call("/fly4/warp", {"index": index, "instant": "true"})


def prepare_drive(speed_c=30.0):
    """Infinite propellant and electricity, Blueshift's interstellar multiplier for speed_c, the engine staged."""
    call("/fly5/cheats", {"propellant": "true", "electricity": "true"})
    ig = call("/fly5/ignite", {})
    # The base speed with the multiplier at 1 (the adapter keeps its top speed for a second), then the multiplier for speed_c.
    call("/fly5/multiplier", {"value": 1})
    time.sleep(1.3)
    base = drive(f5()).get("topSpeedC")
    if base and base > 0:
        m = call("/fly5/multiplier", {"value": speed_c / base})
        time.sleep(1.3)
        log("drive.multiplier", {"base": base, "set": m, "top": drive(f5()).get("topSpeedC")})
    return ig, base


def fly_ship(name=SHIP):
    for attempt in range(3):
        try:
            return s2.fly(name)
        except Exception as e:
            print("fly %s failed (%s); retrying" % (name, e), flush=True)
            time.sleep(10)
    return s2.fly(name)


def stars():
    return R.get("setup.stars") or {}


def event_real(e):
    """'UT 8508502478.4, real 317.82: ...' -> 317.82."""
    try:
        return float(e.split("real ", 1)[1].split(":", 1)[0])
    except (IndexError, ValueError):
        return None


def drop_to_load_seconds(events):
    """Real seconds from the guard's last warp drop to 1x to its approach-radius load (R18), or None."""
    load = next((e for e in reversed(events) if ": approach radius:" in e), None)
    if load is None:
        return None
    t_load = event_real(load)
    drops = [event_real(e) for e in events if "× -> 1×" in e and (event_real(e) or 1e99) <= (t_load or -1)]
    if not drops or t_load is None:
        return None
    return round(t_load - drops[-1], 2)


# ------------------------------------------------------------------ cases

def setup():
    st = ksp.state()
    if st.get("gameLoaded"):
        if st.get("scene") == "FLIGHT":
            s2.scene("TRACKSTATION", save=False); time.sleep(4)
        s2.scene("MAINMENU", save=False); time.sleep(4)
    saves = os.path.join(ksp.root, "saves")
    a, b = os.path.join(saves, SOURCE), os.path.join(saves, SAVE)
    if os.path.isdir(b):
        shutil.rmtree(b)
    shutil.copytree(a, b, ignore=shutil.ignore_patterns("*.kabbackup-*", "pg-before-trip*", "quicksave*", "Backup*", "p4-*", "p4s4-*", "pg-f9*"))
    os.makedirs(os.path.join(b, "Ships", "VAB"), exist_ok=True)
    shutil.copy(os.path.join(HERE, "craft", CRAFT + ".craft"), os.path.join(b, "Ships", "VAB", CRAFT + ".craft"))
    ksp.load_save(SAVE, scene="SPACECENTER"); time.sleep(8)
    guard()
    st = f5()
    log("setup.fly5", st)
    near = call("/fly5/find", {"minLy": 2.5, "maxLy": 5, "max": 5})
    far = call("/fly5/find", {"minLy": 100, "maxLy": 102, "max": 5})
    log("setup.find", {"near": near, "far": far})
    ns, fs = near.get("stars") or [], far.get("stars") or []
    R["setup.stars"] = {"near": ns[0]["id"] if ns else None, "nearLy": ns[0]["ly"] if ns else None,
                        "far": fs[0]["id"] if fs else None, "farLy": fs[0]["ly"] if fs else None,
                        "hop": ns[1]["id"] if len(ns) > 1 else None, "nt": ns[2]["id"] if len(ns) > 2 else None,
                        "ntLy": ns[2]["ly"] if len(ns) > 2 else None}
    s2.save_results()
    verdict("setup.ready", bool(ns) and bool(fs) and st.get("adapterWorking") is True, R["setup.stars"])


def detect():
    m = mark("detect")
    st = f5()
    log("detect.state", {k: st.get(k) for k in ("found", "adapterWorking", "adapterFailure", "drives", "multiplier")})
    verdict("detect.blueshiftAdapter", (st.get("found") or {}).get("Blueshift.WBIWarpEngine") == "adapter" and st.get("adapterWorking") is True,
            st.get("found"))
    errs = s2.errors_since(m)
    verdict("detect.noErrors", not [e for e in errs if "Blueshift" in e or "Warp drives" in e], errs[:3])


def orbit():
    m = mark("orbit")
    r = ksp.launch_craft(CRAFT, facility="VAB")
    log("orbit.launch", r)
    st, took = wait(lambda s: in_flight(s) and (s.get("active") or {}).get("name") == SHIP, 120)
    verdict("orbit.launched", took is not None, (st.get("active") or {}))
    # The drive card on the pad: fitted, off; the gate row present.
    call("/nav", {"destination": stars()["near"]})
    ui(open="true", mode="Jump"); time.sleep(3)
    u = ui()
    panel = u.get("panel") or {}
    rows = {r.get("id"): r for r in panel.get("rows") or []}
    dcard = (panel.get("fly") or {}).get("drive") or {}
    log("orbit.padCard", {"drive": dcard, "rows": list(rows.keys())})
    verdict("orbit.cardOnPad", dcard.get("name") == "Blueshift warp engine" and dcard.get("engaged") is False, dcard)
    verdict("orbit.gateRowOff", (rows.get("WarpDriveOff") or {}).get("passed") is True, rows.get("WarpDriveOff"))
    shot("orbit-1-pad-card")
    ui(open="false")
    tp = call("/travel/probe/teleport", {"shape": "circular", "body": "Kerbin", "altitudeM": 700000})
    log("orbit.teleport", tp)
    st, took = wait(lambda s: in_flight(s) and (s.get("active") or {}).get("situation") == "ORBITING", 60)
    a = st.get("active") or {}
    verdict("orbit.inOrbit", took is not None and a.get("mainBody") == "Kerbin" and abs((a.get("altitude") or 0) - 7e5) < 2e4, a)
    ig, base = prepare_drive(30.0)
    log("orbit.ignite", {"ignite": ig, "baseC": base})
    st = f5()
    log("orbit.drive", {"drive": drive(st), "engines": st.get("engines")})
    verdict("orbit.engineReady", ig.get("ok") and base and base > 0.5 and not drive(st).get("engaged"), {"drive": drive(st), "base": base})
    ksp.save(ORBIT_SAVE)
    no_errors("orbit", m)


def engage(key, star, out, settle=3.0):
    """Throttle up toward `star` (already aimed). From a low Kerbin orbit with the star below the horizon, the drive's
    first move (by position, at 1x) takes the ship under Blueshift's warp altitude and it flames out ("Needs higher
    altitude"): start again from another point of the orbit. Returns the state after the throttle-up."""
    call("/fly5/throttle", {"value": 1})
    time.sleep(settle)
    st = f5()
    for mna in (180, 90, 270):
        if drive(st).get("engaged") or drive(st).get("problem") != "Needs higher altitude" or (st.get("active") or {}).get("mainBody") != "Kerbin":
            break
        call("/fly5/throttle", {"value": 0})
        tp = call("/travel/probe/teleport", {"shape": "circular", "body": "Kerbin", "altitudeM": 700000, "meanAnomalyDeg": mna})
        wait(lambda s: in_flight(s) and (s.get("active") or {}).get("situation") == "ORBITING", 60)
        log(key + ".restartedAt", {"meanAnomalyDeg": mna, "teleport": tp.get("message")})
        out["restartedAtMeanAnomalyDeg"] = mna
        prepare_drive(30.0)
        call("/fly5/aim", {"star": star, "snap": "true"})
        call("/fly5/throttle", {"value": 1})
        time.sleep(settle)
        st = f5()
    return st


def fly_to(key, star, ly, *, leg_timeout):
    """From where the ship is to `star`: point, throttle up, top warp; the guard's approach load and root move; then the
    drive to the SOI edge; then in. Returns measurements."""
    m = mark(key)
    out = {}
    # Blueshift re-reads its multiplier at each scene load: set it again for 30 c (R21).
    prepare_drive(30.0)
    call("/nav", {"destination": star})
    a = call("/fly5/aim", {"star": star, "snap": "true"})
    log(key + ".aim", a)
    st = f5()
    verdict(key + ".record", rec(st).get("star") == star, rec(st))
    aim = rec(st).get("aimErrorDeg")
    verdict(key + ".aimed", aim is not None and aim < 1, aim)   # an exact 0 is a pass
    # The card before the drive starts.
    ui(open="true", mode="Jump"); time.sleep(2.5)
    u = ui()
    dcard = ((u.get("panel") or {}).get("fly") or {}).get("drive") or {}
    log(key + ".cardBefore", dcard)
    out["cardBefore"] = dcard
    shot(key + "-1-card")
    ui(open="false")
    st = engage(key, star, out)
    log(key + ".engaged", {"drive": drive(st), "engines": st.get("engines"), "guard": st.get("guard")})
    verdict(key + ".engaged", drive(st).get("engaged") is True, drive(st))
    # Out of Kerbin's SOI and Kerbol's zone at 1x and modest warp (the drive is slow there), then top warp.
    t0 = time.time()
    warp(4)
    st, took = wait(lambda s: (s.get("active") or {}).get("mainBody") == "PGOrigin" or gstage(s) in ("LoadStar", "Overshoot"), 600, every=1.0)
    out["toGapS"] = took
    log(key + ".inGap", {"took": took, "active": st.get("active"), "drive": drive(st), "warp": st.get("warp"), "guard": st.get("guard")})
    warp(7)
    # The approach: the guard throttles, loads the star at the approach radius and moves the root by reload.
    st, took = wait(lambda s: (s.get("scene") == "FLIGHT" and rec(s).get("rootOn") is True) or rec(s).get("inSystem") is True,
                    leg_timeout, every=2.0)
    out["legRealS"] = round(time.time() - t0, 1)
    log(key + ".approach", {"took": took, "record": rec(st), "guard": st.get("guard"), "drive": drive(st)})
    verdict(key + ".starLoadedRootMoved", took is not None, {"record": rec(st), "guard": (st.get("guard") or {}).get("events")})
    # R18: Blueshift leaves warp by itself when the guard reaches 1x, short of the approach radius; the load follows at once.
    gap = drop_to_load_seconds((st.get("guard") or {}).get("events") or [])
    out["dropToLoadS"] = gap
    log(key + ".dropToLoad", gap)
    verdict(key + ".loadRightAfterDrop", gap is not None and gap < 10, gap)
    st, _ = wait(in_flight, 90)
    time.sleep(3)
    # The cruise was taken off at the stop: the ship moves at its own speed, not 30 c.
    st = f5()
    a0 = st.get("active") or {}
    out["afterLoad"] = {"distanceM": rec(st).get("distanceM"), "orbitSpeed": a0.get("orbitSpeed"), "drive": drive(st)}
    verdict(key + ".ownSpeedAfterLoad", (a0.get("orbitSpeed") or 9e99) < 1e6 and not drive(st).get("engaged"), out["afterLoad"])
    # The drive again: to the SOI edge.
    prepare_drive(30.0)
    call("/fly5/aim", {"star": star, "snap": "true"})
    call("/fly5/throttle", {"value": 1})
    time.sleep(2)
    warp(7)
    st, took = wait(lambda s: gstage(s) == "StopAtSoi" or (gstage(s) == "Idle" and (rec(s).get("distanceM") or 9e99) < 1.2 * SOI), 600, every=0.5)
    time.sleep(1.5)
    st = f5()
    d = rec(st).get("distanceM") or float("nan")
    out["stop"] = {"distanceM": d, "outsideM": d - SOI, "warp": st.get("warp"), "drive": drive(st), "events": (st.get("guard") or {}).get("events")}
    log(key + ".stop", out["stop"])
    verdict(key + ".stopAtSoiEdge", took is not None and SOI < d < SOI + 5e10, out["stop"])
    verdict(key + ".warpAt1", (st.get("warp") or {}).get("index") == 0, st.get("warp"))
    verdict(key + ".driveOff", drive(st).get("engaged") is False, drive(st))
    shot(key + "-2-soi-edge")
    # Engaged again: flies in at 1x (FlyingIn), arrives.
    call("/fly5/throttle", {"value": 1})
    st, took = wait(lambda s: rec(s).get("inSystem") is True or not s.get("record"), 300, every=0.5)
    st2 = f5()
    out["in"] = {"took": took, "active": st2.get("active"), "guard": st2.get("guard"), "record": st2.get("record")}
    log(key + ".in", out["in"])
    verdict(key + ".flewIn", took is not None and (st2.get("active") or {}).get("mainBody") not in (None, "PGOrigin"), out["in"])
    call("/fly5/throttle", {"value": 0})
    R[key + ".numbers"] = out
    s2.save_results()
    no_errors(key, m)
    return out


def near():
    st = stars()
    fly_to("near", st["near"], st["nearLy"], leg_timeout=600)


def savereload():
    m = mark("savereload")
    st = f5()
    if not in_flight(st):
        fly_ship(); wait(in_flight, 60)
    # Out of the system a little, then cruise under warp (course locked), save while locked.
    star = stars()["hop"] or stars()["far"]
    call("/nav", {"destination": star})
    call("/fly5/aim", {"star": star, "snap": "true"})
    prepare_drive(30.0)
    call("/fly5/throttle", {"value": 1})
    time.sleep(2)
    warp(5)
    # Out of the star's SOI (R26: in-system speed up to its edge), then locked at interstellar speed in the gap (R25).
    st, took = wait(lambda s: drive(s).get("locked") is True and (s.get("active") or {}).get("mainBody") == "PGOrigin" and
                    (drive(s).get("speedC") or 0) > 20, 180, every=0.5)
    time.sleep(3)
    st = f5()
    before = {"drive": drive(st), "active": st.get("active"), "ut": st.get("ut")}
    log("savereload.before", before)
    verdict("savereload.locked", took is not None and drive(st).get("locked") is True, drive(st))
    ksp.save("fly5-locked")
    raw = open(os.path.join(ksp.root, "saves", SAVE, "fly5-locked.sfs")).read()
    own = saved_own(raw)
    verdict("savereload.cruiseSaved", "WARP_CRUISES" in raw and own is not None, {"own": own})
    own_mps = own["mps"] if own else float("nan")
    warp(0)
    # 1. Straight back into flight (stock's F9): the cruise taken off at flight start.
    n0 = f5().get("cruisesRestored") or 0
    q = call("/fly5/quickload", {"file": "fly5-locked"})
    log("savereload.quickload", q)
    st, took = wait(lambda s: (s.get("cruisesRestored") or 0) > n0 and in_flight(s), 120, every=0.5)
    call("/fly5/throttle", {"value": 0})
    time.sleep(2)
    st = f5()
    a = st.get("active") or {}
    flight = {"took": took, "drive": drive(st), "active": a, "lastRestore": st.get("lastRestore"), "offMps": st.get("lastRestoreOffMps"),
              "pending": st.get("cruisesPending"), "savedOwnMps": own_mps}
    log("savereload.flight", flight)
    verdict("savereload.flight.shipKept", took is not None and a.get("name") == SHIP, a)
    verdict("savereload.flight.ownVelocity", abs((a.get("orbitSpeed") or 9e99) - own_mps) < 1.0 and "own velocity" in str(st.get("lastRestore")),
            {"orbitSpeed": a.get("orbitSpeed"), "savedOwn": own_mps, "lastRestore": st.get("lastRestore")})
    verdict("savereload.flight.unlocked", drive(st).get("locked") is False, drive(st))
    shot("savereload-1-flight")
    # 2. Into the Tracking Station (R20): the ship not loaded, the cruise taken off there.
    n1 = st.get("cruisesRestored") or 0
    s2.scene("SPACECENTER", save=False); time.sleep(3)
    ksp.load_save(SAVE, scene="TRACKSTATION", file="fly5-locked"); time.sleep(8)
    guard()
    st = f5()
    rows = [v for v in s2.state().get("vessels", []) if v.get("name") == SHIP]
    ts = {"restored": st.get("cruisesRestored"), "pending": st.get("cruisesPending"), "lastRestore": st.get("lastRestore"), "row": rows[:1]}
    log("savereload.ts", ts)
    sma = (rows[0].get("sma") if rows else None) or 0
    verdict("savereload.ts.cruiseTakenOff", (st.get("cruisesRestored") or 0) > n1 and st.get("cruisesPending") == 0 and abs(sma) > 1, ts)
    fly_ship()
    st, _ = wait(in_flight, 90)
    call("/fly5/throttle", {"value": 0})
    time.sleep(3)
    st = f5()
    a = st.get("active") or {}
    after = {"drive": drive(st), "active": a, "restored": st.get("cruisesRestored"), "pending": st.get("cruisesPending")}
    log("savereload.after", after)
    verdict("savereload.shipKept", a.get("name") == SHIP, a)
    # Not exact (R25): the Tracking Station's frame (root at home) differs from the flight frame by about 2 m/s for this
    # ship; the mod's carry keeps that for ships it carries (a round trip without a cruise holds 5e-8 m/s), but the own
    # velocity saved in flight is given back in the Tracking Station's frame without it (2.1 m/s of 7.66 km/s, runs 4, 5).
    verdict("savereload.ownVelocityAfterTs", abs((a.get("orbitSpeed") or 9e99) - own_mps) < max(1.0, 1e-3 * own_mps),
            {"orbitSpeed": a.get("orbitSpeed"), "savedOwn": own_mps})
    # R25: the own velocity is saved relative to the nearest star too, so the Tracking Station's give-back survives the carry:
    # about 1e-3 m/s (5a: 2.1 m/s).
    err = abs((a.get("orbitSpeed") or 9e99) - own_mps)
    log("savereload.tsRoundTripErrorMps", err)
    verdict("savereload.tsRoundTrip", err < 1e-2 and "relative to" in str(ts.get("lastRestore")),
            {"errorMps": err, "orbitSpeed": a.get("orbitSpeed"), "savedOwn": own_mps, "tsRestore": ts.get("lastRestore"), "inGapAtSave": before["active"].get("mainBody")})
    R["savereload.numbers"] = {"before": before, "flight": flight, "ts": ts, "after": after}
    s2.save_results()
    no_errors("savereload", m)


def saved_own(raw):
    """The own velocity saved with the cruise (WARP_CRUISES/CRUISE own = x,y,z; body)."""
    i = raw.find("WARP_CRUISES")
    if i < 0:
        return None
    block = raw[i:i + 2000]
    own = body = None
    for line in block.splitlines():
        t = line.strip()
        if t.startswith("own = "):
            own = [float(x) for x in t[6:].split(",")]
        elif t.startswith("body = "):
            body = t[7:]
    if not own:
        return None
    return {"own": own, "body": body, "mps": sum(x * x for x in own) ** 0.5}


def starhop():
    st = stars()
    if not st.get("hop"):
        verdict("starhop.haveStar", False, st)
        return
    fly_to("starhop", st["hop"], None, leg_timeout=900)


def back_to_orbit(key):
    """The orbit case's save again (through the Space Center): the craft in a 700 km Kerbin orbit, the root at home."""
    m = mark(key)
    if ksp.state().get("gameLoaded"):   # from the main menu (a run of the later cases alone) the save loads directly
        s2.scene("SPACECENTER", save=False); time.sleep(3)
    ksp.load_save(SAVE, scene="SPACECENTER", file=ORBIT_SAVE); time.sleep(6)
    guard()
    fly_ship()
    wait(in_flight, 90)
    no_errors(key, m)


def far():
    back_to_orbit("far-reload")
    st = stars()
    fly_to("far", st["far"], st["farLy"], leg_timeout=2400)


def jump():
    # From the home system: a ship in the gap (where the far leg's throttle-up left it) cannot Jump at all ("The vessel's
    # orbit cannot be read": the trip check needs an orbit about a star), which is step 4's, not the drive's.
    back_to_orbit("jump-reload")
    m = mark("jump")
    dest = stars()["near"]
    call("/nav", {"destination": dest})
    # Pointed at the star: at 1x the drive moves the ship by position while the gate is read.
    call("/fly5/aim", {"star": dest, "snap": "true"})
    prepare_drive(30.0)
    st = engage("jump", dest, {}, settle=2.0)
    verdict("jump.engaged", drive(st).get("engaged") is True, drive(st))
    ui(open="true", mode="Jump"); time.sleep(3)
    u = ui()
    panel = u.get("panel") or {}
    rows = {r.get("id"): r for r in panel.get("rows") or []}
    row = rows.get("WarpDriveOff") or {}
    caps = [b.get("caption") for b in u.get("buttons") or []]
    log("jump.refused", {"row": row, "review": panel.get("review"), "reviewEnabled": panel.get("reviewEnabled"), "buttons": caps})
    verdict("jump.rowBlocks", row.get("passed") is False and row.get("fix") == "Disengage", row)
    verdict("jump.refused", panel.get("reviewEnabled") is False, panel.get("review"))
    shot("jump-1-refused")
    r = ui(click="Disengage")
    time.sleep(2.5)
    u = ui()
    panel = u.get("panel") or {}
    rows = {r.get("id"): r for r in panel.get("rows") or []}
    st = f5()
    log("jump.afterDisengage", {"row": rows.get("WarpDriveOff"), "review": panel.get("review"), "reviewEnabled": panel.get("reviewEnabled"),
                                "drive": drive(st), "reasons": panel.get("reasons")})
    verdict("jump.disengaged", drive(st).get("engaged") is False, drive(st))
    verdict("jump.rowPasses", (rows.get("WarpDriveOff") or {}).get("passed") is True, rows.get("WarpDriveOff"))
    verdict("jump.allowed", panel.get("reviewEnabled") is True, {"review": panel.get("review"), "reasons": panel.get("reasons")})
    shot("jump-2-allowed")
    ui(open="false")
    no_errors("jump", m)


# ------------------------------------------------------------------ step 5 fixes (2026-12-10)

def fx():
    return call("/fly5fix")


def course(st):
    return st.get("course") or {}


def place(st):
    return st.get("place") or {}


def turn(star, clear=True):
    return call("/fly5fix/turn", {"star": star, "clear": "true" if clear else "false"})


def engage_no_target(key, star, out, settle=3.0):
    """engage() without "Point at target": the restart after a flame-out turns the ship again with no record."""
    call("/fly5/throttle", {"value": 1})
    time.sleep(settle)
    st = f5()
    for mna in (180, 90, 270):
        if drive(st).get("engaged") or drive(st).get("problem") != "Needs higher altitude" or (st.get("active") or {}).get("mainBody") != "Kerbin":
            break
        call("/fly5/throttle", {"value": 0})
        tp = call("/travel/probe/teleport", {"shape": "circular", "body": "Kerbin", "altitudeM": 700000, "meanAnomalyDeg": mna})
        wait(lambda s: in_flight(s) and (s.get("active") or {}).get("situation") == "ORBITING", 60)
        log(key + ".restartedAt", {"meanAnomalyDeg": mna, "teleport": tp.get("message")})
        out["restartedAtMeanAnomalyDeg"] = mna
        prepare_drive(30.0)
        turn(star)
        call("/fly5/throttle", {"value": 1})
        time.sleep(settle)
        st = f5()
    return st


def nt_star():
    st = stars()
    if st.get("nt"):
        return st["nt"], st.get("ntLy")
    # A star of its own (not near or hop, whose systems the earlier legs loaded): the closest other one within 8 ly.
    near = call("/fly5/find", {"minLy": 2.5, "maxLy": 8, "max": 10})
    ns = [x for x in near.get("stars") or [] if x.get("id") not in (st.get("near"), st.get("hop"))]
    log("notarget.find", ns[:3])
    pick = ns[0] if ns else None
    if pick:
        st["nt"], st["ntLy"] = pick["id"], pick["ly"]
        R["setup.stars"] = st
        s2.save_results()
        return pick["id"], pick["ly"]
    return None, None


def notarget():
    """R19: no target, no flight record, the drive pointed at an unloaded star: the guard finds it on the course."""
    back_to_orbit("notarget-reload")
    m = mark("notarget")
    out = {}
    star, ly = nt_star()
    if not star:
        verdict("notarget.haveStar", False, stars())
        return
    call("/fly4/reset", {})
    prepare_drive(30.0)
    t = turn(star)
    log("notarget.turn", t)
    st, fs = f5(), fx()
    out["start"] = {"record": fs.get("record"), "target": fs.get("target"), "loaded": (course(fs) or {}).get("loaded"), "ly": ly,
                    "aimErrorDeg": t.get("aimErrorDeg")}
    verdict("notarget.noRecordNoTarget", not st.get("record") and not fs.get("record") and not fs.get("target") and (t.get("aimErrorDeg") or 9) < 1,
            out["start"])
    st = engage_no_target("notarget", star, out)
    verdict("notarget.engaged", drive(st).get("engaged") is True, drive(st))
    t0 = time.time()
    warp(4)
    st, took = wait(lambda s: (s.get("active") or {}).get("mainBody") == "PGOrigin", 600, every=1.0)
    out["toGapS"] = took
    # A player's own aim: turned once more on rails (no SAS drift while packed); the course must cross the 4e12 m SOI
    # from a few light years away, about 0.006 degrees.
    t = turn(star, clear=False)
    out["returnInGap"] = {k: t.get(k) for k in ("aimErrorDeg", "distanceM")}
    time.sleep(1.5)
    out["turnedBefore"] = fx().get("turned")
    log("notarget.inGap", out)
    warp(7)
    # The course watch finds the star (unloaded: by the star query), then the guard takes it as the target.
    fs, took = wait(lambda s: course(s).get("held") == star, 120, every=0.5, fn=fx)
    out["found"] = {"took": took, "course": course(fs), "turned": fs.get("turned"),
                    "place": {k: place(fs).get(k) for k in ("mainBody", "warpRate", "orbitSpeed")}}
    log("notarget.found", out["found"])
    verdict("notarget.courseFound", took is not None and course(fs).get("loaded") is False, out["found"])
    # The approach: lowered warp, loaded at the approach radius, the root moved there by reload.
    st, took = wait(lambda s: s.get("scene") == "FLIGHT" and s.get("anchorStar") == star, 900, every=2.0, fn=f4)
    out["legRealS"] = round(time.time() - t0, 1)
    st, _ = wait(in_flight, 90)
    time.sleep(3)
    fs, st = fx(), f5()
    g4 = f4()
    out["approach"] = {"took": took, "anchorStar": g4.get("anchorStar"), "guardEvents": fs.get("guardEvents"), "messages": fs.get("guardMessages"),
                       "course": course(fs), "ownSpeed": (st.get("active") or {}).get("orbitSpeed"), "drive": drive(st)}
    log("notarget.approach", out["approach"])
    verdict("notarget.loadedAndRootMoved", took is not None, out["approach"])
    verdict("notarget.ownSpeedAfterLoad", ((st.get("active") or {}).get("orbitSpeed") or 9e99) < 1e6 and not drive(st).get("engaged"), out["approach"])
    gap = drop_to_load_seconds(fs.get("guardEvents") or [])
    out["dropToLoadS"] = gap
    verdict("notarget.loadRightAfterDrop", gap is not None and gap < 10, gap)
    msgs = " | ".join(fs.get("guardMessages") or [])
    verdict("notarget.loadLine", "your course crosses" in msgs and "Loading" in msgs, msgs)
    # The drive again, still no target: stopped at the SOI edge, with the line that says why.
    prepare_drive(30.0)
    turn(star)
    call("/fly5/throttle", {"value": 1})
    time.sleep(2)
    warp(7)
    fs, took = wait(lambda s: s.get("guardStage") == "StopAtSoi" or ((course(s).get("distanceM") or 9e99) < 1.2 * SOI and not drive(f5()).get("engaged")),
                    600, every=0.5, fn=fx)
    time.sleep(1.5)
    fs, st = fx(), f5()
    d = course(fs).get("distanceM") or float("nan")
    msgs = fs.get("guardMessages") or []
    out["stop"] = {"distanceM": d, "outsideM": d - SOI, "warp": st.get("warp"), "drive": drive(st), "held": course(fs).get("held"),
                   "messages": msgs[-3:], "events": (fs.get("guardEvents") or [])[-6:]}
    log("notarget.stop", out["stop"])
    verdict("notarget.stopAtSoiEdge", took is not None and SOI < d < SOI + 5e10, out["stop"])
    verdict("notarget.warpAt1", (st.get("warp") or {}).get("index") == 0, st.get("warp"))
    verdict("notarget.driveOff", drive(st).get("engaged") is False, drive(st))
    verdict("notarget.stopLine", any(("Warp drive stopped at the edge of" in x and "your course" in x) for x in msgs), msgs)
    verdict("notarget.noRecordStill", not fs.get("record") and not fs.get("target"), {"record": fs.get("record"), "target": fs.get("target")})
    shot("notarget-1-soi-edge")
    # Engaged again: flies in at 1x, the star let go on arrival.
    call("/fly5/throttle", {"value": 1})
    fs, took = wait(lambda s: place(s).get("mainBody") not in (None, "PGOrigin"), 300, every=0.5, fn=fx)
    call("/fly5/throttle", {"value": 0})
    time.sleep(2)
    fs = fx()
    out["in"] = {"took": took, "place": {k: place(fs).get(k) for k in ("mainBody", "fromMainBodyM", "zoneM", "where")}, "held": course(fs).get("held"),
                 "events": course(fs).get("events")[-3:] if course(fs).get("events") else None}
    log("notarget.in", out["in"])
    verdict("notarget.flewIn", took is not None and not course(fs).get("held"), out["in"])
    R["notarget.numbers"] = out
    s2.save_results()
    no_errors("notarget", m)


def insystem():
    """R26: just inside a generated star's SOI, the drive runs at in-system speed and the ship stays in the system."""
    m = mark("insystem")
    out = {}
    fs = fx()
    pl = place(fs)
    star_body = pl.get("mainBody")
    shown = (pl.get("shownStars") or {}).get(star_body) or {}
    out["zone"] = {"mainBody": star_body, "zoneM": pl.get("zoneM"), "soi": pl.get("mainBodySoi"), "fromStarM": pl.get("fromMainBodyM"), "shown": shown}
    log("insystem.zone", out["zone"])
    verdict("insystem.zoneIsSoi", star_body not in (None, "PGOrigin") and pl.get("zoneM") is not None and abs(pl["zoneM"] - (pl.get("mainBodySoi") or 0)) < 1,
            out["zone"])
    star = shown.get("id")
    if not star:
        verdict("insystem.inGeneratedSystem", False, "runs right after notarget's fly-in: " + str(star_body))
        return
    prepare_drive(30.0)
    if star:
        turn(star)
    call("/fly5/throttle", {"value": 1})
    time.sleep(3)
    samples = []
    t0 = time.time()
    while time.time() - t0 < 10:
        f = fx()
        samples.append({k: place(f).get(k) for k in ("mainBody", "fromMainBodyM", "where", "warpSpeedC")})
        time.sleep(1)
    out["at1x"] = samples
    log("insystem.at1x", samples)
    speeds = [x.get("warpSpeedC") or 0 for x in samples]
    verdict("insystem.inSystemSpeed", all(x.get("where") == "Interplanetary" for x in samples) and max(speeds) < 5 and max(speeds) > 0.5,
            {"where": [x.get("where") for x in samples], "speedC": speeds})
    verdict("insystem.staysInSystem", all(x.get("mainBody") == star_body for x in samples), [x.get("mainBody") for x in samples])
    in_c = max(speeds) if speeds else float("nan")
    out["inSystemSpeedC"] = in_c
    # Inward and outward at 1000x (index 5): at top warp the drive's in-system steps are about 1e12 m a frame, too coarse
    # to measure; the other rates are worked out from the measured speed. Game seconds from the UT, real from the clock.
    soi = pl.get("mainBodySoi") or SOI

    def leg(name, until, timeout=180):
        f0 = place(fx())
        warp(5)
        t = time.time()
        rates, done, f = set(), None, f0
        while time.time() - t < timeout:
            f = place(fx())
            rates.add(f.get("warpRate"))
            if until(f):
                done = round(time.time() - t, 2)
                break
            time.sleep(0.25)
        warp(0)
        call("/fly5/throttle", {"value": 0})
        time.sleep(3)
        r = {"fromM": f0.get("fromMainBodyM"), "toM": f.get("fromMainBodyM"), "realS": done, "gameS": (f.get("ut") or 0) - (f0.get("ut") or 0),
             "rates": sorted(x for x in rates if x), "where": f.get("where"), "speedC": f.get("warpSpeedC"), "mainBody": f.get("mainBody")}
        if r["gameS"] > 0 and r["fromM"] and r["toM"] is not None and f.get("mainBody") == star_body:
            r["meanSpeedC"] = abs(r["fromM"] - r["toM"]) / r["gameS"] / C
        log("insystem." + name, r)
        return r

    out["inward"] = leg("inward", lambda f: (f.get("fromMainBodyM") or 9e99) < 0.25 * soi or f.get("mainBody") != star_body)
    verdict("insystem.inwardCrossed", out["inward"]["realS"] is not None and out["inward"]["mainBody"] == star_body and
            (out["inward"]["toM"] or 9e99) < 0.3 * soi, out["inward"])
    # Outward: turned to the far star (out of the system), until the ship is in the gap.
    far = stars().get("far")
    if far:
        turn(far)
    prepare_drive(30.0)
    call("/fly5/throttle", {"value": 1})
    time.sleep(2)
    out["outward"] = leg("outward", lambda f: f.get("inGap") is True)
    verdict("insystem.outwardLeft", out["outward"]["realS"] is not None, out["outward"])
    if in_c and in_c > 0:
        out["edgeToStarGameS"] = soi / (in_c * C)
        out["edgeToStarRealS"] = {str(r): soi / (in_c * C) / r for r in (1, 1000, 10000, 100000)}
        out["acrossGameS"] = 2 * soi / (in_c * C)
    R["insystem.numbers"] = out
    s2.save_results()
    no_errors("insystem", m)


def anomalies():
    """R24: Blueshift's anomalies never about a parked pool slot; no NaN-orbit warnings over several scene loads; an
    anomaly spawned by Blueshift's own spawner about a live generated body works (finite orbit, kept across scene loads)."""
    m = mark("anomalies")
    out = {"loads": []}
    # Blueshift's own expiry first (entries past their lifetime, e.g. 5a's spawns about parked slots, leave its list), then
    # one spawn by its own check with hosts limited to live generated bodies (a dev switch on the mod's postfix).
    e = call("/fly5fix/anomalies", {"expire": "true"})
    out["expired"] = e.get("expired")
    live = None
    for attempt in range(6):
        g = call("/fly5fix/anomalies", {"spawn": "true", "generatedOnly": "true"})
        rows = g.get("anomalies") or []
        live = next((r for r in rows if r.get("hostLiveGenerated") and r.get("vessel")), None)
        if live:
            break
        time.sleep(1)
    out["liveSpawn"] = {"attempts": attempt + 1, "anomaly": live, "counters": g.get("counters")}
    log("anomalies.liveSpawn", out["liveSpawn"])
    verdict("anomalies.liveSpawned", live is not None and live.get("finite") is True, out["liveSpawn"])
    nan_total = 0
    for i, where in enumerate(["SPACECENTER", "TRACKSTATION", "FLIGHT", "SPACECENTER", "TRACKSTATION", "FLIGHT"]):
        mi = mark("anomalies-%d" % i)
        if where == "FLIGHT":
            fly_ship()
            wait(in_flight, 90)
        else:
            s2.scene(where, save=True)
        time.sleep(8)
        guard()
        a = call("/fly5fix/anomalies", {"sample": 300, "spawn": "true"})
        time.sleep(3)
        a2 = call("/fly5fix/anomalies", {})
        errs = s2.errors_since(mi)
        nan = [x for x in errs if "NaN" in x]
        nan_total += len(nan)
        smp = a.get("sample") or {}
        rows = a2.get("anomalies") or []
        # A parked slot as host: non-travel and not the root (an anomaly that escaped Kerbol, e.g. a "homeworld" one on a
        # hyperbolic orbit after years of game time, flies on in the gap like any vessel; its orbit is finite).
        parked = [r.get("vesselName") for r in rows if r.get("vessel") and r.get("hostNonTravel") and r.get("mainBody") != "PGOrigin"]
        entry = {"scene": where, "sample": {k: smp.get(k) for k in ("draws", "nonTravelHosts", "noOrbit", "notFinite", "refusedFirstPicks", "skipped", "bodies")},
                 "hosts": smp.get("hosts"), "spawned": a.get("spawned"), "anomalies": rows, "unk": a2.get("unkVessels"), "nan": nan, "parkedHosts": parked}
        out["loads"].append(entry)
        log("anomalies.load%d" % i, {"scene": where, "sample": entry["sample"], "spawned": a.get("spawned"), "n": len(rows), "nan": nan,
                                      "hosts": [(r.get("vesselName"), r.get("fixedBody"), r.get("mainBody"), r.get("vessel"), r.get("finite")) for r in rows]})
        verdict("anomalies.load%d.noParkedHost" % i, smp.get("nonTravelHosts") == 0 and smp.get("notFinite") == 0 and not parked,
                {"sample": entry["sample"], "parkedHosts": parked})
        if live:
            kept = next((r for r in rows if r.get("vesselId") == live.get("vesselId")), None)
            verdict("anomalies.load%d.liveKept" % i, kept is not None and kept.get("vessel") and kept.get("finite") and
                    kept.get("mainBody") == live.get("mainBody") and abs((kept.get("sma") or 0) - (live.get("sma") or 0)) < 1e-6 * abs(live.get("sma") or 1),
                    {"was": {k: live.get(k) for k in ("vesselName", "mainBody", "sma")}, "now": kept and {k: kept.get(k) for k in ("vesselName", "mainBody", "sma", "finite")}})
    verdict("anomalies.noNanWarnings", nan_total == 0, nan_total)
    verdict("anomalies.patchRefusedParkedPicks", any(((x["sample"] or {}).get("refusedFirstPicks") or 0) > 0 for x in out["loads"]),
            [(x["sample"] or {}).get("refusedFirstPicks") for x in out["loads"]])
    a = call("/fly5fix/anomalies", {})
    rows = a.get("anomalies") or []
    with_vessel = [r for r in rows if r.get("vessel")]
    out["final"] = rows
    verdict("anomalies.allFinite", all(r.get("finite") for r in with_vessel) and len(with_vessel) > 0,
            [(r.get("vesselName"), r.get("mainBody"), r.get("finite")) for r in rows])
    R["anomalies.numbers"] = {"nanTotal": nan_total, "expired": out["expired"], "liveSpawn": out["liveSpawn"],
                              "loads": [{"scene": x["scene"], "sample": x["sample"], "hosts": x["hosts"], "spawned": x["spawned"], "n": len(x["anomalies"])} for x in out["loads"]],
                              "final": [(r.get("vesselName"), r.get("spawnMode"), r.get("fixedBody"), r.get("mainBody"), r.get("finite")) for r in rows]}
    s2.save_results()
    no_errors("anomalies", m)

ALL = ["setup", "detect", "orbit", "near", "savereload", "starhop", "far", "jump", "notarget", "insystem", "anomalies"]
FUNCS = {n: globals()[n] for n in ALL}

if __name__ == "__main__":
    for c in CASES or ALL:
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
