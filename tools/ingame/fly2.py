"""Flying plan step 2 in game (docs/flying-plan.md): the moving root in the product. Stars at their real galactic positions
about an anchor that follows the player; every trip by reload; saves made before the root migrated on load.

Runs on its own install (KAB_KSP_DIR, e.g. Root-1) with a build of branch real-scale. Saves (fresh copies made by `setup`,
never the owner's): pgfly (from pgtravel), pgflymigrate (from pgtravel, for the migration case), pgflycareer (from
pgcareer). Sources: PG_FLY_SOURCES (default the Almost-Stock install's saves folder).

Cases:
  setup    copy the saves; load pgfly (a save made before the root: migrated on load); the tree, the patches, stars at their
           targets and real distances; the test vessels; two rovers parked in the gap near L (P-FlyGapA/B, 100 m apart);
           reference readings (L's orbiter, L's lander, the gap pair)
  axis     GET /origin/axis: each shown star's body where the sky draws it, seen from Kerbol
  ladder   for each anchor (home, L, G): the root moved there in the Tracking Station, the gap pair re-placed near L, then
           readings against the reference: orbit steady, lander within 10 cm, the pair within 1 mm, no exceptions
  trips    Jump and Cruise home -> L -> G -> home, each by reload (P4's check_trip)
  scenes   Space Center, VAB, Tracking Station focus on Kerbin, L's star and G's star: the anchor follows, no ship moves
           relative to its body
  reload   flying at L: F5/F9, and a main-menu reload: the anchor and the vessel as before
  migrate  pgflymigrate loaded fresh: drifters stay by their old star, home untouched, stars at their targets
  career   pgflycareer: Space Center, Tracking Station, a flight at L, 30 days: no exceptions, no pool body or root in
           contracts
Results in PG_TEST_OUT (fly2.json, shots/).
"""
import json, os, shutil, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out", "fly2"))
os.makedirs(OUT + "/shots", exist_ok=True)
os.environ["PG_TEST_OUT"] = OUT
sys.path.insert(0, HERE)
import p4step2 as s2   # noqa: E402

s2.OUT = OUT
s2.JSON = os.path.join(OUT, "fly2.json")
s2.R = json.load(open(s2.JSON)) if os.path.exists(s2.JSON) else {}
log, verdict, record, call, tp, active = s2.log, s2.verdict, s2.record, s2.call, s2.tp, s2.active
ksp, pg = s2.ksp, s2.pg
R = s2.R

SAVE = "pgfly"
s2.SAVE = SAVE
SOURCES = os.environ.get("PG_FLY_SOURCES", "/home/ayd/Documents/KSP DEV Instances/Almost-Stock/saves")
COPIES = {"pgfly": "pgtravel", "pgflymigrate": "pgtravel", "pgflycareer": "pgcareer"}
GAP_A, GAP_B = "P-FlyGapA", "P-FlyGapB"
L, G = s2.L, s2.G
LY = 9.4607304725808e15
CASES = [a for a in sys.argv[1:] if not a.startswith("--")]


def guard(name=None):
    st = ksp.state()
    if st.get("save") in s2.FORBIDDEN:
        raise SystemExit("Refusing: the loaded save is " + str(st.get("save")) + ".")
    ksp.guard_save([name or s2.SAVE])


s2.guard = guard

_home_vessels = s2.home_vessels


def _home_without_gap(snap, traveller):
    """Ships in the gap orbit the moving root and are carried when it moves: not home vessels for "nothing moved"."""
    return {pid: v for pid, v in _home_vessels(snap, traveller).items() if v.get("mainBody") != "PGOrigin"}


s2.home_vessels = _home_without_gap

_home_diffs = s2.home_diffs


def _home_diffs_escapes(a, b, traveller):
    """A home ship that left Kerbol's SOI during a long skip now orbits the root (a gap ship): physics, not a trip bug."""
    escaped = [pid[:8] for pid, v in b["vessels"].items() if v.get("mainBody") == "PGOrigin" and a["vessels"].get(pid, {}).get("mainBody") == "Sun"]
    return [d for d in _home_diffs(a, b, traveller) if not any(str(d).startswith(e) for e in escaped)]


