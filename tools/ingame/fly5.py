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
                        "hop": ns[1]["id"] if len(ns) > 1 else None}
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
    st, took = wait(lambda s: drive(s).get("locked") is True, 60, every=0.5)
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


ALL = ["setup", "detect", "orbit", "near", "savereload", "starhop", "far", "jump"]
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
