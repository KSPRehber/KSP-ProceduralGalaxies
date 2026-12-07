"""P4 step 4 in game: saves and failures around a trip (docs/p4-plan.md step 4). Trips run in one frame and save once (step
2), so there is no state between systems to resume: step 4 checks the saves on either side of a trip, a crash right after
the commit save, the crew across long skips, and the one-place rule (a vessel is in the flight state or parked, once).
Through the dev routes of src/ProceduralGalaxies/Dev/TravelRoutes.cs (/travel/fail {step: crash}, the ledger in GET /travel)
and Dev/TravelProbe.cs (quicksave, f9, roster, teleport).

Save: pgtravel only, set up by `p4step2.py setup`. Uses p4step2.py's helpers and its full trip check. The injected failure
of every trip step (each reloading the pre-trip backup) is p4step2.py's `fails` case.

Writes p4step4.json and shots/ to PG_TEST_OUT (default tools/ingame/out/p4step4). Each check prints PASS or FAIL.

Usage: python3 p4step4.py <case> [<case> ...] [--switch-save] [--allow-restart]
  quick   a fresh launch (revert available) on a Kerbin orbit; F5 before a re-skin trip home -> G (L's vessels parked), the
          trip with the full check, F5 after it. F9 to the before file: L loaded, its vessels back, the launch at Kerbin, the
          clock back, nothing duplicated, crew as before. F9 to the after file: G loaded, L's vessels parked, the launch at
          G, revert blocked. Then the before file from the Tracking Station (the bridge's quickload, not F9)
  crash   (needs --allow-restart) KSP ends right after a trip's commit save (POST /travel/fail {step: crash}) and is
          relaunched: home -> G in scene, then G -> L by reload (the crash comes before the flight reload). Each time the save
          holds the arrival: the destination loaded, the traveller at the destination star (REF, PG_BODY), the clock at the
          arrival, the record Arrived, revert blocked, the vessels parked and restored as the trip does, nothing duplicated,
          crew as before; flying the traveller gives the saved orbit; the pre-trip backup pg-before-trip holds the departure
  crew    the crewed traveller on cruises of centuries: home -> G (L's crewed lander parked); its crew and the lander's crew
          stay Assigned with no respawn time after the trip, after scene changes (stock's respawn check runs on scene load) and
          after loading the save; then L again, the lander back with its crew
  ledger  a copy of the save with one parked vessel twice: on load the ledger reports it and the log names it; loading the
          system restores one vessel, not two (the second copy stays parked and is reported again). The save is put back
"""
import json, os, re, shutil, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
os.environ.setdefault("PG_TEST_OUT", os.path.join(HERE, "out", "p4step4"))
sys.path.insert(0, HERE)
import p4step2 as s2   # noqa: E402  (helpers; its cases run under __main__ only)

OUT = os.environ["PG_TEST_OUT"]
os.makedirs(OUT + "/shots", exist_ok=True)
s2.OUT = OUT
s2.JSON = os.path.join(OUT, "p4step4.json")
s2.R = {}
R = s2.R
log, verdict, record, call, tp, travel, active, pg = s2.log, s2.verdict, s2.record, s2.call, s2.tp, s2.travel, s2.active, s2.pg
ksp = s2.ksp

ALLOW_RESTART = "--allow-restart" in sys.argv
CASES = [a for a in sys.argv[1:] if not a.startswith("--")]
ESCAPE = {"shape": "escape", "radiusM": 2e10, "periapsisM": 1.5e10, "vInfMps": 8000, "inclinationDeg": 30, "watchS": 5}
SAVE_DIR = os.path.join(ksp.root, "saves", s2.SAVE)


# ------------------------------------------------------------------ helpers

def escape():
    """The active vessel on an escape hyperbola from its star, outbound (teleport shape escape), off rails (as p4step3)."""
    r = tp("teleport", dict(ESCAPE))
    s2.wait_unpacked(30)
    time.sleep(1)
    return r

def settings(**values):
    body = {k: (str(v).lower() if isinstance(v, bool) else v) for k, v in values.items()}
    return call("/travel/settings", body).get("settings") or {}

def last_arrival():
    return json.dumps(tp("last").get("arrival"), sort_keys=True, default=str)