s2.home_diffs = _home_diffs_escapes


def origin():
    return call("/origin")


def saves_dir():
    return os.path.join(ksp.root, "saves")


def load(name, scene="TRACKSTATION"):
    st = ksp.state()
    if st.get("save") in s2.FORBIDDEN:
        raise SystemExit("Refusing: the loaded save is " + str(st.get("save")) + ".")
    s2.SAVE = name
    ksp.load_save(name, scene=scene)
    time.sleep(8)
    guard(name)


def ensure(name=SAVE):
    st = ksp.state()
    if not st.get("gameLoaded") or st.get("save") != name:
        load(name)
    s2.SAVE = name
    guard(name)


def mark():
    return ksp.mark("fly2")


def exceptions_since(m):
    errs = s2.errors_since(m)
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


def stars(o=None):
    return {s["name"]: s for s in (o or origin()).get("stars") or []}


def vessels():
    return s2.state().get("vessels", [])


def placed_ok(key, o):
    rows = [s for s in o.get("stars") or [] if s.get("system")]
    bad = [(s["name"], s.get("offTargetM"), s.get("driftAllowanceM")) for s in rows
           if not isinstance(s.get("offTargetM"), (int, float)) or s["offTargetM"] > (s.get("driftAllowanceM") or 1.0)]
    verdict(key + ".placed", rows and not bad,
            {s["name"]: (s.get("system"), s.get("fromRootM"), s.get("offTargetM"), s.get("driftAllowanceM")) for s in rows} if not bad else bad)


# ------------------------------------------------------------------ setup

def copy_saves():
    st = ksp.state()
    if st.get("gameLoaded"):
        if st.get("scene") == "FLIGHT":
            s2.scene("TRACKSTATION", save=False); time.sleep(4)
        s2.scene("MAINMENU", save=False); time.sleep(4)
    for dst, src in COPIES.items():
        a, b = os.path.join(SOURCES, src), os.path.join(saves_dir(), dst)
        if not os.path.isfile(os.path.join(a, "persistent.sfs")):
            raise SystemExit("No " + a)
        if os.path.isdir(b):
            shutil.rmtree(b)
        shutil.copytree(a, b, ignore=shutil.ignore_patterns("*.kabbackup-*", "pg-before-trip*", "quicksave*"))
    log("setup.copied", COPIES)


def pick_vessels():
    rows = vessels()
    real = [v for v in rows if v.get("type") not in ("Debris", "SpaceObject", "Flag")]
    orbit = [v for v in real if v.get("star") == "PGSlot00" and v.get("situation") == "ORBITING"]
    landed = [v for v in real if v.get("star") == "PGSlot00" and v.get("situation") == "LANDED"]
    home = [v for v in real if v.get("mainBody") == "Kerbin" and v.get("situation") == "ORBITING"]
    return orbit, landed, home


def make_gap_pair():
    for name, mna in ((GAP_A, 0.0), (GAP_B, 1.0)):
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


def place_gap():
    s2.to_ts(save=True)
    gp = call("/origin/place-gap", {"names": GAP_A + "," + GAP_B, "star": "0", "offsetM": 5e12, "spacingM": 100})
    save_now()
    return gp


