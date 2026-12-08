"""P4 step 5 in game: the Travel tab and the confirm window (docs/p4-plan.md step 5), through the dev routes of
src/ProceduralGalaxies/Dev/TravelRoutes.cs: GET /travel/ui (what the tab and the window show, the navigator's buttons) and
POST /travel/ui {open, mode, click, addNode}. `click` presses an enabled button by its caption with the button's own
onClick, so the tab's handlers run as they do for a player; the mouse is not used (the bridge's clicks need ydotool).

Save: pgtravel only, set up by `p4step2.py setup`; uses p4step2.py's helpers.

Writes p4step5.json and shots/ (each state, for a person to judge the layout: UI-VERIFY) to PG_TEST_OUT
(default tools/ingame/out/p4step5). Each check prints PASS or FAIL.

Usage: python3 p4step5.py <case> [<case> ...] [--switch-save]
  tab     in flight at Kerbin: no destination -> the picks (favourites, 12 nearest), a click on one sets it; L as the
          destination: jump ready (every row passes, the estimate filled, Review trip enabled); cruise refused (the cruise row
          fails, "Resolve the checks above"); the rows flip: time warp (fixed by "Set 1x"), a maneuver node (fixed by "Delete
          nodes"), the atmosphere and the minimum altitude (the vessel moved to 69 km and back); the check's cost per call
  trip    a jump home -> L started from the tab: Review trip opens "Confirm travel" (Confirm jump, What happens for an
          Insert, the warnings), Engage jump runs the trip, the window closes, the vessel arrives, the destination is cleared;
          then from L the window for G with loads pinned to group 0 (a re-skin of L's group: the parking and reload lines),
          Cancel closes it; back home by the dev route
  scenes  the Tracking Station and the Space Center: the estimate from the distance alone, Review trip absent and the
          caption "Trips start in flight" where it is asked for
"""
import json, os, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
os.environ.setdefault("PG_TEST_OUT", os.path.join(HERE, "out", "p4step5"))
sys.path.insert(0, HERE)
import p4step2 as s2   # noqa: E402

OUT = os.environ["PG_TEST_OUT"]
os.makedirs(OUT + "/shots", exist_ok=True)
s2.OUT = OUT
s2.JSON = os.path.join(OUT, "p4step5.json")
s2.R = {}
R = s2.R
log, verdict, record, call, tp, travel, active, pg = s2.log, s2.verdict, s2.record, s2.call, s2.tp, s2.travel, s2.active, s2.pg
ksp = s2.ksp
CASES = [a for a in sys.argv[1:] if not a.startswith("--")]
TIMES = "×"


def ui(**body):
    r = call("/travel/ui", body) if body else call("/travel/ui")
    if body.get("click") and not r.get("clicked"):
        print("click %r refused: %s" % (body["click"], r.get("reason")), flush=True)
    return r

def tab(settle=1.5):
    time.sleep(settle)
    return (ui().get("panel") or {})

def rows_by_id(p):
    return {r.get("id"): r for r in p.get("rows") or []}

def wait_tab(pred, timeout=15, what=""):
    t0, p = time.time(), {}
    while time.time() - t0 < timeout:
        p = tab(0.5)
        if pred(p):
            return p
    return p

def nav(**body):
    return call("/nav", body)

def shot(name):
    s2.shot(name)


# ------------------------------------------------------------------ tab

