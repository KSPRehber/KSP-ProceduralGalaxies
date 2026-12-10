"""Probe M0.1 of docs/multi-galaxy-plan.md (step 0): Kerbol far from the moving root, in game.

Other galaxies would put the root 1.5e21 to 5e22 m from Kerbol. This probe moves the root (dev route
POST /origin/move-far, Dev/OriginProbe.cs) to a point anchor that far from Kerbol, given as home's sector plus a large
whole-sector offset, with home vessels present, L loaded and ships in the gap, and reads what breaks.

Runs on its own install (KAB_KSP_DIR, e.g. Fly-3) with main's build plus the probe routes. Save: pgm01, a fresh copy of the
install's own pgfly (a pgtravel copy made before the root: migrated on load); never the owner's saves.

Vessels the setup adds: P-FlyGapA/B (fly2's pair, 100 m apart, 5e12 m beyond L's star), M01-Far (one ship flown at the far
anchor), P-M01A/B (a pair 100 m apart at the far anchor, 1e9 m from M01-Far), M01-HomeRover (landed on Kerbin's runway).

Cases:
  copy      saves/pgfly -> saves/pgm01 (persistent.sfs and Ships only)
  setup     load pgm01; the root and patches; the vessels above; reference readings (L's orbiter, L's lander, the home
            rover, the pair near L)
  home      the baseline: the same sequence as a distance with distanceM 0 (M01-Far 5e12 m from Kerbol, anchored home)
  d1e18     a control inside the home galaxy (100 ly, past FD18's 1e16 m line)
  d1.5e21 d2.4e22 d1e24
            the root moved so Kerbol is that far; M01-Far and P-M01A/B placed at the anchor; then: flight on M01-Far
            (anchor, distances, non-finite values, frame time) and its map view; stock F9; the Tracking Station focused
            on M01-Far; the Space Center; the VAB; a main-menu reload and the flight again; the pair at the anchor read
            about the root after each move; then the root moved back home: every non-gap vessel's saved orbit and landed
            place against before, and the readings against the reference. KSP.log counted per scene (exceptions,
            errors, warnings, look rotation, AABB, NaN).
  home2     the baseline again (frame times bracket the run)
  smallsoi  home orbiters around small spheres (SMALL_SOI) and the leaver parked 60 km above Gilly
  soi1e20 soi3e20 soi7e20 soi1e21 soi1.5e21 soi2.4e22 soi1e24
            the root D away, 30,000 s of warp and a short flight there, the root home: no SOI transition, no orbit
            changed (R22); the frame-local test's counters and cost at D
The R22/R23 fixes add:
  realhome real1.5e21 real2.4e22 real1e24
            a real on-rails SOI change with the root D away: the leaver sent out of Gilly's sphere must become Eve's
  realloaded the same for the flown leaver in physics (stock's own test)
  soibench  the frame-local test's cost and agreement against stock's, home and far
  gaptrack  the pair near L placed once, then four far flights (flight start, F9, focus, Space Center): its spacing
            from the records after each and in physics before and after (PR #22's regression)
  The distance cases also read the pair at the anchor from the exact records (POST /origin/record-sep) at every stage
  and, after the trip home, again about the root with the Tracking Station focused on P-M01A.
Results in PG_TEST_OUT (mg01.json, shots/).
"""
import json, os, re, shutil, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import fly2  # noqa: E402

s2 = fly2.s2
OUT = fly2.OUT
s2.JSON = os.path.join(OUT, "mg01.json")
s2.R = json.load(open(s2.JSON)) if os.path.exists(s2.JSON) else {}
fly2.R = s2.R
R = s2.R
log, verdict, call, tp, ksp, pg = s2.log, s2.verdict, s2.call, s2.tp, s2.ksp, s2.pg

SAVE = os.environ.get("MG01_SAVE", "pgm01")
SOURCE = os.environ.get("MG01_SOURCE", "pgfly")
fly2.SAVE = SAVE
s2.SAVE = SAVE
fly2.ensure.__defaults__ = (SAVE,)

FAR, PAIR_A, PAIR_B, HOME_ROVER = "M01-Far", "P-M01A", "P-M01B", "M01-HomeRover"
GAP_A, GAP_B = fly2.GAP_A, fly2.GAP_B
HOME_TEXT = "2147483647"                      # home's star index in its VBID
DISTANCES = {"home": 0.0, "d1e18": 1e18, "d1.5e21": 1.5e21, "d2.4e22": 2.4e22, "d1e24": 1e24, "home2": 0.0}
UP_M, PAIR_SIDE_M, SPACING_M = 5e12, 1e9, 100.0
CASES = [a for a in sys.argv[1:] if not a.startswith("--")]
KSPLOG = os.path.join(ksp.root, "KSP.log")

origin, fly, save_now = fly2.origin, fly2.fly, fly2.save_now


def mark(tag):
    return ksp.mark("mg01-" + tag)


# ------------------------------------------------------------------ the save file

def sfs_vessels():
    """Every vessel of the saved flight state: name, sit, landed lat/lon/alt and the ORBIT values, by pid."""
    text = open(os.path.join(fly2.saves_dir(), SAVE, "persistent.sfs")).read()
    out = {}
    for m in re.finditer(r"\n\t\tVESSEL\n\t\t\{\n(.*?)\n\t\t\}", text, re.S):
        b = m.group(1)

        def g(k, src=b, ind="\t\t\t"):
            mm = re.search(r"(?:^|\n)%s%s = ([^\n]*)" % (ind, k), src)
            return mm.group(1) if mm else None
        o = re.search(r"\n\t\t\tORBIT\n\t\t\t\{\n(.*?)\n\t\t\t\}", b, re.S)
        ob = o.group(1) if o else ""
        orb = {k: g(k, ob, "\t\t\t\t") for k in ("SMA", "ECC", "INC", "LPE", "LAN", "MNA", "EPH", "REF")}
        out[g("pid")] = {"name": g("name"), "type": g("type"), "sit": g("sit"), "lat": g("lat"), "lon": g("lon"), "alt": g("alt"),
                         "orbit": orb}
    return out


def num(x):
    try:
        return float(x)
    except (TypeError, ValueError):
        return None


def drift(before, after, root_index):
    """Largest change of each saved orbital element (relative for SMA, absolute otherwise) and of landed places, over the
    vessels that do not orbit the root (gap ships are carried on purpose)."""
    worst = {k: 0.0 for k in ("SMA", "ECC", "INC", "LPE", "LAN", "MNA", "EPH")}
    worst_who = {}
    landed = {"lat": 0.0, "lon": 0.0, "alt": 0.0}
    missing, changed_ref, compared = [], [], 0
    for pid, a in before.items():
        if a["orbit"].get("REF") == str(root_index) or a.get("type") in ("SpaceObject",):
            continue
        b = after.get(pid)
        if b is None:
            missing.append(a["name"])
            continue
        if a["orbit"].get("REF") != b["orbit"].get("REF") or a.get("sit") != b.get("sit"):
            changed_ref.append((a["name"], a["orbit"].get("REF"), b["orbit"].get("REF"), a.get("sit"), b.get("sit")))
            continue
        compared += 1
        if a.get("sit") in ("LANDED", "SPLASHED", "PRELAUNCH"):
            # A landed vessel's ORBIT is rewritten from its place and the body's rotation at every save: compare the place.
            for k in landed:
                x, y = num(a.get(k)), num(b.get(k))
                if x is not None and y is not None:
                    landed[k] = max(landed[k], abs(y - x))
            continue
        for k in worst:
            x, y = num(a["orbit"].get(k)), num(b["orbit"].get(k))
            if x is None or y is None or x != x or y != y:
                continue
            d = abs(y - x) / abs(x) if k == "SMA" and x not in (0.0,) else abs(y - x)
            if d > worst[k]:
                worst[k] = d
                worst_who[k] = a["name"]
    return {"compared": compared, "worst": worst, "worstWho": worst_who, "landedMax": landed, "missing": missing, "changedRefOrSit": changed_ref}


# ------------------------------------------------------------------ KSP.log

