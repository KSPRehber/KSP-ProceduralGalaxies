"""EXPERIMENT exp-root in game (docs/research/29-full-scale-galaxy.md, option c): a placeholder root body (PGOrigin) added
at startup, with Kerbol and the ProxyStars as its children, and the origin move (POST /origin/move) that re-lays them out
at a scene change. Needs a build of branch exp-root and KSP started with PG_ORIGIN_ROOT=1, on its own install (Root-1).

Save: pgroot, a fresh copy of pgtravel made by `setup` (L loaded in slot group 0 with its test vessels). Never the
owner's saves.

Cases:
  setup   copy pgtravel to pgroot, load it, check the tree (root, Sun, Kerbol's parent and SOI, the patches), name the
          test vessels (L's orbiting and landed vessels, a home vessel in Kerbin orbit), make a pair of ships in the gap
          near L's star (P-RootGapA/B, 100 m apart), record reference readings at the default layout
  ref     reference readings at the default layout (after reset)
  ladder  for each distance D (Kerbol to L's star): the layout anchored on Kerbol (L D away from the origin, the control:
          as with Kerbol as root), then anchored on L (Kerbol D away). Each time: L's orbiting vessel (orbit steady with
          physics on and after time warp), L's landed vessel (height after the scene load, 10 cm), the gap pair's spacing
          over 10 s, a map view picture, exceptions
  ksc     anchored on L with Kerbol at the largest D: the Space Center, a rover launched on the runway, its steadiness
  reload  anchored on L: save, main menu, load: the layout comes back from the save; L's and the gap vessels as before
  home    anchored on L at the largest D: a jump home from L (inserted at Kerbol far from the origin), readings; then
          anchored back on Kerbol: readings again
  reset   the default layout again
Results in PG_TEST_OUT (exproot.json, shots/).
"""
import json, os, shutil, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out", "exproot"))
os.makedirs(OUT + "/shots", exist_ok=True)
os.environ["PG_TEST_OUT"] = OUT
sys.path.insert(0, HERE)
import p4step2 as s2   # noqa: E402

s2.OUT = OUT
s2.JSON = os.path.join(OUT, "exproot.json")
s2.R = json.load(open(s2.JSON)) if os.path.exists(s2.JSON) else {}
log, verdict, record, call, tp, active = s2.log, s2.verdict, s2.record, s2.call, s2.tp, s2.active
ksp, status, pg = s2.ksp, s2.status, s2.pg
R = s2.R

SAVE = "pgroot"
SOURCE = "pgtravel"
s2.SAVE = SAVE
GAP_A, GAP_B = "P-RootGapA", "P-RootGapB"
ROVER = "P-RootRover"
DISTANCES = [float(x) for x in os.environ.get("EXPROOT_D", "1e16,1e18,1e20,8e20").split(",")]
ANCHORS = os.environ.get("EXPROOT_ANCHORS", "kerbol,0").split(",")
DEFAULT_D = 2 ** 0.5 * 1e13   # Kerbol to group 0's star on the default ring
CASES = [a for a in sys.argv[1:] if not a.startswith("--")]


def guard(name=SAVE):
    st = ksp.state()
    if st.get("save") in s2.FORBIDDEN:
        raise SystemExit("Refusing: the loaded save is " + str(st.get("save")) + ".")
    ksp.guard_save([name])


s2.guard = guard


def origin():
    return call("/origin")


def ensure():
    """The test save loaded (after a relaunch the game is at the main menu)."""
    st = ksp.state()
    if st.get("save") in s2.FORBIDDEN:
        raise SystemExit("Refusing: the loaded save is " + str(st.get("save")) + ".")
    if not st.get("gameLoaded") or st.get("save") != SAVE:
        ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(8)
    guard()


def saves_dir():
    return os.path.join(ksp.root, "saves")


def vessels():
    return s2.state().get("vessels", [])


