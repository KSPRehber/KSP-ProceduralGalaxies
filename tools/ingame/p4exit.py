"""P4 step 8 in game: the exit tests (docs/p4-plan.md step 8), through the dev routes of src/ProceduralGalaxies/Dev/
TravelRoutes.cs, TravelProbe.cs (teleport shape gap, vessel rows with lat/lon/alt/partCount, quicksave/f9, progress),
AgentBridgeHost.cs (/materialize, /swap, /gc, /orbit-planet-slot, /land-on-planet-slot) and MapProbe.cs (/nav).

Saves: pgexit (a fresh copy of pgtravel made by `setup`) and pgexitcareer (a fresh copy of pgcareer made by `career`).
The script never loads pgtest or pgrings and refuses to run while either is loaded. It reuses p4step2.py's full trip
check (same vessel, REF and PG_BODY live and saved, orbit equal to the plan, the skip, parked and restored counts, home
vessels untouched, the TRAVELLER record, revert blocked, no exceptions or PQS restarts), p4step4.py's `quick` (F5 and F9
around a trip) and p4step7.py's career helpers.

Writes p4exit.json and shots/ to PG_TEST_OUT (default tools/ingame/out/p4exit). Each check prints PASS or FAIL; RECORD
lines are for a person to judge.

Usage: python3 p4exit.py <case> [<case> ...] [--switch-save]
  setup     copies pgtravel to pgexit (replacing an older copy), L in slot group 0 and group 1 empty, the crewed traveller
            P4X-trav (Kerbal X) on a 150 km Kerbin orbit
  pick      A and B for the round trip: the nearest stars to home (the Travel tab's picks, at most 20 ly away, so a cruise
            between them fits the trip limit) whose systems have a solid planet or moon to land on (each loaded in the
            Tracking Station to see); L is loaded again after
  round     home -> A (jump) -> B (cruise) -> home (jump), all loads in slot group 0. Left in A: a probe in orbit and a
            rover landed; in B: a crewed lander landed. Then back to A (B's lander parked, A's two back) and to B (A's
            parked, the lander back): each vessel where it was (landed height within 10 cm once flown, every part, crew
            aboard), crew Assigned throughout, nothing duplicated (the ledger). A main-menu reload after each leg: the same
            world after it
  saves     p4step4.py's quick case on pgexit: F5 before and after a re-skin trip, F9 to each, revert blocked after arrival
  gap       O19d (owner 2026-12-08: crossing the gap by flying is allowed): a probe on a Kerbol path flies into the loaded
            ProxyStar's sphere of influence and becomes a vessel of that system (its star), parked with it when another
            system loads into the group and back when it loads again; a probe leaving the sphere stays a home vessel, not
            parked by either load
  repeat    20 re-skin trips (each by the soft reload) between two 31-body K systems, each with the full trip check; Mono
            after a GC every second trip, against 10 plain flight reloads of the same scene (stock's cost per scene change)
  repeatscene  20 in-scene re-skins between the same two systems (home -> X -> home -> Y -> home, ten times), each with
            the full trip check; Mono after a GC after each round, against 10 plain flight reloads of the same scene after
            them (each trip may grow Mono as much as `repeat` allows a reload trip)
  budgets   trip times on the 31-body systems (two in-scene re-skins, a reload trip): the transaction's main-thread time
            without scene loads, and the whole trip; the Travel tab's cost per frame when nothing changes (rebuilds, Poll time)
  career    on pgexitcareer: home -> A -> B -> home -> A -> home (jumps) with step 7's checks: each star's flyby paid once, a
            World First in A paid, A's records kept while B is loaded and back on A's slot after, crew experience unchanged,
            then p4step7.py's contracts check (no contract or home-guard list names a pool body)
  m1swap    regression: the M1 debug swap A -> B -> A (POST /swap SwapABA) with a probe orbiting L's planet
Order: setup pick round saves gap repeat repeatscene budgets career m1swap.
"""
import json, os, re, shutil, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
os.environ.setdefault("PG_TEST_OUT", os.path.join(HERE, "out", "p4exit"))
sys.path.insert(0, HERE)
import p4step7 as s7   # noqa: E402  (imports p4step2 as s2; its cases run under __main__ only)

s2 = s7.s2
OUT = os.environ["PG_TEST_OUT"]
os.makedirs(OUT + "/shots", exist_ok=True)
s2.OUT = OUT
s2.JSON = os.path.join(OUT, "p4exit.json")
s2.R = json.load(open(s2.JSON)) if os.path.exists(s2.JSON) else {}


def _save_results():
    """The results file in one write, through json.dumps (the C encoder): json.dump with indent runs the pure-Python
    encoder's nested generators over the whole file at every verdict, and the test process crashed inside it (SIGSEGV,
    and once an AttributeError from inside the encoder) as the file grew past 1 MB in the long cases."""
    tmp = s2.JSON + ".tmp"
    with open(tmp, "w") as f:
        f.write(json.dumps(s2.R, default=str))
    os.replace(tmp, s2.JSON)


s2.save_results = _save_results
log, verdict, record, call, tp, travel, active = s2.log, s2.verdict, s2.record, s2.call, s2.tp, s2.travel, s2.active
ksp, status, pg = s2.ksp, s2.status, s2.pg
SWITCH = "--switch-save" in sys.argv
CASES = [a for a in sys.argv[1:] if not a.startswith("--")]

SOURCE, SAVE = "pgtravel", "pgexit"
CAREER_SOURCE, CAREER = "pgcareer", "pgexitcareer"
OUR_SAVES = (SAVE, CAREER, SOURCE, CAREER_SOURCE, "pgtravelcareer")
TRAV = "P4X-trav"
CTRAV = "P4X-ctrav"
L, G = s2.L, s2.G
BIG_X = "G92678FBC1719A9CB/S424.1.0/201"     # K, 31 bodies in the P3 soak list (its largest F/G/K systems)
BIG_Y = "G92678FBC1719A9CB/S423.1.0/956"     # K, 31 bodies
ESCAPE = {"shape": "escape", "radiusM": 2e10, "periapsisM": 1.5e10, "vInfMps": 8000, "inclinationDeg": 30, "watchS": 5}
LONG_TRIPS = 1e11
IGNORE = shutil.ignore_patterns("*.kabbackup-*", "pg-before-trip*", "quicksave*", "p4-*", "p4s4-*", "pg-f9b*", "Backup", "dpool-*")
ACTIVE = SAVE


# ------------------------------------------------------------------ saves

def set_save(name):
    global ACTIVE
    ACTIVE = name
    s2.SAVE = name
    s7.SAVE = name


def guard(name=None):
    st = ksp.state()
    if st.get("save") in s2.FORBIDDEN:
        raise SystemExit("Refusing: the loaded save is " + str(st.get("save")) + ".")
    ksp.guard_save([name or ACTIVE])


s2.guard = guard
s7.guard = guard


def saves_dir():
    return os.path.join(ksp.root, "saves")


