"""Far-precision experiment E1-E3 (2026-12-08, branch exp-far-precision; docs/research/29-full-scale-galaxy.md §6): how far from
Kerbol a generated system can sit before something breaks, with Kerbol staying KSP's root.

Runs on its own install copy (Far-1). Set KAB_KSP_DIR, KAB_COMPAT_DATA and KAB_LAUNCH_LOG to it (see the run.sh beside the
results). Each distance relaunches KSP with PG_PROXY_DISTANCE=<D> and uses a fresh copy of the base save `farbase` (a copy of
pgtravel: L loaded with a landed rover P4T-L-rover, an orbiting probe P4T-L-orbit, home probes in Kerbin orbit). The script
never loads pgtest or pgrings.

Usage: python3 farsweep.py <D> [<D> ...] [--cases landed,orbit,gap,soi,scenes] [--keep]   (D in metres)
Per distance:
  layout   group 0's star distance from Kerbol and SOI, as loaded
  landed   the rover at a flight scene start (placement; E3: the "Far: start" log lines show when the body chain is anchored),
           10 s of physics frames (jitter, drift, surface speed), then F5/F9, a Tracking Station round trip and a reload from
           disk: where it is each time (<= 10 cm), height above the terrain, parts
  orbit    the orbiting probe: frames (jitter, orbit spread); a second probe 100 m behind it (stock SetShipOrbitRendezvous),
           their relative jitter; rails warp 100x and 10 000x; F5/F9 and a reload (orbit and spacing unchanged); map view
  gap      a home probe on a Kerbol orbit at radius D, 90 degrees ahead of the star; a second one 100 m behind it; frames,
           relative jitter, warp, temperatures, solar flux and distanceToSun (E2), reload (spacing), map view
  soi      the gap probe sent straight at the star from 1.05 SOI at 100 km/s, then 100 000x warp: the SOI entry (stock's
           slow-down, the new orbit about the star, no NaN)
  scenes   Space Center (the KSC origin correction), Tracking Station, the rover once more
Each phase records exceptions, NaN and Infinity lines from the log. Writes <OUT>/far-<tag>.json and shots/.
"""
import json, math, os, shutil, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out", "farsweep"))
os.makedirs(OUT + "/shots", exist_ok=True)

from pgtest import ksp, pg, status  # noqa: E402,F401
from kab import instances  # noqa: E402

FORBIDDEN = ("pgtest", "pgrings")
BASE = "farbase"
ROVER, ORBITER, ORBIT_MATE = "P4T-L-rover", "P4T-L-orbit", "P4T-p03"
GAP_A, GAP_B = "P4T2-home", "P4T-p016"
ERROR_KEYS = ("Exception", "dT is NaN", "NaN", "Infinity", " threw: ")

R = {}
TAG = None
SAVE = None


def save_results():
    json.dump(R, open(os.path.join(OUT, "far-%s.json" % TAG), "w"), indent=1, default=str)


def log(key, value):
    R[key] = value
    print(key, json.dumps(value, default=str)[:600], flush=True)
    save_results()


def verdict(key, ok, detail=""):
    R.setdefault("verdicts", {})[key] = {"pass": bool(ok), "detail": str(detail)[:500]}
    print(("PASS " if ok else "FAIL ") + key + (": " + str(detail)[:400] if detail != "" else ""), flush=True)
    save_results()


def record(key, what):
    R.setdefault("records", {})[key] = what
    print("RECORD " + key + ": " + str(what)[:400], flush=True)
    save_results()


def shot(name):
    try:
        ksp.screenshot("%s/shots/%s-%s.png" % (OUT, TAG, name), width=1024)
    except Exception as e:
        print("screenshot", name, "failed:", e, flush=True)


def call(path, body=None, method=None, tries=60):
    for attempt in range(tries):
        try:
            return pg(path, body, method=method) or {}
        except Exception:
            if attempt == tries - 1:
                raise
            time.sleep(2)


def tp(path, body=None):
    return call("/travel/probe/" + path, body)


def far():
    return call("/far/state", method="GET")


def scene(name, save=None):
    if save:
        try:
            if ksp.state().get("scene") == "FLIGHT":
                wait_clear()
        except Exception:
            pass
    for attempt in range(10):
        try:
            return ksp.change_scene(name, save=save) if save is not None else ksp.change_scene(name)
        except Exception as e:
            if "busy" not in str(e) or attempt == 9:
                raise
            time.sleep(3)