def errors_mark():
    return ksp.mark("exproot")


def exceptions_since(mark):
    errs = s2.errors_since(mark)
    return [e for e in errs if "Exception" in e or e.startswith("[EXC") or "NaN" in e or "Infinity" in e]


def fly(name):
    for attempt in range(3):
        try:
            return s2.fly(name)
        except Exception as e:
            print("fly %s failed (%s); retrying" % (name, e), flush=True)
            time.sleep(10)
    return s2.fly(name)


def save_now():
    try:
        ksp.save("persistent")
    except Exception as e:
        print("save failed:", e, flush=True)


def move(anchor, d):
    s2.to_ts(save=True)
    r = call("/origin/move", {"anchor": str(anchor), "distanceM": d})
    save_now()
    return r


def star_rows(o):
    return {s["name"]: s for s in o.get("stars") or []}


# ------------------------------------------------------------------ setup

def pick_vessels():
    rows = vessels()
    L_star = "PGSlot00"
    orbit = [v for v in rows if v.get("star") == L_star and v.get("situation") == "ORBITING" and v.get("type") not in ("Debris", "SpaceObject")]
    landed = [v for v in rows if v.get("star") == L_star and v.get("situation") == "LANDED" and v.get("type") not in ("Debris", "SpaceObject")]
    home = [v for v in rows if v.get("mainBody") == "Kerbin" and v.get("situation") == "ORBITING" and v.get("type") not in ("Debris", "SpaceObject")]
    return orbit, landed, home


def setup():
    st = ksp.state()
    if st.get("save") in s2.FORBIDDEN:
        raise SystemExit("Refusing: the loaded save is " + str(st.get("save")) + ".")
    src, dst = os.path.join(saves_dir(), SOURCE), os.path.join(saves_dir(), SAVE)
    if not os.path.isfile(os.path.join(src, "persistent.sfs")):
        raise SystemExit("No saves/" + SOURCE)
    if st.get("gameLoaded"):
        if st.get("scene") == "FLIGHT":
            s2.scene("TRACKSTATION", save=False); time.sleep(4)
        s2.scene("MAINMENU", save=False); time.sleep(4)
    if os.path.isdir(dst):
        shutil.rmtree(dst)
    shutil.copytree(src, dst, ignore=shutil.ignore_patterns("*.kabbackup-*", "pg-before-trip*", "quicksave*"))
    mark = errors_mark()
    ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(8)
    guard()
    o = origin()
    stars = star_rows(o)
    log("setup.origin", o)
    verdict("setup.exists", o.get("exists") and o.get("patchesOk"), "exists %s patches %s" % (o.get("exists"), o.get("patches")))
    verdict("setup.tree", o.get("treeRoot") == "PGOrigin" and o.get("planetariumSun") == "Sun" and o.get("sunInstance") == "Sun",
            "treeRoot %s, Planetarium.Sun %s, Sun.Instance %s" % (o.get("treeRoot"), o.get("planetariumSun"), o.get("sunInstance")))
    k = stars.get("Sun") or {}
    verdict("setup.kerbol", k.get("parent") == "PGOrigin" and abs((k.get("soi") or 0) - 4e12) < 1, "parent %s SOI %s" % (k.get("parent"), k.get("soi")))
    verdict("setup.stars", all(s.get("parent") == "PGOrigin" for n, s in stars.items() if n != "Sun"),
            {n: s.get("parent") for n, s in stars.items()})
    orbit, landed, home = pick_vessels()
    log("setup.vessels", {"orbit": [v["name"] for v in orbit], "landed": [v["name"] for v in landed], "home": [v["name"] for v in home]})
    if not orbit or not landed or not home:
        raise SystemExit("pgtravel lacks an L orbiter, an L lander or a Kerbin orbiter")
    def prefer(rows, name):
        return name if any(v["name"] == name for v in rows) else rows[0]["name"]
    R["names"] = {"orbit": prefer(orbit, "P4T-L-orbit"), "landed": prefer(landed, "P4T-L-lander"), "home": prefer(home, "P4T2-home")}
    s2.save_results()
    make_gap_pair()
    verdict("setup.noExceptions", not exceptions_since(mark), exceptions_since(mark)[:5])