def ksplog_segments(markers, wait=90):
    """KSP.log (flushed lazily) cut at the given markers, in order; counts per segment."""
    last = "[KAB] marker " + markers[-1]
    text = ""
    t0 = time.time()
    while time.time() - t0 < wait:
        text = open(KSPLOG, encoding="utf-8", errors="replace").read()
        if last in text:
            break
        time.sleep(3)
    out = {}
    for i in range(len(markers) - 1):
        a, b = "[KAB] marker " + markers[i], "[KAB] marker " + markers[i + 1]
        ia = text.rfind(a)
        ib = text.find(b, ia) if ia >= 0 else -1
        if ia < 0 or ib < 0:
            out[markers[i].split("#")[0]] = {"error": "markers not in KSP.log"}
            continue
        out[markers[i].split("#")[0]] = count_lines(text[ia:ib].splitlines()[1:])
    return out


def count_lines(lines):
    c = {"exc": 0, "err": 0, "wrn": 0, "exceptionMentions": 0, "lookRotation": 0, "aabb": 0, "isFinite": 0, "nan": 0, "infinity": 0,
         "soiTransitions": 0}
    uniq = {}
    for ln in lines:
        lvl = ln[1:4] if ln.startswith("[") else ""
        msg = re.sub(r"^\[[A-Z]{3} [0-9:.]+\] ", "", ln).strip()
        if lvl == "EXC":
            c["exc"] += 1
        elif lvl == "ERR":
            c["err"] += 1
        elif lvl == "WRN":
            c["wrn"] += 1
        if "Exception" in msg:
            c["exceptionMentions"] += 1
        if "Look rotation viewing vector is zero" in msg:
            c["lookRotation"] += 1
        if "AABB" in msg:
            c["aabb"] += 1
        if "IsFinite" in msg:
            c["isFinite"] += 1
        if re.search(r"\bNaN\b", msg):
            c["nan"] += 1
        if "Infinity" in msg:
            c["infinity"] += 1
        if "SOI Transition" in msg:
            c["soiTransitions"] += 1
        if lvl in ("EXC", "ERR", "WRN") or "SOI Transition" in msg or "AABB" in msg or "IsFinite" in msg or "Look rotation" in msg or re.search(r"\bNaN\b", msg) or "Infinity" in msg:
            key = lvl + " " + re.sub(r"\d+(\.\d+)?(E[+-]?\d+)?", "#", msg)[:160]
            uniq[key] = uniq.get(key, 0) + 1
    c["messages"] = sorted(([k, n] for k, n in uniq.items()), key=lambda x: -x[1])[:25]
    return c


# ------------------------------------------------------------------ readings

def frametime(tag, settle=6):
    """Frame times uncapped (vsync off, no frame limit) for a few seconds, then the install's own cap back."""
    try:
        pg("/frame-cap", {"fps": -1, "vsync": 0})
    except Exception as e:
        return {"error": str(e)}
    time.sleep(settle)
    f1 = ksp.frames()
    time.sleep(3)
    f2 = ksp.frames()
    try:
        pg("/frame-cap", {"fps": 120, "vsync": 1})
    except Exception as e:
        print("frame-cap restore failed:", e, flush=True)
    keys = ("meanMs", "p50Ms", "p95Ms", "p99Ms", "maxMs", "fps", "frames")
    out = {"a": {k: f1.get(k) for k in keys}, "b": {k: f2.get(k) for k in keys}}
    out["p50Ms"] = round((f1.get("p50Ms", 0) + f2.get("p50Ms", 0)) / 2, 3)
    out["meanMs"] = round((f1.get("meanMs", 0) + f2.get("meanMs", 0)) / 2, 3)
    log("ft." + tag, out)
    return out


def gap_rows_by_name():
    return {g["name"]: g for g in origin().get("gap") or []}


def pair_sep(a=PAIR_A, b=PAIR_B):
    rows = gap_rows_by_name()
    ra, rb = rows.get(a), rows.get(b)
    if not ra or not rb or not ra.get("posRoot") or not rb.get("posRoot"):
        return {"sep": None, "why": "not both in the gap", "a": bool(ra), "b": bool(rb)}
    pa, pb = ra["posRoot"], rb["posRoot"]
    sep = sum((x - y) ** 2 for x, y in zip(pa, pb)) ** 0.5
    return {"sep": sep, "aFromRootM": ra.get("fromRootM"), "nearestStarM": ra.get("nearestStarM"), "nearestStar": ra.get("nearestStar")}


def record_sep(a=PAIR_A, b=PAIR_B):
    """R23: two gap ships' spacing from their exact records (POST /origin/record-sep), which holds wherever the root is,
    beside the spacing of their orbits about the root (which carry the root's step at the pair)."""
    r = call("/origin/record-sep", {"a": a, "b": b})
    return {k: r.get(k) for k in ("ok", "reason", "recordSepM", "orbitSepM", "aRecord", "bRecord")}


def soi_state(bench=0):
    """R22: the frame-local SOI test's counters (POST /origin/soi), with a bench of n rounds over every vessel on rails."""
    r = call("/origin/soi", {"bench": bench} if bench else {})
    if not bench:
        return {k: r.get(k) for k in ("ok", "patched", "enabled", "checks", "transitions", "fallbacks")}
    return {k: r.get(k) for k in ("ok", "patched", "enabled", "checks", "transitions", "fallbacks", "onRails", "agree", "fallback", "differ",
                                  "usPerVesselFrameLocal", "usPerVesselWorld", "usPerFrameAllOnRails", "benchRounds", "anchor")}


def active_row(o=None):
    o = o or origin()
    a = o.get("active") or {}
    return {k: a.get(k) for k in ("name", "mainBody", "refBody", "situation", "packed", "fromRootM", "fromKerbolM", "distanceToSun", "sunBody", "sma", "ecc", "parts")}


def wait_flight(name, timeout=120):
    t0 = time.time()
    while time.time() - t0 < timeout:
        try:
            st = ksp.state()
            if st.get("scene") == "FLIGHT":
                a = (origin().get("active") or {})
                if a.get("name") == name and a.get("packed") is False:
                    return True
        except Exception:
            pass
        time.sleep(2)
    return False


def landed_reading(name):
    fly(name)
    s2.calm_landed(60)
    try:
        ksp.group("brakes", True)
    except Exception as e:
        print("brakes:", e, flush=True)
    time.sleep(3)
    a = origin().get("active") or {}
    return {k: a.get(k) for k in ("mainBody", "situation", "altitude", "heightFromTerrain", "srfSpeed", "parts", "fromRootM")}


def readings(tag):
    names = R["names"]
    out = {"tag": tag}
    fly(names["orbit"])
    a = origin().get("active") or {}
    out["orbit"] = {"active": {k: a.get(k) for k in ("mainBody", "situation", "fromRootM", "sunBody", "parts")}, "sample": fly2.sample_orbit(8),
                    "anchor": origin().get("anchorText")}
    out["landed"] = landed_reading(names["landed"])
    s2.shot(tag + "-landedL")
    try:
        out["homeRover"] = landed_reading(HOME_ROVER)
        s2.shot(tag + "-homeRover")
    except Exception as e:
        # A launch from the SPH clears the runway: smallsoi's launches remove the rover.
        out["homeRover"] = {"missing": str(e)}
    fly(GAP_A)
    gaps = []
    for _ in range(10):
        a = origin().get("active") or {}
        nb = [n for n in a.get("nearby") or [] if n.get("name") == GAP_B]
        gaps.append(nb[0]["distanceM"] if nb else None)
        time.sleep(1)
    good = [g for g in gaps if isinstance(g, (int, float))]
    out["gapL"] = {"distances": good, "spread": (max(good) - min(good)) if good else None, "first": good[0] if good else None,
                   "anchor": origin().get("anchorText")}
    s2.shot(tag + "-gapL")
    s2.to_ts(save=True)
    return out