def kstate(tries=30):
    """The bridge state, retried while the game is busy (scene loads)."""
    for attempt in range(tries):
        try:
            return ksp.state()
        except Exception:
            if attempt == tries - 1:
                raise
            time.sleep(2)


def scene_now():
    return kstate().get("scene")


def log_lines(mark):
    try:
        return ksp.log_since(mark).splitlines()
    except Exception as e:
        return ["log unreadable: %s" % e]


def errors_since(mark):
    out, counts = [], {}
    lines = log_lines(mark)
    for i, line in enumerate(lines):
        if line.startswith("[EXC") or any(k in line for k in ERROR_KEYS) or ("PQS" in line and "Restarted" in line):
            if "Far: " in line or "RECORD" in line:
                continue
            frames = [l.strip()[:150] for l in lines[i + 1:i + 3] if l.strip().startswith("at ")]
            e = line.strip()[:220] + (" @ " + " <- ".join(frames) if frames else "")
            if e not in counts:
                out.append(e)
                counts[e] = 0
            counts[e] += 1
    return [e + (" (x%d)" % counts[e] if counts[e] > 1 else "") for e in out][:25]


def exceptions(errs):
    return [e for e in errs if "Exception" in e or e.startswith("[EXC")]


def grep_since(mark, needle, limit=40):
    return [l.strip()[:300] for l in log_lines(mark) if needle in l][:limit]


def errors_verdict(key, mark, known=()):
    """No exceptions since `mark`, except `known` ones (stock's patched conics on deep Kerbol orbits, recorded as a count)."""
    errs = errors_since(mark)
    log(key + ".errors", errs)
    if known:
        record(key + ".known", [e[:160] for e in errs if any(k in e for k in known)])
    ex = [e for e in exceptions(errs) if not any(k in e for k in known)]
    bad = [e for e in errs if ("NaN" in e or "Infinity" in e) and "Exception" not in e]
    verdict(key + ".noExceptions", not ex, "%d exception lines%s" % (len(ex), (": " + ex[0][:200]) if ex else ""))
    if bad:
        record(key + ".nanInfinity", bad[:5])


def vessels():
    return tp("state").get("vessels", [])


def pid_of(name):
    for v in vessels():
        if v.get("name") == name:
            return v["pid"]
    return None


def wait_unpacked(timeout=40):
    t0, a = time.time(), {}
    while time.time() - t0 < timeout:
        try:
            a = (far().get("active") or {})
        except Exception:
            a = {}
        if a.get("packed") is False:
            return a
        time.sleep(1)
    return a


def fly(name, settle=4):
    pid = pid_of(name)
    if pid is None:
        raise RuntimeError("no vessel " + name)
    if scene_now() == "FLIGHT" and (far().get("active") or {}).get("pid") == pid:
        return pid
    if scene_now() == "FLIGHT":
        wait_clear()
        scene("TRACKSTATION", save=True); time.sleep(4)
    ksp.fly_vessel(pid); time.sleep(settle)
    wait_unpacked()
    return pid


def wait_clear(timeout=40):
    """Until stock would save: acceleration under 0.1 g (orbit), or nearly still (landed). Returns the last reading."""
    t0, a = time.time(), {}
    while time.time() - t0 < timeout:
        try:
            a = tp("state").get("active") or {}
        except Exception:
            a = {}
        landed = a.get("situation") in ("LANDED", "SPLASHED", "PRELAUNCH")
        if (a.get("geeForce") is not None and (landed or a["geeForce"] < 0.1)) and (not landed or (a.get("srfSpeed") or 0) < 0.25):
            return a
        time.sleep(1)
    return a


def wait_calm(timeout=60):
    """A landed vessel with its brakes on, until its surface speed stays under 5 cm/s for 3 s."""
    try:
        ksp.group("brakes", True)
    except Exception:
        pass
    t0, calm, a = time.time(), 0, {}
    while time.time() - t0 < timeout:
        a = far().get("active") or {}
        calm = calm + 1 if (a.get("srfSpeed") if a.get("srfSpeed") is not None else 9) < 0.05 else 0
        if calm >= 3:
            return True, a
        time.sleep(1)
    return False, a