def fresh_copy(src, dst):
    """saves/<dst> as a fresh copy of saves/<src> (persistent save, craft; no backups or test files). Leaves the game at
    the main menu when a game was loaded."""
    st = ksp.state()
    if st.get("save") in s2.FORBIDDEN:
        raise SystemExit("Refusing: the loaded save is " + str(st.get("save")) + ".")
    if st.get("gameLoaded") and st.get("save") not in OUR_SAVES and not SWITCH:
        raise SystemExit("The loaded save is " + str(st.get("save")) + ": leave it yourself (or pass --switch-save) first.")
    if not os.path.isfile(os.path.join(saves_dir(), src, "persistent.sfs")):
        raise SystemExit("No saves/" + src + ".")
    if st.get("gameLoaded"):
        if st.get("scene") == "FLIGHT":
            s2.scene("TRACKSTATION", save=False); time.sleep(4)
        s2.scene("MAINMENU", save=False); time.sleep(4)
    dst_path = os.path.join(saves_dir(), dst)
    if os.path.isdir(dst_path):
        shutil.rmtree(dst_path)
    shutil.copytree(os.path.join(saves_dir(), src), dst_path, ignore=IGNORE)


def use(name):
    """The save `name` loaded (Tracking Station when it had to be loaded), this script's save from now on."""
    set_save(name)
    st = ksp.state()
    if st.get("save") in s2.FORBIDDEN:
        raise SystemExit("Refusing: the loaded save is " + str(st.get("save")) + ".")
    if not os.path.isfile(os.path.join(saves_dir(), name, "persistent.sfs")):
        raise SystemExit("No saves/" + name + ": run setup (or career) first.")
    if st.get("save") != name or not st.get("gameLoaded"):
        if st.get("gameLoaded") and st.get("save") not in OUR_SAVES and not SWITCH:
            raise SystemExit("The loaded save is " + str(st.get("save")) + ": leave it yourself (or pass --switch-save) first.")
        if st.get("scene") == "FLIGHT":
            s2.scene("TRACKSTATION", save=False); time.sleep(4)
        ksp.load_save(name, scene="TRACKSTATION"); time.sleep(8)
    guard()


def settings(**values):
    body = {k: (str(v).lower() if isinstance(v, bool) else v) for k, v in values.items()}
    return call("/travel/settings", body).get("settings") or {}


def ledger_clean(key):
    led = travel().get("ledger") or {}
    verdict(key + ".ledger", led.get("duplicates") == [] and (led.get("vessels") or 0) > 0,
            "scene %s, %s vessels, duplicates %s" % (led.get("scene"), led.get("vessels"), led.get("duplicates")))
    return led


def roster():
    return {c["name"]: c for c in tp("roster").get("crew", [])}


def assigned(key, names):
    r = roster()
    bad = {n: (r.get(n) or {}).get("status") for n in names if (r.get(n) or {}).get("status") != "Assigned"}
    verdict(key + ".crewAssigned", bool(names) and not bad, "%s; not Assigned: %s" % (names, bad))


def main_menu_reload(key, watch_crew):
    """Save, main menu, load again: the same world (every vessel on its body, the same parked, crew), the ledger clean."""
    s2.to_ts(save=True)
    before = s2.snapshot()
    mark = ksp.mark("p4x-" + key)
    s2.scene("MAINMENU", save=True); time.sleep(4)
    ksp.load_save(ACTIVE, scene="TRACKSTATION"); time.sleep(8)
    guard()
    after = s2.snapshot()
    diffs = s2.same_world(before, after, None)
    errs = s2.errors_since(mark)
    log(key + ".reload", {"diffs": diffs, "current": after["current"], "bySystem": after["bySystem"], "errors": errs})
    verdict(key + ".reload.sameWorld", not diffs, diffs[:6])
    ledger_clean(key + ".reload")
    assigned(key + ".reload", watch_crew)
    verdict(key + ".reload.noExceptions", not s2.exceptions(errs), s2.exceptions(errs)[:3])
    s2.pin_group0()   # pins live in the session only; trips and loads stay in group 0


# ------------------------------------------------------------------ vessels left in a system

def slots_shown(group=0):
    return [s for s in s7.slots(group) if not s.get("parked")]


def solid_slots(group=0):
    """Solid planets and moons of a group, easiest landing first: no ocean, no air, the lowest surface gravity."""
    out = [s for s in slots_shown(group) if s.get("role") in ("Planet", "Moon") and not s.get("ocean")]
    out.sort(key=lambda s: (bool(s.get("atmosphere")), (s.get("gravParameter") or 0) / max(1.0, (s.get("radius") or 1.0)) ** 2))
    return out


def row(name):
    return next((v for v in s2.state().get("vessels", []) if v.get("name") == name), None)