def compare(key, ref, now):
    o, r = now["orbit"], ref["orbit"]
    sp = o["sample"].get("smaRelSpread")
    dsma = None
    if isinstance(o["sample"].get("smaFirst"), (int, float)) and isinstance(r["sample"].get("smaFirst"), (int, float)):
        dsma = abs(o["sample"]["smaFirst"] - r["sample"]["smaFirst"]) / abs(r["sample"]["smaFirst"])
    verdict(key + ".back.orbitL", sp is not None and sp < 1e-6 and dsma is not None and dsma < 1e-6,
            "sma spread %s, sma vs reference %s (relative), body %s" % (sp, dsma, o["active"].get("mainBody")))
    for k, label in (("landed", "landerL"), ("homeRover", "homeRover")):
        l, rl = now[k], ref[k]
        dh = None
        if isinstance(l.get("heightFromTerrain"), (int, float)) and isinstance(rl.get("heightFromTerrain"), (int, float)):
            dh = l["heightFromTerrain"] - rl["heightFromTerrain"]
        # fly2's 10 cm: a flown lander settles by a centimetre or two each time it unpacks (the home baseline shows it);
        # the saved place (savedLanded) is the exact check.
        verdict(key + ".back." + label, l.get("situation") in ("LANDED", "PRELAUNCH") and dh is not None and abs(dh) < 0.1 and l.get("parts") == rl.get("parts"),
                "situation %s, height change %s m, parts %s/%s" % (l.get("situation"), dh, l.get("parts"), rl.get("parts")))
    gap_check(key, now, ref)


def gap_check(key, now, ref):
    """fly2's ladder check: the pair steady to 1 mm while both are in physics, and within 1 m of its placed 100 m (the two
    drift apart slowly on their own orbits; the spacing is reported to the millimetre). Each case places the pair afresh."""
    g, rg = now["gapL"], ref["gapL"]
    ds = None
    if isinstance(g.get("first"), (int, float)) and isinstance(rg.get("first"), (int, float)):
        ds = g["first"] - rg["first"]
    first = g.get("first")
    verdict(key + ".back.gapPairL", g.get("spread") is not None and g["spread"] < 0.001 and isinstance(first, (int, float)) and abs(first - SPACING_M) < 1.0,
            "spacing %s m (placed 100 m; reference reading %s, change %s m), spread %s m" % (first, rg.get("first"), ds, g.get("spread")))


# ------------------------------------------------------------------ setup

def copy():
    st = ksp.state()
    if st.get("gameLoaded"):
        if st.get("scene") == "FLIGHT":
            s2.scene("TRACKSTATION", save=False); time.sleep(4)
        s2.scene("MAINMENU", save=False); time.sleep(4)
    src, dst = os.path.join(fly2.saves_dir(), SOURCE), os.path.join(fly2.saves_dir(), SAVE)
    if SAVE in s2.FORBIDDEN or not os.path.isfile(os.path.join(src, "persistent.sfs")):
        raise SystemExit("Bad copy %s -> %s" % (src, dst))
    if os.path.isdir(dst):
        shutil.rmtree(dst)
    os.makedirs(dst)
    for f in ("persistent.sfs", "persistent.loadmeta"):
        if os.path.isfile(os.path.join(src, f)):
            shutil.copy2(os.path.join(src, f), os.path.join(dst, f))
    if os.path.isdir(os.path.join(src, "Ships")):
        shutil.copytree(os.path.join(src, "Ships"), os.path.join(dst, "Ships"))
    log("copy", {"from": src, "to": dst})


def make_gap_ship(name, mna):
    pid, where = s2.find(name)
    if pid is not None:
        return "exists"
    s2.launch("Bug-E Buggy", "SPH")
    tp("rename", {"name": name})
    t = tp("teleport", {"shape": "circular", "body": "PGOrigin", "radiusM": 1.5e13, "meanAnomalyDeg": mna, "watchS": 5})
    s2.wait_unpacked(30)
    time.sleep(2)
    s2.to_ts(save=True)
    return {"message": t.get("message"), "ok": t.get("ok", True), "reason": t.get("reason")}


# Home vessels around small spheres of influence (stock: Gilly 126 km, Ike 1.05e6 m, Mun 2.43e6 m; PGSlot20 is L's moon
# in this save, 415 km): the world-position step at the root's distance against each SOI.
SMALL_SOI = {"M01-S-Gilly": ("Gilly", 23000.0), "M01-S-GillyHi": ("Gilly", 100000.0), "M01-S-GillyEdge": ("Gilly", 120000.0),
             "M01-S-Ike": ("Ike", 180000.0),
             "M01-S-Mun": ("Mun", 250000.0), "M01-S-LI": ("PGSlot20", 170000.0)}


#: R22: a ship parked low around Gilly that the real-transition cases send out of Gilly's sphere on its own (real*).
LEAVER, LEAVER_PARK = "M01-S-Leave", ("Gilly", 60000.0)
GILLY_INDEX, EVE_INDEX = "13", "5"


def make_leaver():
    """The leaver, launched from the launch pad (a launch from the runway would clear the home rover) and parked."""
    pid, where = s2.find(LEAVER)
    if pid is not None:
        return "exists"
    s2.to_sc()
    ksp.launch_craft("Bug-E Buggy", facility="SPH", site="LaunchPad"); time.sleep(8)
    tp("rename", {"name": LEAVER})
    t = tp("teleport", {"shape": "circular", "body": LEAVER_PARK[0], "radiusM": LEAVER_PARK[1], "meanAnomalyDeg": 0, "watchS": 5})
    s2.wait_unpacked(30)
    time.sleep(2)
    s2.to_ts(save=True)
    return {"message": t.get("message"), "ok": t.get("ok", True), "reason": t.get("reason")}


def make_small_soi():
    s2.to_ts(save=True)
    call("/origin/move", {"anchor": "home"})
    save_now()
    made = {}
    for name, (body, radius) in list(SMALL_SOI.items()) + [(LEAVER, LEAVER_PARK)]:
        pid, where = s2.find(name)
        if pid is not None:
            made[name] = "exists"
            continue
        if name == LEAVER:
            make_leaver()
            made[name] = "made"
            continue
        s2.launch("Bug-E Buggy", "SPH")
        tp("rename", {"name": name})
        t = tp("teleport", {"shape": "circular", "body": body, "radiusM": radius, "meanAnomalyDeg": 0, "watchS": 5})
        s2.wait_unpacked(30)
        time.sleep(2)
        s2.to_ts(save=True)
        made[name] = {"message": t.get("message"), "ok": t.get("ok", True), "reason": t.get("reason")}
    call("/origin/move", {"anchor": "home"})
    save_now()
    rows = {a["name"]: a["orbit"] for a in sfs_vessels().values() if a["name"] in SMALL_SOI}
    R["smallSoi"] = {"made": made, "saved": rows}
    log("smallSoi", R["smallSoi"])
    verdict("smallSoi.made", len(rows) == len(SMALL_SOI), rows)
    s2.save_results()


def make_home_rover():
    pid, where = s2.find(HOME_ROVER)
    if pid is not None:
        return "exists"
    s2.launch("Bug-E Buggy", "SPH")
    tp("rename", {"name": HOME_ROVER})
    v = s2.calm_landed(60)
    try:
        ksp.group("brakes", True)
    except Exception as e:
        print("brakes:", e, flush=True)
    time.sleep(3)
    s2.to_ts(save=True)
    return {"situation": (v or {}).get("situation")}


def setup():
    m = mark("setup")
    fly2.load(SAVE)
    o = origin()
    log("setup.origin", {k: o.get(k) for k in ("exists", "patchesOk", "anchorText", "migrated", "treeRoot", "planetariumSun", "poolVersion", "origin")})
    verdict("setup.root", o.get("exists") and o.get("patchesOk") and o.get("treeRoot") == "PGOrigin" and o.get("poolVersion") == 4,
            "exists %s patches %s tree %s" % (o.get("exists"), o.get("patchesOk"), o.get("treeRoot")))
    R["rootIndex"] = (o.get("origin") or {}).get("index")
    orbit, landed, home = fly2.pick_vessels()
    log("setup.vessels", {"orbit": [v["name"] for v in orbit], "landed": [v["name"] for v in landed], "home": [v["name"] for v in home]})
    if not orbit or not landed:
        raise SystemExit("pgm01 lacks an L orbiter or an L lander")

    def prefer(rows, name):
        return name if any(v["name"] == name for v in rows) else rows[0]["name"]
    R["names"] = {"orbit": prefer(orbit, "P4T-L-orbit"), "landed": prefer(landed, "P4T-L-lander")}
    s2.save_results()
    made = {}
    for name, mna in ((GAP_A, 0.0), (GAP_B, 1.0), (FAR, 90.0), (PAIR_A, 180.0), (PAIR_B, 181.0)):
        made[name] = make_gap_ship(name, mna)
    made[HOME_ROVER] = make_home_rover()
    log("setup.made", made)
    s2.to_ts(save=True)
    call("/origin/move", {"anchor": "0"})
    log("setup.placeGapL", fly2.place_gap())
    st = s2.galaxy()
    log("setup.pool", {"current": st.get("currentSystem"), "groups": st.get("groups") or st.get("pool")})
    R["reference"] = readings("reference")
    log("reference", R["reference"])
    verdict("setup.noExceptions", not fly2.exceptions_since(m), fly2.exceptions_since(m)[:5])