def sample(frames=500, timeout=90):
    r = call("/far/sample", {"frames": frames})
    if not r.get("ok"):
        return r
    t0 = time.time()
    while time.time() - t0 < timeout:
        time.sleep(2)
        s = call("/far/sample", method="GET")
        if s.get("done"):
            return s
    return call("/far/sample", method="GET")


def f5f9(name):
    """Stock F5 then F9 in flight (the probe's quicksave and quickload), waiting for the flight to come back."""
    wait_clear()
    q = tp("quicksave", {"name": name})
    time.sleep(2)
    l = tp("f9", {"name": name})
    time.sleep(12)
    t0 = time.time()
    while time.time() - t0 < 120:
        try:
            if scene_now() == "FLIGHT" and (far().get("active") or {}).get("packed") is False:
                break
        except Exception:
            pass
        time.sleep(2)
    time.sleep(3)
    return {"quicksave": {k: q.get(k) for k in ("ok", "message", "reason")}, "f9": {k: l.get(k) for k in ("ok", "message", "reason")}}


def reload_from_disk():
    """Leave flight saving, go to the main menu, load the save again (Tracking Station)."""
    if scene_now() == "FLIGHT":
        wait_clear()
        scene("TRACKSTATION", save=True); time.sleep(4)
    try:
        scene("MAINMENU", save=False); time.sleep(6)
    except Exception as e:
        record("reload.mainmenu", "not reached: %s" % e)
    ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(8)
    ksp.guard_save([SAVE])


# ------------------------------------------------------------------ setup

def prepare_save():
    saves = os.path.join(ksp.root, "saves")
    if not os.path.isdir(os.path.join(saves, BASE)):
        raise SystemExit("No base save %s in %s: copy pgtravel to it first." % (BASE, saves))
    dst = os.path.join(saves, "far-" + TAG)
    if os.path.isdir(dst) and "--keep" not in sys.argv:
        shutil.rmtree(dst)
    if not os.path.isdir(dst):
        shutil.copytree(os.path.join(saves, BASE), dst, ignore=shutil.ignore_patterns("Backup*", "*.kabbackup*", "p4-*", "p4s4-*", "pg-f9*"))
    return "far-" + TAG


def relaunch(distance):
    if instances.host_pids(ksp):
        print("closing our KSP (Far-1)", flush=True)
        instances.terminate(ksp, save_first=False)
        time.sleep(3)
    os.environ["PG_PROXY_DISTANCE"] = repr(float(distance))
    t0 = time.time()
    ok = instances.launch(ksp, wait=400)
    log("launch", {"ok": ok, "seconds": round(time.time() - t0, 1), "distance": distance})
    if not ok:
        raise SystemExit("KSP did not start")


def load(save):
    if ksp.state().get("save") in FORBIDDEN:
        raise SystemExit("refusing: owner save loaded")
    ksp.load_save(save, scene="TRACKSTATION"); time.sleep(8)
    ksp.guard_save([save])


# ------------------------------------------------------------------ readings

def check_layout(distance):
    f = far()
    stars = f.get("stars") or []
    g0 = next((s for s in stars if s.get("group") == 0), {})
    log("layout", {"setting": f.get("proxyDistanceSetting"), "soi": f.get("proxySoiSetting"), "stars": stars,
                   "kerbolTransformMagnitude": f.get("kerbolTransformMagnitude")})
    d = g0.get("fromKerbolM") or 0
    verdict("layout.distance", abs(d - distance) <= 1e-6 * distance, "star %s at %.6g m (want %.6g)" % (g0.get("name"), d, distance))


KEYS = ("name", "situation", "lat", "lon", "altitude", "heightFromTerrain", "srfSpeed", "parts", "relToBody", "mainBody", "packed",
        "solarFlux", "distanceToSun", "directSunlight", "externalTemperature", "partTempMax", "skinTempMax", "partsWithBadTemp", "orbit")


def reading():
    f = far()
    a = f.get("active") or {}
    r = {k: a.get(k) for k in KEYS}
    r["chain"] = f.get("chain")
    r["dominantBody"] = f.get("dominantBody")
    r["loaded"] = [(o.get("name"), o.get("distanceFromActive"), o.get("packed")) for o in f.get("loaded") or []]
    return r