def tabcase():
    s2.start_position()
    ui(open="true", mode="jump")
    # 1. No destination: the picks.
    nav(clear="true")
    p = wait_tab(lambda p: (p.get("picksNearest") or 0) > 0, 30)
    log("tab.picks", {k: p.get(k) for k in ("picksFavorites", "picksNearest", "picks", "review")})
    verdict("tab.picks", p.get("picksNearest") == 12 and p.get("destination") is None and p.get("review") == "Choose a destination first",
            "%s favourites, %s nearest; review %r" % (p.get("picksFavorites"), p.get("picksNearest"), p.get("review")))
    shot("tab-picks")
    first = next((x for x in p.get("picks") or [] if not x.get("favorite")), None)
    if first:
        r = ui(click=first["name"])
        p = tab()
        verdict("tab.pickSets", r.get("clicked") == first["name"] and p.get("destination") == first["id"],
                "clicked %r -> destination %s (want %s)" % (r.get("clicked"), p.get("destination"), first["id"]))
    # 2. L as the destination, jump: ready.
    nav(destination=s2.L)
    ui(mode="jump")
    p = wait_tab(lambda p: p.get("reviewEnabled"), 60)
    f = p.get("fields") or {}
    log("tab.jumpReady", p)
    verdict("tab.jumpReady", p.get("reviewEnabled") and p.get("review") == "Review trip" and all(r.get("passed") for r in p.get("rows") or []),
            "review %r; failing rows %s" % (p.get("review"), [r.get("id") for r in p.get("rows") or [] if not r.get("passed")]))
    verdict("tab.jumpEstimate", f.get("speed") == "1d 0h 0m" and f.get("time") == "1d 0h 0m" and (f.get("distance") or "").endswith(" ly") and
            f.get("arrival", "-") != "-" and f.get("depDv") == "None" and f.get("entry", "-") != "-" and f.get("capture", "-") != "-", f)
    shot("tab-jump-ready")
    # 3. Cruise from Kerbin orbit: refused by the cruise row.
    ui(mode="cruise")
    p = wait_tab(lambda p: "BeyondExitRadius" in rows_by_id(p), 15)
    row = rows_by_id(p).get("BeyondExitRadius") or {}
    verdict("tab.cruiseRefused", not p.get("reviewEnabled") and p.get("review") == "Resolve the checks above" and row.get("passed") is False,
            "%r; cruise row: %s" % (p.get("review"), row.get("detail")))
    shot("tab-cruise-refused")
    ui(mode="jump")
    # 4. Time warp: the row fails, "Set 1x" fixes it.
    ksp.warp(index=2)
    p = wait_tab(lambda p: (rows_by_id(p).get("WarpAtOne") or {}).get("passed") is False, 15)
    row = rows_by_id(p).get("WarpAtOne") or {}
    verdict("tab.warpRow", row.get("passed") is False and row.get("fix") == "Set 1" + TIMES and not p.get("reviewEnabled"),
            "%s; fix %r" % (row.get("detail"), row.get("fix")))
    shot("tab-warp")
    r = ui(click="Set 1" + TIMES)
    p = wait_tab(lambda p: (rows_by_id(p).get("WarpAtOne") or {}).get("passed") is True, 15)
    verdict("tab.warpFixed", r.get("clicked") and (rows_by_id(p).get("WarpAtOne") or {}).get("passed") is True and p.get("reviewEnabled"),
            "after the fix: %s" % (rows_by_id(p).get("WarpAtOne") or {}).get("detail"))
    s2.wait_unpacked(30)
    # 5. A maneuver node: the row fails, "Delete nodes" fixes it.
    ui(addNode="900")
    p = wait_tab(lambda p: (rows_by_id(p).get("NoManeuverNodes") or {}).get("passed") is False, 15)
    row = rows_by_id(p).get("NoManeuverNodes") or {}
    verdict("tab.nodeRow", row.get("passed") is False and row.get("fix") == "Delete nodes", "%s; fix %r" % (row.get("detail"), row.get("fix")))
    shot("tab-node")
    r = ui(click="Delete nodes")
    p = wait_tab(lambda p: (rows_by_id(p).get("NoManeuverNodes") or {}).get("passed") is True, 15)
    verdict("tab.nodeFixed", r.get("clicked") and (rows_by_id(p).get("NoManeuverNodes") or {}).get("passed") is True, (rows_by_id(p).get("NoManeuverNodes") or {}).get("detail"))
    # 6. In the atmosphere and below the minimum altitude, then back above. 69 km: inside Kerbin's 70 km atmosphere, where
    # the air is too thin to heat an orbiting vessel during the few seconds it stays.
    s2.kerbin_orbit(69_000)
    p = wait_tab(lambda p: (rows_by_id(p).get("NotInAtmosphere") or {}).get("passed") is False, 15)
    rb = rows_by_id(p)
    verdict("tab.atmosphereRows", (rb.get("NotInAtmosphere") or {}).get("passed") is False and (rb.get("AboveRotatingFrame") or {}).get("passed") is False
            and not p.get("reviewEnabled"), "%s / %s" % ((rb.get("NotInAtmosphere") or {}).get("detail"), (rb.get("AboveRotatingFrame") or {}).get("detail")))
    shot("tab-atmosphere")
    s2.kerbin_orbit()
    p = wait_tab(lambda p: p.get("reviewEnabled"), 20)
    verdict("tab.climbedOut", p.get("reviewEnabled") and all(r.get("passed") for r in p.get("rows") or []),
            [r.get("id") for r in p.get("rows") or [] if not r.get("passed")])
    record("tab.checkCost", "one trip check on the main thread: last %.2f ms, at most %.2f ms (every 0.5 s while the tab is open)" %
           (p.get("checkMs") or 0, p.get("checkMsMax") or 0))
    verdict("tab.checkCheap", (p.get("checkMsMax") or 0) < 25, "max %.2f ms per check" % (p.get("checkMsMax") or 0))
    ui(open="false")
    s2.to_ts(save=True)


# ------------------------------------------------------------------ trip