def settle(timeout=180, still=0.02):
    """The active vessel landed, unpacked and still (three readings 2 s apart under `still` m/s: a lander on legs bounces
    at 0.1-0.2 m/s for several seconds after it touches down or loads)."""
    calm, v = 0, {}
    for _ in range(timeout // 2):
        time.sleep(2)
        v = (status() or {}).get("activeVessel") or {}
        calm = calm + 1 if v.get("situation") in ("LANDED", "SPLASHED") and v.get("packed") is False and (v.get("srfSpeed") or 1) < still else 0
        if calm >= 3:
            return v
    v = dict(v)
    v["unsettled"] = True
    return v


def landed_vessel(key, name, craft, facility, crewed=False, tries=3, height=3, gear=False):
    """A vessel landed on the group's easiest solid body, still and (nearly) whole: relaunched on another spot if it tipped
    or lost more than a tenth of its parts. Its parts after the landing are what the return is compared with."""
    spots = [(12, 40), (-20, 130), (30, -60), (5, -150)]
    bodies = solid_slots(0)
    if not bodies:
        verdict(key + ".landable", False, "no solid planet or moon in %s" % s7.group_system(0))
        return None
    slot = bodies[0]
    for attempt in range(tries):
        s2.to_sc(save=True)
        crew = s2.ensure_crew(1) if crewed else None      # a removed attempt leaves its crew Missing
        ksp.launch_craft(craft, facility=facility, crew=crew); time.sleep(8)
        pid = status()["activeVessel"]["pid"]
        parts0 = (active() or {}).get("parts")
        tp("rename", {"name": name})
        if gear:
            ksp.group("gear", True); time.sleep(2)
        pg("/orbit-planet-slot", {"slot": slot["slot"]}); time.sleep(6)
        lat, lon = spots[attempt % len(spots)]
        # The height is the root part's above the ground, eased down by stock: more than the craft's height below its root.
        pg("/land-on-planet-slot", {"slot": slot["slot"], "lat": lat, "lon": lon, "height": height})
        try:
            ksp.group("brakes", True)
        except Exception:
            pass
        v = settle()
        a = active() or {}
        ok = v.get("situation") == "LANDED" and not v.get("unsettled") and (a.get("parts") or 0) >= 0.9 * (parts0 or 1)
        record(key + ".landing%d" % attempt, "%s on %s at %s,%s: %s, parts %s of %s, alt %s" % (
            name, slot.get("displayName"), lat, lon, v.get("situation"), a.get("parts"), parts0, v.get("altitude")))
        if ok:
            s2.to_ts(save=True)
            r = row(name) or {}
            return {"name": name, "pid": pid, "kind": "landed", "body": r.get("mainBody"), "slot": slot.get("internalName"),
                    "bodyName": slot.get("displayName"), "lat": r.get("lat"), "lon": r.get("lon"), "alt": v.get("altitude"),
                    "altSaved": r.get("alt"), "parts": a.get("parts"), "crew": r.get("crew"), "crewNames": a.get("crewNames") or []}
        # Tipped over or still rolling: remove it and try another spot.
        s2.to_sc(save=True)
        pg("/remove-vessels", {"prefix": name})
    verdict(key + ".landed", False, "%s did not land whole in %d tries" % (name, tries))
    return None


def orbiting_vessel(name, slot):
    s2.to_sc(save=True)
    ksp.launch_craft("Bug-E Buggy", facility="SPH"); time.sleep(8)
    pid = status()["activeVessel"]["pid"]
    tp("rename", {"name": name})
    pg("/orbit-planet-slot", {"slot": slot["slot"], "meanAnomalyDeg": 211}); time.sleep(6)
    s2.wait_unpacked(30)
    a = active() or {}
    s2.to_ts(save=True)
    r = row(name) or {}
    return {"name": name, "pid": pid, "kind": "orbit", "body": r.get("mainBody"), "slot": slot.get("internalName"), "sma": r.get("sma"),
            "ecc": r.get("ecc"), "parts": a.get("parts"), "situation": r.get("situation")}


def check_back(key, kept):
    """Each vessel left behind is in the flight state where it was; landed ones flown to and settled: height within 10 cm,
    every part, the crew aboard."""
    for v in kept:
        k = key + "." + v["name"]
        r = row(v["name"])
        if r is None:
            verdict(k + ".back", False, "not in the flight state")
            continue
        same_body = r.get("mainBody") == v["body"] and r.get("pid") == v["pid"]
        if v["kind"] == "orbit":
            verdict(k + ".back", same_body and s2.close(r.get("sma"), v["sma"], 1e-6) and abs((r.get("ecc") or 0) - (v["ecc"] or 0)) < 1e-6
                    and r.get("partCount") == v["parts"],
                    "%s on %s, sma %s (was %s), ecc %s (was %s), parts %s (was %s)" % (r.get("situation"), r.get("mainBody"), r.get("sma"), v["sma"],
                                                                                    r.get("ecc"), v["ecc"], r.get("partCount"), v["parts"]))
            continue
        verdict(k + ".back", same_body and r.get("situation") == "LANDED" and abs((r.get("lat") or 0) - (v["lat"] or 0)) < 1e-7
                and abs((r.get("lon") or 0) - (v["lon"] or 0)) < 1e-7 and r.get("partCount") == v["parts"],
                "%s on %s at %.6f,%.6f (was %.6f,%.6f), parts %s (was %s)" % (r.get("situation"), r.get("mainBody"), r.get("lat") or 0, r.get("lon") or 0,
                                                                            v["lat"] or 0, v["lon"] or 0, r.get("partCount"), v["parts"]))
        s2.to_ts(save=True)
        ksp.fly_vessel(v["pid"]); time.sleep(6)
        st = settle()
        a = active() or {}
        d = (st.get("altitude") or 0) - (v["alt"] or 0)
        log(k + ".flown", {"altitude": st.get("altitude"), "was": v["alt"], "dAltM": d, "situation": st.get("situation"), "parts": a.get("parts"),
                           "crewNames": a.get("crewNames"), "heightFromTerrain": st.get("heightFromTerrain"), "unsettled": st.get("unsettled")})
        verdict(k + ".height", st.get("situation") == "LANDED" and abs(d) <= 0.10, "altitude %s, landed at %s: %+.3f m" % (st.get("altitude"), v["alt"], d))
        verdict(k + ".parts", a.get("parts") == v["parts"], "%s parts (was %s)" % (a.get("parts"), v["parts"]))
        if v.get("crewNames"):
            verdict(k + ".crewAboard", sorted(a.get("crewNames") or []) == sorted(v["crewNames"]), "%s (was %s)" % (a.get("crewNames"), v["crewNames"]))
        s2.shot(k.replace(".", "-"))
        s2.to_ts(save=True)


def fly_trav(name=None):
    s2.fly(name or TRAV)
    s2.clear_nodes()


def escape():
    r = tp("teleport", dict(ESCAPE))
    s2.wait_unpacked(30)
    time.sleep(1)
    return r


def trip(key, star, kind, mode, how="Jump"):
    t0 = time.time()
    t = s2.check_trip(key, star, kind, mode, how=how)
    s2.R.setdefault("wall", {})[key] = round(time.time() - t0, 1)
    return t


# ------------------------------------------------------------------ setup and pick

def setup():
    fresh_copy(SOURCE, SAVE)
    set_save(SAVE)
    ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(8)
    guard()
    if s7.group_system(1):
        s7.unload(1)
    s7.materialize(L, 0)
    crew = s2.ensure_crew(1)
    s2.launch("Kerbal X", "VAB", crew=crew)
    s2.kerbin_orbit()
    pid = tp("rename", {"name": TRAV}).get("pid")
    s2.to_ts(save=True)
    log("setup", {"systems": {0: s7.group_system(0), 1: s7.group_system(1)}, "traveller": pid, "crew": crew,
                  "vessels": len(s2.state().get("vessels", [])), "parked": len(s2.galaxy().get("parked") or [])})
    verdict("setup.ready", s7.group_system(0) == L and s7.group_system(1) is None and pid is not None,
            "group 0 %s, group 1 %s, traveller %s" % (s7.group_system(0), s7.group_system(1), pid))


def picks_now(timeout=60):
    call("/nav", {"clear": "true"})
    s7.ui(open="true")
    p = s7.wait_tab(lambda p: p.get("picks"), timeout)
    s7.ui(open="false")
    return [x for x in (p.get("picks") or []) if not x.get("favorite")]


def pick():
    use(SAVE)
    s2.to_ts()
    if s7.group_system(1):
        s7.unload(1)
    near = sorted((x for x in picks_now() if 0.01 < (x.get("ly") or 99) <= 20 and x.get("id") not in (L, G)), key=lambda x: x.get("ly"))
    log("pick.nearest", near[:12])
    chosen, seen = [], []
    for c in near[:10]:
        m = s7.materialize(c["id"], 0)
        solid = solid_slots(0)
        seen.append({"id": c["id"], "name": c.get("name"), "ly": c.get("ly"), "load": m, "solid": [s.get("displayName") for s in solid],
                     "bodies": len([s for s in slots_shown(0) if s.get("role") not in ("ProxyStar", "CompanionStar")])})
        if solid:
            chosen.append(c)
        if len(chosen) == 2:
            break
    s7.materialize(L, 0)
    log("pick.seen", seen)
    if len(chosen) < 2:
        verdict("pick.found", False, "fewer than two systems with a solid body within 20 ly: %s" % seen)
        return
    s2.R["pick"] = {"A": chosen[0]["id"], "B": chosen[1]["id"], "Aname": chosen[0].get("name"), "Bname": chosen[1].get("name"),
                    "Aly": chosen[0].get("ly"), "Bly": chosen[1].get("ly")}
    log("pick", s2.R["pick"])
    verdict("pick.found", True, "A %s (%.2f ly), B %s (%.2f ly)" % (chosen[0].get("name"), chosen[0].get("ly"), chosen[1].get("name"), chosen[1].get("ly")))


def ab():
    p = s2.R.get("pick")
    if not p:
        raise SystemExit("Run pick first.")
    return p["A"], p["B"]


# ------------------------------------------------------------------ round

def round_trip():
    use(SAVE)
    A, B = ab()
    mark = ksp.mark("p4x-round")
    s2.pin_group0()
    settings(reset=True)
    if s7.group_system(1):
        s7.unload(1)
    try:
        fly_trav()
        if active().get("star") != "Sun" or abs((active().get("altitude") or 0) - s2.KERBIN_ALT) > 5_000:
            s2.kerbin_orbit()
        trav_crew = active().get("crewNames") or []
        watch = list(trav_crew)
        assigned("round.start", watch)

        # Leg 1: home -> A by jump; A's system replaces L in group 0 (L's vessels parked).
        trip("round.1.homeToA", A, "ReskinInsert", "scene")
        bodies = solid_slots(0)
        probe = orbiting_vessel("P4X-A-probe", bodies[0] if bodies else slots_shown(0)[1])
        rover = landed_vessel("round.1.rover", "P4X-A-rover", "Bug-E Buggy", "SPH")
        kept_a = [v for v in (probe, rover) if v]
        log("round.1.left", kept_a)
        verdict("round.1.leftInA", len(kept_a) == 2 and all(v.get("body") for v in kept_a),
                ["%s %s on %s" % (v["name"], v["kind"], v.get("bodyName") or v.get("body")) for v in kept_a])
        main_menu_reload("round.1", watch)

        # Leg 2: A -> B by cruise (its own group: the hop and the soft reload; A's vessels parked).
        fly_trav()
        escape()
        chk = s2.plan(B, how="Cruise").get("check") or {}
        raised = False
        if not chk.get("canStart") and any("the limit is" in r for r in chk.get("reasons") or []):
            settings(maxTripDurationS=LONG_TRIPS)
            raised = True
        log("round.2.cruisePlan", {"distanceLy": chk.get("distanceLy"), "plan": chk.get("plan"), "reasons": chk.get("reasons"), "limitRaised": raised})
        record("round.2.cruise", "A -> B %.2f ly; trip limit raised for this leg: %s" % (chk.get("distanceLy") or -1, raised))
        trip("round.2.AToB", B, "ReskinInsert", "reload", how="Cruise")
        settings(reset=True)
        lander = landed_vessel("round.2.lander", "P4X-B-lander", "Two-Stage Lander", "VAB", crewed=True, height=15, gear=True)
        kept_b = [lander] if lander else []
        watch += (lander or {}).get("crewNames") or []
        log("round.2.left", kept_b)
        verdict("round.2.leftInB", bool(lander) and bool(lander.get("crewNames")), lander)
        main_menu_reload("round.2", watch)

        # Leg 3: B -> home by jump (an Insert: B stays loaded).
        fly_trav()
        trip("round.3.BToHome", "kerbol", "Insert", "scene")
        assigned("round.3", watch)
        ledger_clean("round.3")
        main_menu_reload("round.3", watch)

        # Leg 4: home -> A again: B's lander parked, A's probe and rover back.
        fly_trav()
        trip("round.4.homeToA", A, "ReskinInsert", "scene")
        check_back("round.4", kept_a)
        par = {p.get("name"): p.get("system") for p in s2.galaxy().get("parked") or []}
        verdict("round.4.landerParked", lander is not None and par.get(lander["name"]) == B, "parked: %s" % par.get((lander or {}).get("name")))
        assigned("round.4", watch)
        main_menu_reload("round.4", watch)

        # Leg 5: A -> B by jump (the soft reload): A's parked, the lander back with its crew.
        fly_trav()
        trip("round.5.AToB", B, "ReskinInsert", "reload")
        check_back("round.5", kept_b)
        par = {p.get("name"): p.get("system") for p in s2.galaxy().get("parked") or []}
        verdict("round.5.AParked", all(par.get(v["name"]) == A for v in kept_a), {v["name"]: par.get(v["name"]) for v in kept_a})
        assigned("round.5", watch)
        main_menu_reload("round.5", watch)

        # Leg 6: B -> home.
        fly_trav()
        trip("round.6.BToHome", "kerbol", "Insert", "scene")
        assigned("round.6", watch)
        ledger_clean("round.6")
        s2.kerbin_orbit()
        s2.to_ts(save=True)
    finally:
        s2.unpin()
        settings(reset=True)
    errs = s2.errors_since(mark)
    log("round.errors", errs)
    verdict("round.noExceptions", not s2.exceptions(errs), s2.exceptions(errs)[:3])
    verdict("round.noPqsRestarts", not s2.pqs_restarts(errs), s2.pqs_restarts(errs)[:3])


# ------------------------------------------------------------------ saves (p4step4's quick on pgexit)

def saves():
    use(SAVE)
    keep = (s2.R, s2.JSON, s2.OUT)
    import p4step4   # noqa: E402  (its import resets p4step2's results: put ours back)
    s2.R, s2.JSON, s2.OUT = keep
    p4step4.quick()


# ------------------------------------------------------------------ gap (O19d)

def cross(key, name, direction):
    """A Bug-E Buggy put on a straight pass across group 0's ProxyStar SOI boundary (teleport shape gap), then warped
    past it: where it was before and after."""
    s2.to_sc(save=True)
    ksp.launch_craft("Bug-E Buggy", facility="SPH"); time.sleep(8)
    pid = tp("rename", {"name": name}).get("pid")
    s2.kerbin_orbit()
    proxy = next((s for s in s7.slots(0) if s.get("role") == "ProxyStar"), {})
    if s2.root_build() and proxy.get("bodyName"):
        # Real scale (flying plan FD17): with the root anchored at home the star is about 1e18 m from it, and a near-straight
        # path about the root that far out is placed and kept billions of metres off along the line (inbound crossed 2 s
        # after the teleport, not 1e5 s; outbound came back into the sphere). Players reach a star by a trip or a drive,
        # which move the root there; so the probe goes into the star's sphere first and flight is loaded again, and the
        # root anchors on that star (R2), about 1e13 m from it.
        tp("teleport", {"shape": "circular", "body": proxy["bodyName"], "altitudeM": 1e11, "watchS": 5})
        s2.wait_unpacked(30)
        s2.to_ts(save=True)
        ksp.fly_vessel(pid); time.sleep(6)
        s2.wait_unpacked(30)
    soi = proxy.get("soi") or 4e12
    dist = soi + 2e9 if direction == "inbound" else soi - 2e9
    t = tp("teleport", {"shape": "gap", "direction": direction, "group": 0, "distanceM": dist, "speedMps": 20000, "watchS": 5})
    s2.wait_unpacked(30)
    time.sleep(2)
    a0 = active()
    g = t.get("gap") or {}
    ut0 = travel().get("ut") or 0
    # Stock's warp-to; near the boundary stock itself drops the rate ("Orbit event imminent"), so this waits for the
    # vessel's main body to change (or the target time), not for a fixed time.
    w = ksp.warp(seconds=max(600.0, 3.0 * (g.get("secondsToBoundary") or 1e5)))
    t0, reached = time.time(), False
    while time.time() - t0 < 600:
        time.sleep(3)
        try:
            if (active() or {}).get("mainBody") != a0.get("mainBody"):
                reached = True
                break
        except Exception:
            pass
    try:
        ksp.warp(stop=True)
    except Exception:
        pass
    time.sleep(3)
    a1 = active()
    events = tp("last").get("soiEvents")
    log(key, {"teleport": {k: t.get(k) for k in ("message", "reason", "gap")}, "before": {k: a0.get(k) for k in ("mainBody", "star", "situation")},
              "warp": w, "crossedAfterRealS": round(time.time() - t0, 1) if reached else None, "skippedS": (travel().get("ut") or 0) - ut0, "after": {k: a1.get(k) for k in ("mainBody", "star", "situation", "sma", "ecc")}, "soiEvents": events})
    return pid, a0, a1


def gap():
    use(SAVE)
    mark = ksp.mark("p4x-gap")
    if s7.group_system(1):
        s7.unload(1)
    s7.materialize(L, 0)
    s2.unpin()
    s2.to_sc(save=True)
    pg("/remove-vessels", {"prefix": "P4X-gap"})      # an earlier run's probes
    # Outside a star's sphere a ship orbits Kerbol; with the moving root (flying plan FD17, FD18) it orbits the root.
    outside = "PGOrigin" if s2.root_build() else "Sun"

    # Inbound: from a Kerbol path into the ProxyStar's sphere.
    pid, a0, a1 = cross("gap.in", "P4X-gap-in", "inbound")
    verdict("gap.in.startedHome", a0.get("mainBody") == outside and a0.get("star") == "Sun", "%s, star %s" % (a0.get("mainBody"), a0.get("star")))
    verdict("gap.in.crossed", a1.get("mainBody") == "PGSlot00" and a1.get("star") == "PGSlot00", "%s, star %s" % (a1.get("mainBody"), a1.get("star")))
    s2.shot("gap-in")
    s2.to_ts(save=True)
    s7.materialize(G, 0)
    par = {p.get("name"): p.get("system") for p in s2.galaxy().get("parked") or []}
    verdict("gap.in.parkedWithL", par.get("P4X-gap-in") == L and row("P4X-gap-in") is None, "parked under %s" % par.get("P4X-gap-in"))
    s7.materialize(L, 0)
    r = row("P4X-gap-in") or {}
    verdict("gap.in.restored", r.get("mainBody") == "PGSlot00" and r.get("pid") == pid, "%s (%s)" % (r.get("mainBody"), r.get("situation")))

    # Outbound: from inside the sphere out into Kerbol's.
    pid2, b0, b1 = cross("gap.out", "P4X-gap-out", "outbound")
    verdict("gap.out.startedInL", b0.get("mainBody") == "PGSlot00", "%s, star %s" % (b0.get("mainBody"), b0.get("star")))
    verdict("gap.out.crossed", b1.get("mainBody") == outside and b1.get("star") == "Sun", "%s, star %s" % (b1.get("mainBody"), b1.get("star")))
    s2.to_ts(save=True)
    s7.materialize(G, 0)
    r = row("P4X-gap-out") or {}
    par = {p.get("name"): p.get("system") for p in s2.galaxy().get("parked") or []}
    verdict("gap.out.notParked", r.get("mainBody") == outside and "P4X-gap-out" not in par, "%s; parked %s" % (r.get("mainBody"), par.get("P4X-gap-out")))
    s7.materialize(L, 0)
    r = row("P4X-gap-out") or {}
    verdict("gap.out.stillHome", r.get("mainBody") == outside and r.get("pid") == pid2, r.get("mainBody"))
    ledger_clean("gap")
    errs = s2.errors_since(mark)
    log("gap.errors", errs)
    verdict("gap.noExceptions", not s2.exceptions(errs), s2.exceptions(errs)[:3])


# ------------------------------------------------------------------ repeat and budgets

def slope(points):
    """Least-squares growth of (x, MB) readings per unit of x, or None with fewer than three."""
    if len(points) < 3:
        return None
    n = len(points)
    mx = sum(x for x, _ in points) / n
    my = sum(y for _, y in points) / n
    den = sum((x - mx) ** 2 for x, _ in points)
    return sum((x - mx) * (y - my) for x, y in points) / den if den else None


def rss_mb():
    """The KSP process's resident memory from /proc (Process.WorkingSet64 and PrivateMemorySize64 read 0 under Wine)."""
    root = os.path.realpath(ksp.root)
    for pid in os.listdir("/proc"):
        if not pid.isdigit():
            continue
        try:
            if open("/proc/%s/comm" % pid).read().strip() != "KSP_x64.exe" or os.path.realpath(os.readlink("/proc/%s/cwd" % pid)) != root:
                continue
            for line in open("/proc/%s/status" % pid):
                if line.startswith("VmRSS:"):
                    return round(int(line.split()[1]) / 1024, 1)
        except OSError:
            continue
    return None


def gc():
    pg("/gc", {}); time.sleep(1)
    m = pg("/gc", {}).get("memory") or {}
    r = {k: round(m[k] / 1048576, 1) for k in ("monoUsed", "monoHeap", "unityAllocated", "unityReserved") if k in m}
    r["rssMb"] = rss_mb()
    try:
        # Unity objects by type (Dev/MemProbe.cs, since P4-1): counts and estimated native sizes.
        u = pg("/mem", {})
        r["gcCount"] = u.get("gcCount")
        r["unity"] = u.get("kinds")
        r["repeatedTextures"] = (u.get("repeatedTextures") or [])[:8]
        r["repeatedMaterials"] = (u.get("repeatedMaterials") or [])[:12]
    except Exception as e:
        r["memError"] = str(e)[:200]
    return r


def wait_reload(prev, timeout=180):
    t0 = time.time()
    while time.time() - t0 < timeout:
        time.sleep(2)
        try:
            if s2.scene_now() != "FLIGHT":
                continue
            lst = pg("/travel/probe/last") or {}
        except Exception:
            continue
        a = lst.get("arrival")
        if lst.get("pendingArrival") is None and a and json.dumps(a, sort_keys=True, default=str) != prev:
            return a
    return None


def at_home():
    """The traveller on a Kerbin orbit, L in group 0 (so a trip to BIG_X or BIG_Y re-skins), group 1 empty."""
    fly_trav()
    if active().get("star") != "Sun":
        trip("pre.home", "kerbol", "Insert", "scene")
    s2.kerbin_orbit()
    if s7.group_system(0) != L or s7.group_system(1):
        s2.to_ts(save=True)
        if s7.group_system(1):
            s7.unload(1)
        s7.materialize(L, 0)
        fly_trav()


def stock_reloads(n=10):
    """Stock's cost per scene change: n plain flight reloads of the same vessel and scene (no re-skin), Mono after a GC
    before the first and after every second one."""
    base = [{"after": 0, **gc()}]
    for j in range(1, n + 1):
        prev = json.dumps(tp("last").get("arrival"), sort_keys=True, default=str)
        tp("reload", {"orbit": "keep", "rot": "keep"})
        wait_reload(prev)
        s2.wait_unpacked(40)
        time.sleep(2)
        if j % 2 == 0:
            base.append({"after": j, **gc()})
    return base


def repeat():
    use(SAVE)
    s2.pin_group0()
    settings(reset=True)
    mark = ksp.mark("p4x-repeat")
    mem = []
    try:
        at_home()
        trip("repeat.00.homeToX", BIG_X, "ReskinInsert", "scene")
        mem.append({"after": 0, **gc()})
        for i in range(1, 21):
            dest = BIG_Y if i % 2 else BIG_X
            trip("repeat.%02d" % i, dest, "ReskinInsert", "reload")
            if i % 2 == 0:
                mem.append({"after": i, **gc()})
                log("repeat.memory", mem)
        # Stock's cost per scene change: plain flight reloads of the same vessel in X (no re-skin).
        base = stock_reloads()
        log("repeat.baseline", base)
        trip("repeat.home", "kerbol", "Insert", "scene")
        s2.kerbin_orbit()
        s2.to_ts(save=True)
    finally:
        s2.unpin()
    errs = s2.errors_since(mark)
    trips_ = [k for k in s2.R if re.match(r"repeat\.\d\d$", k)]
    total = [(s2.R[k].get("last") or {}).get("totalMs") for k in trips_]
    log("repeat.summary", {"trips": len(trips_), "totalMs": total, "memory": mem, "baseline": base})
    mono = [(m["after"], m["monoUsed"]) for m in mem if "monoUsed" in m]
    bmono = [(m["after"], m["monoUsed"]) for m in base if "monoUsed" in m]
    # Growth per trip from the 4th trip on (the first trips warm caches; least squares, a GC reading varies by tens of MB),
    # against stock's growth per plain flight reload.
    per_trip = slope(mono[2:])
    # As in repeatscene: the first plain reloads free what the trips before them left, so stock's growth is read from the
    # second reading on and capped (STOCK_RELOAD_CAP_MB). Read over all readings, run 1 of 2026-12-13 failed by 0.2 MB
    # (14.2 per trip against 9.0); from the second reading the control was 10.1 and 10.3 MB in the two runs.
    per_reload = slope(bmono[1:])
    if per_reload is not None:
        per_reload = min(per_reload, STOCK_RELOAD_CAP_MB)
    record("repeat.memory", "Mono after GC every 2nd trip: %s MB; per trip (from trip 4) %s MB; stock flight reload %s MB per reload (%s)" % (
        [m for _, m in mono], None if per_trip is None else round(per_trip, 1), None if per_reload is None else round(per_reload, 1), [m for _, m in bmono]))
    verdict("repeat.memory", per_trip is not None and per_reload is not None and per_trip <= max(per_reload, 0) + 5.0,
            "per trip %s MB, per stock reload %s MB (allowance 5 MB)" % (None if per_trip is None else round(per_trip, 1), None if per_reload is None else round(per_reload, 1)))
    verdict("repeat.allArrived", len(trips_) == 20 and all((s2.R[k].get("last") or {}).get("state") == "arrived" for k in trips_),
            "%d trips" % len(trips_))
    verdict("repeat.noExceptions", not s2.exceptions(errs), s2.exceptions(errs)[:3])
    verdict("repeat.noPqsRestarts", not s2.pqs_restarts(errs), s2.pqs_restarts(errs)[:3])


# The most of stock's growth per flight reload that repeatscene's allowance takes from its same-session control. Read
# from the second reading on, stock's growth per reload was 3.2-13.2 MB in seven earlier sessions (P4 step 8; the R42 and
# P4-1 runs of 2026-12-12, test-output/fixes/; PR #29's run 10.2 MB, 9.2 MB over all readings; flying step 6 5.8 MB). A
# leak of ours that also grew every plain reload would raise the control with it; the cap keeps the allowance at most
# 20 MB per trip, so R42 (60.8 MB per trip here, 121.6 per re-skin) and P4-1 (61.6 MB per trip here; 34.7 per trip
# in `repeat`) fail at any control.
STOCK_RELOAD_CAP_MB = 15.0


def repeatscene():
    """20 in-scene re-skins (group 0 pinned): home -> X, X -> home, home -> Y, Y -> home, ten times; Mono after a GC after
    each round of four trips, then stock's growth per flight reload in the same session (stock_reloads, as in `repeat`).
    The players' usual re-skin (the reload fallback is `repeat`); since the moving root (FD19) each of these trips reloads
    flight too."""
    use(SAVE)
    s2.pin_group0()
    settings(reset=True)
    mark = ksp.mark("p4x-repeatscene")
    mem, base = [], []
    try:
        at_home()
        mem.append({"after": 0, **gc()})
        for n in range(1, 11):
            trip("repeatscene.%02d.homeToX" % n, BIG_X, "ReskinInsert", "scene")
            trip("repeatscene.%02d.XToHome" % n, "kerbol", "Insert", "scene")
            trip("repeatscene.%02d.homeToY" % n, BIG_Y, "ReskinInsert", "scene")
            trip("repeatscene.%02d.YToHome" % n, "kerbol", "Insert", "scene")
            mem.append({"after": n, **gc()})
            log("repeatscene.memory", mem)
        s2.kerbin_orbit()
        base = stock_reloads()
        log("repeatscene.baseline", base)
        s2.to_ts(save=True)
    finally:
        s2.unpin()
    errs = s2.errors_since(mark)
    keys = [k for k in s2.R if re.match(r"repeatscene\.\d\d\.\w+$", k)]
    mono = [(m["after"], m["monoUsed"]) for m in mem if "monoUsed" in m]
    bmono = [(m["after"], m["monoUsed"]) for m in base if "monoUsed" in m]
    per_round = slope(mono[2:])
    # The old allowance, 5 MB per re-skin, was set when these trips stayed in the flight scene (P4 step 8: 2.4 MB per
    # re-skin). Since the moving root every trip reloads flight (flying plan FD19), these too, and each grows Mono about
    # as much as one of `repeat`'s reload trips (PR #29's run: 12.3 MB per trip here, 12.2 there, stock 9.2-10.2 per
    # reload). So each trip of a round (2 re-skins, 2 inserts) is held to what `repeat` allows a reload trip: stock's
    # growth per flight reload + 5 MB; a re-skin with its insert gets twice that. The first plain reloads free what the
    # trips before them left (Mono fell 67-158 MB over the first two in five of seven earlier sessions), so stock's growth
    # is read from the second reading on.
    per_reload = slope(bmono[1:])
    per_trip = None if per_round is None else per_round / 4
    stock = None if per_reload is None else min(max(per_reload, 0.0), STOCK_RELOAD_CAP_MB)
    allow = None if stock is None else stock + 5.0
    drop = round(bmono[1][1] - bmono[0][1], 1) if len(bmono) > 1 else None
    rnd = lambda v, k=1.0: None if v is None else round(v * k, 1)
    record("repeatscene.memory", "Mono after GC after each round of 2 re-skins and 2 inserts: %s MB; per round (from round 2, least squares) %s MB; "
           "stock flight reload %s MB per reload from the 2nd reading (%s; %s MB across the first 2 reloads)" % (
               [m for _, m in mono], rnd(per_round), rnd(per_reload), [m for _, m in bmono], drop))
    verdict("repeatscene.memory", per_trip is not None and allow is not None and per_trip <= allow,
            "per re-skin %s MB, per trip %s MB; stock reload %s MB (used %s, capped at %s) + 5 MB: allowance %s MB per trip, %s per re-skin" % (
                rnd(per_round, 0.5), rnd(per_trip), rnd(per_reload), rnd(stock), STOCK_RELOAD_CAP_MB, rnd(allow), rnd(allow, 2.0)))
    verdict("repeatscene.allArrived", len(keys) == 40 and all((s2.R[k].get("last") or {}).get("state") == "arrived" for k in keys), "%d trips" % len(keys))
    verdict("repeatscene.noExceptions", not s2.exceptions(errs), s2.exceptions(errs)[:3])
    verdict("repeatscene.noPqsRestarts", not s2.pqs_restarts(errs), s2.pqs_restarts(errs)[:3])


def trip_times(key):
    last = (s2.R.get(key) or {}).get("last") or {}
    steps = last.get("stepMs") or {}
    saves_ms = sum(v for k, v in steps.items() if k in ("Backup", "Commit"))
    main = sum(steps.values())
    return {"totalMs": last.get("totalMs"), "loadMs": last.get("loadMs"), "stepsMs": round(main, 1), "stepsWithoutSavesMs": round(main - saves_ms, 1),
            "savesMs": round(saves_ms, 1), "applyMs": steps.get("Apply"), "steps": steps, "mode": last.get("mode"), "wallS": (s2.R.get("wall") or {}).get(key)}


def tab_cost(key, seconds):
    s7.ui(resetStats="true")
    time.sleep(seconds)
    p = s7.ui().get("panel") or {}
    polls = p.get("polls") or 0
    r = {"seconds": seconds, "rebuilds": p.get("rebuilds"), "polls": polls, "pollMsMean": (p.get("pollMsTotal") or 0) / polls if polls else None,
         "pollMsMax": p.get("pollMsMax"), "checkMs": p.get("checkMs"), "checkMsMax": p.get("checkMsMax")}
    log(key, r)
    return r


def budgets():
    use(SAVE)
    s2.pin_group0()
    settings(reset=True)
    try:
        at_home()
        # The Travel tab while nothing changes: a destination set (the trip check every 0.5 s), then none (the picks).
        call("/nav", {"destination": L})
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
                "rebuilds in 20 s with a destination: %s; in 10 s with the picks: %s" % (with_dest["rebuilds"], no_dest["rebuilds"]))
        verdict("budgets.tab.pollCheap", (with_dest["pollMsMean"] or 1) < 0.5 and (no_dest["pollMsMean"] or 1) < 0.1,
                "Poll per frame: %.4f ms mean with a destination (max %.2f ms, the check %.2f ms every 0.5 s), %.4f ms with the picks" % (
                    with_dest["pollMsMean"] or -1, with_dest["pollMsMax"] or -1, with_dest["checkMsMax"] or -1, no_dest["pollMsMean"] or -1))
        verdict("budgets.tab.closedIdle", closed["polls"] == 0, "%s polls while closed" % closed["polls"])

        # Trips on 31-body systems: two in-scene re-skins and a reload trip.
        trip("budgets.homeToX", BIG_X, "ReskinInsert", "scene")
        trip("budgets.XToHome", "kerbol", "Insert", "scene")
        trip("budgets.homeToY", BIG_Y, "ReskinInsert", "scene")
        trip("budgets.YToX", BIG_X, "ReskinInsert", "reload")
        trip("budgets.XToHome2", "kerbol", "Insert", "scene")
        s2.kerbin_orbit()
        s2.to_ts(save=True)
    finally:
        s2.unpin()
    times = {k: trip_times("budgets." + k) for k in ("homeToX", "XToHome", "homeToY", "YToX", "XToHome2")}
    rep = [trip_times(k) for k in sorted(s2.R) if re.match(r"repeat\.\d\d$", k)]
    log("budgets.times", {"trips": times, "repeat": rep})
    scene_trips = [times[k] for k in ("homeToX", "homeToY")]
    reload_trips = [times["YToX"]] + [r for r in rep if r.get("mode") == "reload"]
    verdict("budgets.apply", all((t["applyMs"] or 1e9) <= 1000 for t in scene_trips + reload_trips),
            "the re-skin (Apply) of 31-body systems: in scene %s ms, on reload trips max %s ms" % (
                [t["applyMs"] for t in scene_trips], max((t["applyMs"] or 0) for t in reload_trips) if reload_trips else None))
    verdict("budgets.mainThread", all((t["stepsMs"] or 1e9) <= 1000 for t in scene_trips + reload_trips),
            "in-scene re-skins %s ms (apply %s, saves %s); reload trips before the load: max %s ms" % (
                [t["stepsMs"] for t in scene_trips], [t["applyMs"] for t in scene_trips], [t["savesMs"] for t in scene_trips],
                max((t["stepsMs"] or 0) for t in reload_trips) if reload_trips else None))
    verdict("budgets.wholeTrip", all((t["totalMs"] or 1e9) <= 6000 for t in scene_trips + reload_trips),
            "in-scene %s ms; reload trips engage to flight max %s ms (load %s ms)" % (
                [round(t["totalMs"] or 0) for t in scene_trips], max(round(t["totalMs"] or 0) for t in reload_trips) if reload_trips else None,
                max(round(t["loadMs"] or 0) for t in reload_trips) if reload_trips else None))