# ------------------------------------------------------------------ one distance

def distance_case(key):
    D = DISTANCES[key]
    fly2.ensure(SAVE)
    if not R.get("reference"):
        raise SystemExit("Run setup first.")
    s2.to_ts(save=True)
    # The pair near L placed afresh with the root at L, as fly2's ladder does before each anchor (so earlier flights'
    # physics, which leave the two a little relative speed, do not add up across cases), then the root home.
    call("/origin/move", {"anchor": "0"})
    fly2.place_gap()
    call("/origin/move", {"anchor": "home"})
    save_now()
    root_index = R.get("rootIndex") or 97
    before = sfs_vessels()
    marks = [mark(key + ".move")]
    out = {"distanceM": D}

    # The root moved far, the ships placed at the anchor.
    r = call("/origin/move-far", {"distanceM": D})
    out["move"] = {k: r.get(k) for k in ("ok", "reason", "moved", "anchorText", "sectorOffset", "kerbolWantFromRootM", "kerbolNowFromRootM")}
    out["move"]["stars"] = {s["name"]: (s.get("system"), s.get("fromRootM"), s.get("offTargetM"), s.get("driftAllowanceM")) for s in r.get("stars") or [] if s.get("system")}
    log(key + ".move", out["move"])
    want, now = r.get("kerbolWantFromRootM"), r.get("kerbolNowFromRootM")
    verdict(key + ".move", r.get("ok") and isinstance(now, (int, float)) and isinstance(want, (int, float)) and abs(now - want) <= max(1.0, 1e-14 * want),
            "Kerbol %s m from the root (layout wants %s), anchor %s" % (now, want, r.get("anchorText")))
    fly2.placed_ok(key + ".move", r)
    p1 = call("/origin/place-at-anchor", {"names": FAR, "upM": UP_M})
    p2 = call("/origin/place-at-anchor", {"names": PAIR_A + "," + PAIR_B, "upM": UP_M, "sideM": PAIR_SIDE_M, "spacingM": SPACING_M})
    log(key + ".placed", {"far": p1.get("placed"), "pair": p2.get("placed")})
    save_now()
    out["pairPlaced"] = pair_sep(); log(key + ".pairPlaced", out["pairPlaced"])
    out["recPlaced"] = record_sep(); log(key + ".recPlaced", out["recPlaced"])
    out["soiBench"] = soi_state(2000); log(key + ".soiBench", out["soiBench"])
    out["farTs0"] = call("/origin/far")
    s2.shot(key + "-ts-placed")

    # Flight at the far anchor (FD18 for a ship far from every star), and its map view.
    marks.append(mark(key + ".flight"))
    fly(FAR)
    ok = wait_flight(FAR, 60)
    o = origin()
    out["flight"] = {"ok": ok, "anchor": o.get("anchorText"), "anchorRaw": o.get("anchor"), "active": active_row(o), "last": o.get("last")}
    out["flight"]["far"] = call("/origin/far")
    out["pairAfterFlightStart"] = pair_sep(); log(key + ".pairAfterFlightStart", out["pairAfterFlightStart"])
    out["recAfterFlightStart"] = record_sep(); log(key + ".recAfterFlightStart", out["recAfterFlightStart"])
    log(key + ".flight", out["flight"])
    a = out["flight"]["active"]
    want_anchor = (HOME_TEXT in (o.get("anchor") or "")) if D < 1e16 else ((o.get("anchor") or "").startswith("point"))
    verdict(key + ".flight.anchor", ok and want_anchor, "%s; active %s" % (o.get("anchorText"), a))
    fk = a.get("fromKerbolM")
    # The anchor lands on a whole 64 ly sector, so the distance asked is met to a sector (14% at 1e18, 0.04% at 1.5e21):
    # the check is against the layout's own Kerbol distance from the root.
    kw = (out["move"].get("kerbolWantFromRootM") or 0.0) if D >= 1e16 else D
    verdict(key + ".flight.kerbolDistance", isinstance(fk, (int, float)) and (D < 1e16 or abs(fk - kw) / kw < 0.01),
            "ship %s m from Kerbol (asked %s, layout %s), %s m from the root, sun body %s, distanceToSun %s" % (fk, D, kw, a.get("fromRootM"), a.get("sunBody"), a.get("distanceToSun")))
    verdict(key + ".flight.finite", not out["flight"]["far"].get("nonFinite"), (out["flight"]["far"].get("nonFinite") or [])[:5])
    out["ft"] = {"flight": frametime(key + ".flight")}
    s2.shot(key + "-flight")
    marks.append(mark(key + ".map"))
    pg("/map", {"on": "true"}); time.sleep(5)
    out["map"] = {"far": call("/origin/far"), "anchor": origin().get("anchorText")}
    out["ft"]["map"] = frametime(key + ".map")
    s2.shot(key + "-map")
    try:
        pg("/map-camera", {"distance": 1e9})
        time.sleep(3)
        s2.shot(key + "-map-wide")
    except Exception as e:
        print("map zoom:", e, flush=True)
    verdict(key + ".map.finite", not out["map"]["far"].get("nonFinite"), (out["map"]["far"].get("nonFinite") or [])[:5])
    pg("/map", {"on": "false"}); time.sleep(2)

    # Stock F9 in flight.
    marks.append(mark(key + ".f9"))
    a0 = active_row()
    o0 = origin()
    f5 = call("/origin/f5", {})
    time.sleep(4)
    f9 = call("/origin/f9", {})
    time.sleep(8)
    ok = wait_flight(FAR, 120)
    o1 = origin()
    a1 = active_row(o1)
    out["f9"] = {"f5": f5, "route": f9, "ok": ok, "scene": ksp.state().get("scene"), "anchorBefore": o0.get("anchorText"), "anchorAfter": o1.get("anchorText"), "before": a0, "after": a1}
    log(key + ".f9", out["f9"])
    dk = (a1.get("fromKerbolM") or 0) - (a0.get("fromKerbolM") or 0)
    same_kind = (o0.get("anchor") or "").split(" ")[0] == (o1.get("anchor") or "").split(" ")[0]
    verdict(key + ".f9", ok and f9.get("ok") and same_kind and a1.get("name") == FAR and a1.get("mainBody") == a0.get("mainBody"),
            "anchor %s -> %s; distance from Kerbol changed %s m; from root %s -> %s" % (o0.get("anchorText"), o1.get("anchorText"), dk, a0.get("fromRootM"), a1.get("fromRootM")))
    out["f9"]["fromKerbolChangeM"] = dk
    out["pairAfterF9"] = pair_sep(); log(key + ".pairAfterF9", out["pairAfterF9"])
    out["recAfterF9"] = record_sep(); log(key + ".recAfterF9", out["recAfterF9"])

    # Tracking Station, focused on the far ship.
    marks.append(mark(key + ".ts"))
    s2.to_ts(save=True); time.sleep(3)
    ts_first = origin().get("anchorText")
    fo = call("/origin/focus", {"vessel": FAR})
    time.sleep(4)
    o = origin()
    out["ts"] = {"firstAnchor": ts_first, "focus": fo, "anchor": o.get("anchorText"), "far": call("/origin/far")}
    out["ft"]["ts"] = frametime(key + ".ts")
    s2.shot(key + "-ts")
    log(key + ".ts", {k: v for k, v in out["ts"].items() if k != "far"})
    verdict(key + ".ts", fo.get("ok") and ((HOME_TEXT in (o.get("anchor") or "")) if D < 1e16 else (o.get("anchor") or "").startswith("point")) and not out["ts"]["far"].get("nonFinite"),
            "first %s, on %s: %s; non-finite %s" % (ts_first, FAR, o.get("anchorText"), (out["ts"]["far"].get("nonFinite") or [])[:3]))
    out["pairAfterTs"] = pair_sep(); log(key + ".pairAfterTs", out["pairAfterTs"])
    out["recAfterTs"] = record_sep(); log(key + ".recAfterTs", out["recAfterTs"])

    # Space Center and VAB (anchored home).
    marks.append(mark(key + ".sc"))
    s2.to_sc(save=True); time.sleep(4)
    o = origin()
    out["sc"] = {"anchor": o.get("anchorText"), "far": call("/origin/far")}
    out["ft"]["sc"] = frametime(key + ".sc")
    s2.shot(key + "-sc")
    verdict(key + ".sc", HOME_TEXT in (o.get("anchor") or "") and not out["sc"]["far"].get("nonFinite"), o.get("anchorText"))
    marks.append(mark(key + ".vab"))
    s2.scene("VAB", save=True)
    time.sleep(6)
    o = origin()
    out["vab"] = {"anchor": o.get("anchorText"), "scene": ksp.state().get("scene")}
    out["ft"]["vab"] = frametime(key + ".vab")
    s2.shot(key + "-vab")
    verdict(key + ".vab", out["vab"]["scene"] == "EDITOR" and HOME_TEXT in (o.get("anchor") or ""), out["vab"])
    s2.to_sc(save=False); time.sleep(3)

    # A main-menu reload of a save written with the far anchor, then the flight again.
    marks.append(mark(key + ".menu"))
    s2.to_ts(save=True); time.sleep(3)
    call("/origin/focus", {"vessel": FAR}); time.sleep(3)
    save_now()
    saved = origin().get("anchor")
    s2.scene("MAINMENU", save=False); time.sleep(4)
    m_load = mark(key + ".menuload")
    fly2.load(SAVE)
    applied = [ln for ln in ksp.log_since(m_load).splitlines() if "OriginRoot: the save's layout applied" in ln or "OriginRoot: layout: anchor" in ln]
    out["menu"] = {"saved": saved, "applied": applied[:4], "anchorInTs": origin().get("anchorText")}
    fly(FAR)
    ok = wait_flight(FAR, 60)
    o = origin()
    out["menu"]["flightAnchor"] = o.get("anchorText")
    out["menu"]["active"] = active_row(o)
    out["pairAfterMenu"] = pair_sep(); log(key + ".pairAfterMenu", out["pairAfterMenu"])
    out["recAfterMenu"] = record_sep(); log(key + ".recAfterMenu", out["recAfterMenu"])
    log(key + ".menu", out["menu"])
    saved_kind = (saved or "").split(" ")[0]
    applied_ok = any("the save's layout applied" in x and (D < 1e16 or "point" in x) for x in applied)
    verdict(key + ".menuReload", ok and applied_ok and
            ((HOME_TEXT in (o.get("anchor") or "")) if D < 1e16 else (o.get("anchor") or "").startswith("point")),
            "saved %s...; applied %s; flight %s" % ((saved or "")[:60], [x[-140:] for x in applied[:2]], o.get("anchorText")))
    s2.shot(key + "-menu-flight")

    # Back home: the saved orbits and landed places against before, then the readings against the reference.
    marks.append(mark(key + ".home"))
    s2.to_ts(save=True); time.sleep(2)
    call("/origin/move", {"anchor": "home"})
    save_now()
    after = sfs_vessels()
    out["drift"] = drift(before, after, root_index)
    log(key + ".drift", out["drift"])
    w = out["drift"]["worst"]
    verdict(key + ".back.savedOrbits", out["drift"]["compared"] > 0 and not out["drift"]["missing"] and not out["drift"]["changedRefOrSit"] and
            w["SMA"] == 0 and w["ECC"] == 0 and w["INC"] == 0 and w["LAN"] == 0 and w["LPE"] == 0 and w["MNA"] == 0 and w["EPH"] == 0,
            "%d vessels; worst %s; landed %s; missing %s; changed %s" % (out["drift"]["compared"], w, out["drift"]["landedMax"], out["drift"]["missing"][:3], out["drift"]["changedRefOrSit"][:3]))
    verdict(key + ".back.savedLanded", all(v == 0 for v in out["drift"]["landedMax"].values()), out["drift"]["landedMax"])
    small = {}
    for pid, a in before.items():
        if a["name"] in SMALL_SOI:
            b = after.get(pid) or {"orbit": {}}
            small[a["name"]] = {"before": {k: a["orbit"].get(k) for k in ("REF", "SMA", "ECC")},
                                "after": {k: b["orbit"].get(k) for k in ("REF", "SMA", "ECC")}}
    if small:
        out["smallSoi"] = small
        log(key + ".smallSoi", small)
        same = all(v["before"] == v["after"] for v in small.values())
        verdict(key + ".back.smallSoi", same, {n: "%s %s -> %s %s" % (v["before"].get("REF"), v["before"].get("SMA"), v["after"].get("REF"),
                                                                      v["after"].get("SMA")) for n, v in small.items()})
    out["pairHome"] = pair_sep(); log(key + ".pairHome", out["pairHome"])
    out["recHome"] = record_sep(); log(key + ".recHome", out["recHome"])
    now = readings(key)
    out["readings"] = now
    compare(key, R["reference"], now)
    # R23: back at the pair (the Tracking Station focus on P-M01A re-anchors on it, P-M01B carried by its record): its
    # spacing read about the root where that is exact again, after the trip home.
    marks.append(mark(key + ".pairBack"))
    s2.to_ts(save=True); time.sleep(2)
    out["pairBackFocus"] = call("/origin/focus", {"vessel": PAIR_A}); time.sleep(4)
    out["pairBack"] = pair_sep(); log(key + ".pairBack", out["pairBack"])
    out["recBack"] = record_sep(); log(key + ".recBack", out["recBack"])
    out["pairBackAnchor"] = origin().get("anchorText")
    save_now()
    marks.append(mark(key + ".end"))
    out["markers"] = marks
    out["log"] = ksplog_segments(marks, wait=30)
    log(key + ".log", {seg: {k: v for k, v in c.items() if k != "messages"} for seg, c in out["log"].items()})
    total_exc = sum(c.get("exc", 0) for c in out["log"].values() if isinstance(c, dict))
    verdict(key + ".noExceptions", total_exc == 0, {seg: c.get("messages", [])[:3] for seg, c in out["log"].items() if isinstance(c, dict) and c.get("exc")})
    pair_verdict(key, out)
    out["mem"] = mem(key)
    R.setdefault("runs", {})[key] = out
    s2.save_results()