def surface_distance(a, b):
    if not a or not b or a.get("lat") is None or b.get("lat") is None:
        return None
    radius = (a.get("relToBody") or 0) - (a.get("altitude") or 0)

    def xyz(r):
        rr = radius + r["altitude"]
        la, lo = math.radians(r["lat"]), math.radians(r["lon"])
        return (rr * math.cos(la) * math.cos(lo), rr * math.cos(la) * math.sin(lo), rr * math.sin(la))
    return math.dist(xyz(a), xyz(b))


def jitter_verdict(key, s, limit=0.01):
    j = s.get("jitter") or {}
    verdict(key, (j.get("max") if j.get("max") is not None else 99) < limit,
            "second difference max %.3g m, p95 %.3g m, median %.3g m, over 1 m: %s; frames %s%s" % (
                j.get("max") or -1, j.get("p95") or -1, j.get("median") or -1, j.get("over1m"), s.get("frames"),
                (", failure: " + str(s.get("failure"))) if s.get("failure") else ""))


def neighbours(key, s, limit=0.05):
    others = s.get("others") or []
    for o in others:
        verdict(key + "." + str(o.get("name")), (o.get("max") if o.get("max") is not None else 99) < limit,
                "at %.1f m, relative second difference max %.3g m, p95 %.3g m, step median %.3g m" % (
                    o.get("distance") or -1, o.get("max") or -1, o.get("p95") or -1, o.get("stepMedian") or -1))
    if not others:
        verdict(key, False, "no neighbour within 2.5 km: %s" % (reading().get("loaded")))


# ------------------------------------------------------------------ cases

def case_landed():
    mark = ksp.mark("far landed " + TAG)
    fly(ROVER, settle=2)
    first = reading()
    log("landed.first", first)
    record("landed.startLog", grep_since(mark, "Far: ", 30))
    calm, c = wait_calm()
    record("landed.calm", "%s, surface speed %s" % (calm, c.get("srfSpeed")))
    s = sample(500)
    log("landed.sample", s)
    jitter_verdict("landed.jitter", s)
    verdict("landed.still", (s.get("srfSpeedMax") or 99) < 0.5 and (s.get("surfaceDriftMaxM") or 99) < 0.5,
            "surface speed max %.3g m/s, drift %.3g m, situations %s" % (s.get("srfSpeedMax") or -1, s.get("surfaceDriftMaxM") or -1, s.get("situations")))
    settled = reading()
    log("landed.settled", settled)
    verdict("landed.parts", settled.get("parts") == first.get("parts") and settled.get("situation") == "LANDED",
            "parts %s -> %s, %s, height above terrain %s" % (first.get("parts"), settled.get("parts"), settled.get("situation"), settled.get("heightFromTerrain")))
    checks = []
    q = f5f9("far-landed")
    time.sleep(3)
    checks.append(("f9", reading(), q))
    wait_clear()
    scene("TRACKSTATION", save=True); time.sleep(4)
    fly(ROVER, settle=6); time.sleep(3)
    checks.append(("trackingStation", reading(), None))
    reload_from_disk()
    fly(ROVER, settle=6); time.sleep(3)
    checks.append(("reload", reading(), None))
    record("landed.reloadStartLog", grep_since(mark, "Far: ", 60)[-12:])
    for k, r, extra in checks:
        d = surface_distance(settled, r)
        dh = (r.get("heightFromTerrain") or 0) - (settled.get("heightFromTerrain") or 0)
        log("landed." + k, {"reading": r, "extra": extra})
        verdict("landed." + k, d is not None and d <= 0.10 and r.get("parts") == settled.get("parts") and r.get("situation") == "LANDED",
                "moved %.3g m, height %+.3g m, parts %s, %s" % (d if d is not None else -1, dh, r.get("parts"), r.get("situation")))
    shot("landed")
    errors_verdict("landed", mark)