def wait_arrival(prev, timeout=180):
    """Waits until the probe host has finished an arrival (here: F9) other than `prev`."""
    t0 = time.time()
    while time.time() - t0 < timeout:
        time.sleep(2)
        try:
            if s2.scene_now() != "FLIGHT":
                continue
            l = pg("/travel/probe/last") or {}
        except Exception:
            continue
        a = l.get("arrival")
        if l.get("pendingArrival") is None and a and json.dumps(a, sort_keys=True, default=str) != prev:
            return a
    return None

def ledger_ok(key, scene, t=None):
    """The one-place check of the last scene load: run in `scene`, recently, no duplicates."""
    t = t or travel()
    led = t.get("ledger") or {}
    ok = led.get("scene") == scene and (led.get("ageS") or 1e9) < 300 and led.get("duplicates") == [] and (led.get("vessels") or 0) > 0
    verdict(key + ".ledger", ok, "scene %s, %s s ago, %s vessels, duplicates %s" % (led.get("scene"), round(led.get("ageS") or -1), led.get("vessels"), led.get("duplicates")))
    return led

def crew_statuses():
    return {c["name"]: (c.get("status"), c.get("respawnUT")) for c in tp("roster").get("crew", []) if c.get("type") == "Crew"}

def saved_vessel(pid, name="persistent"):
    """The VESSEL of `pid` in saves/pgtravel/<name>.sfs: UT, REF, PG_BODY, SMA, ECC, sit, crew."""
    ut, vessels = s2.sfs(name)
    v = vessels.get(pid)
    o = (s2.children(v, "ORBIT") or [None])[0] if v else None
    num = lambda k: float(s2.value(o, k)) if o and s2.value(o, k) else None
    crew = [c for part in (s2.children(v, "PART") if v else []) for k, c in part["values"] if k == "crew"]
    return {"ut": ut, "found": v is not None, "ref": s2.value(o, "REF") if o else None, "pgBody": s2.value(o, "PG_BODY") if o else None,
            "sma": num("SMA"), "ecc": num("ECC"), "sit": s2.value(v, "sit") if v else None, "crew": crew}

def scenario_node(name="persistent"):
    """The GalaxyScenario SCENARIO node of a save file (parsed)."""
    path = os.path.join(SAVE_DIR, name + ".sfs")
    root = s2.parse_cfg(open(path, encoding="utf-8", errors="replace").read())
    game = (s2.children(root, "GAME") or [root])[0]
    return next((n for n in s2.children(game, "SCENARIO") if s2.value(n, "name") == "GalaxyScenario"), None)

def ksp_log_tail(nbytes=400_000):
    try:
        with open(ksp.log_path, "rb") as f:
            f.seek(0, 2)
            f.seek(max(0, f.tell() - nbytes))
            return f.read().decode("utf-8", errors="replace")
    except OSError as e:
        return "log unreadable: %s" % e

def in_pool(snap, pid):
    """Vessels of the loaded generated system (group 0's ProxyStar is PGSlot00) other than `pid`."""
    return [p for p, v in snap["vessels"].items() if v.get("star") == "PGSlot00" and p != pid]


# ------------------------------------------------------------------ quick: F5 and F9 around a trip