PAIR_STAGES = ("Placed", "AfterFlightStart", "AfterF9", "AfterTs", "AfterMenu", "Home", "Back")


def pair_verdict(key, out):
    """R23: the 100 m pair at the anchor through every stage. About the root (posRoot) where the root is at the pair (every
    stage but Home far away: there the orbits hold the root's step at the pair, 262 km at 1.5e21 m, so they say nothing);
    from the exact records wherever they exist, and at Home they must. Records within 1 cm (their offsets carry the step of
    5e12 m, 1 mm). About the root within 5 cm: an orbit 1e13 m from the root holds a place to its angles' precision, one
    ulp near 2 pi being 8.9 mm there (the probe's home baselines read 99.995 to 100.007 m)."""
    D = out.get("distanceM") or 0.0
    seps = {s: (out.get("pair" + s) or {}).get("sep") for s in PAIR_STAGES}

    def live(r):
        # A record counts only while both ships' orbits are the ones it wrote (placed afresh, the old ones are stale).
        return r and all((r.get(k) or "").endswith("orbit as written") for k in ("aRecord", "bRecord"))
    recs = {s: (out.get("rec" + s) or {}).get("recordSepM") if live(out.get("rec" + s)) else None for s in PAIR_STAGES}
    about_root = {s: x for s, x in seps.items() if not (s == "Home" and D >= 1e19)}
    log(key + ".pairAtAnchor", {"aboutRoot": seps, "fromRecords": recs})
    ok_root = all(isinstance(x, (int, float)) and abs(x - SPACING_M) < 0.05 for x in about_root.values())
    ok_rec = all(x is None or abs(x - SPACING_M) < 0.01 for x in recs.values()) and isinstance(recs.get("Home"), (int, float))
    worst = max([abs(x - SPACING_M) for x in list(about_root.values()) + list(recs.values()) if isinstance(x, (int, float))] or [None])
    verdict(key + ".pairAtAnchor", ok_root and ok_rec,
            "about the root %s m; from the records %s m; worst off 100 m by %s m" % (
                {s: None if x is None else round(x, 4) for s, x in seps.items()}, {s: None if x is None else round(x, 4) for s, x in recs.items()}, worst))