def case_orbit():
    mark = ksp.mark("far orbit " + TAG)
    # The mate first: on the probe's orbit 100 m behind it.
    target = pid_of(ORBITER)
    fly(ORBIT_MATE, settle=4)
    rv = call("/far/rendezvous", {"pid": target, "alongM": -100})
    log("orbit.rendezvous", {k: rv.get(k) for k in ("ok", "message", "reason")})
    time.sleep(3)
    scene("TRACKSTATION", save=True); time.sleep(3)
    fly(ORBITER, settle=6)
    time.sleep(4)
    first = reading()
    log("orbit.first", first)
    s = sample(500)
    log("orbit.sample", s)
    jitter_verdict("orbit.jitter", s)
    verdict("orbit.smaSteady", (s.get("smaSpreadRel") or 0) < 1e-6, "sma spread %.3g relative" % (s.get("smaSpreadRel") or 0))
    neighbours("orbit.mate", s)
    sma0 = (first.get("orbit") or {}).get("sma")
    for idx, secs in ((3, 8), (6, 8)):
        try:
            ksp.warp(index=idx)
            time.sleep(secs)
            record("orbit.warp%d" % idx, "rate %s" % (kstate().get("warp") or {}).get("rate"))
        except Exception as e:
            record("orbit.warp%d" % idx, "refused: %s" % e)
        ksp.warp(stop=True); time.sleep(4)
    after = reading()
    sma1 = (after.get("orbit") or {}).get("sma")
    verdict("orbit.afterWarp", bool(sma0 and sma1 and abs(sma1 - sma0) <= 1e-6 * abs(sma0) and after.get("situation") == "ORBITING"),
            "sma %s -> %s, %s" % (sma0, sma1, after.get("situation")))
    s2 = sample(250)
    log("orbit.sampleAfterWarp", s2)
    jitter_verdict("orbit.jitterAfterWarp", s2)
    neighbours("orbit.mateAfterWarp", s2)
    shot("orbit-flight")
    pg("/map", {"on": "true"}); time.sleep(4)
    shot("orbit-map")
    pg("/map", {"on": "false"}); time.sleep(2)
    pre = reading()
    pre_mate = [x for x in pre.get("loaded") or [] if x[0] == ORBIT_MATE]
    q = f5f9("far-orbit")
    r9 = reading()
    log("orbit.f9", {"reading": r9, "q": q, "before": pre_mate})
    reload_from_disk()
    fly(ORBITER, settle=6); time.sleep(3)
    rr = reading()
    log("orbit.reload", rr)
    for k, r in (("f9", r9), ("reload", rr)):
        sma = (r.get("orbit") or {}).get("sma")
        mate = [x for x in r.get("loaded") or [] if x[0] == ORBIT_MATE]
        # The mate drifts apart slowly (its orbit differs a little), so compare with the spacing just before the save, allowing
        # for the time the reload took.
        gap = abs((mate[0][1] or 0) - (pre_mate[0][1] or 0)) if mate and pre_mate else None
        verdict("orbit." + k, bool(sma and sma1 and abs(sma - sma1) <= 1e-6 * abs(sma1)) and gap is not None and gap < 50,
                "sma %s (was %s), mate %s (before the save %s)" % (sma, sma1, mate, pre_mate))
    errors_verdict("orbit", mark)


def gap_place(name, distance):
    """`name` on a circular Kerbol orbit at radius `distance`, 90 degrees ahead of group 0's star."""
    fly(name, settle=4)
    st = far()
    star = next((s for s in st.get("stars") or [] if s.get("group") == 0), {})
    # Circular orbits with inclination, LAN and argument of periapsis 0: the longitude is the mean anomaly.
    lon = (star.get("meanAnomalyRad") or 0) + math.radians(star.get("lan") or 0) + math.radians(star.get("argPe") or 0)
    mna = lon + math.pi / 2
    t = tp("teleport", {"shape": "circular", "body": "Sun", "radiusM": repr(float(distance)), "meanAnomalyDeg": repr(math.degrees(mna) % 360),
                        "inclinationDeg": "0", "watchS": "5"})
    time.sleep(3)
    wait_unpacked(30)
    return t


