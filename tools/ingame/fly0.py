"""Flying plan step 0b probes (docs/flying-plan.md) in game, on exp-root's build with PG_ORIGIN_ROOT=1, on its own install
(Root-1, Blueshift installed there only). Saves: pgfly (a copy of pgtravel) and pgflycareer (a copy of pgcareer). Never the
owner's saves. Routes: Dev/FlyProbe.cs (/fly/...) and Dev/OriginProbe.cs (/origin...).

Cases:
  target     F0.9: an empty point 3e16 m from L's star as the active vessel's target: what stock holds, SAS target hold,
             the navball and map pictures, then quicksave and quickload
  career     R5: pgflycareer; stock's asteroid and comet spawner and Sentinel's body walk with the root at home and with
             the root at L 1e18 m from Kerbol
  far        R7: L 2e19 m from Kerbol (root at L); a ship in the gap 1e13 m from L: its sun, flux, temperatures, errors
  straight   a ship at 30 c on a straight path in the gap: logged errors and frame time at 1x and on rails, against the
             same ship in orbit
  throttle   at 30 c toward L: the move per frame at each warp rate, and how fast stock drops warp
  blueshift  F0.8: what Blueshift reads (its scenario's fields and its verdicts for the vessel) at L and in the gap
Results in PG_TEST_OUT (fly0.json, shots/).
"""
import json, os, shutil, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out", "fly0"))
os.makedirs(OUT + "/shots", exist_ok=True)
os.environ["PG_TEST_OUT"] = OUT
sys.path.insert(0, HERE)
import p4step2 as s2   # noqa: E402

s2.OUT = OUT
s2.JSON = os.path.join(OUT, "fly0.json")
s2.R = json.load(open(s2.JSON)) if os.path.exists(s2.JSON) else {}
log, verdict, call, ksp = s2.log, s2.verdict, s2.call, s2.ksp
R = s2.R
SAVE, CAREER = "pgfly", "pgflycareer"
s2.SAVE = SAVE
ORBITER = "P4T-L-orbit"
C = 299792458.0
CASES = [a for a in sys.argv[1:] if not a.startswith("--")]


def guard(name=None):
    st = ksp.state()
    if st.get("save") in s2.FORBIDDEN:
        raise SystemExit("Refusing: the loaded save is " + str(st.get("save")) + ".")
    ksp.guard_save([SAVE, CAREER])


s2.guard = guard


def load(name, scene="TRACKSTATION"):
    st = ksp.state()
    if st.get("save") != name or not st.get("gameLoaded"):
        if st.get("scene") == "FLIGHT":
            s2.scene("TRACKSTATION", save=False); time.sleep(4)
        ksp.load_save(name, scene=scene); time.sleep(8)
    guard()


def mark():
    return ksp.mark("fly0")


def errors(m):
    return [e for e in s2.errors_since(m) if "Exception" in e or e.startswith("[EXC") or "NaN" in e or "Infinity" in e]


def fly(name):
    for attempt in range(3):
        try:
            return s2.fly(name)
        except Exception as e:
            print("fly %s failed (%s); retrying" % (name, e), flush=True)
            time.sleep(10)
    return s2.fly(name)


def move(anchor, d):
    s2.to_ts(save=True)
    r = call("/origin/move", {"anchor": str(anchor), "distanceM": d})
    try:
        ksp.save("persistent")
    except Exception as e:
        print("save failed:", e, flush=True)
    return r


def sample(frames=300, wait=None):
    call("/fly/sample", {"frames": frames})
    time.sleep(wait or max(4, frames / 40))
    for _ in range(20):
        r = call("/fly/sample", method="GET")
        if not r.get("running"):
            return r
        time.sleep(2)
    return r


def shot(name):
    try:
        s2.shot(name)
    except Exception as e:
        print("shot failed:", e, flush=True)


# ------------------------------------------------------------------ F0.9