def setup():
    copy_saves()
    m = mark()
    load(SAVE)
    o = origin()
    st = stars(o)
    log("setup.origin", o)
    verdict("setup.exists", o.get("exists") and o.get("patchesOk") and o.get("poolVersion") == 4, "exists %s patches %s poolVersion %s" % (o.get("exists"), o.get("patches"), o.get("poolVersion")))
    verdict("setup.tree", o.get("treeRoot") == "PGOrigin" and o.get("planetariumSun") == "Sun" and o.get("sunInstance") == "Sun",
            "treeRoot %s, Planetarium.Sun %s, Sun.Instance %s" % (o.get("treeRoot"), o.get("planetariumSun"), o.get("sunInstance")))
    k = st.get("Sun") or {}
    verdict("setup.kerbol", k.get("parent") == "PGOrigin" and abs((k.get("soi") or 0) - 4e12) < 1, "parent %s SOI %s" % (k.get("parent"), k.get("soi")))
    verdict("setup.migrated", isinstance(o.get("migrated"), int) and o["migrated"] >= 0, "migrated %s; anchor %s" % (o.get("migrated"), o.get("anchorText")))
    placed_ok("setup", o)
    # Real distances: L 139.7 ly and G 39.9 ly from home (P4 step 3), so from Kerbol.
    lrow = [s for s in o.get("stars") or [] if s.get("system") == L]
    grow = [s for s in o.get("stars") or [] if s.get("system") == G]
    if lrow:
        verdict("setup.realDistanceL", abs(lrow[0]["fromKerbolM"] / LY - 139.7) < 0.1, "L %.3f ly from Kerbol" % (lrow[0]["fromKerbolM"] / LY))
    if grow:
        verdict("setup.realDistanceG", abs(grow[0]["fromKerbolM"] / LY - 39.9) < 0.1, "G %.3f ly from Kerbol" % (grow[0]["fromKerbolM"] / LY))
    orbit, landed, home = pick_vessels()
    log("setup.vessels", {"orbit": [v["name"] for v in orbit], "landed": [v["name"] for v in landed], "home": [v["name"] for v in home]})
    if not orbit or not landed or not home:
        raise SystemExit("pgfly lacks an L orbiter, an L lander or a Kerbin orbiter")
    def prefer(rows, name):
        return name if any(v["name"] == name for v in rows) else rows[0]["name"]
    R["names"] = {"orbit": prefer(orbit, "P4T-L-orbit"), "landed": prefer(landed, "P4T-L-lander"), "home": prefer(home, "P4T2-home")}
    s2.save_results()
    make_gap_pair()
    log("setup.placeGap", place_gap())
    R["reference"] = readings("reference")
    log("reference", R["reference"])
    verdict("setup.noExceptions", not exceptions_since(m), exceptions_since(m)[:5])


# ------------------------------------------------------------------ readings

def sample_orbit(seconds=8):
    smas = []
    for _ in range(seconds):
        a = (origin().get("active") or {})
        smas.append(a.get("sma"))
        time.sleep(1)
    good = [x for x in smas if isinstance(x, (int, float))]
    return {"smaFirst": good[0] if good else None, "smaRelSpread": (max(good) - min(good)) / abs(good[0]) if good else None}


def readings(tag):
    m = mark()
    out = {"tag": tag}
    names = R["names"]
    fly(names["orbit"])
    a = origin().get("active") or {}
    out["anchorInFlight"] = origin().get("anchorText")
    out["orbit"] = {"active": {k: a.get(k) for k in ("mainBody", "refBody", "situation", "fromRootM", "fromKerbolM", "distanceToSun", "sunBody", "parts")}}
    out["orbit"]["sample"] = sample_orbit(8)
    s2.shot(tag + "-orbit")
    fly(names["landed"])
    s2.calm_landed(60)
    try:
        ksp.group("brakes", True)
    except Exception as e:
        print("brakes:", e, flush=True)
    time.sleep(2)
    a = origin().get("active") or {}
    out["landed"] = {k: a.get(k) for k in ("mainBody", "situation", "altitude", "heightFromTerrain", "srfSpeed", "parts", "fromRootM")}
    s2.shot(tag + "-landed")
    fly(GAP_A)
    gaps = []
    for _ in range(10):
        a = origin().get("active") or {}
        nb = [n for n in a.get("nearby") or [] if n.get("name") == GAP_B]
        gaps.append(nb[0]["distanceM"] if nb else None)
        time.sleep(1)
    a = origin().get("active") or {}
    good = [g for g in gaps if isinstance(g, (int, float))]
    out["gap"] = {"distances": good, "spread": (max(good) - min(good)) if good else None, "fromRootM": a.get("fromRootM"),
                  "mainBody": a.get("mainBody"), "sunBody": a.get("sunBody"), "distanceToSun": a.get("distanceToSun"), "parts": a.get("parts")}
    s2.to_ts(save=True)
    out["exceptions"] = exceptions_since(m)
    return out