def tripcase():
    pid = s2.start_position()
    s2.pin_group0()
    try:
        nav(destination=s2.L)
        ui(open="true", mode="jump")
        p = wait_tab(lambda p: p.get("reviewEnabled"), 60)
        r = ui(click="Review trip")
        time.sleep(1.5)
        c = (ui().get("confirm") or {})
        log("trip.confirm", c)
        steps = c.get("steps") or []
        verdict("trip.confirmOpen", r.get("clicked") and c.get("open") and c.get("title") == "Confirm jump" and c.get("engage") == "Engage jump" and
                c.get("engageEnabled"), {k: c.get(k) for k in ("open", "title", "engage", "engageEnabled", "problem")})
        verdict("trip.whatHappensInsert", len(steps) == 4 and steps[0].startswith("The game is saved as pg-before-trip") and steps[1] == "Time advances by 1d 0h 0m."
                and " arrives " in steps[2] and steps[3] == "The game is saved.", steps)
        verdict("trip.revertWarning", (c.get("warnings") or [None])[-1] == "Revert to launch is not available after this.", c.get("warnings"))
        shot("confirm-jump")
        before = s2.snapshot()
        mark = ksp.mark("p4s5-trip")
        r = ui(click="Engage jump")
        t = s2.wait_trip(60)
        last = t.get("last") or {}
        time.sleep(2)
        a = s2.wait_unpacked(30)
        after = ui()
        errs = s2.errors_since(mark)
        log("trip.engaged", {"click": r.get("clicked"), "last": {k: last.get(k) for k in ("state", "kind", "travel", "mode", "destination", "totalMs")},
                             "active": {k: a.get(k) for k in ("pid", "mainBody", "star")}, "confirm": after.get("confirm"), "errors": errs})
        verdict("trip.engaged", r.get("clicked") == "Engage jump" and last.get("state") == "arrived" and last.get("destination") == s2.L and a.get("pid") == pid
                and a.get("star") == "PGSlot00", "%s to %s; vessel on %s" % (last.get("state"), last.get("destination"), a.get("mainBody")))
        verdict("trip.windowClosed", not (after.get("confirm") or {}).get("open"), (after.get("confirm") or {}).get("open"))
        verdict("trip.destinationCleared", (after.get("panel") or {}).get("destination") is None and (call("/nav").get("destination") is None),
                (after.get("panel") or {}).get("destination"))
        verdict("trip.noExceptions", not s2.exceptions(errs), s2.exceptions(errs)[:3])
        shot("trip-arrived")
        # Since step 6 the arrival leaves a capture node (O17), and the gate wants no nodes: delete it for the next trip.
        time.sleep(1)
        verdict("trip.captureNode", (s2.travel().get("last") or {}).get("captureNode") == "added" and len(ui().get("nodes") or []) == 1,
                (s2.travel().get("last") or {}).get("captureNode"))
        ui(clearNodes="true")
        # From L, the window for G with loads pinned to group 0: a re-skin of the traveller's own group.
        nav(destination=s2.G)
        p = wait_tab(lambda p: p.get("reviewEnabled"), 90)
        ui(click="Review trip")
        time.sleep(1.5)
        c = (ui().get("confirm") or {})
        steps = c.get("steps") or []
        log("trip.confirmReskin", c)
        verdict("trip.whatHappensReskin", len(steps) == 6 and " leaves KSP. Its " in steps[1] and " vessels are parked in the save" in steps[1] and
                " is loaded into KSP." in steps[2] and steps[5] == "The game is saved, and KSP reloads the flight.", steps)
        verdict("trip.parkingWarning", any("will be parked in the save" in w for w in c.get("warnings") or []), c.get("warnings"))
        shot("confirm-reskin")
        r = ui(click="Cancel")
        time.sleep(1)
        verdict("trip.cancelCloses", r.get("clicked") == "Cancel" and not (ui().get("confirm") or {}).get("open"), "")
        nav(clear="true")
        ui(open="false", clearNodes="true")
    finally:
        s2.unpin()
    s2.check_trip("trip.home", "kerbol", "Insert", "scene")
    ui(clearNodes="true")
    s2.to_ts(save=True)


# ------------------------------------------------------------------ scenes

def scenes():
    s2.start_position()
    nav(destination=s2.L)
    for name in ("TRACKSTATION", "SPACECENTER"):
        if name == "TRACKSTATION":
            s2.to_ts(save=True)
        else:
            s2.to_sc(save=True)
        for mode in ("jump", "cruise"):
            ui(open="true", mode=mode)
            p = tab(2)
            f = p.get("fields") or {}
            btns = [b.get("caption") for b in ui().get("buttons") or []]
            log("scenes.%s.%s" % (name, mode), {"panel": p, "buttons": btns})
            ok = (f.get("distance") or "").endswith(" ly") and (f.get("time") or "-") != "-" and "Review trip" not in btns and \
                p.get("review") == "Trips start in flight" and (f.get("speed") == ("1d 0h 0m" if mode == "jump" else "0.15 c"))
            verdict("scenes.%s.%s" % (name, mode), ok, f)
            shot("scene-%s-%s" % (name.lower(), mode))
    ui(open="false")
    nav(clear="true")
    s2.to_ts(save=True)


CASE_FUNCS = {"tab": tabcase, "trip": tripcase, "scenes": scenes}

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