# ------------------------------------------------------------------ R22: real transitions, cost

REAL_SOI = {"realhome": 0.0, "real1.5e21": 1.5e21, "real2.4e22": 2.4e22, "real1e24": 1e24}


def warp_for(seconds, timeout=180):
    ut0 = ksp.state().get("ut")
    try:
        w = ksp.warp(seconds=seconds)
        res = {k: w.get(k) for k in ("ok", "rate", "reason", "message") if k in w}
    except Exception as e:
        res = {"error": str(e)}
    t0 = time.time()
    while time.time() - t0 < timeout:
        ut = ksp.state().get("ut")
        if isinstance(ut, (int, float)) and isinstance(ut0, (int, float)) and ut >= ut0 + seconds - 5:
            break
        time.sleep(3)
    try:
        ksp.warp(stop=True)
    except Exception:
        pass
    res["utPassedS"] = (ksp.state().get("ut") or 0) - (ut0 or 0)
    return res


def park_leaver():
    s2.to_ts(save=True)
    if s2.find(LEAVER)[0] is None:
        make_leaver()
    call("/origin/move", {"anchor": "home"})
    p = call("/origin/place-soi", {"vessel": LEAVER, "body": LEAVER_PARK[0], "radiusM": LEAVER_PARK[1], "speedFactor": 1.0})
    save_now()
    return p


def real_soi_case(key, warp_s=20000.0):
    """R22: a real on-rails SOI change still happens with the root D away. The leaver, parked low around Gilly, is put on
    an escape path from 120 km (twice the circular speed: out of Gilly's 126 km sphere in about an hour) with the root
    there; time passes in the Tracking Station; it must be Eve's afterwards (stock's "On-Rails SOI Transition from Gilly
    to Eve", decided by the frame-local test), and nothing else may change body. Then parked again."""
    D = REAL_SOI[key]
    fly2.ensure(SAVE)
    park_leaver()
    m = mark(key)
    out = {"D": D}
    if D:
        r = call("/origin/move-far", {"distanceM": D})
        out["anchor"], out["kerbolFromRootM"] = r.get("anchorText"), r.get("kerbolNowFromRootM")
        call("/origin/place-at-anchor", {"names": FAR, "upM": UP_M})
    out["soiBefore"] = soi_state()
    out["placed"] = call("/origin/place-soi", {"vessel": LEAVER, "body": "Gilly", "radiusM": 120000.0, "speedFactor": 2.0})
    save_now()
    before = {a["name"]: a for a in sfs_vessels().values()}
    out["warp"] = warp_for(warp_s)
    out["soiAfter"] = soi_state()
    save_now()
    after = {a["name"]: a for a in sfs_vessels().values()}
    text = ksp.log_since(m)
    out["transitions"] = [ln.strip() for ln in text.splitlines() if "SOI Transition" in ln]
    out["recalculated"] = [ln.strip() for ln in text.splitlines() if ln.strip().startswith("recalculating orbit for")][:20]
    lb, la = (before.get(LEAVER) or {}).get("orbit", {}), (after.get(LEAVER) or {}).get("orbit", {})
    out["leaver"] = {"before": {k: lb.get(k) for k in ("REF", "SMA", "ECC")}, "after": {k: la.get(k) for k in ("REF", "SMA", "ECC")}}
    others = sorted(n for n, a in before.items() if n != LEAVER and n in after and a["orbit"].get("REF") != after[n]["orbit"].get("REF"))
    out["othersChangedBody"] = others
    log(key, out)
    dt = (out["soiAfter"].get("transitions") or 0) - (out["soiBefore"].get("transitions") or 0)
    verdict(key + ".leaves", lb.get("REF") == GILLY_INDEX and la.get("REF") == EVE_INDEX and any("from Gilly to Eve" in t for t in out["transitions"]) and dt >= 1,
            "leaver %s -> %s (SMA %s -> %s); %d stock transition line(s) %s; %d decided frame-local; warp %s" % (
                lb.get("REF"), la.get("REF"), lb.get("SMA"), la.get("SMA"), len(out["transitions"]), out["transitions"][:3], dt, out["warp"]))
    verdict(key + ".othersKept", not others and len(out["transitions"]) == dt, "others changed body: %s; transitions %s" % (others, out["transitions"][:5]))
    out["parked"] = park_leaver()
    R.setdefault("real", {})[key] = out
    s2.save_results()


def real_loaded():
    """R22: a loaded vessel's SOI change is stock's own (physics, CoMD), untouched: the leaver flown, set 600 m inside
    Gilly's sphere moving out at 20 m/s (and 50 m/s across: a purely radial state is a degenerate orbit, which the
    teleport turns into a fall onto Gilly), must be Eve's within a minute; and the frame-local counter must not move
    (loaded vessels in physics are not its business)."""
    fly2.ensure(SAVE)
    park_leaver()
    m = mark("realLoaded")
    fly(LEAVER)
    ok = wait_flight(LEAVER, 90)
    out = {"flown": ok, "anchor": origin().get("anchorText")}
    soi0 = soi_state()
    # Gilly's sphere is 126,123.27 m; the state is in the orbit frame (Orbit.getRelativePositionAtUT's axes).
    t = tp("teleport", {"shape": "state", "body": "Gilly", "px": 125500.0, "py": 0.0, "pz": 0.0, "vx": 20.0, "vy": 50.0, "vz": 0.0, "watchS": 3})
    out["teleport"] = {k: t.get(k) for k in ("ok", "reason", "message", "state")}
    seen = []
    for _ in range(90):
        a = origin().get("active") or {}
        seen.append((a.get("mainBody"), a.get("packed")))
        if a.get("mainBody") == "Eve":
            break
        time.sleep(1)
    soi1 = soi_state()
    out["seen"] = seen
    out["soi"] = {"before": soi0, "after": soi1}
    text = ksp.log_since(m)
    out["recalculated"] = [ln.strip() for ln in text.splitlines() if "recalculating orbit for" in ln][:10]
    log("realLoaded", out)
    verdict("realLoaded.leaves", any(b == "Eve" for b, _ in seen), "bodies seen %s; %s" % (seen[-5:], out["recalculated"][:3]))
    R["realLoaded"] = out
    out["parked"] = park_leaver()
    s2.save_results()


def soibench():
    """R22's cost: the frame-local test against stock's world test, every vessel on rails in the Tracking Station, the root
    home and far; with their answers compared."""
    fly2.ensure(SAVE)
    rows = {}
    for D in (0.0, 1.5e21, 2.4e22, 1e24):
        s2.to_ts(save=True)
        if D:
            call("/origin/move-far", {"distanceM": D})
        else:
            call("/origin/move", {"anchor": "home"})
        time.sleep(2)
        rows[str(D)] = soi_state(5000)
        log("soibench.%g" % D, rows[str(D)])
    call("/origin/move", {"anchor": "home"})
    save_now()
    R["soibench"] = rows
    home = rows["0.0"]
    verdict("soibench.homeAgrees", home.get("onRails") and home.get("agree") == home.get("onRails"), {k: home.get(k) for k in ("onRails", "agree", "differ")})
    s2.save_results()