def f9(key, name, want, pid, want_current, want_body, blocked):
    """Stock's F9 of `name` (through the probe): the world equal to snapshot `want`, the vessel at `want_body`."""
    prev = last_arrival()
    mark = ksp.mark("p4s4-" + key)
    q = tp("f9", {"name": name})
    arr = wait_arrival(prev) or {}
    time.sleep(5)
    a = s2.wait_unpacked(40)
    now = s2.snapshot()
    t = travel()
    diffs = s2.same_world(want, now, None)
    errs = s2.errors_since(mark)
    log(key, {"f9": q, "arrival": arr, "diffs": diffs, "current": now["current"], "active": {k: a.get(k) for k in ("pid", "mainBody", "situation", "packed")},
              "ut": now["ut"], "wantUt": want["ut"], "revert": {k: t.get(k) for k in ("revertBlocked", "canRevertToLaunch")}, "ledger": t.get("ledger"),
              "record": t.get("record"), "errors": errs})
    verdict(key + ".loaded", q.get("ok") and bool(arr) and now["current"] == want_current, "%s; loaded %s (want %s)" % (q.get("reason") or q.get("message"), now["current"], want_current))
    verdict(key + ".world", not diffs, diffs[:6])
    verdict(key + ".vessel", a.get("pid") == pid and a.get("mainBody") == want_body and a.get("packed") is False,
            "%s on %s (want %s)" % (a.get("pid", "")[:8], a.get("mainBody"), want_body))
    d = (now["ut"] or 0) - (want["ut"] or 0)
    verdict(key + ".clock", 0 <= d < 120, "UT now - UT at F5 = %.1f s" % d)
    ledger_ok(key, "FLIGHT", t)
    if blocked:
        time.sleep(5)   # SwapTransaction re-asserts the block 1 s and 5 s after the flight starts
        t = travel()
        verdict(key + ".revertBlocked", t.get("revertBlocked") is True and t.get("canRevertToLaunch") is False,
                "revertBlocked %s, canRevertToLaunch %s" % (t.get("revertBlocked"), t.get("canRevertToLaunch")))
    else:
        record(key + ".revert", "before the trip: revertBlocked %s, canRevertToLaunch %s (stock's rule after F9)" % (t.get("revertBlocked"), t.get("canRevertToLaunch")))
    verdict(key + ".noExceptions", not s2.exceptions(errs), s2.exceptions(errs)[:3])
    verdict(key + ".noPqsRestarts", not s2.pqs_restarts(errs), s2.pqs_restarts(errs)[:3])
    s2.shot(key)
    return now


def quick():
    trav = s2.start_position()            # the traveller on a 150 km Kerbin orbit, L loaded
    s2.pin_group0()
    try:
        # A fresh launch, so revert to launch is available before the trip; half an orbit from the traveller.
        s2.to_sc(save=True)
        ksp.launch_craft("Bug-E Buggy", facility="SPH"); time.sleep(8)
        s2.kerbin_orbit(mna=180)
        pid = tp("rename", {"name": "P4T4-rev"}).get("pid")
        t = travel()
        verdict("quick.revertBeforeTrip", t.get("canRevertToLaunch") is True and not t.get("revertBlocked"),
                "canRevertToLaunch %s, revertBlocked %s" % (t.get("canRevertToLaunch"), t.get("revertBlocked")))

        f5 = tp("quicksave", {"name": "p4s4-before"})
        before = s2.snapshot()
        verdict("quick.f5before", f5.get("ok"), f5.get("reason") or f5.get("file"))
        s2.check_trip("quick.homeToG", s2.G, "ReskinInsert", "scene")
        f5 = tp("quicksave", {"name": "p4s4-after"})
        after = s2.snapshot()
        verdict("quick.f5after", f5.get("ok"), f5.get("reason") or f5.get("file"))
        log("quick.snapshots", {"before": {"current": before["current"], "bySystem": before["bySystem"], "ut": before["ut"]},
                                "after": {"current": after["current"], "bySystem": after["bySystem"], "ut": after["ut"]}})

        # F9 back before the trip (G -> L: the stored skin re-applied, L's vessels back), then forward again (L -> G).
        f9("quick.f9before", "p4s4-before", before, pid, s2.L, "Kerbin", blocked=False)
        f9("quick.f9after", "p4s4-after", after, pid, s2.G, (after["vessels"].get(pid) or {}).get("mainBody"), blocked=True)
        rec = travel().get("record") or {}
        verdict("quick.f9after.record", rec.get("phase") == "Arrived" and rec.get("vesselPid") == pid and rec.get("destination") == s2.G,
                {k: rec.get(k) for k in ("phase", "vesselPid", "destination")})

        # The before file again, from the Tracking Station (the bridge's quickload: load the file, start in the TS).
        s2.to_ts(save=False)
        mark = ksp.mark("p4s4-quick.tsload")
        ksp.quickload("p4s4-before", scene="TRACKSTATION"); time.sleep(8)
        now = s2.snapshot()
        diffs = s2.same_world(before, now, None)
        errs = s2.errors_since(mark)
        log("quick.tsload", {"diffs": diffs, "current": now["current"], "errors": errs})
        verdict("quick.tsload.world", now["current"] == s2.L and not diffs, diffs[:6] or now["current"])
        ledger_ok("quick.tsload", "TRACKSTATION")
        verdict("quick.tsload.noExceptions", not s2.exceptions(errs), s2.exceptions(errs)[:3])
    finally:
        s2.unpin()
    # Leave the traveller's start position and no P4T4- vessel behind.
    s2.to_sc(save=True)
    r = pg("/remove-vessels", {"prefix": "P4T4-"})
    log("quick.cleanup", {"removed": r.get("removed")})
    s2.to_ts(save=True)


