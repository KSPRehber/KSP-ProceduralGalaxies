"""BetterTimeWarp compatibility pass (docs/flying-plan.md step 5, "BetterTimeWarp"): the mod's flight code at the warp rates
of BetterTimeWarpContinued 2.3.13 (GPL; read for behaviour only, reached by reflection through the /btw dev routes).

Runs on `Warp-BTW` (a copy of `Root-1`: Blueshift 1.19.1, plus BetterTimeWarp with ClickThroughBlocker and ToolbarControl)
with a dev build (the /fly4, /fly5 and /btw routes). Save: pgbtw, a fresh copy of the install's pgfly made by `setup` (L in
slot group 0, group 1 empty, the home probe P4T2-home in a Kerbin orbit). Never the owner's saves.

BTW's main addon is KSPAddon(SpaceCentre, once): it starts at the first Space Centre of a session (the script visits it).
BTW's rate sets (its PluginData config): rails sets always have 8 rates, physics sets 4, the first always 1x.
  Standard Warp          1, 5, 10, 50, 100, 1,000, 10,000, 100,000        (stock)
  Five Warp              1, 5, 25, 125, 1,000, 10,000, 100,000, 1,000,000
  Hyper Warp             1, 10, 100, 1,000, 10,000, 100,000, 1,000,000, 10,000,000
  Standard Physics Warp  1, 2, 3, 4                                         (stock)
  Soft Physics Warp      1, 1.25, 1.5, 1.75
  Physics Warp 4-12      1, 4, 8, 12
  Slow-Mo                1, 0.5, 0.25, 0.1                                  (descending)

Cases (each places the ship itself; most use the dev drive, a real velocity at drive speed):
  setup     copy pgfly to pgbtw, load it, find the test stars (about 3.5 ly and 100 ly from home)
  rates     every BTW set selected in turn: stock's warpRates / physicsWarpRates follow it
  switch    a set switch mid-flight: 30 c toward a star 1.5 ly away at 100,000x (Standard, the guard asleep between
            checks), then Hyper Warp and a warp key at the top index (a glide to 10,000,000x): does the guard see it at once
  approach  [--set=NAME] the dev drive at 30 c from home to the near star at the set's top rate: the throttle to 1x,
            each step against what is left, the load at the approach radius, the root move; the drive again: the stop at the
            SOI edge, in at the kept 100 km/s
  rails     rails warp alone at the top rate with a flight record: 0.1 c from 5e15 m: the throttle, the load at the approach
            radius, the reload; then stock's own SOI entry at its "orbit event imminent" rate (warpRates[3])
  course    R19 with no record and no target, at the top rate: the dev drive at 30 c aimed at a star, and rails warp alone
  cap       the course watch's look-ahead at the top rate: 300 c with no record (the look-ahead's 60 ly cap)
  r32       a speed raise under warp (R32, R40) at the top rate, at the set's worst moment (its top rate's step just under a
            tenth of what is left: 2e14 m outside the approach radius at Hyper, 2e13 m at Five, 2e12 m at Standard), 10x and
            30x, applied inside a physics step (as Blueshift's and KSPIE's raises) and between two steps (in Update, as a
            button's handler might: R40)
  physics   physics warp with "Physics Warp 4-12" (12x): the dev drive at 1 c toward an unloaded star; the rates the guard
            picks against the distance left (its physics step)
  slowmo    "Slow-Mo" (physics rates 1, 0.5, 0.25, 0.1) in physics mode with the guard holding: what the hold does
  clock     UT set to 1e11 and 1e12 s, then a short approach at the top rate: times, the drive card's arrival, no errors
  display   R36 at the top rate: the navball and the map at drive speed in the gap (screenshots)
Options: --set=NAME (BTW set for approach, rails, course, r32, clock, display; default Hyper Warp).
Results in PG_TEST_OUT (btw.json, shots/).
"""
import json, os, shutil, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out", "btw"))
os.makedirs(OUT + "/shots", exist_ok=True)
os.environ["PG_TEST_OUT"] = OUT
sys.path.insert(0, HERE)
import p4step2 as s2   # noqa: E402

s2.OUT = OUT
s2.JSON = os.path.join(OUT, "btw.json")
s2.R = json.load(open(s2.JSON)) if os.path.exists(s2.JSON) else {}
log, verdict, call = s2.log, s2.verdict, s2.call
ksp, pg = s2.ksp, s2.pg
R = s2.R

SAVE, SOURCE = "pgbtw", "pgfly"
s2.SAVE = SAVE
SHIP = "P4T2-home"
LY = 9.4607304725808e15
C = 299792458.0
SOI = 4e12
APPROACH = 10 * SOI
SET = next((a.split("=", 1)[1] for a in sys.argv[1:] if a.startswith("--set=")), "Hyper Warp")
TAG = "" if SET == "Hyper Warp" else "-" + SET.split()[0].lower()
CASES = [a for a in sys.argv[1:] if not a.startswith("--")]
STANDARD, STANDARD_PHYS = "Standard Warp", "Standard Physics Warp"


def guard(name=None):
    st = ksp.state()
    if st.get("save") in s2.FORBIDDEN:
        raise SystemExit("Refusing: the loaded save is " + str(st.get("save")) + ".")
    ksp.guard_save([name or SAVE])


s2.guard = guard


def f4():
    return call("/fly4")


def bt():
    return call("/btw")


def shot(name, wait=1.5):
    time.sleep(wait)
    path = os.path.join(OUT, "shots", name + ".png")
    try:
        ksp.screenshot(path, width=1024)
    except Exception as e:
        print("screenshot", name, "failed:", e, flush=True)
    return path


def mark(tag):
    return ksp.mark("btw-" + tag)


KNOWN = ("PQ.GetRightmostCornerPQ", "PQS Kerbin: Restarted", "CheckEncounter failed")


def no_errors(key, m):
    raw = s2.errors_since(m)
    errs = [e for e in raw if ("Exception" in e or e.startswith("[EXC") or e.startswith("[ERR") or "NaN" in e or "Infinity" in e)
            and not any(k in e for k in KNOWN) and not e.startswith("UnityEngine.") and not e.startswith("ModuleManager.")]
    verdict(key + ".noExceptions", not errs, errs[:5])
    return errs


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


def rec(st):
    return st.get("record") or {}


def groups(st=None):
    return (st or f4()).get("groups") or []


def stars():
    return R.get("setup.stars") or {}