# ------------------------------------------------------------------ career

def career():
    fresh_copy(CAREER_SOURCE, CAREER)
    set_save(CAREER)
    ksp.load_save(CAREER, scene="TRACKSTATION"); time.sleep(8)
    guard()
    if s7.world().get("mode") != "CAREER":
        raise SystemExit("saves/%s is not a career game." % CAREER)
    A, B = ab()
    mark = ksp.mark("p4x-career")
    if s7.group_system(1):
        s7.unload(1)
    s7.materialize(L, 0)
    crew = s2.ensure_crew(1)
    s2.launch("Kerbal X", "VAB", crew=crew)
    s2.kerbin_orbit()
    tp("rename", {"name": CTRAV})
    s2.to_ts(save=True)
    s2.pin_group0()
    try:
        fly_trav(CTRAV)
        names = active().get("crewNames") or []
        crew0 = s7.crew_rows(names)
        verdict("career.crewed", bool(names) and all(r.get("status") == "Assigned" for r in crew0.values()), crew0)

        # 1. home -> A: A's star flyby is a World First (paid).
        f0 = s7.funds()
        trip("career.1.homeToA", A, "ReskinInsert", "scene")
        time.sleep(4)
        p = s7.progress()
        f1 = s7.funds()
        star_a = s7.tree(p, "PGSlot00")
        verdict("career.1.starFlyby", star_a.get("flyby") in ("reached", "complete"), star_a)
        verdict("career.1.starPaid", (f1 or 0) > (f0 or 0), "funds %s -> %s" % (f0, f1))
        # A World First in A: a probe orbiting A's first planet or moon.
        body = s7.first_planet(0)
        o = s7.orbit_probe("P4X-C-A-orbit", body["slot"])
        p = s7.progress()
        t_a = s7.tree(p, body["internalName"])
        a_body = body["live"]
        verdict("career.1.orbitRecord", t_a.get("orbitVessel") == "P4X-C-A-orbit", t_a)
        verdict("career.1.orbitPaid", (o["fundsAfter"] or 0) > (o["fundsBefore"] or 0), "funds %s -> %s" % (o["fundsBefore"], o["fundsAfter"]))
        s7.consistent("career.1", p)

        # 2. A -> B: B's star paid; A's records kept in PARKED.
        fly_trav(CTRAV)
        f0 = s7.funds()
        trip("career.2.AToB", B, "ReskinInsert", "reload")
        time.sleep(4)
        p = s7.progress()
        f1 = s7.funds()
        star_b = s7.tree(p, "PGSlot00")
        kept = s7.record_of(p, A, a_body)
        verdict("career.2.starFlyby", star_b.get("flyby") in ("reached", "complete") and star_b.get("bodyTree") and star_b.get("inTree"), star_b)
        verdict("career.2.starPaid", (f1 or 0) > (f0 or 0), "funds %s -> %s" % (f0, f1))
        # Arriving is not escaping: the reload's SOI change runs from the hop's Kerbol orbit to B's star, never from == to
        # (stock's CelestialBodyEscape awards "Escape <body>" for any SOI change from its body).
        verdict("career.2.noEscapeOfB", star_b.get("escape") not in ("reached", "complete"), "B's star: escape %s" % star_b.get("escape"))
        verdict("career.2.AKept", (kept or {}).get("orbitVessel") == "P4X-C-A-orbit", kept)
        verdict("career.2.slotNotA", s7.tree(p, body["internalName"]).get("orbitVessel") != "P4X-C-A-orbit", s7.tree(p, body["internalName"]))
        s7.consistent("career.2", p)

        # 3. B -> home: crew unchanged; both systems' records kept.
        trip("career.3.BToHome", "kerbol", "Insert", "scene")
        verdict("career.3.crew", s7.crew_rows(names) == crew0, {"before": crew0, "now": s7.crew_rows(names)})

        # 4. home -> A: A's records back on its slot, B's kept; nothing A already holds is reached (and paid) again.
        f0 = s7.funds()
        m4 = ksp.mark("p4x-career4")
        trip("career.4.homeToA", A, "ReskinInsert", "scene")
        time.sleep(4)
        p = s7.progress()
        f1 = s7.funds()
        reached4 = re.findall(r"\[Progress Node Reached\]: (\S+)", ksp.log_since(m4))
        sl = s7.slot_showing(a_body)
        back = s7.tree(p, sl["internalName"]) if sl else {}
        verdict("career.4.ARestored", back.get("orbitVessel") == "P4X-C-A-orbit", back)
        verdict("career.4.BKept", any(b.get("id") for b in s7.parked_records(p, B)), s7.parked_records(p, B))
        star_a2 = s7.tree(p, "PGSlot00")
        record("career.4.reached", "nodes reached on the way back to A: %s; funds %s -> %s; A's star now %s" % (
            reached4, f0, f1, {k: star_a2.get(k) for k in ("flyby", "escape", "orbit")}))
        verdict("career.4.notReachedAgain", "Flyby" not in reached4 and "PGSlot00" not in reached4 and star_a2.get("flyby") in ("reached", "complete"),
                "reached on the way: %s (A's star flyby was held already)" % reached4)
        s7.consistent("career.4", p)

        # 5. A -> home, save and reload: the records in the file.
        trip("career.5.AToHome", "kerbol", "Insert", "scene")
        verdict("career.5.crew", s7.crew_rows(names) == crew0, {"before": crew0, "now": s7.crew_rows(names)})
        s2.kerbin_orbit()
        s7.reload_save()
        f = s7.saved_progress()
        sl = s7.slot_showing(a_body)
        verdict("career.5.file", sl is not None and f["progress"].get(sl["internalName"]) == "P4X-C-A-orbit" and bool(f["parked"].get(B)),
                {"slot": sl and sl.get("internalName"), "progress": f["progress"], "parkedB": f["parked"].get(B)})
    finally:
        s2.unpin()
    errs = s2.errors_since(mark)
    log("career.errors", errs)
    verdict("career.noExceptions", not s2.exceptions(errs), s2.exceptions(errs)[:3])
    # p4step7's contracts check (L in group 0, G in group 1, 30 days at the Space Center).
    s7.contracts()