# ------------------------------------------------------------------ crash: KSP ends after the commit save

def relaunch(key):
    """Waits for the crashed game to be gone, clears what is left, launches KSP and loads pgtravel in the Tracking Station."""
    from kab import instances
    t0 = time.time()
    while time.time() - t0 < 60 and ksp.ping():
        time.sleep(1)
    gone = not ksp.ping()
    text = ksp_log_tail()
    crashed = "dev crash after the commit save" in text
    committed = re.findall(r"Trip step Commit done in [0-9.]+ ms", text)
    cleared = instances.terminate(ksp, save_first=False, log=lambda m: print(m, flush=True))
    log(key + ".crash", {"bridgeGone": gone, "crashLogged": crashed, "commitLogged": committed[-1:] if committed else None, "cleared": cleared,
                         "waitS": round(time.time() - t0, 1)})
    verdict(key + ".crashedAfterCommit", gone and crashed and bool(committed), "bridge gone %s, crash logged %s, commit logged %s" % (gone, crashed, bool(committed)))
    time.sleep(5)
    t1 = time.time()
    up = instances.launch(ksp)
    s2.ensure_save()
    s2.to_ts(save=False)
    record(key + ".relaunch", "launched %s, save loaded after %.0f s" % (up, time.time() - t1))
    return up