def fly_ship(name=SHIP):
    for attempt in range(3):
        try:
            return s2.fly(name)
        except Exception as e:
            print("fly %s failed (%s); retrying" % (name, e), flush=True)
            time.sleep(10)
    return s2.fly(name)


def ensure_btw():
    """BTW's main addon is KSPAddon(SpaceCentre, once): it starts at the first Space Centre of a session and lives on."""
    if bt().get("instance"):
        return True
    s2.scene("SPACECENTER", save=False)
    b, _ = wait(lambda x: x.get("instance") is True, 60, fn=bt)
    time.sleep(2)
    return bool(b and b.get("instance"))


START = "btw-start"   # the save file written by setup: the root at home, group 1 empty, no flight records


def fresh():
    """Back to setup's start (no test star loaded, the root at home, no flight records), then flying the home probe."""
    st = f4()
    test = {x for x in (stars().get("near"), stars().get("near2"), stars().get("far")) if x}
    g = groups(st) if st.get("groups") else []
    clean = (st.get("scene") == "FLIGHT" and not (set(g) & test) and st.get("anchorStar") not in test and not st.get("records")
             and in_flight(st) and (st.get("active") or {}).get("name") == SHIP)
    if clean:
        return st
    if ksp.state().get("gameLoaded"):
        s2.scene("MAINMENU", save=False); time.sleep(4)
    ksp.load_save(SAVE, scene="SPACECENTER", file=START); time.sleep(6)
    guard()
    ensure_btw()
    fly_ship()
    st, _ = wait(in_flight, 90)
    time.sleep(2)
    return st


def ensure_flying():
    if not ksp.state().get("gameLoaded"):
        return fresh()   # a new KSP at the main menu: setup's start save
    ensure_btw()
    st = f4()
    if not in_flight(st) or (st.get("active") or {}).get("name") != SHIP:
        fly_ship()
        st, _ = wait(in_flight, 90)
    return st


def select(name):
    r = call("/btw/select", {"name": name})
    if not r.get("ok"):
        raise SystemExit("BTW set not selected: " + str(r))
    return r


def live_rates(physics=False):
    b = bt()
    return [float(x) for x in (b.get("physicsWarpRates") if physics else b.get("warpRates")) or []]


def top_index(rates=None):
    rates = rates or live_rates()
    return max(range(len(rates)), key=lambda i: rates[i])


def index_at_most(rate, rates=None):
    rates = rates or live_rates()
    ok = [i for i in range(len(rates)) if rates[i] <= rate * 1.0001]
    return max(ok, key=lambda i: rates[i]) if ok else 0


def warp(index, instant=True):
    return call("/fly4/warp", {"index": index, "instant": "true" if instant else "false"})


def event_real(e):
    """'UT 8508502478.4, real 317.82: ...' -> 317.82."""
    try:
        return float(e.split("real ", 1)[1].split(":", 1)[0])
    except (IndexError, ValueError):
        return None


def rate_steps(events):
    """The guard's warp changes as (real, from, to) from its events ('warp 100000× -> 10000×, ...')."""
    out = []
    for e in events or []:
        if "warp " in e and "× -> " in e:
            try:
                body = e.split(": ", 1)[1]
                a = body.split("warp ", 1)[1].split("×", 1)[0]
                b = body.split("-> ", 1)[1].split("×", 1)[0]
                out.append((event_real(e), float(a), float(b)))
            except (IndexError, ValueError):
                pass
    return out


def gap_place(star, distance, inbound=0.0, lateral=1000.0):
    """The ship `distance` from `star` in the gap. Some sideways speed always: a ship at rest about the root has a radial
    orbit (eccentricity 1), whose elements KSP turns into a position far from the one asked (2026-12-10, physics case)."""
    p = call("/fly4/place", {"star": star, "distanceM": distance, "inboundMps": inbound, "lateralMps": lateral or 1000.0})
    wait(in_flight, 60)
    time.sleep(1.5)
    st = f4()
    got = rec(st).get("distanceM") if star != "home" else None
    log("place", {"star": star, "asked": distance, "fromStarM": p.get("fromStarM"), "recordDistanceM": got})
    return p


def stop_all():
    call("/fly4/drive", {"on": "false"})
    warp(0)
    time.sleep(1)


def samples():
    return (call("/btw/samples").get("samples")) or []


def save_samples(name, ss):
    with open(os.path.join(OUT, name + ".json"), "w") as f:
        json.dump(ss, f, indent=0)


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
    ksp.load_save(SAVE, scene="SPACECENTER"); time.sleep(10)
    guard()
    ensure_btw()
    st = f4()
    if groups(st)[0] != s2.L:
        call("/gmap/load", {"star": s2.L, "group": 0}); time.sleep(3)
    if len(groups()) > 1 and groups()[1]:
        call("/gmap/unload", {"group": 1})
    near = call("/fly5/find", {"minLy": 2.5, "maxLy": 5, "max": 5})
    far = call("/fly5/find", {"minLy": 100, "maxLy": 102, "max": 3})
    ns, fs = near.get("stars") or [], far.get("stars") or []
    R["setup.stars"] = {"near": ns[0]["id"] if ns else None, "nearLy": ns[0]["ly"] if ns else None,
                        "near2": ns[1]["id"] if len(ns) > 1 else None, "near2Ly": ns[1]["ly"] if len(ns) > 1 else None,
                        "far": fs[0]["id"] if fs else None, "farLy": fs[0]["ly"] if fs else None}
    s2.save_results()
    b = bt()
    log("setup.btw", {k: b.get(k) for k in ("typeFound", "instance", "currentWarp", "currentPhys", "warpRates", "physicsWarpRates", "lossless")})
    pid, where = s2.find(SHIP)
    verdict("setup.ready", bool(ns) and where == "flight" and b.get("instance") is True, {"stars": R["setup.stars"], "ship": where, "btw": b.get("instance")})
    ksp.save("persistent")
    ksp.save(START)


