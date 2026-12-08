"""P4 step 3 in game: cruise and the time skip (docs/p4-plan.md step 3), through the dev routes of
src/ProceduralGalaxies/Dev/TravelRoutes.cs (/travel/plan and /travel/start with mode cruise, /travel/settings,
/travel/warp-exit) and Dev/TravelProbe.cs (teleport shape escape, alarms with vessel).

Save: pgtravel only, set up by `p4step2.py setup` (the traveller P4T2-trav, the home probe, L's three vessels). Uses
p4step2.py's helpers and its full trip check (same vessel, REF and PG_BODY, orbit equal to the plan, the skip, parked and
restored counts, home vessels untouched, the TRAVELLER record, revert blocked, no exceptions or PQS restarts).

Writes p4step3.json and shots/ to PG_TEST_OUT (default tools/ingame/out/p4step3). Each check prints PASS or FAIL.

Usage: python3 p4step3.py <case> [<case> ...] [--switch-save]
  cruise    from Kerbin orbit a cruise is refused (the orbit never leaves Kerbol); on an escape orbit from Kerbol (set by
            the teleport route) it plans the coast out to the exit radius plus distance / cruise speed; a cruise to L with
            the full trip check, the traveller's own alarm deleted and another alarm in the skip fired; then from an escape
            orbit about L's star a cruise home, and a cruise from home to G (a re-skin). UT advanced by each plan
  limits    a cruise past the trip limit and one past the game's time limit are refused with their reasons (limits set low
            by /travel/settings, then reset)
  exitrule  with the escape-orbit rule off (O9's other way) a cruise from inside the exit radius is refused; "warp to the
            exit radius" starts stock's warp (stopped again); with the exit radius below the vessel it may start
"""
import math, os, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
os.environ.setdefault("PG_TEST_OUT", os.path.join(HERE, "out", "p4step3"))
sys.path.insert(0, HERE)
import p4step2 as s2   # noqa: E402  (helpers; its cases run under __main__ only)

OUT = os.environ["PG_TEST_OUT"]
os.makedirs(OUT + "/shots", exist_ok=True)
s2.OUT = OUT
s2.JSON = os.path.join(OUT, "p4step3.json")
s2.R = {}
R = s2.R
log, verdict, record, call, tp, travel, active = s2.log, s2.verdict, s2.record, s2.call, s2.tp, s2.travel, s2.active
ksp = s2.ksp

LY_M = 9.4607304725808e15       # Core Units.LightYear
C_MPS = 299_792_458.0
ESCAPE = {"shape": "escape", "radiusM": 2e10, "periapsisM": 1.5e10, "vInfMps": 8000, "inclinationDeg": 30, "watchS": 5}
# Since P4 step 5 the default trip limit is 1e10 s (O8, about 1 090 KSP years) and L is 3 208 years away at 0.15 c: the cruise
# cases raise the limit to the old 1e11 s. limits checks the default refusal first.
LONG_TRIPS = 1e11
CASES = [a for a in sys.argv[1:] if not a.startswith("--")]


def escape(**extra):
    """The active vessel on an escape hyperbola from its star, outbound (teleport shape escape), off rails."""
    body = dict(ESCAPE)
    body.update(extra)
    r = tp("teleport", body)
    s2.wait_unpacked(30)
    time.sleep(1)
    return r


def check_of(star, travel_mode="cruise"):
    """The gate and plan for a trip to `star` now (POST /travel/plan with the mode)."""
    return (s2.plan(star, how=travel_mode.capitalize()).get("check") or {})


def settings(**values):
    body = {k: (str(v).lower() if isinstance(v, bool) else v) for k, v in values.items()}
    return call("/travel/settings", body).get("settings") or {}


def alarms():
    return tp("world").get("alarms") or []


def plan_math(key, chk, settings_now):
    """The cruise plan's own arithmetic: interstellar time = distance / cruise speed, coast = the exit status's time."""
    p = chk.get("plan") or {}
    ex = chk.get("exit") or {}
    ly, inter, coast, dur = p.get("distanceLy"), p.get("interstellarDurationS"), p.get("exitCoastS"), p.get("durationS")
    speed = settings_now.get("cruiseSpeedMps") or 0.15 * C_MPS
    want_inter = ly * LY_M / speed if ly else None
    ok = (inter is not None and want_inter is not None and abs(inter - want_inter) <= 1e-9 * want_inter and coast is not None and coast > 0
          and dur is not None and abs(dur - (coast + inter)) <= 1e-6 * dur and ex.get("timeToExitS") is not None
          and abs(coast - ex["timeToExitS"]) <= max(5.0, 1e-6 * coast))
    verdict(key + ".planMath", ok, "%.3f ly: interstellar %s s (want %s), coast %s s (exit status %s s), total %s s = %.1f KSP years" % (
        ly or 0, inter, want_inter, coast, ex.get("timeToExitS"), dur, (dur or 0) / (426 * 21600)))