def crash_trip(key, star, kind, want_body_star, how_parked):
    """One trip that ends the process right after its commit save, then the relaunch and the checks of the save."""
    pid = active().get("pid")
    s2.clear_nodes()
    ksp.save("persistent")
    t = s2.plan(star)
    chk = t.get("check") or {}
    before = s2.snapshot()
    pool_before = in_pool(before, pid)
    log(key + ".plan", {"kind": chk.get("kind"), "canStart": chk.get("canStart"), "reasons": chk.get("reasons"), "plan": chk.get("plan"),
                        "inPoolBefore": len(pool_before), "parkedBefore": before["bySystem"], "current": before["current"]})
    verdict(key + ".kind", chk.get("kind") == kind, "%s (want %s)" % (chk.get("kind"), kind))
    if not chk.get("canStart"):
        verdict(key + ".gate", False, "; ".join(chk.get("reasons") or []))
        return None
    plan = chk.get("plan") or {}
    f = call("/travel/fail", {"step": "crash"})
    verdict(key + ".armed", f.get("ok"), f.get("reason") or f.get("message"))
    try:
        r = pg("/travel/start", {})
        log(key + ".start", r)
    except Exception as e:
        log(key + ".start", "no answer (the game ended): %r" % e)
    relaunch(key)

    after = s2.snapshot()
    tr = travel()
    saved = saved_vessel(pid)
    backup = saved_vessel(pid, "pg-before-trip")
    log(key + ".after", {"current": after["current"], "bySystem": after["bySystem"], "saved": saved, "backup": backup,
                         "record": tr.get("record"), "revertBlocked": tr.get("revertBlocked"), "ledger": tr.get("ledger")})
    verdict(key + ".loaded", after["current"] == star, "%s (want %s)" % (after["current"], star))
    v = after["vessels"].get(pid) or {}
    verdict(key + ".traveller", saved["found"] and v.get("star") == "PGSlot00" and saved["pgBody"] == want_body_star,
            "saved PG_BODY %s (want %s), REF %s, live star %s on %s" % (saved["pgBody"], want_body_star, saved["ref"], v.get("star"), v.get("mainBody")))
    dur = plan.get("durationS")
    skip = None if saved["ut"] is None or backup["ut"] is None else saved["ut"] - backup["ut"]
    verdict(key + ".clock", skip is not None and dur is not None and abs(skip - dur) <= 1e-3 and abs(backup["ut"] - (plan.get("departureUt") or 0)) < 60,
            "saved UT - backup UT = %s (planned skip %s); backup UT - planned departure = %s" % (skip, dur, None if backup["ut"] is None else backup["ut"] - (plan.get("departureUt") or 0)))
    rec = tr.get("record") or {}
    verdict(key + ".record", rec.get("phase") == "Arrived" and rec.get("vesselPid") == pid and rec.get("destination") == star and rec.get("kind") == kind,
            {k: rec.get(k) for k in ("phase", "kind", "vesselPid", "destination")})
    verdict(key + ".revertBlocked", tr.get("revertBlocked") is True, tr.get("revertBlocked"))
    origin = before["current"]
    if how_parked == "parkOrigin":       # home -> G: the loaded system L leaves with its vessels parked, G's come back
        want = before["bySystem"].get(star, 0)
        ok = after["bySystem"].get(origin, 0) == before["bySystem"].get(origin, 0) + len(pool_before) and \
            len(in_pool(after, pid)) == want and after["bySystem"].get(star, 0) == 0
        verdict(key + ".parked", ok, "%s parked in %s (before %s + %d in the system); in the pool now: %d (parked in %s before: %d)" %
                (after["bySystem"].get(origin, 0), origin, before["bySystem"].get(origin, 0), len(pool_before), len(in_pool(after, pid)), star, want))
    else:                                # G -> L: G's other vessels parked, L's parked vessels back in the flight state
        want = before["bySystem"].get(star, 0)
        ok = after["bySystem"].get(star, 0) == 0 and len(in_pool(after, pid)) == want and \
            after["bySystem"].get(origin, 0) == before["bySystem"].get(origin, 0) + len(pool_before)
        verdict(key + ".restored", ok, "%d in the pool now (parked in %s before: %d; left parked: %d); %d parked in %s (before %d + %d)" %
                (len(in_pool(after, pid)), star, want, after["bySystem"].get(star, 0), after["bySystem"].get(origin, 0), origin,
                 before["bySystem"].get(origin, 0), len(pool_before)))
    verdict(key + ".crew", before["crew"] == after["crew"],
            {k: (before["crew"].get(k), after["crew"].get(k)) for k in set(before["crew"]) | set(after["crew"]) if before["crew"].get(k) != after["crew"].get(k)})
    ledger_ok(key, "TRACKSTATION", tr)
    # The backup is the player's undo: the traveller where it was at departure.
    verdict(key + ".backup", backup["found"] and backup["pgBody"] != saved["pgBody"], "backup PG_BODY %s, REF %s" % (backup["pgBody"], backup["ref"]))

    # Flying it: the saved orbit, live.
    s2.fly(s2.TRAVELLER)
    time.sleep(3)
    a = s2.wait_unpacked(40)
    verdict(key + ".flies", a.get("pid") == pid and s2.close(a.get("sma"), saved["sma"], 1e-6) and s2.close(a.get("ecc"), saved["ecc"], 1e-6),
            "live sma %s ecc %s; saved %s %s" % (a.get("sma"), a.get("ecc"), saved["sma"], saved["ecc"]))
    # Home vessels compared in flight, as before the trip: an unloaded vessel's saved situation is never refreshed by stock
    # (Vessel.BackupVessel leaves it), so the Tracking Station can show an older one than flight computes.
    hd = s2.home_diffs(before, s2.snapshot(), pid)
    verdict(key + ".homeUntouched", not hd, hd[:4])
    s2.shot(key)
    return after


def crash():
    if not ALLOW_RESTART:
        raise SystemExit("crash ends and relaunches KSP: pass --allow-restart.")
    s2.start_position()
    s2.pin_group0()
    try:
        crash_trip("crash.homeToG", s2.G, "ReskinInsert", s2.G, "parkOrigin")
        # Pins are not saved: group 0 again, so G -> L re-skins the traveller's own group (the hop and the reload path).
        s2.pin_group0()
        crash_trip("crash.GToL", s2.L, "ReskinInsert", s2.L, "restore")
    finally:
        try:
            call("/travel/fail", {"step": "none"}, tries=3)
        except Exception:
            pass
        s2.unpin()
    s2.kerbin_orbit()
    s2.to_ts(save=True)


# ------------------------------------------------------------------ crew across long skips