def rates():
    m = mark("rates")
    ensure_flying()
    b = bt()
    sets = b.get("sets") or []
    log("rates.sets", sets)
    verdict("rates.found", b.get("typeFound") and b.get("instance") and len(sets) >= 2, {"sets": len(sets)})
    for s in sets:
        r = select(s["name"])
        time.sleep(0.5)
        now = bt()
        live = now.get("physicsWarpRates") if s.get("physics") else now.get("warpRates")
        log("rates.set." + s["name"], {"set": s.get("rates"), "live": live, "index": now.get("index"), "rate": now.get("rate"),
                                       "maxRate": now.get("maxRate")})
        verdict("rates.applied." + s["name"].replace(" ", ""), [float(x) for x in live] == [float(x) for x in s.get("rates")], live)
    # Mid-flight at index 7: does the rate in effect follow a switch of the array at once, or only at the next key?
    select(STANDARD); select(STANDARD_PHYS)
    gap_place("home", 6e12)
    warp(7)
    time.sleep(1.5)
    before = bt()
    select("Hyper Warp")
    time.sleep(1.5)
    after = bt()
    warp(7, instant=False)   # a warp key at the top index (stock's glide)
    time.sleep(0.25)
    glide = bt()
    time.sleep(1.5)
    after_key = bt()
    log("rates.switchAtTop", {"before": {k: before.get(k) for k in ("index", "rate")}, "after": {k: after.get(k) for k in ("index", "rate")},
                              "glide": {k: glide.get(k) for k in ("index", "rate")}, "afterKey": {k: after_key.get(k) for k in ("index", "rate")}})
    verdict("rates.switchKeepsRateUntilKey", abs(after.get("rate", 0) - before.get("rate", 0)) < 1 and after_key.get("rate", 0) > 9e6,
            {"before": before.get("rate"), "after": after.get("rate"), "afterKey": after_key.get("rate")})
    warp(0)
    shot("rates-1-hyper")
    select(STANDARD)
    no_errors("rates", m)


def switch_leg(key, star, place_m, inbound, drive_c, min_sleep):
    """Standard Warp at 100,000x until the guard sleeps (its sleep computed for a top of 100,000x), then Hyper Warp and a
    warp key at the top index at once (stock glides to 10,000,000x over a second)."""
    fresh()
    select(STANDARD)
    stop_all()
    gap_place(star, place_m, inbound=inbound)
    call("/fly4/record", {"star": star})
    if drive_c:
        d = call("/fly4/drive", {"on": "true", "star": star, "speedC": drive_c, "aimOffsetM": 2e11})
        log(key + ".drive", d)
        time.sleep(1.0)
    call("/fly4/reset", {})
    warp(7)
    g = {}
    t0 = time.time()
    while time.time() - t0 < 20:
        g = bt().get("guard") or {}
        if (g.get("wakeInS") or 0) > min_sleep:
            break
        time.sleep(0.05)
    call("/btw/sample", {"steps": 1500})
    t1 = time.time()
    select("Hyper Warp")
    kp = warp(7, instant=False)
    lag = round(time.time() - t1, 3)
    log(key + ".key", {"guardBefore": g, "selectAndKeyRealS": lag, "key": kp})
    st, took = wait(lambda s: (s.get("reload") or {}).get("busy") or rec(s).get("loaded") or (s.get("warp") or {}).get("index") == 0, 40, every=0.3)
    time.sleep(2)
    ss = samples()
    save_samples(key + "-samples", ss)
    st = f4()
    gd = st.get("guard") or {}
    raise_i = next((i for i, x in enumerate(ss) if (x.get("rate") or 0) > 1.001e5), None)
    cut_i = None
    if raise_i is not None:
        for i in range(raise_i + 1, len(ss)):
            if ss[i]["rate"] < ss[i - 1]["rate"] * 0.999:
                cut_i = i
                break
    dists = [x.get("distanceM") for x in ss if x.get("distanceM") is not None]
    dmin = min(dists) if dists else None
    imin = dists.index(dmin) if dists else None
    passed = dmin is not None and imin < len(dists) - 1 and dists[-1] > dmin * 1.5
    worst = None
    if raise_i is not None:
        hi = cut_i if cut_i is not None else len(ss) - 1
        for i in range(raise_i, hi):
            x, y = ss[i], ss[i + 1]
            if x.get("distanceM") and y.get("distanceM"):
                left = x["distanceM"] - APPROACH
                if left > 0:
                    worst = max(worst or 0, (x["distanceM"] - y["distanceM"]) / left)
    # The guard's own wake ("woke: warp 105362.7× is above the 100000× the sleep was computed for"): the rate it woke at.
    woke = next((e for e in gd.get("events") or [] if ": woke: warp " in e), None)
    woke_rate = float(woke.split(": woke: warp ", 1)[1].split("×", 1)[0]) if woke else None
    out = {"raiseStep": raise_i, "cutStep": cut_i, "wokeAtRate": woke_rate,
           "stepsAtRaisedRate": (cut_i - raise_i) if (raise_i is not None and cut_i is not None) else None,
           "realSecondsAtRaisedRate": round(ss[cut_i]["real"] - ss[raise_i]["real"], 3) if (raise_i is not None and cut_i is not None) else None,
           "peakRate": max(x["rate"] for x in ss[raise_i:cut_i + 1]) if (raise_i is not None and cut_i is not None) else None,
           "distanceAtRaise": ss[raise_i]["distanceM"] if raise_i is not None else None,
           "distanceAtCut": ss[cut_i]["distanceM"] if cut_i is not None else None, "worstStepShareWhileRaised": worst,
           "minDistanceM": dmin, "passedTheStar": passed, "loaded": rec(st).get("loaded"),
           "events": (gd.get("events") or [])[-8:], "worstShare": gd.get("worstShare")}
    log(key + ".result", out)
    # A glide from 100,000x to 10,000,000x adds about 200,000x a physics step: woken in its first steps.
    verdict(key + ".guardWakesAtOnce", woke_rate is not None and woke_rate < 5e5, woke)
    verdict(key + ".stepsUnderATenthWhileRaised", worst is not None and worst <= 0.1 + 1e-9, worst)
    verdict(key + ".noOvershoot", dmin is not None and dmin > SOI and not passed, {"min": dmin, "passed": passed})
    stop_all()
    select(STANDARD)
    return out