# ------------------------------------------------------------------ R23: the gap pair near L through several far flights

def gap_reading():
    """The pair near L read in physics (fly2's way: P-FlyGapA flown, P-FlyGapB's distance for 10 s) and from the records."""
    fly(GAP_A)
    gaps = []
    for _ in range(10):
        a = origin().get("active") or {}
        nb = [n for n in a.get("nearby") or [] if n.get("name") == GAP_B]
        gaps.append(nb[0]["distanceM"] if nb else None)
        time.sleep(1)
    good = [g for g in gaps if isinstance(g, (int, float))]
    s2.to_ts(save=True)
    return {"first": good[0] if good else None, "spread": (max(good) - min(good)) if good else None, "rec": record_sep(GAP_A, GAP_B)}


def gaptrack(dists=(1.5e21, 2.4e22, 1e24, 3e20)):
    """PR #22's regression: the pair parked near L placed once, then a flight on M01-Far at each far distance (flight
    start with M01-Far the anchor ship, F9, the Tracking Station focus on it, the Space Center): its spacing from the
    records after each, and in physics at the start and the end."""
    fly2.ensure(SAVE)
    m = mark("gaptrack")
    s2.to_ts(save=True)
    call("/origin/move", {"anchor": "0"})
    fly2.place_gap()
    call("/origin/move", {"anchor": "home"})
    save_now()
    out = {"start": gap_reading(), "rounds": []}
    log("gaptrack.start", out["start"])
    for D in dists:
        s2.to_ts(save=True)
        call("/origin/move", {"anchor": "home"})
        call("/origin/move-far", {"distanceM": D})
        call("/origin/place-at-anchor", {"names": FAR, "upM": UP_M})
        save_now()
        fly(FAR)
        ok = wait_flight(FAR, 60)
        anchor = origin().get("anchorText")
        rec_flight = record_sep(GAP_A, GAP_B)
        call("/origin/f5", {}); time.sleep(4)
        call("/origin/f9", {}); time.sleep(8)
        wait_flight(FAR, 120)
        rec_f9 = record_sep(GAP_A, GAP_B)
        s2.to_ts(save=True); time.sleep(2)
        call("/origin/focus", {"vessel": FAR}); time.sleep(4)
        rec_ts = record_sep(GAP_A, GAP_B)
        s2.to_sc(save=True); time.sleep(4)
        s2.to_ts(save=True); time.sleep(2)
        rec_home = record_sep(GAP_A, GAP_B)
        row = {"D": D, "flown": ok, "anchor": anchor, "flight": rec_flight, "f9": rec_f9, "ts": rec_ts, "home": rec_home}
        out["rounds"].append(row)
        log("gaptrack.%g" % D, row)
    call("/origin/move", {"anchor": "home"})
    save_now()
    out["end"] = gap_reading()
    log("gaptrack.end", out["end"])
    text = ksp.log_since(m)
    out["exceptions"] = [ln for ln in text.splitlines() if "Exception" in ln][:10]
    R["gaptrack"] = out
    gaptrack_verdict(out)
    s2.save_results()


def gaptrack_verdict(out):
    """The records must not move over the far flights (1 mm: their offsets carry the step of 5e12 m): that is PR #22's
    regression (0.39 m left of 100 after one far flight). In physics within 10 cm of the start: each reading flies the pair
    itself, from orbits 1.5e13 m from the root that hold a place to their angles' precision (one ulp near 2 pi is 13 mm
    there), and back on rails the two are captured again from such orbits (new epochs), so each reading moves the spacing
    by a few cm on its own (proposed R27)."""
    recs = [x for r in out["rounds"] for x in (r["flight"].get("recordSepM"), r["f9"].get("recordSepM"), r["ts"].get("recordSepM"), r["home"].get("recordSepM"))]
    first, last = out["start"].get("first"), out["end"].get("first")
    r0 = (out["start"].get("rec") or {}).get("recordSepM")
    verdict("gaptrack.records", r0 is not None and all(isinstance(x, (int, float)) and abs(x - r0) < 0.001 for x in recs),
            "from the records: start %s m, after each stage %s" % (r0, [None if x is None else round(x, 5) for x in recs]))
    verdict("gaptrack.physics", isinstance(first, (int, float)) and isinstance(last, (int, float)) and abs(last - first) < 0.1 and abs(last - SPACING_M) < 1.0,
            "in physics: %s m before %d far flights, %s m after (spread %s)" % (first, len(out["rounds"]), last, out["end"].get("spread")))
    verdict("gaptrack.noExceptions", not out["exceptions"], out["exceptions"][:3])


def logs():
    """KSP.log is flushed lazily: count every run's segments again from its stored markers (best after KSP has quit)."""
    for key, out in (R.get("runs") or {}).items():
        if out.get("markers"):
            out["log"] = ksplog_segments(out["markers"], wait=5)
            log(key + ".log", {seg: {k: v for k, v in c.items() if k != "messages"} for seg, c in out["log"].items()})
    s2.save_results()


def cpu_others():
    """The busiest other processes (the host is shared: a background build skews frame times)."""
    try:
        import subprocess
        top = subprocess.run(["top", "-bn1", "-w", "200"], capture_output=True, text=True, timeout=20).stdout.splitlines()
        rows = [ln.split() for ln in top[7:12]]
        return [(r[-1], r[8]) for r in rows if len(r) > 11]
    except Exception as e:
        return str(e)


def ftcheck():
    """Flight frame time with the root home and 1e24 m away, alternated three times, the host's load beside each: whether
    the far flight costs more than home or the run happened to share the CPU."""
    fly2.ensure(SAVE)
    rows = []
    for i, D in enumerate((0.0, 1e24, 0.0, 1e24, 0.0, 1e24)):
        s2.to_ts(save=True)
        if D:
            call("/origin/move-far", {"distanceM": D})
            call("/origin/place-at-anchor", {"names": FAR, "upM": UP_M})
        else:
            call("/origin/move", {"anchor": "home"})
            call("/origin/place-at-anchor", {"names": FAR, "upM": UP_M})
        save_now()
        fly(FAR)
        ok = wait_flight(FAR, 60)
        ft = frametime("ftcheck%d.%s" % (i, "far" if D else "home"))
        rows.append({"D": D, "ok": ok, "anchor": origin().get("anchorText"), "p50Ms": ft.get("p50Ms"), "meanMs": ft.get("meanMs"), "cpu": cpu_others()})
        log("ftcheck", rows[-1])
    s2.to_ts(save=True)
    call("/origin/move", {"anchor": "home"})
    save_now()
    R["ftcheck"] = rows
    mem("ftcheck")
    s2.save_results()


# ------------------------------------------------------------------ memory

def ksp_pids():
    """The Linux processes of this install's KSP (Wine: a few; the game is the largest)."""
    out = []
    for d in os.listdir("/proc"):
        if not d.isdigit():
            continue
        try:
            cmd = open("/proc/%s/cmdline" % d, "rb").read().replace(b"\0", b" ").decode("utf-8", "replace")
            if "KSP_x64.exe" in cmd and os.path.realpath("/proc/%s/cwd" % d) == os.path.realpath(ksp.root):
                out.append(int(d))
        except (OSError, ValueError):
            pass
    return out


def mem(tag, gc=True):
    """KSP's resident memory plus swap (/proc/<pid>/status, the largest of the install's processes), and, after a full
    collection, the game's own Mono and Unity figures (POST /gc). Logged and kept under R["memRows"]."""
    row = {"tag": tag, "t": round(time.time(), 1)}
    best = None
    for pid in ksp_pids():
        try:
            st = dict(ln.split(":", 1) for ln in open("/proc/%d/status" % pid).read().splitlines() if ":" in ln)
            rss = int(st.get("VmRSS", "0 kB").split()[0]) / 1024.0
            swap = int(st.get("VmSwap", "0 kB").split()[0]) / 1024.0
            if best is None or rss + swap > best[1] + best[2]:
                best = (pid, rss, swap)
        except (OSError, ValueError):
            pass
    if best:
        row.update({"pid": best[0], "rssMB": round(best[1]), "swapMB": round(best[2]), "totalMB": round(best[1] + best[2])})
    if gc:
        try:
            m = pg("/gc", {}).get("memory") or {}
            row.update({k: round(m[k] / 1048576.0) for k in ("monoUsed", "unityAllocated", "unityReserved", "privateBytes") if k in m})
        except Exception as e:
            row["gcError"] = str(e)
    rows = R.get("memRows")
    if not isinstance(rows, list):
        rows = R["memRows"] = []
    rows.append(row)
    log("mem." + tag, row)
    return row