def target():
    load(SAVE)
    # A crewed ship: a probe core's SAS may lack Target hold (fly1: P4T-L-orbit could not set it).
    roster = s2.tp("roster").get("crew", [])
    pilots = [c["name"] for c in roster if c.get("status") == "Available" and c.get("type") == "Crew" and c.get("trait") == "Pilot"]
    if not pilots:
        s2.tp("hire", {"count": 1, "trait": "Pilot"})
        roster = s2.tp("roster").get("crew", [])
        pilots = [c["name"] for c in roster if c.get("status") == "Available" and c.get("type") == "Crew" and c.get("trait") == "Pilot"]
    log("target.pilot", {"name": pilots[:1], "row": [c for c in roster if pilots and c.get("name") == pilots[0]]})
    s2.launch(craft="Kerbal X", facility="VAB", crew=pilots[:1])
    s2.kerbin_orbit(150_000); time.sleep(4)
    av = s2.status()["activeVessel"]
    name, pid = av["name"], av["pid"]
    log("target.vessel", {"name": name, "pid": pid})
    time.sleep(6)
    m = mark()
    r = call("/fly/target", {"body": "0", "x": 3e16, "y": 0, "z": 1e15})
    log("target.set", r)
    verdict("target.stockHolds", "Empty point" in str(r.get("stockTarget")), r.get("stockTarget"))
    verdict("target.vesselHolds", "Empty point" in str(r.get("vesselTarget")), r.get("vesselTarget"))
    shot("target-flight-navball")
    s = call("/fly/sas", {"mode": "Target"})
    time.sleep(3)
    s = call("/fly/sas", {"mode": "Target"})
    log("target.sas", s)
    angles = []
    for _ in range(12):
        time.sleep(3)
        angles.append(call("/fly/sas", method="GET").get("angleToTargetDeg"))
    log("target.sasAngles", angles)
    good = [a for a in angles if isinstance(a, (int, float))]
    verdict("target.sasHolds", bool(s.get("set")) and bool(good) and good[-1] < 5,
            "canSet %s set %s angles %s" % (s.get("canSet"), s.get("set"), [round(a, 1) for a in good]))
    shot("target-flight-pointed")
    call("/map", {"on": "true"}); time.sleep(4)
    shot("target-map")
    call("/map", {"on": "false"}); time.sleep(2)
    verdict("target.noErrors", not errors(m), errors(m)[:5])
    # Persistence: save, leave flight, fly the ship again.
    s2.scene("SPACECENTER", save=True); time.sleep(5)
    ksp.fly_vessel(pid); time.sleep(8)
    after = call("/fly/target", method="GET")
    log("target.afterReturn", after)
    verdict("target.survivesSceneChange", "Empty point" in str(after.get("vesselTarget") or ""), after.get("vesselTarget"))
    s2.save_results()


# ------------------------------------------------------------------ R5

def career():
    st = ksp.state()
    if st.get("scene") == "FLIGHT":
        s2.scene("TRACKSTATION", save=False); time.sleep(4)
    load(CAREER, scene="SPACECENTER")
    o = call("/origin")
    log("career.origin", {k: o.get(k) for k in ("anchor", "treeRoot", "planetariumSun")})
    for where in ("home", "far"):
        if where == "far":
            r = move(0, 1e18)
            log("career.move", r)
            s2.scene("SPACECENTER", save=True); time.sleep(6)
        m = mark()
        for kind in ("asteroid", "comet"):
            r = call("/fly/spawn", {"kind": kind})
            log("career.%s.%s" % (where, kind), r)
            verdict("career.%s.%s" % (where, kind), r.get("ok") and bool(r.get("added")), r.get("added") or r.get("reason"))
        s = call("/fly/sentinel", {})
        log("career.%s.sentinel" % where, s)
        verdict("career.%s.sentinel" % where, s.get("ok") and s.get("threw") == 0 and s.get("checked", 0) > 0,
                "checked %s threw %s" % (s.get("checked"), s.get("threw")))
        time.sleep(10)
        verdict("career.%s.noErrors" % where, not errors(m), errors(m)[:5])
    move("kerbol", 2 ** 0.5 * 1e13)
    s2.save_results()


# ------------------------------------------------------------------ R7

def far():
    load(SAVE)
    r = move(0, 2e19)
    log("far.move", r)
    fly(ORBITER); time.sleep(6)
    m = mark()
    st = call("/fly/state", {"ref": "root", "fromStar": "0", "px": 1e13, "py": 0, "pz": 0, "vx": 0, "vy": 50, "vz": 0})
    log("far.state", st)
    time.sleep(5)
    h = call("/fly/heat")
    log("far.heat", h)
    verdict("far.finite", h.get("ok") and not h.get("nonFinite"), "nonFinite %s; star %s, Sun.Instance %s, values %s" %
            (h.get("nonFinite"), h.get("activeStar"), h.get("sunInstance"), h.get("values")))
    sm = sample(300)
    log("far.sample", sm)
    call("/fly/warp", {"index": 4}); time.sleep(8)
    h2 = call("/fly/heat")
    log("far.heatWarp", h2)
    call("/fly/warp", {"index": 0}); time.sleep(3)
    verdict("far.noErrors", not errors(m), errors(m)[:6])
    shot("far-gap")
    s2.save_results()


# ------------------------------------------------------------------ straight drive paths