# ------------------------------------------------------------------ cases

def cruise():
    s2.start_position()                      # the traveller on a 150 km Kerbin orbit, L loaded
    s2.pin_group0()
    settings(reset=True, maxTripDurationS=LONG_TRIPS)
    try:
        # 1. Bound to Kerbol (Kerbin orbit): a cruise is refused with a reason, a jump is not.
        chk = check_of(s2.L)
        log("cruise.bound", {k: chk.get(k) for k in ("canStart", "reasons", "exit", "rows")})
        verdict("cruise.boundRefused", not chk.get("canStart") and (chk.get("exit") or {}).get("state") == "WillNotExit" and chk.get("reasons"),
                "%s; exit %s" % ("; ".join(chk.get("reasons") or []), (chk.get("exit") or {}).get("state")))
        verdict("cruise.boundJumpAllowed", check_of(s2.L, "jump").get("canStart"), "a jump from the same orbit")

        # 2. On an escape orbit from Kerbol: the cruise's plan.
        esc = escape()
        log("cruise.escape", esc.get("escape"))
        chk = check_of(s2.L)
        st = travel()
        log("cruise.homeToL.planned", {k: chk.get(k) for k in ("canStart", "reasons", "exit", "plan", "distanceLy")})
        verdict("cruise.escapeAllowed", chk.get("canStart") and (chk.get("exit") or {}).get("isEscaping"),
                "; ".join(chk.get("reasons") or []) or "exit %s" % (chk.get("exit") or {}).get("state"))
        plan_math("cruise.homeToL", chk, st.get("settings") or {})

        # 3. Alarms: one of the traveller's own and one of no vessel, both inside the skip.
        a = tp("alarms", {"offsets": "1000000", "clear": True, "vessel": True})
        b = tp("alarms", {"offsets": "2000000", "clear": False})
        mine = [x.get("title") for x in a.get("added") or []]
        other = [x.get("title") for x in b.get("added") or []]
        log("cruise.alarmsBefore", {"mine": a.get("added"), "other": b.get("added")})

        t = s2.check_trip("cruise.homeToL", s2.L, "Insert", "scene", how="Cruise")
        last = (t or {}).get("last") or {}
        after = alarms()
        titles = {x.get("title"): x for x in after}
        verdict("cruise.homeToL.ownAlarmDeleted", mine and all(m in (last.get("alarmsDeleted") or []) and m not in titles for m in mine),
                "deleted %s; still there: %s" % (last.get("alarmsDeleted"), [m for m in mine if m in titles]))
        o = titles.get(other[0]) if other else None
        # P0.2: an alarm inside the skip fires on the next tick (left to stock: triggered, or gone once actioned).
        verdict("cruise.homeToL.otherAlarmFired", other and (o is None or o.get("triggered") or (o.get("timeToAlarm") or 0) <= 0),
                "other alarm after the skip: %s" % ({k: o.get(k) for k in ("triggered", "actioned", "timeToAlarm")} if o else "removed by stock"))

        # 4. Back home: an escape orbit about L's star, then a cruise to Kerbol.
        escape()
        chk = check_of("kerbol")
        log("cruise.LToHome.planned", {k: chk.get(k) for k in ("canStart", "reasons", "exit", "plan")})
        plan_math("cruise.LToHome", chk, travel().get("settings") or {})
        s2.check_trip("cruise.LToHome", "kerbol", "Insert", "scene", how="Cruise")

        # 5. A re-skin cruise: home to G (in scene, L's vessels parked).
        escape()
        chk = check_of(s2.G)
        log("cruise.homeToG.planned", {k: chk.get(k) for k in ("canStart", "reasons", "exit", "plan", "kind")})
        plan_math("cruise.homeToG", chk, travel().get("settings") or {})
        s2.check_trip("cruise.homeToG", s2.G, "ReskinInsert", "scene", how="Cruise")
    finally:
        s2.unpin()
        settings(reset=True)
        tp("alarms", {"offsets": "", "clear": True})
    s2.kerbin_orbit()
    s2.to_ts(save=True)