def ref():
    """Reference readings at the default layout."""
    ensure()
    reset()
    R["reference"] = readings("default")
    log("reference", R["reference"])


def make_gap_pair():
    """Two rovers launched at the Space Center, put on circular orbits about the origin 5e12 m beyond L's star (outside
    its SOI), 100 m apart."""
    for name, mna in ((GAP_A, 0.0), (GAP_B, 100.0 / 1.5e13 * 180 / 3.141592653589793)):
        pid, where = s2.find(name)
        if pid is not None:
            continue
        s2.launch("Bug-E Buggy", "SPH")
        tp("rename", {"name": name})
        t = tp("teleport", {"shape": "circular", "body": "PGOrigin", "radiusM": 1.5e13, "meanAnomalyDeg": mna, "watchS": 5})
        log("setup.gap." + name, {"message": t.get("message"), "ok": t.get("ok", True), "reason": t.get("reason")})
        s2.wait_unpacked(30)
        time.sleep(2)
        s2.to_ts(save=True)


# ------------------------------------------------------------------ readings

def sample_orbit(seconds=10):
    smas, dists = [], []
    for _ in range(seconds):
        a = (origin().get("active") or {})
        smas.append(a.get("sma"))
        dists.append(a.get("fromMainBodyM"))
        time.sleep(1)
    good = [x for x in smas if isinstance(x, (int, float))]
    spread = (max(good) - min(good)) / abs(good[0]) if good else None
    return {"smaFirst": good[0] if good else None, "smaRelSpread": spread, "samples": len(good)}


def warp_check():
    try:
        ksp.warp(index=5); time.sleep(5); ksp.warp(stop=True); time.sleep(4)
    except Exception as e:
        return {"warp": "failed: %s" % e}
    return {"after": (origin().get("active") or {}).get("sma")}


def readings(tag):
    mark = errors_mark()
    out = {"tag": tag, "origin": {k: origin().get(k) for k in ("anchor", "layoutId", "last")}}
    names = R["names"]
    # L orbiter
    fly(names["orbit"])
    a = origin().get("active") or {}
    out["orbit"] = {"active": {k: a.get(k) for k in ("mainBody", "refBody", "situation", "fromOriginM", "ulpAtOriginM", "fromKerbolM", "ulpAtKerbolM", "distanceToSun", "parts")}}
    out["orbit"]["sample"] = sample_orbit(8)
    out["orbit"]["warp"] = warp_check()
    s2.shot(tag + "-orbit")
    try:
        pg("/map", {"on": "true"}); time.sleep(3); s2.shot(tag + "-orbit-map"); pg("/map", {"on": "false"})
    except Exception as e:
        out["orbit"]["map"] = "failed: %s" % e
    # L lander
    fly(names["landed"])
    v = s2.calm_landed(60) or {}
    try:
        ksp.group("brakes", True)
    except Exception as e:
        print("brakes:", e, flush=True)
    time.sleep(2)
    a = origin().get("active") or {}
    out["landed"] = {k: a.get(k) for k in ("mainBody", "situation", "altitude", "heightFromTerrain", "srfSpeed", "parts", "fromOriginM", "ulpAtOriginM")}
    s2.shot(tag + "-landed")
    # Gap pair
    fly(GAP_A)
    gaps = []
    for _ in range(10):
        a = origin().get("active") or {}
        nb = [n for n in a.get("nearby") or [] if n.get("name") == GAP_B]
        gaps.append(nb[0]["distanceM"] if nb else None)
        time.sleep(1)
    a = origin().get("active") or {}
    good = [g for g in gaps if isinstance(g, (int, float))]
    out["gap"] = {"distances": good, "spread": (max(good) - min(good)) if good else None, "fromOriginM": a.get("fromOriginM"),
                  "ulpAtOriginM": a.get("ulpAtOriginM"), "mainBody": a.get("mainBody"), "parts": a.get("parts")}
    s2.to_ts(save=True)
    out["exceptions"] = exceptions_since(mark)
    return out