def compare(key, ref, now):
    o, r = now.get("orbit", {}), ref.get("orbit", {})
    sp = (o.get("sample") or {}).get("smaRelSpread")
    verdict(key + ".orbit", sp is not None and sp < 1e-6 and o.get("active", {}).get("mainBody") == r.get("active", {}).get("mainBody"),
            "sma spread %s, body %s, %s m from the root" % (sp, o.get("active", {}).get("mainBody"), o.get("active", {}).get("fromRootM")))
    l, rl = now.get("landed", {}), ref.get("landed", {})
    dh = None
    if isinstance(l.get("heightFromTerrain"), (int, float)) and isinstance(rl.get("heightFromTerrain"), (int, float)):
        dh = l["heightFromTerrain"] - rl["heightFromTerrain"]
    verdict(key + ".landed", l.get("situation") == "LANDED" and dh is not None and abs(dh) < 0.1 and l.get("parts") == rl.get("parts"),
            "situation %s, height change %s m, parts %s/%s" % (l.get("situation"), dh, l.get("parts"), rl.get("parts")))
    g = now.get("gap", {})
    first = (g.get("distances") or [None])[0]
    verdict(key + ".gap", g.get("spread") is not None and g["spread"] < 0.001 and first is not None and abs(first - 100) < 1 and g.get("parts") == ref.get("gap", {}).get("parts"),
            "spacing %s m (placed 100 m), spread %s m, %s m from the root, sun %s" % (first, g.get("spread"), g.get("fromRootM"), g.get("sunBody")))
    verdict(key + ".noExceptions", not now.get("exceptions"), (now.get("exceptions") or [])[:4])


# ------------------------------------------------------------------ cases

def axis():
    ensure()
    s2.to_ts(save=False)
    m = mark()
    for focus in ("home", "0"):
        r = call("/origin/move", {"anchor": focus})
        a = call("/origin/axis")
        log("axis." + focus, a)
        rows = a.get("stars") or []
        verdict("axis.%s.layoutVsElement" % focus, rows and all(x.get("layoutVsElementDeg", 9) < 1e-6 for x in rows),
                {x["star"]: x.get("layoutVsElementDeg") for x in rows})
        verdict("axis.%s.bodyVsSky" % focus, rows and all(x.get("bodyVsSkyDeg", 9) < 0.5 for x in rows),
                {x["star"]: x.get("bodyVsSkyDeg") for x in rows})
    verdict("axis.noExceptions", not exceptions_since(m), exceptions_since(m)[:4])


def ladder():
    ensure()
    ref = R.get("reference")
    if not ref:
        raise SystemExit("Run setup first.")
    for anchor in ("home", "0", G):
        key = "ladder." + ("G" if anchor == G else anchor)
        # The pair is placed with the root at L (where positions are exact), then the root goes to the ladder's anchor:
        # the pair must come back exact (its gap record), whatever the anchor.
        s2.to_ts(save=True)
        call("/origin/move", {"anchor": "0"})
        log(key + ".placeGap", place_gap())
        r = call("/origin/move", {"anchor": anchor})
        log(key + ".move", {"result": r.get("result"), "reason": r.get("reason"), "anchor": r.get("anchorText")})
        if r.get("ok") is False:
            verdict(key + ".move", False, r.get("reason"))
            continue
        placed_ok(key, r)
        save_now()
        now = readings(key)
        log(key, now)
        compare(key, ref, now)