def limits():
    s2.start_position()
    settings(reset=True)
    try:
        escape()
        # The default trip limit (O8, 1e10 s) refuses L, 3 208 years away.
        chk = check_of(s2.L)
        why = "; ".join(chk.get("reasons") or [])
        verdict("limits.defaultRefusesL", not chk.get("canStart") and "the limit is" in why, why)
        settings(maxTripDurationS=LONG_TRIPS)
        chk = check_of(s2.L)
        dur = (chk.get("plan") or {}).get("durationS") or 0
        verdict("limits.baseline", chk.get("canStart"), "cruise %.3g s with the trip limit at %g s" % (dur, LONG_TRIPS))
        settings(maxTripDurationS=dur / 2)
        chk = check_of(s2.L)
        why = "; ".join(chk.get("reasons") or [])
        verdict("limits.tripLimit", not chk.get("canStart") and "the limit is" in why, why)
        settings(reset=True, maxTripDurationS=LONG_TRIPS, maxUniversalTimeS=(travel().get("ut") or 0) + dur / 2)
        chk = check_of(s2.L)
        why = "; ".join(chk.get("reasons") or [])
        verdict("limits.timeLimit", not chk.get("canStart") and "time limit" in why, why)
    finally:
        settings(reset=True)
    s2.kerbin_orbit()
    s2.to_ts(save=True)


def exitrule():
    s2.start_position()
    settings(reset=True)
    try:
        escape()
        settings(cruiseFromEscapeOrbit=False, maxTripDurationS=LONG_TRIPS)
        chk = check_of(s2.L)
        log("exitrule.inside", {k: chk.get(k) for k in ("canStart", "reasons", "exit", "rows")})
        verdict("exitrule.insideRefused", not chk.get("canStart") and (chk.get("exit") or {}).get("state") == "WillExit",
                "%s; exit %s" % ("; ".join(chk.get("reasons") or []), (chk.get("exit") or {}).get("state")))
        ut0 = travel().get("ut")
        w = call("/travel/warp-exit", {})
        time.sleep(3)
        ut1 = travel().get("ut")
        ksp.warp(stop=True)
        time.sleep(2)
        s2.wait_unpacked(30)
        verdict("exitrule.warpToExit", w.get("ok") and ut1 is not None and ut0 is not None and ut1 - ut0 > 100,
                "%s; UT %s -> %s in 3 s" % (w.get("reason") or w.get("message"), ut0, ut1))
        # The exit radius moved inside the vessel's distance: it has left the system, so the cruise may start.
        settings(exitRadiusM=1.5e10, maxTripDurationS=LONG_TRIPS)
        chk = check_of(s2.L)
        verdict("exitrule.beyondAllowed", chk.get("canStart") and (chk.get("exit") or {}).get("state") == "Exited",
                "%s; exit %s" % ("; ".join(chk.get("reasons") or []), (chk.get("exit") or {}).get("state")))
        w = call("/travel/warp-exit", {})
        verdict("exitrule.warpBeyondRefused", not w.get("ok") and "already beyond" in (w.get("reason") or ""), w.get("reason"))
    finally:
        settings(reset=True)
        ksp.warp(stop=True)
    s2.kerbin_orbit()
    s2.to_ts(save=True)


CASE_FUNCS = {"cruise": cruise, "limits": limits, "exitrule": exitrule}

if __name__ == "__main__":
    if not CASES or any(c not in CASE_FUNCS for c in CASES):
        print(__doc__)
        sys.exit(2)
    st = ksp.state()
    if st.get("save") in s2.FORBIDDEN:
        raise SystemExit("Refusing to run: the loaded save is " + str(st.get("save")) + ". Load pgtravel (or go to the main menu) first.")
    for name in CASES:
        print("=== " + name, flush=True)
        t0 = time.time()
        try:
            CASE_FUNCS[name]()
        except SystemExit:
            raise
        except Exception as e:
            log(name + ".error", repr(e))
            verdict(name + ".ran", False, repr(e))
        R.setdefault("timings", {})[name] = round(time.time() - t0, 1)
        s2.save_results()
    fails_ = [k for k, v in (R.get("verdicts") or {}).items() if not v["pass"]]
    print("DONE; %d FAIL in this run%s" % (len(fails_), (": " + ", ".join(fails_[:20])) if fails_ else ""), flush=True)