def case_gap(distance):
    mark = ksp.mark("far gap " + TAG)
    ta = gap_place(GAP_A, distance)
    log("gap.teleportA", {k: ta.get(k) for k in ("ok", "message", "reason")})
    scene("TRACKSTATION", save=True); time.sleep(3)
    fly(GAP_B, settle=4)
    rv = call("/far/rendezvous", {"pid": pid_of(GAP_A), "alongM": -100})
    log("gap.rendezvous", {k: rv.get(k) for k in ("ok", "message", "reason", "active")})
    time.sleep(3)
    scene("TRACKSTATION", save=True); time.sleep(3)
    fly(GAP_A, settle=6); time.sleep(4)
    a = reading()
    log("gap.first", a)
    verdict("gap.placed", a.get("mainBody") == "Sun" and abs(((a.get("orbit") or {}).get("sma") or 0) - distance) <= 1e-6 * distance,
            "%s around %s, sma %s, loaded %s" % (a.get("situation"), a.get("mainBody"), (a.get("orbit") or {}).get("sma"), a.get("loaded")))
    s = sample(500)
    log("gap.sample", s)
    jitter_verdict("gap.jitter", s)
    verdict("gap.smaSteady", (s.get("smaSpreadRel") or 0) < 1e-6, "sma spread %.3g relative" % (s.get("smaSpreadRel") or 0))
    neighbours("gap.mate", s)
    # E2: temperatures, flux, distanceToSun out in the gap.
    t = reading()
    log("gap.thermal", {k: t.get(k) for k in ("solarFlux", "distanceToSun", "directSunlight", "externalTemperature", "partTempMax", "skinTempMax", "partsWithBadTemp")})
    dts = t.get("distanceToSun")
    record("gap.distanceToSun", "%s (orbit radius %.4g m)" % (dts, distance))
    verdict("gap.temperatures", (t.get("partsWithBadTemp") or 0) == 0 and t.get("partTempMax") is not None and 0 < (t.get("partTempMax") or 0) < 2000,
            "part max %s K, skin max %s K, bad %s, flux %s" % (t.get("partTempMax"), t.get("skinTempMax"), t.get("partsWithBadTemp"), t.get("solarFlux")))
    for idx in (3, 7):
        try:
            ksp.warp(index=idx); time.sleep(6)
            record("gap.warp%d" % idx, "rate %s" % (kstate().get("warp") or {}).get("rate"))
        except Exception as e:
            record("gap.warp%d" % idx, "refused: %s" % e)
        ksp.warp(stop=True); time.sleep(4)
    after = reading()
    verdict("gap.afterWarp", after.get("mainBody") == "Sun" and abs(((after.get("orbit") or {}).get("sma") or 0) - distance) <= 1e-6 * distance,
            "%s, sma %s, loaded %s" % (after.get("situation"), (after.get("orbit") or {}).get("sma"), after.get("loaded")))
    s2 = sample(250)
    log("gap.sampleAfterWarp", s2)
    neighbours("gap.mateAfterWarp", s2)
    shot("gap-flight")
    pg("/map", {"on": "true"}); time.sleep(4)
    shot("gap-map")
    pg("/map", {"on": "false"}); time.sleep(2)
    reload_from_disk()
    fly(GAP_A, settle=6); time.sleep(4)
    rr = reading()
    log("gap.reload", rr)
    record("gap.reloadMate", rr.get("loaded"))
    errors_verdict("gap", mark, known=KNOWN_SOI)


KNOWN_SOI = ("PatchedConics._CalculatePatch", "dT is NaN", "getObtAtUT infinite UT", "CheckEncounter")