def census():
    """The P4-1 leak census (GET /leaks): per tag, objects alive and how many come from earlier scenes."""
    try:
        c = pg("/leaks")
    except Exception as e:
        return {"error": str(e)}
    tags = c.get("tags") if isinstance(c, dict) else None
    if isinstance(tags, dict):
        return {"scene": c.get("scene"), "monoUsedMb": c.get("monoUsedMb"),
                "tags": {k: {kk: v.get(kk) for kk in ("alive", "fromEarlierScenes", "mb") if isinstance(v, dict) and kk in v} for k, v in tags.items()}}
    return c


def memloop(kind, n=6):
    """n rounds of: the root moved (home kind: to L's star; far kind: 1.5e21, 2.4e22 and 1e24 m in turn), M01-Far placed
    at the anchor and flown, the Tracking Station again, the root home; memory after each round. The same number of
    root moves and scene loads either way, so the two slopes compare."""
    fly2.ensure(SAVE)
    far = (1.5e21, 2.4e22, 1e24)
    rows = []
    mem("memloop.%s.start" % kind)
    for i in range(n):
        s2.to_ts(save=True)
        # plain kind: the same scene loads with no root move (a Mun orbiter at home, so flight start keeps the anchor).
        ship = "M01-S-Mun" if kind == "plain" else FAR
        if kind == "far":
            call("/origin/move-far", {"distanceM": far[i % len(far)]})
        elif kind == "home":
            call("/origin/move", {"anchor": "0"})
        if kind != "plain":
            call("/origin/place-at-anchor", {"names": FAR, "upM": UP_M})
        save_now()
        fly(ship)
        ok = wait_flight(ship, 90)
        time.sleep(5)
        s2.to_ts(save=True)
        if kind != "plain":
            call("/origin/move", {"anchor": "home"})
        save_now()
        row = mem("memloop.%s.%d" % (kind, i))
        row["flown"] = ok
        rows.append(row)
    R.setdefault("memloops", []).append({"kind": kind, "rows": rows, "census": census()})
    log("memloop." + kind + ".census", R["memloops"][-1]["census"])
    s2.save_results()


# ------------------------------------------------------------------ R22: small spheres of influence

SOI_DISTANCES = {"soi1e20": 1e20, "soi3e20": 3e20, "soi7e20": 7e20, "soi1e21": 1e21, "soi1.5e21": 1.5e21, "soi2.4e22": 2.4e22,
                 "soi1e24": 1e24}


def soi_case(key, warp_s=30000.0):
    """The root moved so Kerbol is D away (as a flight to a far star would), time passed there (stock warp in the
    Tracking Station, then a short flight on M01-Far), the root home: the small-sphere orbiters' saved orbits against
    before, and stock's on-rails SOI transitions in the log (none may happen: R22). The frame-local test's counters and
    its cost against stock's world test at that distance (POST /origin/soi) beside."""
    D = SOI_DISTANCES[key]
    fly2.ensure(SAVE)
    s2.to_ts(save=True)
    call("/origin/move", {"anchor": "home"})
    save_now()
    before = sfs_vessels()
    m = mark(key + ".move")
    r = call("/origin/move-far", {"distanceM": D})
    out = {"D": D, "kerbolFromRootM": r.get("kerbolNowFromRootM"), "anchor": r.get("anchorText")}
    call("/origin/place-at-anchor", {"names": FAR, "upM": UP_M})
    save_now()
    out["soiBench"] = soi_state(2000)
    out["soiBefore"] = soi_state()
    out["warp"] = warp_for(warp_s, 150)
    out["utPassedS"] = out["warp"].get("utPassedS")
    fly(FAR)
    out["flown"] = wait_flight(FAR, 90)
    time.sleep(15)
    s2.to_ts(save=True)
    out["soiAfter"] = soi_state()
    call("/origin/move", {"anchor": "home"})
    save_now()
    after = sfs_vessels()
    text = ksp.log_since(m)
    out["soiTransitions"] = [ln.strip() for ln in text.splitlines() if "SOI Transition" in ln]
    out["exceptions"] = [ln.strip() for ln in text.splitlines() if "Exception" in ln][:10]
    small = {}
    for pid, a in before.items():
        if a["name"] in SMALL_SOI:
            b = after.get(pid) or {"orbit": {}}
            small[a["name"]] = {"before": {k: a["orbit"].get(k) for k in ("REF", "SMA", "ECC", "INC", "MNA")},
                                "after": {k: b["orbit"].get(k) for k in ("REF", "SMA", "ECC", "INC", "MNA")}}
    out["smallSoi"] = small
    out["drift"] = drift(before, after, R.get("rootIndex"))
    damaged = sorted(n for n, v in small.items() if v["before"] != v["after"])
    out["damaged"] = damaged
    log(key, out)
    flips = out["drift"]["changedRefOrSit"]
    verdict(key + ".smallSoiKept", not damaged and not out["soiTransitions"] and not flips,
            "%d transitions; damaged %s; body or situation changed %s; %s" % (
                len(out["soiTransitions"]), damaged, flips[:5],
                {n: "%s %s/%s -> %s %s/%s" % (v["before"]["REF"], v["before"]["SMA"], v["before"]["ECC"], v["after"]["REF"],
                                              v["after"]["SMA"], v["after"]["ECC"]) for n, v in small.items() if n in damaged}))
    verdict(key + ".noExceptions", not out["exceptions"], out["exceptions"][:3])
    out["mem"] = mem(key)
    R.setdefault("soi", {})[key] = out
    s2.save_results()


def recheck():
    """Verdicts whose check changed during the probe, again from the stored numbers (no game needed): the pair near L
    (fly2's ladder check), the ship's distance from Kerbol (against the layout's, since the anchor lands on a whole
    sector) and the pair at the anchor (1 cm)."""
    for key, out in (R.get("runs") or {}).items():
        if out.get("readings") and R.get("reference"):
            gap_check(key, out["readings"], R["reference"])
        D = DISTANCES.get(key, 0.0)
        fk = ((out.get("flight") or {}).get("active") or {}).get("fromKerbolM")
        kw = ((out.get("move") or {}).get("kerbolWantFromRootM") or 0.0) if D >= 1e16 else D
        if isinstance(fk, (int, float)):
            verdict(key + ".flight.kerbolDistance", D < 1e16 or (kw and abs(fk - kw) / kw < 0.01),
                    "ship %s m from Kerbol (asked %s, layout %s)" % (fk, D, kw))
        if any((out.get("pair" + s) or {}).get("sep") is not None for s in PAIR_STAGES):
            pair_verdict(key, out)
    if R.get("gaptrack", {}).get("end"):
        gaptrack_verdict(R["gaptrack"])
    s2.save_results()


FUNCS = {"copy": copy, "setup": setup, "smallsoi": make_small_soi, "logs": logs, "recheck": recheck, "ftcheck": ftcheck,
         "mem": lambda: mem("now"), "memhome": lambda: memloop("home"), "memfar": lambda: memloop("far"),
         "memplain": lambda: memloop("plain"), "realloaded": real_loaded, "soibench": soibench, "gaptrack": gaptrack}
for _k in DISTANCES:
    FUNCS[_k] = (lambda k: (lambda: distance_case(k)))(_k)
for _k in SOI_DISTANCES:
    FUNCS[_k] = (lambda k: (lambda: soi_case(k)))(_k)
for _k in REAL_SOI:
    FUNCS[_k] = (lambda k: (lambda: real_soi_case(k)))(_k)

if __name__ == "__main__":
    for c in CASES or ["setup", "home", "d1.5e21", "d2.4e22", "d1e24", "home2"]:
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