def switch_down(key, star):
    """Hyper Warp at 10,000,000x, 6 ly out at 30 c (the top rate allowed down to 1.9 ly), then Standard Warp selected at
    once: stock keeps 10,000,000x under index 7, which now lists 100,000x. The guard must judge by the rate in effect and
    cut to 100,000x well before Hyper's own throttle would (1.9 ly)."""
    fresh()
    select("Hyper Warp")
    stop_all()
    gap_place(star, 6 * LY)
    call("/fly4/record", {"star": star})
    call("/fly4/drive", {"on": "true", "star": star, "speedC": 30, "aimOffsetM": 2e11})
    time.sleep(1.0)
    call("/fly4/reset", {})
    call("/btw/sample", {"steps": 1500})
    warp(7)
    select(STANDARD)
    st, took = wait(lambda s: (s.get("reload") or {}).get("busy") or rec(s).get("loaded") or (s.get("warp") or {}).get("index") == 0, 40, every=0.3)
    time.sleep(2)
    ss = samples()
    save_samples(key + "-samples", ss)
    st = f4()
    gd = st.get("guard") or {}
    above = [x for x in ss if x.get("rate", 0) > 1.001e5]   # physics steps run above Standard's top after the switch
    dists = [x.get("distanceM") for x in ss if x.get("distanceM") is not None]
    dmin = min(dists) if dists else None
    imin = dists.index(dmin) if dists else None
    passed = dmin is not None and imin < len(dists) - 1 and dists[-1] > dmin * 1.5
    out = {"stepsAbove1e5": len(above), "maxRate": max((x.get("rate", 0) for x in ss), default=None), "minDistanceM": dmin,
           "passedTheStar": passed, "loaded": rec(st).get("loaded"), "anchorStar": st.get("anchorStar"),
           "events": (gd.get("events") or [])[-8:], "worstShare": gd.get("worstShare")}
    log(key + ".result", out)
    verdict(key + ".guardJudgesTheRateInEffect", len(above) <= 3, {"stepsAbove1e5": len(above), "maxRate": out["maxRate"]})
    verdict(key + ".noOvershoot", dmin is not None and dmin > SOI and not passed, {"min": dmin, "passed": passed})
    stop_all()
    select(STANDARD)
    return out


def switch():
    """A set switch mid-flight while the guard sleeps between checks: with the dev drive at 30 c 1.2 ly out (a sleep of
    up to 1 s), and on rails alone at 0.1 c 5e15 m out (up to 30 s). Then the other way: Standard selected at 1e7x."""
    m = mark("switch")
    ensure_flying()
    near = stars()["near"]
    R["switch.numbers"] = {
        "drive": switch_leg("switch.drive", near, 1.2 * LY, 0, 30, 0.6),
        "rails": switch_leg("switch.rails", near, 5e15, 0.1 * C, 0, 5.0),
        "down": switch_down("switch.down", near),
    }
    s2.save_results()
    no_errors("switch", m)


def switchdown():
    """The switch case's last leg alone (a slower set selected at 1e7x)."""
    m = mark("switchdown")
    ensure_flying()
    R["switchdown.numbers"] = switch_down("switch.down", stars()["near"])
    s2.save_results()
    no_errors("switchdown", m)


def approach():
    """The dev drive at 30 c from home to the near star at the set's top rate (fly4 cruise2 and arrive, with BTW)."""
    m = mark("approach" + TAG)
    key = "approach" + TAG
    fresh()
    near = stars()["near"]
    select(SET)
    rates_ = live_rates()
    top = top_index(rates_)
    stop_all()
    gap_place("home", 6e12)
    st = f4()
    r0 = (st.get("reload") or {}).get("count", 0)
    call("/fly4/reset", {})
    d = call("/fly4/drive", {"on": "true", "star": near, "speedC": 30, "aimOffsetM": 2e11})
    log(key + ".drive", {"drive": d, "rates": rates_, "top": rates_[top]})
    time.sleep(1.5)
    t0 = time.time()
    warp(top)
    st, took = wait(lambda s: (s.get("reload") or {}).get("count", 0) > r0 and in_flight(s) and s.get("anchorStar") == near, 600, every=1.0)
    leg = round(time.time() - t0, 1)
    st, _ = wait(in_flight, 60)
    gd = st.get("guard") or {}
    ev = gd.get("events") or []
    steps = rate_steps(ev)
    load = next((e for e in ev if ": approach radius:" in e), "")
    out = {"legRealS": leg, "throttleSeconds": gd.get("throttleSeconds"), "worstShare": gd.get("worstShare"), "rateSteps": steps,
           "firstRateAllowed": steps[0][2] if steps else None, "loadEvent": load, "reloadSeconds": (st.get("reload") or {}).get("lastSeconds"),
           "distanceAfterM": rec(st).get("distanceM")}
    log(key + ".approach", out)
    verdict(key + ".rootOnStar", took is not None and st.get("anchorStar") == near, st.get("anchor"))
    verdict(key + ".atApproachRadius", SOI < (rec(st).get("distanceM") or 0) <= APPROACH * 1.01, rec(st).get("distanceM"))
    verdict(key + ".stepsUnderATenth", 0 < (gd.get("worstShare") or 0) <= 0.1 + 1e-9, gd.get("worstShare"))
    shot(key + "-1-approach-radius")
    # The drive again, keeping 100 km/s: the stop at the SOI edge (stock caps warp at warpRates[3] for the encounter).
    call("/fly4/reset", {})
    d = call("/fly4/drive", {"on": "true", "star": near, "speedC": 30, "keepMps": 1e5, "aimOffsetM": 1.5e12})
    time.sleep(1.5)
    t1 = time.time()
    warp(top)
    time.sleep(1.0)
    capped = bt()
    st, took = wait(lambda s: (s.get("drive") or {}).get("engaged") is False, 300, every=0.5)
    st = f4()
    gd = st.get("guard") or {}
    dist = rec(st).get("distanceM") or 0
    soi = rec(st).get("soi") or SOI
    ev = gd.get("events") or []
    out2 = {"realS": round(time.time() - t1, 1), "stockCapRate": capped.get("rate"), "distanceM": dist, "outsideM": dist - soi,
            "worstShare": gd.get("worstShare"), "throttleSeconds": gd.get("throttleSeconds"), "rateSteps": rate_steps(ev), "warp": st.get("warp")}
    log(key + ".soiStop", out2)
    verdict(key + ".stoppedAtSoiEdge", took is not None and soi <= dist <= soi + 10 * 30 * C * 0.04, "%.6g m (SOI %.4g)" % (dist, soi))
    verdict(key + ".soiStepsUnderATenth", 0 < (gd.get("worstShare") or 0) <= 0.1 + 1e-9, gd.get("worstShare"))
    verdict(key + ".warp1x", (st.get("warp") or {}).get("index") == 0, st.get("warp"))
    shot(key + "-2-soi-edge")
    # In at the kept 100 km/s, at the rate stock's fly4 used (1,000x).
    warp(index_at_most(1000))
    st, took = wait(lambda s: (s.get("active") or {}).get("mainBody") not in (None, "PGOrigin"), 240, every=1.0)
    warp(0)
    time.sleep(2)
    st = f4()
    verdict(key + ".soiEntry", took is not None, (st.get("active") or {}).get("mainBody"))
    verdict(key + ".recordCleared", not any(r.get("star") == near for r in st.get("records") or []), st.get("cleared"))
    R[key + ".numbers"] = {"approach": out, "soiStop": out2}
    s2.save_results()
    select(STANDARD)
    no_errors(key, m)