def case_soi():
    """Stock's patched conics fail on these near-straight hyperbolas about Kerbol at every distance, 1e13 m included
    ("dT is NaN" in GetDTforTrueAnomaly, then a NullReferenceException in _CalculatePatch, every frame): recorded, not counted.
    The SOI entry itself is stock's on-rails position check ("On-Rails SOI Transition")."""
    mark = ksp.mark("far soi " + TAG)
    fly(GAP_A, settle=4)
    ap = call("/far/approach", {"group": 0, "soiFactor": 1.05, "speedMps": 1e5})
    log("soi.approach", ap)
    time.sleep(4)
    wait_unpacked(20)
    wait_clear()
    star = next((s for s in far().get("stars") or [] if s.get("group") == 0), {}).get("name")
    before = reading()
    for attempt in range(5):
        try:
            ksp.warp(index=7)
        except Exception as e:
            record("soi.warp", "refused: %s" % e)
        time.sleep(2)
        if ((kstate().get("warp") or {}).get("rate") or 1) > 1:
            break
        wait_clear()
    t0, rates, entered = time.time(), [], None
    while time.time() - t0 < 240:
        time.sleep(1)
        st = kstate()
        rates.append((st.get("warp") or {}).get("rate"))
        a = (far().get("active") or {})
        if a.get("mainBody") == star:
            entered = a
            break
    took = time.time() - t0
    ksp.warp(stop=True); time.sleep(4)
    after = reading()
    log("soi.after", {"before": before, "after": after, "rates": rates[-15:]})
    o = after.get("orbit") or {}
    verdict("soi.entered", entered is not None and after.get("mainBody") == star,
            "main body %s after %.0f s, warp rates seen %s" % (after.get("mainBody"), took, sorted(set(x for x in rates if x is not None))))
    ok_orbit = o.get("sma") is not None and not any(isinstance(v, float) and (math.isnan(v) or math.isinf(v)) for v in o.values())
    verdict("soi.orbit", ok_orbit and entered is not None, "orbit about %s: %s; relative to the star %.6g m out" % (o.get("body"), o, after.get("relToBody") or -1))
    record("soi.transition", grep_since(mark, "SOI Transition", 10))
    errs = errors_since(mark)
    known = [e for e in errs if any(k in e for k in KNOWN_SOI)]
    log("soi.errors", errs)
    record("soi.knownPatchedConics", len(known))
    other = [e for e in exceptions(errs) if not any(k in e for k in KNOWN_SOI)]
    verdict("soi.noNewExceptions", not other, "%d other exception lines%s" % (len(other), (": " + other[0][:200]) if other else ""))


def case_scenes():
    mark = ksp.mark("far scenes " + TAG)
    if scene_now() == "FLIGHT":
        scene("TRACKSTATION", save=False); time.sleep(4)   # the soi probe may be falling into the star
    scene("SPACECENTER"); time.sleep(8)
    shot("ksc")
    record("scenes.kscCorrection", grep_since(mark, "PreciseFloatingOrigin"))
    scene("TRACKSTATION"); time.sleep(4)
    shot("ts")
    fly(ROVER, settle=6); time.sleep(3)
    r = reading()
    log("scenes.rover", r)
    verdict("scenes.rover", r.get("situation") == "LANDED" and (r.get("heightFromTerrain") if r.get("heightFromTerrain") is not None else 99) < 3,
            "%s, height %s, parts %s" % (r.get("situation"), r.get("heightFromTerrain"), r.get("parts")))
    record("scenes.flightCorrection", grep_since(mark, "PreciseFloatingOrigin"))
    shot("rover-final")
    errors_verdict("scenes", mark)


CASES = {"landed": case_landed, "orbit": case_orbit, "gap": None, "soi": case_soi, "scenes": case_scenes}


def run(distance):
    global TAG, R, SAVE
    TAG = ("%.0e" % distance).replace("+", "")
    R = {"distance": distance, "started": time.strftime("%Y-%m-%d %H:%M:%S")}
    wanted = ["landed", "orbit", "gap", "soi", "scenes"]
    if "--cases" in sys.argv:
        wanted = sys.argv[sys.argv.index("--cases") + 1].split(",")
    SAVE = prepare_save()
    relaunch(distance)
    load(SAVE)
    check_layout(distance)
    for name in wanted:
        fn = (lambda: case_gap(distance)) if name == "gap" else CASES[name]
        try:
            fn()
        except Exception as e:
            verdict(name + ".ran", False, "%s: %s" % (type(e).__name__, e))
            try:
                if scene_now() == "FLIGHT":
                    scene("TRACKSTATION", save=False); time.sleep(4)
            except Exception:
                pass
    R["finished"] = time.strftime("%Y-%m-%d %H:%M:%S")
    v = R.get("verdicts", {})
    print("SUMMARY %s: %d pass, %d fail: %s" % (TAG, sum(1 for x in v.values() if x["pass"]), sum(1 for x in v.values() if not x["pass"]),
                                                [k for k, x in v.items() if not x["pass"]]), flush=True)
    save_results()


if __name__ == "__main__":
    ds = [float(a) for a in sys.argv[1:] if a[0].isdigit()]
    if not ds:
        raise SystemExit(__doc__)
    for d in ds:
        run(d)