def crew_check(key, names, roster0):
    """Each of `names` still Assigned with the respawn time it had (no Missing, no timer); nobody else changed."""
    now = crew_statuses()
    bad = {n: (roster0.get(n), now.get(n)) for n in names if (now.get(n) or (None,))[0] != "Assigned" or now.get(n) != roster0.get(n)}
    # Kerbals Missing before (earlier tests' removed vessels) respawn over a long skip: stock's rule, recorded, not a change.
    settled = lambda n: (roster0.get(n) or (None,))[0] in ("Assigned", "Available")
    others = {n: (roster0.get(n), now.get(n)) for n in set(roster0) | set(now) if n not in names and settled(n) and roster0.get(n) != now.get(n)}
    respawned = sorted(n for n in roster0 if not settled(n) and roster0.get(n) != now.get(n))
    if respawned:
        record(key + ".respawned", "Missing before, now %s" % {n: now.get(n) for n in respawned})
    verdict(key, not bad and not others and bool(names), "watched %s; changed %s; others changed %s" % (names, bad, others))
    return now


def crew():
    trav = s2.start_position()
    s2.pin_group0()
    settings(reset=True)
    try:
        ksp.save("persistent")
        lander = next((p for p, v in s2.snapshot()["vessels"].items() if v.get("name") == "P4T-L-lander"), None)
        trav_crew = saved_vessel(trav)["crew"]
        lander_crew = saved_vessel(lander)["crew"] if lander else []
        roster0 = crew_statuses()
        log("crew.start", {"traveller": trav_crew, "lander": lander_crew, "roster": roster0})
        verdict("crew.setup", bool(trav_crew) and bool(lander_crew) and all((roster0.get(n) or (None,))[0] == "Assigned" for n in trav_crew + lander_crew),
                "traveller %s, lander %s" % (trav_crew, lander_crew))
        watch = trav_crew + lander_crew

        # A cruise of centuries: home -> G re-skins L away, the lander parked with its crew.
        escape()
        t = s2.check_trip("crew.homeToG", s2.G, "ReskinInsert", "scene", how="Cruise")
        last = (t or {}).get("last") or {}
        record("crew.homeToG.skip", "%.0f s = %.1f KSP years" % (last.get("durationS") or 0, (last.get("durationS") or 0) / (426 * 21600)))
        crew_check("crew.afterTrip", watch, roster0)
        ksp.save("persistent")
        sc = scenario_node()
        parked = [v for p in s2.children(sc, "PARKED") for sy in s2.children(p, "SYSTEM") for v in s2.children(sy, "VESSEL")] if sc else []
        lander_node = next((v for v in parked if s2.value(v, "pid") == lander), None)
        lc = [c for part in (s2.children(lander_node, "PART") if lander_node else []) for k, c in part["values"] if k == "crew"]
        verdict("crew.landerParkedWithCrew", lander_node is not None and lc == lander_crew, "parked %s with %s" % (lander_node is not None, lc))
        verdict("crew.travellerCrewAboard", saved_vessel(trav)["crew"] == trav_crew, saved_vessel(trav)["crew"])

        # Scene loads run stock's respawn check (ProtoCrewMember.CheckRespawnTimer): never for Assigned crew.
        s2.to_ts(save=True)
        crew_check("crew.trackingStation", watch, roster0)
        s2.to_sc(save=True)
        crew_check("crew.spaceCenter", watch, roster0)
        ksp.load_save(s2.SAVE, scene="SPACECENTER"); time.sleep(6)
        crew_check("crew.reloaded", watch, roster0)
        led = travel().get("ledger") or {}
        verdict("crew.reloaded.ledger", led.get("duplicates") == [], led.get("duplicates"))
    finally:
        settings(reset=True)
        s2.unpin()
    # Home again with L loaded: the lander restored with its crew.
    s2.start_position()
    snap = s2.snapshot()
    verdict("crew.landerBack", lander in snap["vessels"] and saved_vessel(lander)["crew"] == lander_crew if lander else False,
            "lander in the flight state %s; crew in the save %s" % (lander in snap["vessels"], saved_vessel(lander)["crew"] if lander else None))
    crew_check("crew.end", watch, roster0)
    s2.to_ts(save=True)


# ------------------------------------------------------------------ ledger: a vessel parked twice

def block_end(lines, i):
    """The index of the "}" closing the node whose name is on line i (KSP writes "{" on the next line)."""
    depth = 0
    for j in range(i + 1, len(lines)):
        s = lines[j].strip()
        if s == "{":
            depth += 1
        elif s == "}":
            depth -= 1
            if depth == 0:
                return j
    raise ValueError("unclosed node at line %d" % i)