def rails():
    """Rails warp alone (no drive) at the top rate with a flight record: 0.1 c from 5e15 m."""
    m = mark("rails" + TAG)
    key = "rails" + TAG
    fresh()
    near = stars()["near"]
    select(SET)
    top = top_index()
    stop_all()
    st = f4()
    r0 = (st.get("reload") or {}).get("count", 0)
    gap_place(near, 5e15, inbound=0.1 * C, lateral=1000)
    call("/fly4/record", {"star": near})
    call("/fly4/reset", {})
    t0 = time.time()
    warp(top)
    st, took = wait(lambda s: (s.get("reload") or {}).get("count", 0) > r0 and in_flight(s) and s.get("anchorStar") == near, 600, every=1.0)
    leg = round(time.time() - t0, 1)
    st, _ = wait(in_flight, 60)
    gd = st.get("guard") or {}
    ev = gd.get("events") or []
    out = {"legRealS": leg, "throttleSeconds": gd.get("throttleSeconds"), "worstShare": gd.get("worstShare"), "rateSteps": rate_steps(ev),
           "loadEvent": next((e for e in ev if ": approach radius:" in e), ""), "distanceAfterM": rec(st).get("distanceM"),
           "speedMps": (st.get("active") or {}).get("speedMps")}
    log(key + ".approach", out)
    verdict(key + ".rootOnStar", took is not None and st.get("anchorStar") == near, st.get("anchor"))
    verdict(key + ".atApproachRadius", SOI < (rec(st).get("distanceM") or 0) <= APPROACH * 1.01, rec(st).get("distanceM"))
    verdict(key + ".stepsUnderATenth", 0 < (gd.get("worstShare") or 0) <= 0.1 + 1e-9, gd.get("worstShare"))
    # On: no drive, the root on the star: the guard only watches; stock clamps an orbit with an SOI change to index 3
    # (ClampRateToOrbitTransitions), 1,000x under Hyper. At 0.1 c the last 3.6e13 m take about 20 min of real time at
    # 1,000x: stock's clamp checked, the time projected from the approach radius, not waited for (the record is cleared
    # on arrival and the idle guard keeps no live distance).
    call("/fly4/reset", {})
    t1 = time.time()
    warp(top)
    time.sleep(1.5)
    capped = bt()
    st, took = wait(lambda s: (s.get("active") or {}).get("mainBody") not in (None, "PGOrigin") or rec(s).get("inSystem") is True, 20, every=1.0)
    warp(0)
    time.sleep(2)
    st = f4()
    speed = out.get("speedMps") or 0.1 * C
    projected = (APPROACH - SOI) / ((capped.get("rate") or 1) * speed)
    out2 = {"realS": round(time.time() - t1, 1), "stockRate": capped.get("rate"), "stockIndex": capped.get("index"), "mainBody": (st.get("active") or {}).get("mainBody"),
            "projectedRealSToSoi": projected,
            "guardStage": (st.get("guard") or {}).get("stage"), "records": st.get("records"), "cleared": (st.get("cleared") or [])[-3:]}
    log(key + ".soiEntry", out2)
    verdict(key + ".stockEncounterCap", took is not None or capped.get("index") == 3,
            {"index": capped.get("index"), "rate": capped.get("rate"), "projectedRealS": projected})
    R[key + ".numbers"] = {"approach": out, "in": out2}
    s2.save_results()
    select(STANDARD)
    no_errors(key, m)


def course():
    """R19 at the top rate: no record and no target. The dev drive at 30 c aimed at the near star, then rails warp alone."""
    m = mark("course" + TAG)
    key = "course" + TAG
    fresh()
    near = stars()["near"]
    select(SET)
    top = top_index()
    stop_all()
    gap_place("home", 6e12)
    st = f4()
    r0 = (st.get("reload") or {}).get("count", 0)
    call("/fly4/reset", {})
    call("/fly4/drive", {"on": "true", "star": near, "speedC": 30, "aimOffsetM": 0})
    call("/fly4/record", {"clear": "true"})
    time.sleep(1.5)
    t0 = time.time()
    warp(top)
    st, took = wait(lambda s: (s.get("reload") or {}).get("count", 0) > r0 and in_flight(s) and s.get("anchorStar") == near, 600, every=1.0)
    leg = round(time.time() - t0, 1)
    st, _ = wait(in_flight, 60)
    b = bt()
    gd = st.get("guard") or {}
    out = {"legRealS": leg, "course": b.get("course"), "worstShare": gd.get("worstShare"), "throttleSeconds": gd.get("throttleSeconds"),
           "rateSteps": rate_steps(gd.get("events")), "loadEvent": next((e for e in gd.get("events") or [] if ": approach radius:" in e), ""),
           "records": st.get("records")}
    log(key + ".drive", out)
    verdict(key + ".driveFoundAndLoaded", took is not None and st.get("anchorStar") == near, st.get("anchor"))
    verdict(key + ".driveStepsUnderATenth", 0 < (gd.get("worstShare") or 0) <= 0.1 + 1e-9, gd.get("worstShare"))
    verdict(key + ".noRecord", not any(r.get("star") == near for r in st.get("records") or []), st.get("records"))
    # Rails warp alone, no record: 0.1 c toward the second near star from 5e15 m.
    other = stars().get("near2") or near
    fresh()
    select(SET)
    st = f4()
    r0 = (st.get("reload") or {}).get("count", 0)
    stop_all()
    gap_place(other, 5e15, inbound=0.1 * C, lateral=1000)
    call("/fly4/record", {"clear": "true"})
    call("/fly4/reset", {})
    t0 = time.time()
    warp(top)
    st, took = wait(lambda s: (s.get("reload") or {}).get("count", 0) > r0 and in_flight(s) and s.get("anchorStar") == other, 600, every=1.0)
    st, _ = wait(in_flight, 60)
    b = bt()
    gd = st.get("guard") or {}
    out2 = {"legRealS": round(time.time() - t0, 1), "course": b.get("course"), "worstShare": gd.get("worstShare"), "throttleSeconds": gd.get("throttleSeconds"),
            "rateSteps": rate_steps(gd.get("events")), "messages": None}
    log(key + ".rails", out2)
    verdict(key + ".railsFoundAndLoaded", took is not None and st.get("anchorStar") == other, st.get("anchor"))
    verdict(key + ".railsStepsUnderATenth", 0 < (gd.get("worstShare") or 0) <= 0.1 + 1e-9, gd.get("worstShare"))
    R[key + ".numbers"] = {"drive": out, "rails": out2}
    s2.save_results()
    stop_all()
    select(STANDARD)
    no_errors(key, m)