def compare(key, ref, now):
    """Verdicts for one reading against the reference (the default layout)."""
    o, r = now.get("orbit", {}), ref.get("orbit", {})
    sp = (o.get("sample") or {}).get("smaRelSpread")
    verdict(key + ".orbit", sp is not None and sp < 1e-6 and o.get("active", {}).get("mainBody") == r.get("active", {}).get("mainBody"),
            "sma spread %s, body %s" % (sp, o.get("active", {}).get("mainBody")))
    l, rl = now.get("landed", {}), ref.get("landed", {})
    dh = None
    if isinstance(l.get("heightFromTerrain"), (int, float)) and isinstance(rl.get("heightFromTerrain"), (int, float)):
        dh = l["heightFromTerrain"] - rl["heightFromTerrain"]
    verdict(key + ".landed", l.get("situation") == "LANDED" and dh is not None and abs(dh) < 0.1 and l.get("parts") == rl.get("parts"),
            "situation %s, height change %s m, parts %s/%s" % (l.get("situation"), dh, l.get("parts"), rl.get("parts")))
    g = now.get("gap", {})
    first = (g.get("distances") or [None])[0]
    verdict(key + ".gap", g.get("spread") is not None and g["spread"] < 0.05 and first is not None and abs(first - 100) < 1
            and g.get("parts") == ref.get("gap", {}).get("parts"),
            "spacing %s m (placed 100 m), spread %s m, from origin %s m" % (first, g.get("spread"), g.get("fromOriginM")))
    verdict(key + ".noExceptions", not now.get("exceptions"), (now.get("exceptions") or [])[:4])


def ladder():
    ensure()
    ref = R.get("reference")
    if not ref:
        raise SystemExit("Run setup first.")
    for d in DISTANCES:
        dk = "%.0e" % d
        for anchor in ANCHORS:
            key = "ladder.%s.%s" % (dk, "kerbol" if anchor == "kerbol" else "L")
            r = move(anchor, d)
            log(key + ".move", {"result": r.get("result"), "reason": r.get("reason"), "stars": r.get("stars")})
            if r.get("ok") is False and r.get("reason"):
                verdict(key + ".move", False, r.get("reason"))
                continue
            gp = call("/origin/place-gap", {"names": GAP_A + "," + GAP_B, "star": "0", "offsetM": 5e12, "spacingM": 100})
            save_now()
            log(key + ".placeGap", gp.get("placed") or gp.get("reason"))
            now = readings(key)
            log(key, now)
            compare(key, ref, now)


def ksc():
    ensure()
    d = max(DISTANCES)
    r = move("0", d)
    log("ksc.move", {"result": r.get("result")})
    mark = errors_mark()
    s2.to_sc(save=True); time.sleep(5); s2.shot("ksc-spacecenter")
    s2.launch("Bug-E Buggy", "SPH")
    tp("rename", {"name": ROVER})
    try:
        ksp.group("brakes", True)
    except Exception as e:
        print("brakes:", e, flush=True)
    time.sleep(10)
    samples = []
    for _ in range(5):
        a = origin().get("active") or {}
        samples.append((a.get("srfSpeed"), a.get("heightFromTerrain")))
        time.sleep(2)
    log("ksc.samples", samples)
    a = origin().get("active") or {}
    log("ksc.rover", {k: a.get(k) for k in ("mainBody", "situation", "srfSpeed", "heightFromTerrain", "parts", "fromOriginM", "ulpAtOriginM")})
    s2.shot("ksc-rover")
    hs = [h for _, h in samples if isinstance(h, (int, float))]
    verdict("ksc.rover", a.get("situation") in ("LANDED", "PRELAUNCH") and (a.get("srfSpeed") or 9) < 0.05 and (a.get("parts") or 0) > 1
            and hs and max(hs) - min(hs) < 0.01,
            "situation %s srfSpeed %s parts %s, %s m from the origin" % (a.get("situation"), a.get("srfSpeed"), a.get("parts"), a.get("fromOriginM")))
    s2.to_sc(save=True)
    verdict("ksc.noExceptions", not exceptions_since(mark), exceptions_since(mark)[:5])