# ------------------------------------------------------------------ M1 swap regression

def m1swap():
    use(SAVE)
    s2.unpin()
    if s7.group_system(1):
        s7.unload(1)
    s7.materialize(L, 0)
    s2.to_sc(save=True)
    ksp.launch_craft("Bug-E Buggy", facility="SPH"); time.sleep(8)
    pid = tp("rename", {"name": "P4X-m1"}).get("pid")
    pg("/orbit-planet-slot", {"slot": 1}); time.sleep(6)
    s2.wait_unpacked(30)
    a0 = active()
    mark = ksp.mark("p4x-m1swap")
    sw = pg("/swap", {"mode": "SwapABA"})
    step = None
    for _ in range(90):
        time.sleep(2)
        try:
            step = (status().get("swap") or {}).get("step")
        except Exception:
            continue
        if step in ("Done", "Failed"):
            break
    time.sleep(5)
    a1 = s2.wait_unpacked(40)
    text = ksp.log_since(mark)
    fin = re.findall(r"Swap SwapABA finished in (\d+) ms total", text)
    errs = s2.errors_since(mark)
    log("m1swap", {"start": sw, "step": step, "totalMs": int(fin[-1]) if fin else None, "before": {k: a0.get(k) for k in ("mainBody", "sma", "ecc")},
                   "after": {k: a1.get(k) for k in ("pid", "mainBody", "sma", "ecc", "packed")}, "current": s2.current(), "errors": errs})
    verdict("m1swap.done", step == "Done", "%s in %s ms" % (step, fin[-1] if fin else None))
    verdict("m1swap.vessel", a1.get("pid") == pid and a1.get("mainBody") == a0.get("mainBody") and s2.close(a1.get("sma"), a0.get("sma"), 1e-6),
            "%s sma %s -> %s" % (a1.get("mainBody"), a0.get("sma"), a1.get("sma")))
    verdict("m1swap.loaded", s2.current() == L, s2.current())
    verdict("m1swap.noExceptions", not s2.exceptions(errs), s2.exceptions(errs)[:3])
    s2.to_sc(save=True)
    pg("/remove-vessels", {"prefix": "P4X-m1"})
    s2.to_ts(save=True)