def cap():
    """The course watch's 60 ly look-ahead at the top rate: 300 c with no record and no target, from 99 ly out toward the
    far star (1 ly out from home, flying away from it). At 1e7x the ship covers about 95 ly a real second, more than the
    look-ahead between two course checks; the look-ahead covers 1.2e6x at 300 c."""
    m = mark("cap" + TAG)
    key = "cap" + TAG
    fresh()
    far = stars()["far"]
    select(SET)
    rates_ = live_rates()
    top = top_index(rates_)
    stop_all()
    st = f4()
    r0 = (st.get("reload") or {}).get("count", 0)
    gap_place(far, 99 * LY)
    call("/fly4/record", {"clear": "true"})
    call("/fly4/reset", {})
    call("/fly4/drive", {"on": "true", "star": far, "speedC": 300, "aimOffsetM": 0})
    call("/fly4/record", {"clear": "true"})
    time.sleep(1.5)
    b0 = bt()
    call("/btw/sample", {"steps": 2500})
    warp(top)
    st, took = wait(lambda s: (s.get("reload") or {}).get("count", 0) > r0 or (s.get("warp") or {}).get("index") == 0, 60, every=0.5)
    time.sleep(1.0)
    ss = samples()
    save_samples("cap-samples" + TAG, ss)
    st, _ = wait(in_flight, 90)
    b = bt()
    gd = st.get("guard") or {}
    dists = [x.get("distanceM") for x in ss if x.get("distanceM") is not None]
    dmin = min(dists) if dists else None
    passed = bool(dists) and dists.index(dmin) < len(dists) - 1 and dists[-1] > dmin * 1.5
    out = {"lookAheadLyAtEngage": ((b0.get("course") or {}).get("lookAheadM") or 0) / LY, "rateCapAtEngage": (b0.get("course") or {}).get("rateCap"),
           "ratesSeen": sorted({x.get("rate") for x in ss}), "maxRateSeen": max((x.get("rate") or 0) for x in ss) if ss else None,
           "loaded": took is not None and st.get("anchorStar") == far, "anchorStar": st.get("anchorStar"), "minDistanceM": dmin, "passed": passed,
           "worstShare": gd.get("worstShare"), "throttleSeconds": gd.get("throttleSeconds"), "courseEvents": ((b.get("course") or {}).get("events") or [])[-4:],
           "guardEvents": (gd.get("events") or [])[-6:]}
    log(key + ".result", out)
    verdict(key + ".loadedAtApproachRadius", out["loaded"], out["anchorStar"])
    verdict(key + ".noOvershoot", dmin is not None and dmin > SOI and not passed, {"min": dmin, "passed": passed})
    verdict(key + ".stepsUnderATenth", 0 < (gd.get("worstShare") or 0) <= 0.1 + 1e-9, gd.get("worstShare"))
    stop_all()
    select(STANDARD)
    no_errors(key, m)


def r32():
    """A speed raise under warp (R32, R40) at the top rate, at the set's worst moment: inside a physics step (before the
    guard's late check, as Blueshift's and KSPIE's), and between physics steps (in Update, as a button's handler might:
    the guard's check before the step, R40). The step flown at the new speed: for a raise inside a step, the one after the
    first sample at the new speed (that sample's place came from the old speed); for a raise in Update, the one ending at
    that sample. Its length is the speed times the UT it covered."""
    m = mark("r32" + TAG)
    ensure_flying()
    near = stars()["near"]
    select(SET)
    rates_ = live_rates()
    top = top_index(rates_)
    res = {}
    v0 = 0.3   # c
    worst = 10 * rates_[top] * v0 * C * 0.02          # what is left when the top rate's step is a tenth of it
    raise_at, place_at = APPROACH + 1.11 * worst, APPROACH + 11 * worst
    for k, where in ((10, ""), (30, ""), (10, "u"), (30, "u")):
        key = "r32%s.k%d%s" % (TAG, k, where)
        fresh()
        select(SET)
        stop_all()
        st = f4()
        r0 = (st.get("reload") or {}).get("count", 0)
        gap_place(near, place_at)
        call("/fly4/record", {"star": near})
        call("/fly4/reset", {})
        call("/fly4/drive", {"on": "true", "star": near, "speedC": v0, "aimOffsetM": 2e11})
        time.sleep(1.5)
        call("/btw/sample", {"steps": 1500})
        call("/btw/speed", {"speedC": v0 * k, "atDistanceM": raise_at, "inUpdate": "true" if where else "false"})
        warp(top)
        st, took = wait(lambda s: (s.get("reload") or {}).get("busy") or (s.get("reload") or {}).get("count", 0) > r0
                        or (s.get("warp") or {}).get("index") == 0, 60, every=0.3)
        time.sleep(1.0)
        b = bt()
        ss = samples()
        save_samples("r32-samples" + TAG + "-k%d%s" % (k, where), ss)
        st = f4()
        gd = st.get("guard") or {}
        res_txt = b.get("pendingSpeedResult")
        # The steps around the raise: the path flown (speed x UT covered) and the change in distance, against what was left
        # to the approach radius at the step's start.
        i = next((j for j, s in enumerate(ss) if (s.get("speedMps") or 0) > v0 * C * (1 + (k - 1) * 0.5)), None)
        rows = ss[max(0, (i or 0) - 2):(i or 0) + 6]
        steps_ = []
        for a, bb in zip(rows, rows[1:]):
            if a.get("distanceM") is None or bb.get("distanceM") is None:
                continue
            left = a["distanceM"] - APPROACH
            moved = a["distanceM"] - bb["distanceM"]
            flown = (bb if where else a).get("speedMps") or 0   # Update: the step after the raise ends at the first fast sample
            path = flown * (bb["ut"] - a["ut"])
            steps_.append({"ut": a["ut"], "rate": a["rate"], "rateAfter": bb["rate"], "speedMps": flown, "leftM": left, "movedM": moved,
                           "pathM": path, "share": path / left if left > 0 else None, "dAfter": bb["distanceM"]})
        dmin = min((s["distanceM"] for s in ss if s.get("distanceM") is not None), default=None)
        # Passed the star: a step that leaves the ship farther from it than before while flying at it.
        passed = any(x["movedM"] < 0 for x in steps_)
        raise_step = next((x for x in steps_ if (x.get("speedMps") or 0) > v0 * C * 1.5), None)
        out = {"raised": res_txt, "raiseStep": raise_step, "steps": steps_, "minSampledDistanceM": dmin, "passedTheStar": passed,
               "events": (gd.get("events") or [])[-10:], "worstShare": gd.get("worstShare"), "raiseAtM": raise_at, "placeAtM": place_at,
               "preStep": {x: gd.get(x) for x in ("preStepChecks", "preStepBeforeClock", "preStepAfterClock")}}
        log(key, out)
        res["%d%s" % (k, where)] = out
        verdict(key + ".notPassed", not passed and dmin is not None and dmin > SOI, {"passed": passed, "minSampled": dmin})
        verdict(key + ".raiseStepUnderATenth", raise_step is not None and 0 < (raise_step.get("share") or 0) <= 0.1 + 1e-9,
                raise_step.get("share") if raise_step else None)
        stop_all()
    R["r32" + TAG + ".numbers"] = res
    s2.save_results()
    select(STANDARD)
    no_errors("r32" + TAG, m)