def straight():
    load(SAVE)
    move(0, 2 ** 0.5 * 1e13)
    fly(ORBITER); time.sleep(6)
    base = sample(300)
    log("straight.baseline", base)
    m = mark()
    st = call("/fly/state", {"ref": "root", "fromStar": "0", "px": 2e13, "py": 0, "pz": 0, "vx": 30 * C, "vy": 1e5, "vz": 0})
    log("straight.state", st)
    time.sleep(4)
    at1 = sample(300)
    log("straight.1x", at1)
    rails = {}
    for idx in (3, 5, 7):
        call("/fly/warp", {"index": idx}); time.sleep(4)
        rails[idx] = sample(200)
    call("/fly/warp", {"index": 0}); time.sleep(3)
    log("straight.rails", rails)
    errs = errors(m)
    log("straight.errors", errs[:10])
    record = {"baselineMeanMs": base.get("meanMs"), "1xMeanMs": at1.get("meanMs"), "1xErrors": at1.get("errorCount"),
              "rails": {k: (v.get("meanMs"), v.get("errorCount")) for k, v in rails.items()}}
    log("straight.summary", record)
    verdict("straight.noErrors", not errs and not at1.get("errorCount"), "1x errors %s, rails %s, first %s" %
            (at1.get("errorCount"), {k: v.get("errorCount") for k, v in rails.items()}, (at1.get("errors") or errs)[:2]))
    verdict("straight.frameCost", (at1.get("meanMs") or 0) < 2 * (base.get("meanMs") or 1) + 5,
            "baseline %.1f ms, 1x %.1f ms" % (base.get("meanMs") or 0, at1.get("meanMs") or 0))
    s2.save_results()


# ------------------------------------------------------------------ the warp throttle

def throttle():
    load(SAVE)
    move(0, 2 ** 0.5 * 1e13)
    fly(ORBITER); time.sleep(6)
    # 1e16 m out from L's star, inbound at 30 c, missing the centre by 3e12 m.
    st = call("/fly/state", {"ref": "root", "fromStar": "0", "px": 1e16, "py": 3e12, "pz": 0, "vx": -30 * C, "vy": 0, "vz": 0})
    log("throttle.state", st)
    time.sleep(3)
    rows = {}
    for idx in range(0, 8):
        r = call("/fly/warp", {"index": idx}); time.sleep(3)
        w = call("/fly/warp", method="GET")
        rows[idx] = {"rate": w.get("rate"), "meanMoveM": w.get("meanMoveM"), "meanUtStepS": w.get("meanUtStepS"), "samples": w.get("samples")}
        print("warp", idx, rows[idx], flush=True)
        if idx >= 1 and (w.get("rate") or 0) <= 1:
            rows[idx]["note"] = "rate refused"
    log("throttle.rates", rows)
    # How fast stock drops warp when asked without instant: poll the rate.
    call("/fly/warp", {"index": 7}); time.sleep(3)
    t0 = time.time()
    call("/fly/warp", {"index": 0, "instant": "false"})
    seen = []
    for _ in range(30):
        w = call("/fly/warp", method="GET")
        seen.append((round(time.time() - t0, 2), w.get("rate")))
        if (w.get("rate") or 0) <= 1:
            break
        time.sleep(0.2)
    log("throttle.dropNotInstant", seen)
    call("/fly/warp", {"index": 0}); time.sleep(2)
    s2.save_results()


# ------------------------------------------------------------------ F0.8 Blueshift

def blueshift():
    load(SAVE)
    b0 = call("/fly/blueshift", method="GET")
    log("blueshift.ts", b0)
    verdict("blueshift.installed", b0.get("installed"), b0.get("fields") and list(b0["fields"].keys())[:20])
    move(0, 1e17)
    b1 = call("/fly/blueshift", method="GET")
    log("blueshift.tsAfterMove", b1)
    fly(ORBITER); time.sleep(6)
    log("blueshift.atL", call("/fly/blueshift", method="GET"))
    call("/fly/state", {"ref": "root", "fromStar": "0", "px": 2e13, "py": 0, "pz": 0, "vx": 0, "vy": 50, "vz": 0}); time.sleep(4)
    log("blueshift.inGap", call("/fly/blueshift", method="GET"))
    call("/fly/state", {"ref": "root", "fromStar": "0", "px": 5e15, "py": 0, "pz": 0, "vx": 0, "vy": 50, "vz": 0}); time.sleep(4)
    log("blueshift.farGap", call("/fly/blueshift", method="GET"))
    s2.to_ts(save=False)
    move("kerbol", 2 ** 0.5 * 1e13)
    s2.save_results()


FUNCS = {"target": target, "career": career, "far": far, "straight": straight, "throttle": throttle, "blueshift": blueshift}

if __name__ == "__main__":
    for c in CASES:
        print("===", c, flush=True)
        try:
            FUNCS[c]()
        except SystemExit:
            raise
        except Exception as e:
            import traceback
            traceback.print_exc()
            log(c + ".error", repr(e))
            s2.save_results()
    v = R.get("verdicts", {})
    fails = [k for k, x in v.items() if not x.get("pass")]
    print("DONE; %d PASS, %d FAIL: %s" % (len(v) - len(fails), len(fails), ", ".join(fails)), flush=True)