CASE_FNS = {"setup": setup, "pick": pick, "round": round_trip, "saves": saves, "gap": gap, "repeat": repeat, "repeatscene": repeatscene, "budgets": budgets,
            "career": career, "m1swap": m1swap}

if __name__ == "__main__":
    if not CASES or any(c not in CASE_FNS for c in CASES):
        print(__doc__)
        sys.exit(2)
    st = ksp.state()
    if st.get("save") in s2.FORBIDDEN:
        raise SystemExit("Refusing to run: the loaded save is " + str(st.get("save")) + ".")
    s2.SWITCH_SAVE = SWITCH
    for name in CASES:
        print("=== " + name, flush=True)
        prefixes = (name + ".",) if name != "saves" else ("quick.",)
        old = {k: v for k, v in (s2.R.get("verdicts") or {}).items() if k.startswith(prefixes)}
        for k in old:
            del s2.R["verdicts"][k]
        if old:
            s2.R.setdefault("staleVerdicts", {}).update(old)
        t0 = time.time()
        try:
            CASE_FNS[name]()
        except SystemExit:
            raise
        except Exception as e:
            import traceback
            log(name + ".error", traceback.format_exc()[-1500:])
            verdict(name + ".ran", False, repr(e))
            try:
                call("/travel/fail", {"step": "none"}, tries=3)
                s2.unpin()
            except Exception:
                pass
        s2.R.setdefault("timings", {})[name] = round(time.time() - t0, 1)
        s2.save_results()
    v = s2.R.get("verdicts") or {}
    ran = [k for k in v if any(k.startswith(c + ".") for c in CASES) or ("saves" in CASES and k.startswith("quick."))]
    fails_ = [k for k in ran if not v[k]["pass"]]
    print("DONE; %d PASS, %d FAIL%s" % (len(ran) - len(fails_), len(fails_), (": " + ", ".join(fails_[:25])) if fails_ else ""), flush=True)