def reload():
    ensure()
    d = max(DISTANCES)
    r = move("0", d)
    before = origin()
    log("reload.before", {k: before.get(k) for k in ("anchor", "layoutId")})
    s2.scene("MAINMENU", save=True); time.sleep(5)
    mark = errors_mark()
    ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(8)
    guard()
    after = origin()
    log("reload.after", {k: after.get(k) for k in ("anchor", "layoutId", "stars")})
    verdict("reload.layout", after.get("layoutId") == before.get("layoutId") and after.get("anchor") == before.get("anchor"),
            "before %s/%s after %s/%s" % (before.get("anchor"), before.get("layoutId"), after.get("anchor"), after.get("layoutId")))
    now = readings("reload")
    log("reload.readings", now)
    compare("reload", R["reference"], now)


def home():
    ensure()
    d = max(DISTANCES)
    move("0", d)
    names = R["names"]
    mark = errors_mark()
    fly(names["orbit"])
    plan = call("/travel/plan", {"star": "kerbol"})
    log("home.plan", {k: plan.get(k) for k in ("canStart", "reasons", "kind")})
    start = call("/travel/start", {})
    log("home.start", {k: start.get(k) for k in ("ok", "reason", "state", "message")})
    time.sleep(8)
    a = origin().get("active") or {}
    log("home.arrived", {k: a.get(k) for k in ("mainBody", "refBody", "sma", "ecc", "fromOriginM", "ulpAtOriginM", "fromKerbolM", "distanceToSun", "parts")})
    smp = sample_orbit(8)
    log("home.sample", smp)
    verdict("home.arrived", a.get("refBody") == "Sun" and smp.get("smaRelSpread") is not None and smp["smaRelSpread"] < 1e-6,
            "ref %s, sma spread %s, %s m from the origin" % (a.get("refBody"), smp.get("smaRelSpread"), a.get("fromOriginM")))
    s2.shot("home-arrived")
    r = move("kerbol", d)
    fly(names["orbit"])
    a = origin().get("active") or {}
    smp = sample_orbit(8)
    log("home.reanchored", {"active": {k: a.get(k) for k in ("refBody", "fromOriginM", "ulpAtOriginM")}, "sample": smp})
    verdict("home.reanchored", a.get("refBody") == "Sun" and smp.get("smaRelSpread") is not None and smp["smaRelSpread"] < 1e-6,
            "%s m from the origin, sma spread %s" % (a.get("fromOriginM"), smp.get("smaRelSpread")))
    s2.to_ts(save=True)
    verdict("home.noExceptions", not exceptions_since(mark), exceptions_since(mark)[:5])


def reset():
    ensure()
    r = move("kerbol", DEFAULT_D)
    log("reset", {"result": r.get("result")})


def anchor_now():
    return origin().get("anchor")


def focus(body):
    r = call("/map-camera", {"body": body, "distanceRadii": 40})
    time.sleep(3)
    return r