def physics():
    """Physics warp 12x (BTW "Physics Warp 4-12"): the dev drive at 1 c toward an unloaded star, from just outside the
    guard's reach. Which rate the guard picks against the distance left shows the physics step it uses."""
    m = mark("physics")
    fresh()
    near = stars()["near"]
    select(STANDARD)
    select("Physics Warp 4-12")
    stop_all()
    st = f4()
    r0 = (st.get("reload") or {}).get("count", 0)
    v = 1.0 * C
    gap_place(near, APPROACH + 2e11)
    call("/fly4/record", {"star": near})
    call("/fly4/reset", {})
    call("/fly4/drive", {"on": "true", "star": near, "speedC": 1.0, "aimOffsetM": 2e11})
    time.sleep(1.5)
    call("/btw/sample", {"steps": 3000})
    w = call("/btw/rate", {"mode": "physics", "index": 3, "instant": "true"})
    log("physics.warp", w)
    st, took = wait(lambda s: (s.get("reload") or {}).get("busy") or (s.get("reload") or {}).get("count", 0) > r0, 400, every=1.0)
    ss = samples()
    save_samples("physics-samples", ss)
    st, _ = wait(in_flight, 60)
    gd = st.get("guard") or {}
    ev = gd.get("events") or []
    steps = rate_steps(ev)
    # The distance left at each of the guard's lowerings, against FD22's threshold with a 0.02 s step (10 x rate x v x 0.02).
    lowers = []
    for e in ev:
        if "warp " in e and "× -> " in e:
            try:
                left = float(e.split("×, ", 1)[1].split(" m to the stop", 1)[0])
                frame = float(e.split("frame ", 1)[1].split(" s", 1)[0])
                a = float(e.split("warp ", 1)[1].split("×", 1)[0])
                lowers.append({"from": a, "leftM": left, "frame": frame, "thresholdAt002": 10 * a * v * 0.02})
            except (IndexError, ValueError):
                pass
    modes = sorted({s.get("mode") for s in ss})
    ups = sorted({(s.get("rate"), s.get("fixedDeltaTime")) for s in ss})
    out = {"took": took, "rateSteps": steps, "lowerings": lowers, "worstShare": gd.get("worstShare"), "throttleSeconds": gd.get("throttleSeconds"),
           "modes": modes, "rateAndFixedDt": ups[:10], "loadEvent": next((e for e in ev if ": approach radius:" in e), "")}
    log("physics.result", out)
    verdict("physics.loaded", took is not None, took)
    verdict("physics.stepsUnderATenth", 0 < (gd.get("worstShare") or 0) <= 0.1 + 1e-9, gd.get("worstShare"))
    stop_all()
    call("/btw/rate", {"mode": "rails", "index": 0, "instant": "true"})
    select(STANDARD_PHYS)
    no_errors("physics", m)


def slowmo():
    """Slow-Mo (physics rates 1, 0.5, 0.25, 0.1, descending) in physics mode: the guard's hold right after a drive change,
    a rate below 1x left alone, and the stop at the approach radius at 1x (each step under a tenth of what is left)."""
    m = mark("slowmo")
    fresh()
    near = stars()["near"]
    select(STANDARD)
    select("Slow-Mo")
    stop_all()
    st = f4()
    r0 = (st.get("reload") or {}).get("count", 0)
    gap_place(near, APPROACH + 6e10)
    call("/fly4/record", {"star": near})
    call("/btw/rate", {"mode": "physics", "index": 2, "instant": "true"})
    call("/fly4/reset", {})
    call("/fly4/drive", {"on": "true", "star": near, "speedC": 10, "aimOffsetM": 2e11})
    # The drive engaged in physics mode at 0.25x: the guard checks every step for 2 s (no sleep after a drive change).
    call("/btw/rate", {"mode": "physics", "index": 2, "instant": "true"})
    time.sleep(2.5)
    a = bt()
    ev = (f4().get("guard") or {}).get("events") or []
    spam = [e for e in ev if "gliding down" in e or "warp raised" in e]
    call("/btw/rate", {"mode": "physics", "index": 0, "instant": "true"})
    st, took = wait(lambda s: (s.get("reload") or {}).get("busy") or (s.get("reload") or {}).get("count", 0) > r0, 120, every=0.5)
    st, _ = wait(in_flight, 60)
    gd = st.get("guard") or {}
    out = {"at025": {k: a.get(k) for k in ("mode", "index", "rate", "physicsWarpRates")}, "guardAt025": a.get("guard"), "holdEvents": len(spam),
           "holdEventSample": spam[-3:], "worstShare": gd.get("worstShare"), "loadEvent": next((e for e in gd.get("events") or [] if ": approach radius:" in e), ""),
           "took": took}
    log("slowmo.result", out)
    verdict("slowmo.noHoldSpam", len(spam) < 5, len(spam))
    verdict("slowmo.slowRateLeftAlone", abs((a.get("rate") or 0) - 0.25) < 1e-3, a.get("rate"))
    verdict("slowmo.loaded", took is not None, took)
    verdict("slowmo.stepsUnderATenth", 0 < (gd.get("worstShare") or 0) <= 0.1 + 1e-9, gd.get("worstShare"))
    stop_all()
    call("/btw/rate", {"mode": "rails", "index": 0, "instant": "true"})
    select(STANDARD_PHYS)
    no_errors("slowmo", m)