def trips():
    ensure()
    pid = s2.start_position()
    log("trips.start", {"traveller": pid, "current": s2.current()})
    s2.pin_group0()
    try:
        s2.check_trip("trips.homeToL.jump", L, "Insert", "reload")
        o = origin(); log("trips.homeToL.origin", {"anchor": o.get("anchorText"), "active": o.get("active")})
        verdict("trips.homeToL.anchor", L in (o.get("anchor") or ""), o.get("anchorText"))
        s2.check_trip("trips.LToG.jump", G, "ReskinInsert", "reload")
        o = origin(); verdict("trips.LToG.anchor", G in (o.get("anchor") or ""), o.get("anchorText"))
        s2.check_trip("trips.GToHome.jump", "kerbol", "Insert", "reload")
        o = origin(); verdict("trips.GToHome.anchor", s2.SEED in (o.get("anchor") or "") and "2147483647" in (o.get("anchor") or ""), o.get("anchorText"))
        # Cruise: leave Kerbin's SOI on an escape orbit first (P4 step 3's setup), then cruise to G.
        try:
            esc = tp("teleport", {"shape": "escape", "radiusM": 2e10, "periapsisM": 1.5e10, "vInfMps": 8000, "inclinationDeg": 30, "watchS": 5})
            log("trips.cruise.escape", esc.get("escape") or esc.get("message"))
            s2.wait_unpacked(30)
        except Exception as e:
            log("trips.cruise.escape", "failed: %s" % e)
        # G stayed loaded in group 0 since L -> G, so home -> G is an Insert.
        s2.check_trip("trips.homeToG.cruise", G, "Insert", "reload", how="Cruise")
    finally:
        s2.unpin()
    s2.to_ts(save=True)
    placed_ok("trips.end", origin())


def rel_orbits():
    """Each vessel's orbit about its own body (sma, ecc, body), from the bridge's vessel rows."""
    out = {}
    for v in vessels():
        if v.get("type") in ("Debris", "SpaceObject", "Flag"):
            continue
        out[v.get("pid")] = (v.get("mainBody"), v.get("sma"), v.get("ecc"), v.get("situation"))
    return out


def same_orbits(a, b):
    diffs = []
    for pid, x in a.items():
        y = b.get(pid)
        if y is None:
            diffs.append((pid, "gone"))
            continue
        if x[0] != y[0] or x[3] != y[3]:
            diffs.append((pid, x, y))
            continue
        if x[0] == "PGOrigin" or x[3] in ("LANDED", "SPLASHED", "PRELAUNCH"):
            continue
        if isinstance(x[1], (int, float)) and isinstance(y[1], (int, float)) and abs(x[1] - y[1]) > 1e-6 * max(1.0, abs(x[1])):
            diffs.append((pid, x, y))
    return diffs


def ensure_L():
    """scenes and reload read L in slot group 0 (PGSlot01, P4T-L-orbit): trips leave G there, so load L back first."""
    ensure()
    if s2.current() == L:
        return
    s2.to_ts(save=True)
    s2.pin_group0()
    try:
        r, took = s2.gmap_load(L)
        log("ensureL", {"took": took, "current": s2.current()})
    finally:
        s2.unpin()
    s2.to_ts(save=True)


def scenes():
    ensure_L()
    s2.to_ts(save=True)
    base = rel_orbits()
    m = mark()
    seq = []
    s2.to_sc(save=True); time.sleep(3)
    seq.append(("SPACECENTER", origin().get("anchorText")))
    try:
        s2.scene("VAB", save=True); time.sleep(6)
        seq.append(("EDITOR", origin().get("anchorText")))
        s2.to_sc(save=False); time.sleep(3)
    except Exception as e:
        seq.append(("EDITOR", "failed: %s" % e))
    s2.to_ts(save=True); time.sleep(3)
    for body in ("Kerbin", "PGSlot01", "PGSlot41"):
        try:
            pg("/map-camera", {"body": body, "distanceRadii": 8})
        except Exception as e:
            print("focus", body, e, flush=True)
        time.sleep(3)
        o = origin()
        seq.append(("TS " + body, o.get("anchorText")))
        s2.shot("scenes-ts-" + body)
    log("scenes.sequence", seq)
    home_anchor = [a for s, a in seq if s in ("SPACECENTER", "EDITOR")]
    verdict("scenes.homeAnchor", home_anchor and all(a and "2147483647" in a for a in home_anchor), home_anchor)
    ts = {s: a for s, a in seq if s.startswith("TS ")}
    verdict("scenes.tsFollows", ts.get("TS PGSlot01") and L in ts["TS PGSlot01"] and ts.get("TS Kerbin") and "2147483647" in ts["TS Kerbin"], ts)
    after = rel_orbits()
    d = same_orbits(base, after)
    verdict("scenes.noShipMoved", not d, d[:4])
    placed_ok("scenes", origin())
    verdict("scenes.noExceptions", not exceptions_since(m), exceptions_since(m)[:4])