def rule():
    """R1-R3: the root follows the player. Kerbol 8e20 m from L's star throughout."""
    ensure()
    D = 8e20
    s2.to_ts(save=True)
    focus("PGSlot01")
    r = call("/origin/move", {"anchor": "0", "distanceM": D})
    save_now()
    log("rule.start", {"anchor": anchor_now(), "result": r.get("result")})
    mark = errors_mark()
    # Tracking Station focus (R2, R3): Kerbin moves the root home, L's planet moves it back.
    focus("Kerbin")
    a_home = anchor_now()
    s2.shot("rule-ts-kerbin")
    focus("PGSlot01")
    a_l = anchor_now()
    s2.shot("rule-ts-L")
    verdict("rule.tsFocus", a_home == "Sun" and a_l == "PGSlot00", "Kerbin focus -> %s, L focus -> %s" % (a_home, a_l))
    # Space Center (R2): home.
    s2.to_sc(save=True)
    time.sleep(3)
    a_sc = anchor_now()
    verdict("rule.spaceCenter", a_sc == "Sun", "anchor %s" % a_sc)
    # Flight start (R2): flying a vessel at L moves the root to L before it loads.
    s2.to_ts(save=True)
    fly(R["names"]["landed"])
    a = origin().get("active") or {}
    verdict("rule.flightL", anchor_now() == "PGSlot00" and (a.get("fromOriginM") or 1e30) < 1e14,
            "anchor %s, %s m from the origin" % (anchor_now(), a.get("fromOriginM")))
    try:
        ksp.group("brakes", True)
    except Exception:
        pass
    # The jump home (R1): an L orbiter, by the reload path.
    s2.to_ts(save=False)
    orbiters = [v["name"] for v in vessels() if v.get("star") == "PGSlot00" and v.get("situation") == "ORBITING"
                and v.get("type") not in ("Debris", "SpaceObject") and v["name"] not in (GAP_A, GAP_B)]
    log("rule.orbiters", orbiters)
    fly(orbiters[0])
    s2.clear_nodes()
    plan = call("/travel/plan", {"star": "kerbol"})
    start = call("/travel/start", {})
    log("rule.jump.start", {k: start.get(k) for k in ("ok", "reason", "state", "message")})
    ok, a = False, {}
    for _ in range(24):
        time.sleep(5)
        try:
            a = origin().get("active") or {}
            st = call("/travel").get("last") or {}
            if st.get("state") in ("arrived", "failed", "recovered") and a.get("refBody"):
                ok = True
                break
        except Exception as ex:
            print("waiting:", ex, flush=True)
    log("rule.jump.arrived", {"state": (call("/travel").get("last") or {}).get("state"),
                              "active": {k: a.get(k) for k in ("name", "refBody", "fromOriginM", "ulpAtOriginM", "sma", "ecc")}, "anchor": anchor_now()})
    smp = sample_orbit(8)
    verdict("rule.jumpHome", ok and a.get("refBody") == "Sun" and anchor_now() == "Sun" and smp.get("smaRelSpread") is not None
            and smp["smaRelSpread"] < 1e-6, "state ok %s, ref %s, anchor %s, %s m from the origin, sma spread %s" %
            (ok, a.get("refBody"), anchor_now(), a.get("fromOriginM"), smp.get("smaRelSpread")))
    s2.shot("rule-jump-home")
    s2.to_ts(save=True)
    verdict("rule.noExceptions", not exceptions_since(mark), exceptions_since(mark)[:5])


FUNCS = {"setup": setup, "ref": ref, "rule": rule, "ladder": ladder, "ksc": ksc, "reload": reload, "home": home, "reset": reset}

if __name__ == "__main__":
    for c in CASES or ["setup", "ref", "ladder", "ksc", "reload", "home", "reset"]:
        print("==== " + c, flush=True)
        try:
            FUNCS[c]()
        except SystemExit:
            raise
        except Exception as e:
            log(c + ".error", repr(e))
            verdict(c + ".ran", False, repr(e))
    v = R.get("verdicts", {})
    print("PASS %d FAIL %d" % (sum(1 for x in v.values() if x["pass"]), sum(1 for x in v.values() if not x["pass"])), flush=True)