def clock():
    """UT at 1e11 and 1e12 s: the clock's step, the guard and the drive card at the top rate."""
    m = mark("clock" + TAG)
    fresh()
    near = stars()["near"]
    select(SET)
    top = top_index()
    res = {}
    for ut in (1e11, 1e12):
        key = "clock%s.%g" % (TAG, ut)
        fresh()
        select(SET)
        stop_all()
        sk = call("/travel/probe/skip", {"ut": ut, "force": "true"})
        log(key + ".skip", sk)
        r = call("/fly4/reload", {"why": "clock test"})
        time.sleep(3)
        st, _ = wait(in_flight, 120)
        gap_place(near, APPROACH + 0.5 * LY)
        call("/fly4/record", {"star": near})
        call("/fly4/reset", {})
        call("/fly4/drive", {"on": "true", "star": near, "speedC": 30, "aimOffsetM": 2e11})
        time.sleep(1.5)
        call("/nav", {"destination": near})
        call("/travel/ui", {"open": "true", "mode": "Jump"}); time.sleep(2.5)
        u = call("/travel/ui")
        dcard = ((u.get("panel") or {}).get("fly") or {}).get("drive") or {}
        shot(key.replace(".", "-") + "-card")
        call("/travel/ui", {"open": "false"})
        r0 = (f4().get("reload") or {}).get("count", 0)
        call("/btw/sample", {"steps": 3000})
        t0 = time.time()
        warp(top)
        st, took = wait(lambda s: (s.get("reload") or {}).get("count", 0) > r0 and in_flight(s), 300, every=1.0)
        ss = samples()
        st, _ = wait(in_flight, 60)
        gd = st.get("guard") or {}
        uts = [s["ut"] for s in ss if s.get("rate") == 1.0]
        d1 = [b - a for a, b in zip(uts, uts[1:]) if 0 < b - a < 1]
        out = {"utAfter": st.get("ut"), "card": dcard, "legRealS": round(time.time() - t0, 1), "worstShare": gd.get("worstShare"),
               "throttleSeconds": gd.get("throttleSeconds"), "distanceAfterM": rec(st).get("distanceM"), "rootOnStar": st.get("anchorStar") == near,
               "frameSeconds": gd.get("frameSeconds"), "utStepAt1x": sorted(set(round(x, 9) for x in d1))[:6]}
        log(key, out)
        res[ut] = out
        verdict(key + ".loaded", took is not None and st.get("anchorStar") == near, st.get("anchor"))
        verdict(key + ".stepsUnderATenth", 0 < (gd.get("worstShare") or 0) <= 0.1 + 1e-9, gd.get("worstShare"))
    R["clock" + TAG + ".numbers"] = res
    s2.save_results()
    select(STANDARD)
    no_errors("clock" + TAG, m)


def display():
    """R36 at the top rate: 30 c from about 5 ly out toward the far star (100 ly), so the ship passes 40 to 60 ly from the
    root while the pictures are taken (at 1e7x it covers about 9.5 ly a real second): R36's cruise view (the course line,
    no orbit lines), the navball's north turn per frame, the flight view and the map (screenshots)."""
    m = mark("display" + TAG)
    fresh()
    far = stars()["far"]
    select(SET)
    top = top_index()
    stop_all()
    gap_place(far, 95 * LY)
    call("/fly4/record", {"star": far})
    call("/fly4/drive", {"on": "true", "star": far, "speedC": 30, "aimOffsetM": 2e11})
    time.sleep(1.5)
    warp(top)
    time.sleep(3.5)
    w = bt()
    call("/trace/start", {"frames": 60})
    shot("display%s-1-flight" % TAG, wait=0.3)
    cv1 = call("/cruise")
    call("/map", {"on": "true"}); time.sleep(1.2)
    shot("display%s-2-map" % TAG, wait=0.2)
    cv2 = call("/cruise")
    call("/map", {"on": "false"}); time.sleep(0.5)
    tr = call("/trace")
    a = f4()
    sm = tr.get("samples") or []
    def turns_of(field):
        return [x.get(field) for x in sm if isinstance(x.get(field), (int, float)) and x.get(field) >= 0]
    turns = turns_of("ballNorthTurnDeg")        # the ball shown (R36's postfix applied)
    stock = turns_of("navNorthTurnDeg")         # stock's own north, without the postfix: for comparison
    out = {"warp": {k: w.get(k) for k in ("index", "rate")}, "fromRootLy": ((a.get("active") or {}).get("fromRootM") or 0) / LY,
           "traceSamples": len(sm), "ballNorthTurnMaxDeg": max(turns) if turns else None, "ballNorthTurnsOver1deg": sum(1 for t in turns if t > 1),
           "patchAppliedFrames": sum(1 for x in sm if x.get("ballPatchFrame") == x.get("frame")),
           "stockNorthTurnMaxDeg": max(stock) if stock else None, "stockNorthTurnsOver1deg": sum(1 for t in stock if t > 1),
           "cruiseFlight": {k: cv1.get(k) for k in ("cruising", "label", "linesSkipped", "patchesSkipped", "drawFrames")},
           "cruiseMap": {k: cv2.get(k) for k in ("cruising", "label", "linesSkipped", "patchesSkipped", "drawFrames")}}
    log("display" + TAG, out)
    verdict("display%s.cruiseView" % TAG, bool(cv1.get("cruising")) and bool(cv2.get("cruising")), out["cruiseFlight"])
    with open(os.path.join(OUT, "display%s-trace.json" % TAG), "w") as f:
        json.dump(tr, f, default=str)
    verdict("display%s.navballSteady" % TAG, out["ballNorthTurnMaxDeg"] is not None and out["ballNorthTurnMaxDeg"] < 1,
            {"ball": out["ballNorthTurnMaxDeg"], "stockWithoutR36": out["stockNorthTurnMaxDeg"], "patched": out["patchAppliedFrames"]})
    stop_all()
    select(STANDARD)
    no_errors("display" + TAG, m)


ALL = ["setup", "rates", "switch", "approach", "rails", "course", "cap", "r32", "physics", "slowmo", "clock", "display"]

if __name__ == "__main__":
    for c in CASES or ALL:
        print("==== " + c + " (" + SET + ")", flush=True)
        globals()[c]()
    v = R.get("verdicts") or {}
    print("verdicts: %d pass, %d fail" % (sum(1 for x in v.values() if x["pass"]), sum(1 for x in v.values() if not x["pass"])), flush=True)