def reload():
    ensure_L()
    names = R["names"]
    m = mark()
    fly(names["orbit"])
    a0 = origin()
    ksp.quicksave(); time.sleep(3)
    ksp.quickload(); time.sleep(12)
    fly(names["orbit"])
    s2.wait_unpacked(40)
    a1 = origin()
    verdict("reload.f9Anchor", a0.get("anchor") == a1.get("anchor"), "%s -> %s" % (a0.get("anchorText"), a1.get("anchorText")))
    o0, o1 = a0.get("active") or {}, a1.get("active") or {}
    verdict("reload.f9Vessel", o0.get("name") == o1.get("name") and o0.get("mainBody") == o1.get("mainBody") and
            abs((o0.get("sma") or 0) - (o1.get("sma") or 1)) < 1e-6 * abs(o0.get("sma") or 1), (o0.get("name"), o0.get("sma"), o1.get("sma")))
    s2.to_ts(save=True)
    anchor_saved = origin().get("anchor")
    s2.scene("MAINMENU", save=False); time.sleep(4)
    load(SAVE)
    a2 = origin()
    verdict("reload.menuAnchor", a2.get("anchor") == anchor_saved, "%s (saved %s)" % (a2.get("anchorText"), anchor_saved))
    placed_ok("reload", a2)
    verdict("reload.noExceptions", not exceptions_since(m), exceptions_since(m)[:4])


# Two drifters written into pgflymigrate in the old layout (Kerbol the root, L's star 1e13 m out at mean anomaly 0, epoch 0):
# one 6e12 m beyond L's old place (outside its 4e12 m SOI), one 5e12 m from Kerbol on the far side.
DRIFTERS = {"P4T-p013": ({"SMA": "16000000000000", "MNA": "0"}, "PGSlot00", 6e12),
            "P4T2-trav": ({"SMA": "5000000000000", "MNA": "3.141592653589793"}, "Sun", 5e12)}


def plant_drifters(path):
    import re
    t = open(path).read()
    done = []
    for name, (vals, _, _) in DRIFTERS.items():
        i = t.find("\n\t\t\tname = " + name + "\n")
        if i < 0:
            continue
        j = t.find("ORBIT\n", i)
        k = t.find("}", j)
        block = t[j:k]
        new = block
        for key, v in dict({"REF": "0", "ECC": "0", "INC": "0", "LPE": "0", "LAN": "0", "EPH": "0"}, **vals).items():
            new = re.sub(r"(\n\t*%s = )\S+" % key, lambda mm: mm.group(1) + v, new)
        t = t[:j] + new + t[k:]
        done.append(name)
    open(path, "w").write(t)
    return done