def child_blocks(lines, i, name):
    """(start, end) of each child node `name` of the node at line i."""
    out, j, end = [], i + 2, block_end(lines, i)
    while j < end:
        s = lines[j].strip()
        if j + 1 < end and lines[j + 1].strip() == "{":
            e = block_end(lines, j)
            if s == name:
                out.append((j, e))
            j = e + 1
        else:
            j += 1
    return out

def duplicate_parked(src, dst, system):
    """Writes `dst`: `src` with the first VESSEL parked under `system` written twice. Returns its pid and name."""
    lines = open(src, encoding="utf-8").read().split("\n")
    game = next(i for i, l in enumerate(lines) if l.strip() == "GAME")
    scen = next(s for s, e in child_blocks(lines, game, "SCENARIO") if any(l.strip() == "name = GalaxyScenario" for l in lines[s:e]))
    parked = child_blocks(lines, scen, "PARKED")[0][0]
    sysb = next(s for s, e in child_blocks(lines, parked, "SYSTEM") if any(l.strip() == "id = " + system for l in lines[s:e]))
    vs, ve = child_blocks(lines, sysb, "VESSEL")[0]
    pid = next(l.split("=", 1)[1].strip() for l in lines[vs:ve] if l.strip().startswith("pid = "))
    name = next(l.split("=", 1)[1].strip() for l in lines[vs:ve] if l.strip().startswith("name = "))
    out = lines[:ve + 1] + lines[vs:ve + 1] + lines[ve + 1:]
    open(dst, "w", encoding="utf-8").write("\n".join(out))
    return pid, name


def ledger():
    s2.start_position()
    s2.to_ts(save=True)
    # L's vessels parked: load G from the Tracking Station.
    s2.materialize(s2.G)
    s2.to_sc(save=True)
    s2.to_ts(save=True)
    good = os.path.join(SAVE_DIR, "p4s4-good.sfs")
    dup = os.path.join(SAVE_DIR, "p4s4-dup.sfs")
    shutil.copyfile(os.path.join(SAVE_DIR, "persistent.sfs"), good)
    pid, name = duplicate_parked(good, dup, s2.L)
    log("ledger.file", {"pid": pid, "name": name, "parkedBefore": s2.galaxy().get("parked") and len(s2.galaxy()["parked"])})
    try:
        mark = ksp.mark("p4s4-ledger")
        ksp.load_save(s2.SAVE, scene="TRACKSTATION", file="p4s4-dup"); time.sleep(6)
        t = travel()
        led = t.get("ledger") or {}
        dups = led.get("duplicates") or []
        text = ksp.log_since(mark)
        verdict("ledger.reported", led.get("scene") == "TRACKSTATION" and len(dups) == 1 and dups[0].get("pid") == pid and
                dups[0].get("places") == ["parked in " + s2.L] * 2, dups)
        verdict("ledger.logged", ("Vessel " + pid + " is in more than one place") in text, "error line for %s" % pid)
        # Loading L restores the vessel once; the second copy stays parked and is reported against the flight state.
        mark = ksp.mark("p4s4-ledger-restore")
        s2.materialize(s2.L)
        st = s2.state()
        copies = [v for v in st.get("vessels", []) if v.get("pid") == pid]
        par = [p for p in s2.galaxy().get("parked") or [] if p.get("pid") == pid]
        text = ksp.log_since(mark)
        verdict("ledger.restoredOnce", len(copies) == 1 and len(par) == 1 and "the flight state already holds a vessel with this pid" in text,
                "%d in the flight state, %d still parked" % (len(copies), len(par)))
        s2.to_sc(save=False)
        led = travel().get("ledger") or {}
        dups = led.get("duplicates") or []
        verdict("ledger.reportedAgain", len(dups) == 1 and dups[0].get("places") == ["the flight state", "parked in " + s2.L],
                dups)
    finally:
        # The save as it was before the copy: load the good file, write it as persistent.
        ksp.load_save(s2.SAVE, scene="TRACKSTATION", file="p4s4-good"); time.sleep(6)
        ksp.save("persistent")
        time.sleep(2)
        ksp.load_save(s2.SAVE, scene="TRACKSTATION"); time.sleep(6)
    led = travel().get("ledger") or {}
    verdict("ledger.cleanAgain", led.get("duplicates") == [], led.get("duplicates"))
    s2.materialize(s2.L)
    s2.to_ts(save=True)


CASE_FUNCS = {"quick": quick, "crash": crash, "crew": crew, "ledger": ledger}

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