def migrate():
    m = mark()
    st = ksp.state()
    if st.get("gameLoaded"):
        s2.scene("MAINMENU", save=st.get("scene") != "FLIGHT"); time.sleep(4)
    planted = plant_drifters(os.path.join(saves_dir(), "pgflymigrate", "persistent.sfs"))
    log("migrate.planted", planted)
    load("pgflymigrate")
    o = origin()
    log("migrate.origin", {k: o.get(k) for k in ("anchorText", "migrated", "last", "gap")})
    placed_ok("migrate", o)
    gap = {g["name"]: g for g in o.get("gap") or []}
    rows = {}
    for name in planted:
        want_star, want_d = DRIFTERS[name][1], DRIFTERS[name][2]
        g = gap.get(name) or {}
        rows[name] = (g.get("nearestStar"), g.get("nearestStarM"), want_star, want_d)
    ok = planted and all(r[0] == r[2] and isinstance(r[1], (int, float)) and abs(r[1] - r[3]) < 0.05 * r[3] for r in rows.values())
    verdict("migrate.driftersByTheirStar", ok, rows)
    verdict("migrate.count", o.get("migrated") == len(planted), "migrated %s, planted %d" % (o.get("migrated"), len(planted)))
    _, _, home = pick_vessels()
    verdict("migrate.homeVessels", len(home) > 0, [v["name"] for v in home][:6])
    verdict("migrate.noExceptions", not exceptions_since(m), exceptions_since(m)[:4])
    s2.scene("MAINMENU", save=False); time.sleep(4)


def career():
    m = mark()
    st = ksp.state()
    if st.get("gameLoaded"):
        s2.scene("MAINMENU", save=st.get("scene") != "FLIGHT"); time.sleep(4)
    load("pgflycareer", scene="SPACECENTER")
    o = origin()
    verdict("career.scAnchor", "2147483647" in (o.get("anchor") or ""), o.get("anchorText"))
    s2.to_ts(save=True); time.sleep(3)
    try:
        ksp.warp(index=6); time.sleep(10); ksp.warp(stop=True); time.sleep(3)
    except Exception as e:
        log("career.warp", "failed: %s" % e)
    guards = pg("/home-guards")
    log("career.guards", guards)
    save_now()
    import re
    text = open(os.path.join(saves_dir(), "pgflycareer", "persistent.sfs")).read()
    i = text.find("name = ContractSystem")
    block = text[i:text.find("\n\tSCENARIO", i + 1)] if i >= 0 else ""
    refs = [int(x) for x in re.findall(r"(?:targetBody|body|Body) = (\d+)\s*$", block, re.M)]
    pool = [x for x in refs if x >= 17]
    verdict("career.contractsHome", not pool, "body refs %s; pool or root: %s" % (sorted(set(refs)), pool))
    verdict("career.noExceptions", not exceptions_since(m), exceptions_since(m)[:6])
    # R5: stock's asteroid and comet spawner and Sentinel's body walk, with the root at home (Space Center) and moved to L
    # (Tracking Station focus on L's planet). SMAs beyond Eeloo hit stock's unbounded list read before SentinelRootWalk.
    for where in ("home", "L"):
        m2 = mark()
        if where == "home":
            s2.to_sc(save=True); time.sleep(4)
        else:
            s2.to_ts(save=True); time.sleep(3)
            pg("/map-camera", {"body": "PGSlot01", "distanceRadii": 8}); time.sleep(4)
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
        verdict("career.%s.noExceptions" % where, not exceptions_since(m2), exceptions_since(m2)[:5])
    save_now()
    s2.scene("MAINMENU", save=True); time.sleep(4)


FUNCS = {"copy": copy_saves, "setup": setup, "axis": axis, "ladder": ladder, "trips": trips, "scenes": scenes, "reload": reload, "migrate": migrate, "career": career}

if __name__ == "__main__":
    for c in CASES or ["setup", "axis", "ladder", "scenes", "reload", "trips", "migrate", "career"]:
        print("== " + c, flush=True)
        try:
            FUNCS[c]()
        except SystemExit:
            raise
        except Exception as e:
            import traceback
            traceback.print_exc()
            verdict(c + ".ran", False, "%s: %s" % (type(e).__name__, e))
        s2.save_results()
    v = R.get("verdicts", {})
    bad = [k for k, x in v.items() if not x.get("pass")]
    print("DONE; %d PASS, %d FAIL%s" % (len(v) - len(bad), len(bad), (": " + ", ".join(bad)) if bad else ""), flush=True)
