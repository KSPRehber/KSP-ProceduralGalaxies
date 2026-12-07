"""P4 step 0 probes in game: docs/p4-plan.md step 0 (P0.1-P0.8) and docs/research/25-inflight-travel.md §4.4 (P0.9-P0.16),
through the dev routes of src/ProceduralGalaxies/Dev/TravelProbe.cs (/travel/probe/...).

Save: pgtravel, a copy of pgrings that the lead makes first (copy saves/pgrings to saves/pgtravel). The career probes use
pgtravelcareer, which `careersetup` creates as a new career game with pgrings' seed. This script never loads pgtest or
pgrings and refuses to run while either is loaded.

Writes p4step0.json and screenshots (shots/) to PG_TEST_OUT (default tools/ingame/out/p4step0). Each probe prints PASS or
FAIL for the criteria a script can measure, RECORD for what only a person can judge, and stores the raw numbers. Test
vessels start on a circular 150 km Kerbin orbit checked off rails (verdict <probe>.setupOrbit); missing crew is hired
through the stock roster. Log errors are stored with their first stack frames.

Usage: python3 p4step0.py <probe> [<probe> ...] [--allow-restart] [--switch-save]
  --switch-save lets the script leave another loaded save (unsaved changes there are lost); without it the script only
  switches between pgtravel and pgtravelcareer.
  setupL      L (G92678FBC1719A9CB/S420.0.-2/300) with an orbiting probe, a landed rover and a crewed lander (P0.9 set-up)
  p01         hyperbolic ORBIT node written in the Tracking Station, REF Kerbol and PGSlot00, e 1.01 / 1.3 / 3 (D5)
  p02         time skip in the Tracking Station: 1 day, 100 years, 1e10 s, then UT 1e11 and 9.9e11 (D6); p02c on the career save
  p03         maneuver node frame on a circular orbit: unit ΔV along x, y, z measured at the node time; a FLIGHTPLAN written
              in the Tracking Station (step 6)
  p04         a ProtoVessel moved between Kerbol and PGSlot00: sit, old/reset/written rot, stale TARGET (step 2's node edits)
  p05         a crewed vessel kept outside PARKED: Missing, then respawn (problem 2)
  p06         progress and XP for a hidden or re-used slot (career; O12, O13)
  p07         arrival geometry at 2e11 and 5e11 m from Kerbol and PGSlot00: patches, encounters, warp rates, map
  p08         cost: Tracking Station load, apply, flight load, the M1 swap, an in-flight trip, for 31-slot systems
  p09         in-flight re-skin while the vessel is at home, one frame and split, F5, main-menu reload, 20 trips for memory;
              p09c on the career save
  p010        terrain after an in-flight re-skin, with and without ResetAndWait
  p011        the interstellar teleport in flight: R_entry, v∞, e 1.01 / 1.3 / 3 / 20, and the reverse leg; the origin
              distance per physics tick; three recentre calls tried after the teleport (driver, setOffset, precise)
  p012        the time skip in flight with everything packed (1 day, 100 years, 1e10 s), each vessel classed as drift or
              a named error; p012raw without packing
  p013        the soft reload (variant C) from a checked orbit, against stock's switch to an unloaded vessel
  p014        L → G with two hops; the gate refusing with a neighbour
  p015        failure injected at each in-flight step, recovered from the backup; F9 before and after a trip
  p015quit    KSP closed in the middle of a split apply, relaunched (needs --allow-restart: it restarts KSP)
  p016        CommNet occluder radii after an in-flight re-skin, with and without the reset; p016looks on a Looks install
  careersetup creates pgtravelcareer (new career game, galaxy seed of pgrings)
  clean       removes the P4T- test vessels of the loaded system (Space Center)
The recommended order (safest first) is in docs/p4-plan.md step 0, "Probe kit".
"""
import json, os, re, sys, time
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out", "p4step0"))
os.makedirs(OUT + "/shots", exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg, status

SAVE = "pgtravel"
CAREER = "pgtravelcareer"
FORBIDDEN = ("pgtest", "pgrings")
SEED = "92678FBC1719A9CB"
S = lambda s: "G" + SEED + "/S" + s
L = S("420.0.-2/300")                                   # loaded system: 3 planets, 1 moon (p5step7c's A)
G = S("420.0.0/2")                                      # another system with solid planets (looks B2, B5)
AIR = S("420.0.0/0")                                    # planets with air and clouds (looks EVE)
BIG_A, BIG_B = S("438.3.0/716"), S("447.-3.0/426")      # 31-slot systems (swap20mem.py)
KERBIN_ALT = 150_000                                    # above Kerbin's rotating-frame altitude (research 25 §4.4)
DAY_S = 21_600
YEAR_S = 426 * DAY_S
ALLOW_RESTART = "--allow-restart" in sys.argv
SWITCH_SAVE = "--switch-save" in sys.argv
PROBES = [a for a in sys.argv[1:] if not a.startswith("--")]

R = {}
JSON = os.path.join(OUT, "p4step0.json")
if os.path.exists(JSON):
    R = json.load(open(JSON))


# ------------------------------------------------------------------ results

def save_results():
    json.dump(R, open(JSON, "w"), indent=1, default=str)

def log(key, value):
    R[key] = value
    print(key, json.dumps(value, default=str)[:900], flush=True)
    save_results()

def verdict(key, ok, detail=""):
    R.setdefault("verdicts", {})[key] = {"pass": bool(ok), "detail": str(detail)[:400], "at": time.strftime("%Y-%m-%d %H:%M:%S")}
    print(("PASS " if ok else "FAIL ") + key + (": " + str(detail)[:300] if detail != "" else ""), flush=True)
    save_results()

def record(key, what):
    print("RECORD " + key + ": " + what, flush=True)

def shot(name):
    try:
        ksp.screenshot(f"{OUT}/shots/{name}.png", width=1280)
    except Exception as e:
        print("screenshot", name, "failed:", e, flush=True)


# ------------------------------------------------------------------ bridge helpers

def tp(path, body=None, method=None, tries=90):
    """A /travel/probe route. Retries while the game does not answer (scene loads)."""
    for attempt in range(tries):
        try:
            return pg("/travel/probe/" + path, body, method=method) or {}
        except Exception:
            if attempt == tries - 1:
                raise
            time.sleep(2)

def until_ready(path, body, timeout=180):
    """Routes that answer {pending: true} while a system is generated on a worker: call again until they are done."""
    t0 = time.time()
    while True:
        r = tp(path, body)
        if not r.get("pending") or time.time() - t0 > timeout:
            return r
        time.sleep(1)

def scene(name, save=None):
    """Scene change that waits out the bridge's "game busy" replies (a load still settling)."""
    for attempt in range(10):
        try:
            return ksp.change_scene(name, save=save) if save is not None else ksp.change_scene(name)
        except Exception as e:
            if "busy" not in str(e) or attempt == 9:
                raise
            time.sleep(3)

def state():
    return tp("state")

def scene_now():
    return ksp.state().get("scene")

def to_ts(save=True):
    sc = scene_now()
    if sc == "FLIGHT":
        scene("TRACKSTATION", save=save); time.sleep(5)
    elif sc != "TRACKSTATION":
        scene("TRACKSTATION"); time.sleep(5)

def to_sc(save=True):
    sc = scene_now()
    if sc == "FLIGHT":
        scene("SPACECENTER", save=save); time.sleep(4)
    elif sc != "SPACECENTER":
        scene("SPACECENTER"); time.sleep(4)

def guard(name):
    st = ksp.state()
    if st.get("save") in FORBIDDEN:
        raise SystemExit("Refusing: the loaded save is " + str(st.get("save")) + ".")
    ksp.guard_save([name])

def ensure_save(name=SAVE):
    names = [s.get("name") for s in (ksp.saves().get("saves") or [])]
    if name not in names:
        raise SystemExit("No save '" + name + "'. " + ("Copy saves/pgrings to saves/pgtravel first." if name == SAVE else "Run careersetup first."))
    st = ksp.state()
    if st.get("gameLoaded") and st.get("save") not in (SAVE, CAREER) and not SWITCH_SAVE:
        raise SystemExit("The loaded save is " + str(st.get("save")) + ": leave it yourself (or pass --switch-save) before running the probes.")
    if st.get("save") != name or not st.get("gameLoaded"):
        if st.get("scene") == "FLIGHT":
            scene("TRACKSTATION", save=False); time.sleep(4)
        ksp.load_save(name, scene="TRACKSTATION"); time.sleep(6)
    guard(name)

def discard(name=SAVE):
    """Leaves whatever happened since the last save: back to the Tracking Station from the save on disk."""
    if scene_now() == "FLIGHT":
        scene("TRACKSTATION", save=False); time.sleep(4)
    ksp.load_save(name, scene="TRACKSTATION"); time.sleep(6)
    guard(name)

def galaxy():
    return status().get("galaxy") or {}

def current():
    return galaxy().get("currentSystem")

def materialize(star, settle=10):
    to_ts()
    if current() == star:
        return "already loaded"
    m = pg("/materialize", {"star": star}).get("message")
    time.sleep(settle)
    return m

def launch(craft="Bug-E Buggy", facility="SPH", crew=None):
    to_sc()
    ksp.launch_craft(craft, facility=facility, crew=crew); time.sleep(8)
    return status()["activeVessel"]["pid"]

def active():
    return state().get("active") or {}

def wait_unpacked(timeout=30):
    """The active vessel's state once it is off rails (or the last one read when the timeout runs out)."""
    t0, a = time.time(), {}
    while time.time() - t0 < timeout:
        a = active()
        if a.get("packed") is False:
            return a
        time.sleep(1)
    return a

def orbit_problems(a):
    """What is wrong with the active vessel's orbit for a probe that needs a clean circular orbit above the air and above
    the rotating-frame altitude (empty when it is fine)."""
    o, f = a.get("orbit") or {}, a.get("frame") or {}
    probs = []
    if a.get("situation") != "ORBITING":
        probs.append("situation %s" % a.get("situation"))
    if o.get("ecc") is None or not o["ecc"] < 0.01:
        probs.append("eccentricity %s" % o.get("ecc"))
    if f.get("nearRadial"):
        probs.append("near-radial (r.v %s)" % f.get("radialDot"))
    if f.get("inAtmosphere") or f.get("periapsisClearOfAir") is False:
        probs.append("in or into the air (PeA %s m)" % f.get("peA"))
    if f.get("aboveRotatingFrame") is False:
        probs.append("below the rotating-frame altitude (%s m)" % f.get("rotatingFrameAltitude"))
    if f.get("orbitDriverMode") == "IDLE":
        probs.append("OrbitDriver IDLE")
    for k in ("frameError", "exitError"):
        if a.get(k):
            probs.append("%s: %s" % (k, a[k]))
    if not a:
        probs.append("no active vessel in /state")
    return probs

def kerbin_orbit(alt=KERBIN_ALT, inc=0.0, mna=0.0, tries=2):
    """The active vessel on a circular Kerbin orbit (SetShipOrbit through /teleport), waited off rails and checked
    (orbit_problems); teleported again once if the check fails. Returns the record, with "problems" empty when fine."""
    rec = {}
    for attempt in range(tries):
        t = tp("teleport", {"shape": "circular", "body": "Kerbin", "altitudeM": alt, "inclinationDeg": inc, "meanAnomalyDeg": mna, "watchS": 5})
        wait_unpacked(30)
        time.sleep(1)
        a = active()
        rec = {"try": attempt + 1, "ok": t.get("ok"), "reason": t.get("reason"), "activeOnGround": t.get("activeOnGround"),
               "orbitDriverModeFixed": t.get("orbitDriverModeFixed"), "before": t.get("before"), "situation": a.get("situation"),
               "packed": a.get("packed"), "orbit": a.get("orbit"), "frame": a.get("frame"), "problems": orbit_problems(a)}
        if t.get("ok") and not rec["problems"]:
            break
    return rec

SETUP = {}

def fresh(tag, craft="Bug-E Buggy", facility="SPH", crew=None, inc=0.0, mna=0.0):
    """A new test vessel in a 150 km Kerbin orbit, named P4T-<tag>, checked off rails on a clean circular orbit
    (verdict <probe>.setupOrbit). Returns its pid (flight, active)."""
    pid = launch(craft, facility, crew)
    rec = kerbin_orbit(inc=inc, mna=mna)
    tp("rename", {"name": "P4T-" + tag})
    SETUP[tag] = rec
    probe, _, rest = tag.partition("-")
    verdict("%s.setupOrbit%s" % (probe, "." + rest if rest else ""), not rec["problems"] and rec.get("ok"),
            "; ".join(rec["problems"]) or "e %s, PeA %s m, %s" % ((rec.get("orbit") or {}).get("ecc"), (rec.get("frame") or {}).get("peA"), rec.get("situation")))
    return pid

def available_crew(n=1):
    return [c["name"] for c in tp("roster").get("crew", []) if c.get("status") == "Available" and c.get("type") == "Crew"][:n]

def ensure_crew(n=1, trait="Pilot"):
    """n Available crew; hires the missing ones through the stock roster (/travel/probe/hire). Returns (names, hired)."""
    have = available_crew(n)
    hired = []
    if len(have) < n:
        h = tp("hire", {"count": n - len(have), "trait": trait})
        hired = [c.get("name") for c in h.get("hired") or []]
        have = available_crew(n)
    return have, hired

def crew_status(names):
    return {c["name"]: {k: c.get(k) for k in ("status", "respawnUT", "experienceLevel")} for c in tp("roster").get("crew", []) if c["name"] in names}

ERROR_KEYS = ("Exception", "dT is NaN", "NaN Orbit", " threw: ")

def errors_since(mark, limit=25):
    """Error lines in the log since `mark`, each with its source: the first two stack frames below it (Player.log prints
    the trace on the following "  at ..." lines; stock's PatchedConics prints caught exceptions with Console.WriteLine,
    which has no [ERR]/[EXC] prefix). Repeats are folded into one entry with a count."""
    try:
        text = ksp.log_since(mark)
    except Exception as e:
        return ["log unreadable: %s" % e]
    lines = text.splitlines()
    order, counts = [], {}
    for i, line in enumerate(lines):
        if not (line.startswith("[ERR") or line.startswith("[EXC") or any(k in line for k in ERROR_KEYS) or ("PQS" in line and "Restarted" in line)):
            continue
        frames = []
        for nxt in lines[i + 1:i + 9]:
            s = nxt.strip()
            if not s.startswith("at "):
                break
            if "get_StackTrace" in s or s.startswith("at (wrapper"):
                continue
            s = re.sub(r"\s+in <[0-9a-f]+>:0\s*$", "", s[3:])
            m = re.match(r"(\S+) \(.*\) (\[0x[0-9a-f]+\])$", s)  # method and IL offset, without the parameter list
            frames.append(m.group(1) + " " + m.group(2) if m else s)
            if len(frames) == 2:
                break
        entry = line.strip()[:220] + (" @ " + " <- ".join(frames) if frames else "")
        if entry not in counts:
            order.append(entry)
            counts[entry] = 0
        counts[entry] += 1
    return [e + (" (x%d)" % counts[e] if counts[e] > 1 else "") for e in order][:limit]

def exceptions(errs):
    return [e for e in errs if "Exception" in e or e.startswith("[EXC")]

def last_arrival():
    return json.dumps(tp("last").get("arrival"), sort_keys=True, default=str)

def wait_arrival(prev, timeout=180):
    """Waits until the probe host has finished an arrival (reload, switch, recovery, F9) other than `prev`."""
    t0 = time.time()
    while time.time() - t0 < timeout:
        time.sleep(2)
        try:
            if scene_now() != "FLIGHT":
                continue
            l = pg("/travel/probe/last") or {}
        except Exception:
            continue
        a = l.get("arrival")
        if l.get("pendingArrival") is None and a and json.dumps(a, sort_keys=True, default=str) != prev:
            return a
    return None

def wait_watch(timeout=75):
    t0, w = time.time(), {}
    while time.time() - t0 < timeout:
        w = tp("last").get("watch") or {}
        if w.get("done"):
            break
        time.sleep(2)
    return w

def wait_run(key="reskin", timeout=300):
    """Waits until a split apply (reskin or trip) reports done."""
    t0, r = time.time(), {}
    while time.time() - t0 < timeout:
        r = tp("last").get(key) or {}
        if not r.get("running"):
            return r
        time.sleep(2)
    return r

def mem():
    m = ksp.memory(True)
    return {k: m.get(k) for k in ("monoUsed", "unityAllocated")}

def nz(x, default):
    """x, or default when x is missing (0 and 0.0 stay as they are)."""
    return default if x is None else x

def vessel_row(st, pid):
    return next((v for v in st.get("vessels", []) if v.get("pid") == pid), None)

def solid_slots():
    out = []
    for s in status().get("slots", []):
        t = (s.get("pqs") or {}).get("terrain") or {}
        if s.get("parked") or not t or t.get("field") in (None, "smooth") or s.get("isStar"):
            continue
        out.append(s)
    return out

def calm_landed(timeout=120):
    calm = 0
    for _ in range(timeout // 2):
        time.sleep(2)
        v = (status() or {}).get("activeVessel") or {}
        calm = calm + 1 if v.get("situation") == "LANDED" and v.get("packed") is False and nz(v.get("srfSpeed"), 1) < 0.2 else 0
        if calm >= 3:
            return v
    return (status() or {}).get("activeVessel")

def sfs_ut(save, name):
    """FLIGHTSTATE/UT of saves/<save>/<name>.sfs."""
    path = os.path.join(ksp.root, "saves", save, name + ".sfs")
    try:
        text = open(path, encoding="utf-8", errors="replace").read()
    except OSError:
        return None
    i = text.find("FLIGHTSTATE")
    m = re.search(r"\n\s*UT = ([^\s]+)", text[i:]) if i >= 0 else None
    return float(m.group(1)) if m else None

def snapshot():
    """Where every vessel is, what is parked, the crew: for 'nothing moved, nothing duplicated'."""
    st, gal = state(), galaxy()
    vessels = {v["pid"]: v.get("mainBody") for v in st.get("vessels", []) if v.get("type") != "SpaceObject"}
    parked = [p.get("pid") for p in gal.get("parked") or []]
    crew = {c["name"]: c.get("status") for c in tp("roster").get("crew", [])}
    return {"current": gal.get("currentSystem"), "vessels": vessels, "parked": parked, "crew": crew}

def same_world(a, b, traveller):
    """Differences between two snapshots, ignoring the traveller's body."""
    diffs = []
    if a["current"] != b["current"]:
        diffs.append("loaded %s -> %s" % (a["current"], b["current"]))
    for pid, body in a["vessels"].items():
        if pid == traveller:
            continue
        if b["vessels"].get(pid) != body:
            diffs.append("%s: %s -> %s" % (pid[:8], body, b["vessels"].get(pid)))
    if sorted(a["parked"]) != sorted(b["parked"]):
        diffs.append("parked %d -> %d" % (len(a["parked"]), len(b["parked"])))
    dup = set(b["vessels"]) & set(b["parked"])
    if dup or len(set(b["parked"])) != len(b["parked"]):
        diffs.append("duplicated: %s" % sorted(dup))
    if a["crew"] != b["crew"]:
        diffs.append("crew %s" % {k: (a["crew"].get(k), b["crew"].get(k)) for k in set(a["crew"]) | set(b["crew"]) if a["crew"].get(k) != b["crew"].get(k)})
    return diffs


# ------------------------------------------------------------------ set-up

def ensure_L_vessels():
    """L with P4T-L-orbit (probe in orbit), P4T-L-rover (landed) and P4T-L-lander (crewed, landed). Idempotent."""
    ensure_save()
    materialize(L)
    names = {v.get("name") for v in state().get("vessels", [])} | {p.get("name") for p in galaxy().get("parked") or []}
    made = {}
    if "P4T-L-orbit" not in names:
        launch()
        pg("/orbit-planet-slot", {"slot": 1}); time.sleep(6)
        made["orbit"] = tp("rename", {"name": "P4T-L-orbit"}).get("pid")
        to_ts(save=True)
    if "P4T-L-rover" not in names:
        launch()
        pg("/orbit-planet-slot", {"slot": 1}); time.sleep(6)
        pg("/land-on-planet-slot", {"slot": 1, "lat": 7, "lon": 23, "height": 10})
        ksp.group("brakes", True)
        v = calm_landed()
        made["rover"] = {"pid": tp("rename", {"name": "P4T-L-rover"}).get("pid"), "situation": (v or {}).get("situation")}
        to_ts(save=True)
    if "P4T-L-lander" not in names:
        crew, _ = ensure_crew(1)
        launch("Kerbal X", "VAB", crew=crew)
        pg("/orbit-planet-slot", {"slot": 1}); time.sleep(6)
        pg("/land-on-planet-slot", {"slot": 1, "lat": 12, "lon": 40, "height": 10})
        v = calm_landed()
        made["lander"] = {"pid": tp("rename", {"name": "P4T-L-lander"}).get("pid"), "crew": crew, "situation": (v or {}).get("situation")}
        to_ts(save=True)
    if made:
        log("setupL", made)
    return made

def setupL():
    ensure_L_vessels()
    st = state()
    log("setupL.vessels", [{k: v.get(k) for k in ("name", "situation", "mainBody", "crew")} for v in st.get("vessels", []) if (v.get("name") or "").startswith("P4T-L-")])

def careersetup():
    names = [s.get("name") for s in (ksp.saves().get("saves") or [])]
    if CAREER in names:
        print(CAREER, "exists", flush=True)
        return
    st = ksp.state()
    if st.get("save") in FORBIDDEN:
        raise SystemExit("Refusing: the loaded save is " + str(st.get("save")) + "; load pgtravel first.")
    if st.get("gameLoaded") and st.get("save") not in (SAVE, CAREER) and not SWITCH_SAVE:
        raise SystemExit("The loaded save is " + str(st.get("save")) + ": leave it yourself (or pass --switch-save) first.")
    if st.get("gameLoaded"):
        if st.get("scene") == "FLIGHT":
            scene("TRACKSTATION", save=False); time.sleep(4)
        scene("MAINMENU", save=True); time.sleep(4)
    ksp.new_game(CAREER, "CAREER"); time.sleep(6)
    guard(CAREER)
    g = pg("/galaxy", {"seed": SEED})
    time.sleep(2)
    shot("careersetup-sc")
    scene("TRACKSTATION"); time.sleep(5)
    m = pg("/materialize", {"want": "Moons"}); time.sleep(10)
    ksp.save("persistent")
    log("careersetup", {"galaxy": g, "materialize": m.get("message"), "current": current()})

def clean():
    for name in (SAVE,):
        ensure_save(name)
        to_sc()
        r = pg("/remove-vessels", {"prefix": "P4T-"})
        log("clean." + name, {"removed": r.get("removed"), "vessels": r.get("vessels")})


# ------------------------------------------------------------------ P0.1

def p01():
    """Hyperbolic ORBIT node (D5): the vessel's ORBIT rewritten in the Tracking Station from Core's values; KSP's orbit
    against Core's propagation at five times, pass below 1e-9 relative. Also after a save and a flight load."""
    ensure_save(); materialize(L)
    mark = ksp.mark("p4-p01")
    pid = fresh("p01")
    to_ts(save=True)
    cases = [("kerbol-e1.01", {"to": "kerbol", "ecc": 1.01}), ("kerbol-e1.3", {"to": "kerbol", "ecc": 1.3}),
             ("kerbol-e3", {"to": "kerbol", "ecc": 3}), ("kerbol-planner", {"to": "kerbol"}),
             ("proxy-e1.01", {"to": "proxy", "ecc": 1.01}), ("proxy-e3", {"to": "proxy", "ecc": 3}), ("proxy-planner", {"to": "proxy"})]
    out = {}
    for name, extra in cases:
        r = tp("rewrite", {"pid": pid, "orbit": "arrival", "rEntry": 5e11, **extra})
        c, e = r.get("check") or {}, r.get("edit") or {}
        out[name] = {"ok": r.get("ok"), "reason": r.get("reason"), "arrival": r.get("arrival"), "edit": e, "check": c,
                     "loadedSituation": r.get("loadedSituation"), "persistentIdKept": r.get("persistentIdKept")}
        verdict("p01." + name + ".ts", r.get("ok") and c.get("pass"), "posRel %s velRel %s (raw %s, xzy %s)" % (
            c.get("maxPosRel"), c.get("maxVelRel"), c.get("maxPosRelRaw"), c.get("maxPosRelXzy")) if r.get("ok") else r.get("reason"))
        verdict("p01." + name + ".stamp", e.get("stampMatches"), "%s (want %s)" % (e.get("stamp"), e.get("stampExpected")))
        verdict("p01." + name + ".persistentId", r.get("persistentIdKept"), "")
        if name.endswith("planner") and r.get("ok"):
            # Through a save and a flight load: the orbit as KSP writes and reads it again.
            ksp.fly_vessel(pid)
            f0 = tp("orbit-check", {"pid": pid}); time.sleep(5)
            f1 = tp("orbit-check", {"pid": pid})
            out[name]["flight"] = {"first": f0, "after5s": f1}
            fc = f0.get("check") or {}
            verdict("p01." + name + ".flight", fc.get("pass"), "posRel %s velRel %s packed %s" % (fc.get("maxPosRel"), fc.get("maxVelRel"), f0.get("packed")))
            pg("/map", {"on": "true"}); time.sleep(3); shot("p01-" + name + "-map"); pg("/map", {"on": "false"})
            to_ts(save=True)
    errs = errors_since(mark)
    log("p01", {"pid": pid, "cases": out, "errors": errs})
    verdict("p01.noExceptions", not exceptions(errs), exceptions(errs)[:3])


# ------------------------------------------------------------------ P0.2

def p02(career=False):
    """The time skip in the Tracking Station (D6): the clock, vessel positions, the saved UT, alarms, contracts (career),
    space objects, near 1e11-1e12 s. Ends by loading the save from disk, so the skip is not kept."""
    name = CAREER if career else SAVE
    tag = "p02c" if career else "p02"
    ensure_save(name); to_ts()
    mark = ksp.mark("p4-" + tag)
    if career:
        log(tag + ".accepted", tp("contracts", {"accept": 3}).get("accepted"))
    tp("alarms", {"offsets": "3600,43200,%d,%d,%d" % (2 * DAY_S, 50 * YEAR_S, 200 * YEAR_S)})
    steps = [("1day", {"dt": DAY_S}), ("100y", {"dt": 100 * YEAR_S}), ("1e10", {"dt": 1e10}), ("ut1e11", {"ut": 1e11}), ("ut9.9e11", {"ut": 9.9e11})]
    for label, body in steps:
        m2 = ksp.mark("p4-%s-%s" % (tag, label))
        r = tp("skip", body)
        time.sleep(4)
        c = tp("skip-check")
        fname = "p4-%s-%s" % (tag, label)
        ksp.save(fname)
        saved_ut = sfs_ut(name, fname)
        wb, wn = c.get("worldBefore") or {}, c.get("worldNow") or {}
        fired = [a for a in wn.get("alarms", []) if (a.get("title") or "").startswith("PG probe") and (a.get("triggered") or a.get("actioned"))]
        errs = errors_since(m2)
        rec = {"skip": r, "ut": c.get("ut"), "savedUtInMemory": c.get("savedUt"), "savedUtInFile": saved_ut,
               "packedPass": c.get("packedPass"), "gone": c.get("gone"),
               "worstPosErrM": max([v.get("posErrM") or 0 for v in c.get("vessels", [])] or [0]),
               "failedVessels": [v for v in c.get("vessels", []) if v.get("pass") is False][:8],
               "alarmsFired": [a.get("title") for a in fired], "alarms": wn.get("alarms"),
               "contractsBefore": wb.get("contracts"), "contractsNow": wn.get("contracts"),
               "spaceObjectsBefore": wb.get("spaceObjectCount"), "spaceObjectsNow": wn.get("spaceObjectCount"), "errors": errs}
        log("%s.%s" % (tag, label), rec)
        verdict("%s.%s.clock" % (tag, label), r.get("ok") and c.get("ut") is not None and c["ut"] >= r.get("to", 0), "ut %s target %s" % (c.get("ut"), r.get("to")))
        verdict("%s.%s.savedUt" % (tag, label), saved_ut is not None and abs(saved_ut - c["ut"]) < 60, "file %s now %s" % (saved_ut, c.get("ut")))
        # Stock removes unclaimed asteroids and comets when their lifetime runs out: expected over a long skip.
        real = [f for f in (c.get("failed") or []) if not (f.get("class") == "gone" and (f.get("type") == "SpaceObject" or
                str(f.get("name") or "").startswith(("Unknown", "Ast. "))))]
        expired = [f.get("name") for f in (c.get("failed") or []) if f not in real]
        verdict("%s.%s.vesselsOnTheirOrbits" % (tag, label), c.get("packedPass") or (c.get("failed") and not real),
                skip_failures(c) + ("; expired space objects (stock): %s" % ", ".join(expired) if expired else ""))
        verdict("%s.%s.noExceptions" % (tag, label), not exceptions(errs), exceptions(errs)[:3])
        shot("%s-%s" % (tag, label))
    log(tag + ".errors", errors_since(mark))
    record(tag, "alarms fired, contracts and space objects are in %s.*: they decide what the confirm window warns about" % tag)
    discard(name)


# ------------------------------------------------------------------ P0.3

def p03():
    """Maneuver node frame (step 6): on a circular, inclined Kerbin orbit, stock nodes with ΔV (1,0,0), (0,1,0), (0,0,1),
    each measured at the node time (the velocity change from the patch to the next patch there) against radial-out, orbit
    normal and prograde. The decompile predicts x = +radial out, y = +orbit normal, z = +prograde (PatchedConicSolver.cs
    859-866). Then a FLIGHTPLAN written into the VESSEL node in the Tracking Station is there in flight.
    The first run's vessel was on a near-radial orbit (the teleport packed it while landed), where radial and prograde
    coincide and stock's patched conics return NaN: the node route now refuses such an orbit and fresh() checks it."""
    ensure_save(); materialize(L)
    mark = ksp.mark("p4-p03")
    pid = fresh("p03", inc=20)
    setup = SETUP.get("p03") or {}
    r = tp("node", {"axes": "true", "dtS": 600, "clear": "true"})
    rows = r.get("rows") or []
    log("p03.axes", {"ok": r.get("ok"), "reason": r.get("reason"), "orbitAtNode": r.get("orbitAtNode"), "orbit": r.get("orbit"),
                     "setup": {k: setup.get(k) for k in ("problems", "orbit", "frame", "orbitDriverModeFixed", "activeOnGround")}, "rows": rows})
    if not r.get("ok") or len(rows) != 3:
        verdict("p03.axes", False, r.get("reason") or "%d rows" % len(rows))
    else:
        x, y, z = rows
        def c(row, k):
            return (row.get("components") or {}).get(k)
        def unit(row):
            return abs(nz(row.get("deltaMps"), 0) - 1) < 1e-3
        node = x.get("orbitAtNode") or {}
        xr = c(x, "radialOut")
        sign = "?" if xr is None else ("+" if xr > 0 else "-")
        verdict("p03.xRadialOut", x.get("axis") == "+radialOut" and unit(x),
                "x is %s radial-out: along radial-out %s, in-plane-out %s, prograde %s, normal %s m/s (|dv| %s); orbit at the node e %s, flight-path %s deg" % (
                    sign, xr, c(x, "inPlaneOut"), c(x, "prograde"), c(x, "orbitNormal"), x.get("deltaMps"), node.get("ecc"), node.get("flightPathDeg")))
        verdict("p03.yOrbitNormal", y.get("axis") == "+orbitNormal" and unit(y),
                "%s: normal %s, r x v %s, radial-out %s, prograde %s m/s" % (y.get("axis"), c(y, "orbitNormal"), c(y, "rxv"), c(y, "radialOut"), c(y, "prograde")))
        verdict("p03.zPrograde", z.get("axis") == "+prograde" and unit(z),
                "%s: prograde %s, radial-out %s, normal %s m/s" % (z.get("axis"), c(z, "prograde"), c(z, "radialOut"), c(z, "orbitNormal")))
        verdict("p03.burnVector", all(nz(row.get("burnVsDeltaDeg"), 180) < 1e-3 for row in rows),
                "stock GetBurnVector against the measured change: %s deg" % [row.get("burnVsDeltaDeg") for row in rows])
        record("p03", "DeltaV = (x: %s, y: %s, z: %s)" % (x.get("axis"), y.get("axis"), z.get("axis")))
    to_ts(save=True)
    w = tp("rewrite", {"pid": pid, "orbit": "keep", "maneuver": "10,20,30", "maneuverDt": 1800})
    want_ut = (w.get("edit") or {}).get("maneuverUt")
    ksp.fly_vessel(pid); time.sleep(6)
    nodes = tp("nodes").get("nodes") or []
    log("p03.flightPlan", {"written": w.get("edit"), "inFlight": nodes})
    ok = len(nodes) == 1 and want_ut is not None and abs(nodes[0]["ut"] - want_ut) < 1e-3 and [round(x, 6) for x in nodes[0]["dv"]] == [10, 20, 30]
    verdict("p03.flightPlanFromTrackingStation", ok, json.dumps(nodes))
    errs = errors_since(mark)
    log("p03.errors", errs)
    verdict("p03.noExceptions", not exceptions(errs), exceptions(errs)[:3])
    tp("node", {"dv": "0,0,0", "clear": "true"})
    to_ts(save=True)


# ------------------------------------------------------------------ P0.4

def p04():
    """A ProtoVessel moved between stars in the Tracking Station: sit ORBITING / ESCAPING, old rot, reset rot, rot written
    for the new body, a stale TARGET. Records what stock does on load; fails only on exceptions or a lost vessel."""
    ensure_save(); materialize(L)
    pid = fresh("p04")
    to_ts(save=True)
    cases = [("toProxy-ORBITING-oldRot-staleTarget", {"to": "proxy", "sit": "ORBITING", "rot": "keep", "target": "Mun"}),
             ("toKerbol-ESCAPING-oldRot", {"to": "kerbol", "sit": "ESCAPING", "rot": "keep"}),
             ("toProxy-ESCAPING-rotReset-hiddenTarget", {"to": "proxy", "sit": "ESCAPING", "rot": "reset", "target": "PGSlot39"}),
             ("toKerbol-ESCAPING-rotReset-noTarget", {"to": "kerbol", "sit": "ESCAPING", "rot": "reset", "target": "clear"}),
             ("toKerbol-ORBITING-rotReset", {"to": "kerbol", "sit": "ORBITING", "rot": "reset"}),
             ("toProxy-auto-rotWrite", {"to": "proxy", "sit": "auto", "rot": "write"}),
             ("toKerbol-auto-rotWrite", {"to": "kerbol", "sit": "auto", "rot": "write"})]
    for name, extra in cases:
        mark = ksp.mark("p4-p04-" + name)
        r = tp("rewrite", {"pid": pid, "orbit": "arrival", **extra})
        time.sleep(3)
        row = vessel_row(state(), pid) or {}
        ksp.fly_vessel(pid); time.sleep(8)
        a = state().get("active") or {}
        errs = errors_since(mark)
        rec = {"before": r.get("before"), "written": r.get("edit"), "tsSituationAtLoad": r.get("loadedSituation"),
               "tsSituationLater": row.get("situation"), "flightSituation": a.get("situation"), "flightPid": a.get("pid"),
               "rotErrDeg": a.get("rotErrDeg"), "noseToProgradeDeg": a.get("noseToProgradeDeg"), "target": a.get("target"),
               "parts": a.get("parts"), "errors": errs}
        log("p04." + name, rec)
        verdict("p04.%s.flies" % name, r.get("ok") and a.get("pid") == pid, r.get("reason") or "")
        verdict("p04.%s.noExceptions" % name, not exceptions(errs), exceptions(errs)[:3])
        record("p04." + name, "sit written %s, KSP shows %s in the Tracking Station and %s in flight; rot error %s deg" % (
            (r.get("edit") or {}).get("sit"), row.get("situation"), a.get("situation"), a.get("rotErrDeg")))
        shot("p04-" + name)
        to_ts(save=True)


# ------------------------------------------------------------------ P0.5

def p05():
    """Away crew outside PARKED: a crewed vessel taken out of the flight state and out of PARKED; after a save its crew are
    expected Missing, then respawned (M1 open problem 1). Put back at the end."""
    ensure_save(); materialize(L)
    crew, hired = ensure_crew(1)
    if not crew:
        verdict("p05.crew", False, "no Available crew")
        return
    pid = launch("Kerbal X", "VAB", crew=crew)
    pg("/orbit-planet-slot", {"slot": 1}); time.sleep(6)
    tp("rename", {"name": "P4T-p05"})
    to_ts(save=True)
    mark = ksp.mark("p4-p05")
    rec = {"crew": crew, "hired": hired, "before": crew_status(crew)}
    rec["stash"] = tp("stash", {"pid": pid})
    rec["afterStash"] = crew_status(crew)
    ksp.save("persistent"); time.sleep(2)
    rec["afterSave"] = crew_status(crew)
    tp("skip", {"dt": 3 * DAY_S}); time.sleep(4)
    ksp.save("persistent"); time.sleep(2)
    rec["afterSkipAndSave"] = crew_status(crew)
    rec["unstash"] = tp("unstash", {"pid": pid})
    ksp.save("persistent"); time.sleep(2)
    rec["afterUnstash"] = crew_status(crew)
    st = state()
    rec["vesselBack"] = vessel_row(st, pid)
    rec["errors"] = errors_since(mark)
    log("p05", rec)
    missing = all((rec["afterSave"].get(n) or {}).get("status") == "Missing" for n in crew)
    verdict("p05.missingAfterSave", missing, json.dumps(rec["afterSave"]))
    record("p05", "after the skip: %s; after putting the vessel back: %s" % (json.dumps(rec["afterSkipAndSave"]), json.dumps(rec["afterUnstash"])))


# ------------------------------------------------------------------ P0.6

def p06():
    """Progress and XP for absent bodies (career, O12/O13): a slot's progress nodes and a crew FLIGHT_LOG entry, then the
    slot hidden, then the slot showing another body, each after a save and a main-menu reload."""
    ensure_save(CAREER); to_ts()
    if not current():
        pg("/materialize", {"want": "Moons"}); time.sleep(10)
    bodies = [s for s in status().get("slots", []) if not s.get("parked") and not s.get("isStar")]
    if not bodies:
        verdict("p06.setup", False, "no shown planet slot")
        return
    slot = bodies[-1]
    target, live = slot["bodyName"], slot.get("live")
    kerbal = (tp("roster").get("crew") or [{}])[0].get("name")
    rec = {"slot": target, "liveBody": live, "kerbal": kerbal}
    rec["progressBefore"] = tp("progress", {"body": target})
    for part in ("flyby", "orbit"):
        tp("progress", {"body": target, "action": "complete", "part": part})
    rec["crewLog"] = tp("crew-log", {"kerbal": kerbal, "type": "Orbit", "target": target})
    ksp.save("persistent")
    rec["shown"] = {"progress": tp("progress", {"body": target}), "crew": crew_status([kerbal])}

    def reload():
        scene("MAINMENU", save=True); time.sleep(3)
        ksp.load_save(CAREER, scene="TRACKSTATION"); time.sleep(6)
        guard(CAREER)

    def slot_now():
        return next((s for s in status().get("slots", []) if s.get("bodyName") == target), {})

    for _ in range(8):  # a system in which that slot is hidden
        pg("/materialize", {"want": "AnyPlanet"}); time.sleep(8)
        if slot_now().get("parked"):
            break
    rec["hiddenNow"] = slot_now().get("parked")
    ksp.save("persistent"); reload()
    rec["hidden"] = {"system": current(), "parked": slot_now().get("parked"), "progress": tp("progress", {"body": target}),
                     "crew": crew_status([kerbal]), "roster": [c for c in tp("roster").get("crew", []) if c["name"] == kerbal]}
    for _ in range(8):  # a system in which that slot shows another body
        pg("/materialize", {"want": "Moons"}); time.sleep(8)
        s = slot_now()
        if not s.get("parked") and s.get("live") != live:
            break
    ksp.save("persistent"); reload()
    s = slot_now()
    rec["other"] = {"system": current(), "live": s.get("live"), "displayName": s.get("displayName"), "progress": tp("progress", {"body": target}),
                    "crew": crew_status([kerbal]), "roster": [c for c in tp("roster").get("crew", []) if c["name"] == kerbal]}
    log("p06", rec)
    record("p06", "progress for %s and %s's XP while hidden and when the slot shows another body are in p06 (decides O12, O13)" % (target, kerbal))


# ------------------------------------------------------------------ P0.7

def p07():
    """Arrival geometry: the vessel on its arrival hyperbola 2e11 and 5e11 m from Kerbol and from PGSlot00. Patched-conic
    patches (at most 150), encounters, the warp rates allowed there, map view shots."""
    ensure_save(); materialize(L)
    pid = fresh("p07")
    for to in ("kerbol", "proxy"):
        for r in (2e11, 5e11):
            name = "%s-%g" % (to, r)
            kerbin_orbit()
            mark = ksp.mark("p4-p07-" + name)
            t = tp("teleport", {"to": to, "rEntry": r, "watchS": 10})
            time.sleep(6)
            a = state().get("active") or {}
            patches = a.get("patches") or []
            errs = errors_since(mark)
            log("p07." + name, {"ok": t.get("ok"), "reason": t.get("reason"), "arrival": t.get("arrival"), "patches": patches,
                                "maxTotalPatches": a.get("maxTotalPatches"), "patchLimit": a.get("patchLimit"),
                                "warpRates": a.get("warpRates"), "maxWarpIndex": a.get("maxWarpIndex"), "exit": a.get("exit"), "errors": errs})
            verdict("p07.%s.placed" % name, t.get("ok") and (t.get("check") or {}).get("pass"), t.get("reason") or (t.get("check") or {}).get("maxPosRel"))
            verdict("p07.%s.patches" % name, 0 < len(patches) <= 150, "%d patches, encounters %s" % (len(patches), sorted({p.get("encounter") for p in patches if p.get("encounter")})))
            verdict("p07.%s.noExceptions" % name, not exceptions(errs), exceptions(errs)[:3])
            pg("/map", {"on": "true"}); time.sleep(3)
            shot("p07-%s-map" % name)
            pg("/map-camera", {"body": "Sun" if to == "kerbol" else "PGSlot00", "distanceRadii": 4000, "pitchDeg": 60}); time.sleep(3)
            shot("p07-%s-map-star" % name)
            pg("/map", {"on": "false"})
    to_ts(save=True)


# ------------------------------------------------------------------ P0.8

def applied_ms(text):
    a = re.findall(r"applied to (\d+) slots in (\d+) ms", text)
    return [(int(n), int(ms)) for n, ms in a]

def p08():
    """Cost for 31-slot systems: Tracking Station load, the apply, a flight load, the M1 swap A→B→A, and in-flight trips
    (scene and reload). Budgets: transaction main thread ≤ 1 s, whole trip ≤ 6 s."""
    ensure_save()
    to_sc()
    rec = {}
    t0 = time.time(); scene("TRACKSTATION"); rec["trackingStationLoadS"] = round(time.time() - t0, 2)
    mark = ksp.mark("p4-p08-apply")
    t0 = time.time(); m = pg("/materialize", {"star": BIG_A}); rec["materializeCallS"] = round(time.time() - t0, 2)
    time.sleep(8)
    rec["applied"] = applied_ms(ksp.log_since(mark))
    pid = launch()
    pg("/orbit-planet-slot", {"slot": 1}); time.sleep(6)
    tp("rename", {"name": "P4T-p08"})
    scene("TRACKSTATION", save=True); time.sleep(4)
    t0 = time.time(); ksp.fly_vessel(pid); rec["flightLoadS"] = round(time.time() - t0, 2)
    time.sleep(5)
    mark = ksp.mark("p4-p08-swap")
    sw = pg("/swap", {"mode": "SwapABA"})
    for _ in range(90):
        time.sleep(2)
        try:
            s = (status().get("swap") or {})
        except Exception:
            continue
        if s.get("step") in ("Done", "Failed"):
            break
    text = ksp.log_since(mark)
    fin = re.findall(r"Swap SwapABA finished in (\d+) ms total", text)
    rec["m1Swap"] = {"start": sw, "step": (status().get("swap") or {}).get("step"), "totalMs": int(fin[-1]) if fin else None, "applied": applied_ms(text)}
    time.sleep(5)
    # In-flight trips: home → B (scene), then B → A (reload, with the hop).
    kerbin_orbit()
    mark = ksp.mark("p4-p08-trip")
    t0 = time.time(); r1 = until_ready("trip", {"star": BIG_B, "mode": "scene"}); wall1 = time.time() - t0
    w1 = wait_watch()
    rec["tripScene"] = {"ok": r1.get("ok"), "ms": r1.get("ms"), "wallS": round(wall1, 2), "unpackMs": w1.get("unpackMs"), "applied": applied_ms(ksp.log_since(mark))}
    prev = last_arrival()
    t0 = time.time(); r2 = until_ready("trip", {"star": BIG_A, "mode": "reload"}); arr = wait_arrival(prev); wall2 = time.time() - t0
    w2 = wait_watch()
    rec["tripReload"] = {"ok": r2.get("ok"), "ms": r2.get("ms"), "arrival": arr, "wallS": round(wall2, 2), "engageToControlMs": w2.get("unpackMs")}
    log("p08", rec)
    apply_ms = [ms for _, ms in rec["tripScene"]["applied"]]
    verdict("p08.applyUnder1s", apply_ms and max(apply_ms) <= 1000, apply_ms)
    verdict("p08.tripSceneUnder6s", r1.get("ok") and (r1.get("ms") or {}).get("total", 1e9) + (w1.get("unpackMs") or 0) <= 6000,
            "total %s ms + unpack %s ms" % ((r1.get("ms") or {}).get("total"), w1.get("unpackMs")))
    verdict("p08.tripReloadUnder6s", r2.get("ok") and nz(w2.get("unpackMs"), 1e9) <= 6000, "engage to control %s ms" % w2.get("unpackMs"))
    record("p08", "M1 swap %s ms; TS load %s s; flight load %s s" % (rec["m1Swap"]["totalMs"], rec["trackingStationLoadS"], rec["flightLoadS"]))
    discard()


# ------------------------------------------------------------------ P0.9

def p09(career=False):
    """In-flight re-skin while the vessel is at home (decides C and A2): one frame, split per slot, back to L each time;
    F5 and a main-menu reload; 40 re-skins L ↔ G for memory (the second 20 judged)."""
    name, tag = (CAREER, "p09c") if career else (SAVE, "p09")
    ensure_save(name)
    if career:
        to_ts()
        if not current():
            pg("/materialize", {"want": "Moons"}); time.sleep(10)
        home_sys = current()
    else:
        ensure_L_vessels()
        home_sys = L
    materialize(home_sys)
    gal = galaxy()
    other = G if not career else None
    if career:
        for _ in range(4):  # any other system with planets for the career run
            pg("/materialize", {"want": "AnyPlanet"}); time.sleep(8)
            if current() != home_sys:
                other = current()
                break
        materialize(home_sys)
        gal = galaxy()
    in_home = [v for v in state().get("vessels", []) if v.get("star") == "PGSlot00"]
    parked_other = [p for p in gal.get("parked") or [] if p.get("system") == other]
    try:
        trav = fresh(tag)
    except Exception as e:
        verdict(tag + ".launch", False, "could not launch a test vessel: %s (a career copy needs a vessel in Kerbin orbit)" % e)
        return
    world0 = tp("world")
    mark = ksp.mark("p4-" + tag)
    runs = {}
    for label, star, extra in (("oneFrame", other, {}), ("backA", home_sys, {}), ("split", other, {"split": "true"}), ("backB", home_sys, {})):
        m2 = ksp.mark("p4-%s-%s" % (tag, label))
        r = until_ready("reskin-inflight", {"star": star, **extra})
        if r.get("running"):
            r = wait_run("reskin")
        ft = pg("/p5/frametime")
        st = state()
        errs = errors_since(m2)
        runs[label] = {"result": r, "frametime": ft, "slots": st.get("slots"), "traveller": vessel_row(st, trav), "errors": errs}
        log("%s.%s" % (tag, label), runs[label])
        ta = r.get("travellerAfterReskin") or {}
        verdict("%s.%s.ok" % (tag, label), r.get("ok"), r.get("reason") or r.get("failed") or "")
        verdict("%s.%s.noExceptions" % (tag, label), not exceptions(errs), exceptions(errs)[:3])
        verdict("%s.%s.travellerOrbit" % (tag, label), nz(ta.get("smaRel"), 1) < 1e-9 and nz(ta.get("ecc"), 1) < 1e-9 and ta.get("sameBody"), json.dumps(ta))
        apply = (r.get("ms") or {}).get("apply")
        if apply is not None:
            verdict("%s.%s.applyUnder1s" % (tag, label), apply <= 1000, "%s ms" % apply)
        if label == "oneFrame":
            verdict(tag + ".parkedAll", r.get("parked") == len(in_home) == r.get("expectedToPark"), "parked %s, L had %d, expected %s" % (r.get("parked"), len(in_home), r.get("expectedToPark")))
            verdict(tag + ".restoredAll", r.get("restored") == len(parked_other), "restored %s, parked in G %d" % (r.get("restored"), len(parked_other)))
    if career:
        world1 = tp("world")
        changed = [c for c0, c in zip(world0.get("contracts", []), world1.get("contracts", [])) if c0.get("state") != c.get("state")]
        verdict(tag + ".contractsUnchanged", not changed, changed[:3])
        crew = [c for c in tp("roster").get("crew", []) if c.get("status") not in ("Available", "Assigned")]
        verdict(tag + ".crewNotLost", not crew, [c["name"] + " " + c["status"] for c in crew])
    # F5, then a main-menu reload: the loaded system and its vessels come back.
    log(tag + ".f5", tp("quicksave", {"name": "p4-%s-f5" % tag}))
    scene("MAINMENU", save=True); time.sleep(3)
    ksp.load_save(name, scene="TRACKSTATION"); time.sleep(6)
    guard(name)
    after = [v for v in state().get("vessels", []) if v.get("star") == "PGSlot00"]
    log(tag + ".reload", {"current": current(), "vesselsInLoaded": len(after), "before": len(in_home)})
    verdict(tag + ".reload", current() == home_sys and len(after) == len(in_home), "current %s, %d vessels (had %d)" % (current(), len(after), len(in_home)))
    if career:
        return
    # 40 re-skins for memory, measured after a full GC at 0, 20 and 40: the first 20 may fill caches (P5 saw Mono rise
    # over its first 30 systems, then stay flat), so the verdict reads the second 20, for both Mono and Unity.
    ksp.fly_vessel(trav); time.sleep(6)
    until_ready("reskin-inflight", {"star": other}); until_ready("reskin-inflight", {"star": home_sys})
    marks = [mem()]
    for i in range(40):
        r = until_ready("reskin-inflight", {"star": other if i % 2 == 0 else home_sys})
        if not r.get("ok"):
            verdict(tag + ".memoryLoop", False, "run %d: %s" % (i, r.get("reason") or r.get("failed")))
            break
        time.sleep(1)
        if i in (19, 39):
            time.sleep(2)
            marks.append(mem())
    per = lambda a, b, k: (b[k] - a[k]) / 2**20 / 20
    halves = [{"unityMbPerTrip": per(a, b, "unityAllocated"), "monoMbPerTrip": per(a, b, "monoUsed")} for a, b in zip(marks, marks[1:])]
    log(tag + ".memory", {"marks": marks, "halves": halves})
    last = halves[-1] if halves else {"unityMbPerTrip": float("nan"), "monoMbPerTrip": float("nan")}
    verdict(tag + ".memory", len(halves) == 2 and last["unityMbPerTrip"] <= 0.1 and last["monoMbPerTrip"] <= 0.5,
            "; ".join("trips %d-%d: Unity %.3f MB, Mono %.3f MB per trip" % (20 * n + 1, 20 * n + 20, h["unityMbPerTrip"], h["monoMbPerTrip"])
                      for n, h in enumerate(halves)))
    log(tag + ".errors", errors_since(mark))
    to_ts(save=True)


# ------------------------------------------------------------------ P0.10

def p010():
    """Terrain after an in-flight re-skin (decides the ResetAndWait step): land on a solid planet of G right after, with
    ResetAndWait on (pass: sphere alive with quads, no PQS restart, lander within 0.1 m over 50 s) and off (record)."""
    ensure_save(); materialize(L)
    trav = fresh("p010")
    for reset in ("true", "false"):
        kerbin_orbit()
        mark = ksp.mark("p4-p010-" + reset)
        r = until_ready("reskin-inflight", {"star": G, "pqsReset": reset})
        slots = solid_slots()
        if not r.get("ok") or not slots:
            verdict("p010.%s.setup" % reset, False, r.get("reason") or "no solid slot in G")
            continue
        slot = slots[0]
        pg("/orbit-planet-slot", {"slot": slot["slot"]}); time.sleep(8)
        pg("/land-on-planet-slot", {"slot": slot["slot"], "lat": 7, "lon": 23, "height": 10})
        ksp.group("brakes", True)
        v = calm_landed(90)
        samples = []
        for _ in range(25):
            g = pg("/ground-check")
            samples.append({k: g.get(k) for k in ("situation", "packed", "groundRay", "altitude", "terrainAlt")})
            time.sleep(2)
        st = state()
        srow = next((s for s in st.get("slots", []) if s.get("slot") == slot["slot"]), {})
        rays = [s["groundRay"] for s in samples if s.get("groundRay") is not None and s.get("packed") is False]
        text = ksp.log_since(mark)
        restarted = "Restarted" in text and "PQS" in text
        errs = errors_since(mark)
        rec = {"reskin": r.get("ms"), "slot": slot["internalName"], "pqs": srow.get("pqs"), "landed": (v or {}).get("situation"),
               "parts": (st.get("active") or {}).get("parts"), "groundRaySpread": (max(rays) - min(rays)) if rays else None,
               "samples": samples[-5:], "pqsRestarted": restarted, "errors": errs}
        log("p010." + ("resetOn" if reset == "true" else "resetOff"), rec)
        pqs = srow.get("pqs") or {}
        if reset == "true":
            verdict("p010.alive", pqs.get("alive") and pqs.get("quads"), json.dumps(pqs))
            verdict("p010.noRestart", not restarted, "")
            verdict("p010.groundSteady", rec["groundRaySpread"] is not None and rec["groundRaySpread"] <= 0.1 and rec["landed"] == "LANDED",
                    "spread %s m, %s" % (rec["groundRaySpread"], rec["landed"]))
            verdict("p010.noExceptions", not exceptions(errs), exceptions(errs)[:3])
        else:
            record("p010.resetOff", "alive %s quads %s landed %s spread %s (if no terrain, research 25 §1.2 item 4 holds)" % (
                pqs.get("alive"), pqs.get("quads"), rec["landed"], rec["groundRaySpread"]))
        shot("p010-reset-" + reset)
        kerbin_orbit()
        until_ready("reskin-inflight", {"star": L})
    to_ts(save=True)


# ------------------------------------------------------------------ P0.11

def origin_detail(t, ot):
    """The origin distances of one teleport: same frame (transform and double orbit state), from the second physics tick on,
    at the unpack, and the origin shifts the host saw."""
    same, after = t.get("sameFrame") or {}, t.get("after") or {}
    unpack = ot.get("atUnpack") or {}
    shifts = ["%.4g m @tick %s" % (s.get("offsetM"), s.get("ticks")) for s in ot.get("shifts") or []]
    return ("same frame %s m (orbit state %s m), after AfterSwap %s m; from tick 2 max %s m (orbit state %s m); at unpack %s m "
            "(tick %s); shifts %s" % (same.get("worldDistance"), same.get("orbitOriginDistanceM"), after.get("worldDistance"),
                                      ot.get("maxOriginDistanceFromTick2M"), ot.get("maxOrbitOriginDistanceFromTick2M"),
                                      unpack.get("originDistanceM"), unpack.get("ticks"), shifts[:6]))

def origin_ok(ot):
    """The vessel within 20 m of the origin from the second physics tick after the teleport to the unpack."""
    unpack = ot.get("atUnpack") or {}
    return nz(ot.get("maxOriginDistanceFromTick2M"), 1e9) <= 20 and nz(unpack.get("originDistanceM"), 1e9) <= 20

def p011():
    """The interstellar teleport in flight (decides A1): SetShipOrbit onto the arrival hyperbola about PGSlot00, then
    FrameSafety.AfterSwap; then the reverse leg to Kerbol. Each case starts from a checked circular Kerbin orbit.
    Origin: the first runs read the transform in the frame of SetShipOrbit (34-290 km: the float rounding of a ~1e13 m
    position, while the double orbit state is at the origin). The verdict now uses the host's origin track (from the second
    physics tick to the unpack); the same-frame values are recorded. Then three recentre calls tried right after the
    teleport (driver, setOffset, precise: TravelProbe.Recentre), to tell step 2 which one works."""
    ensure_save(); materialize(L)
    trav = fresh("p011")
    variants = [("r5e11-v5k", {"rEntry": 5e11, "vInf": 5000}), ("r2e11-v2k", {"rEntry": 2e11, "vInf": 2000}),
                ("e1.01", {"ecc": 1.01}), ("e1.3", {"ecc": 1.3}), ("e3", {"ecc": 3}), ("e20", {"ecc": 20})]
    for i, (name, extra) in enumerate(variants):
        start = kerbin_orbit()
        mark = ksp.mark("p4-p011-" + name)
        watch = 60 if i == 0 else 20
        t = tp("teleport", {"to": "proxy", "watchS": watch, **extra})
        same, after, chk = t.get("sameFrame") or {}, t.get("after") or {}, t.get("check") or {}
        parts0 = t.get("partsBefore")
        w = wait_watch(watch + 15)
        ot = tp("last").get("originTrack") or {}
        st = state()
        errs = errors_since(mark)
        log("p011." + name, {"start": {k: start.get(k) for k in ("problems", "orbit")}, "teleport": t, "watch": w, "originTrack": ot,
                             "active": st.get("active"), "errors": errs})
        soi = [e.get("text") for e in same.get("events", []) if e.get("kind") == "soi"]
        verdict("p011.%s.start" % name, not start.get("problems"), "; ".join(start.get("problems") or []) or "circular Kerbin orbit")
        verdict("p011.%s.orbit" % name, t.get("ok") and chk.get("pass"), t.get("reason") or "posRel %s velRel %s" % (chk.get("maxPosRel"), chk.get("maxVelRel")))
        verdict("p011.%s.oneSoiEvent" % name, same.get("soiEvents") == 1 and soi and soi[0].endswith("Kerbin -> PGSlot00"), soi)
        verdict("p011.%s.starSameFrame" % name, same.get("sunLightTarget") == "PGSlot00" and same.get("vesselStar") == "PGSlot00",
                "%s / %s" % (same.get("sunLightTarget"), same.get("vesselStar")))
        verdict("p011.%s.origin" % name, origin_ok(ot), origin_detail(t, ot))
        verdict("p011.%s.frameVel" % name, after.get("frameVel") in (0, 0.0), after.get("frameVel"))
        verdict("p011.%s.unpack" % name, (w.get("unpackMs") or 0) >= 2000 and (w.get("unpackTicks") or 0) >= 120,
                "%s ms, %s ticks" % (w.get("unpackMs"), w.get("unpackTicks")))
        verdict("p011.%s.parts" % name, parts0 is not None and w.get("minParts") == parts0,
                "%s of %s, max %s g" % (w.get("minParts"), parts0, w.get("maxGeeAfterUnpack")))
        verdict("p011.%s.noExceptions" % name, not exceptions(errs), exceptions(errs)[:3])
        if i == 0:
            pg("/map", {"on": "true"}); time.sleep(3); shot("p011-%s-map" % name)
            pg("/map-camera", {"body": "PGSlot00", "distanceRadii": 4000, "pitchDeg": 60}); time.sleep(3); shot("p011-%s-map-star" % name)
            pg("/map", {"on": "false"})
            # The reverse leg.
            mark = ksp.mark("p4-p011-reverse")
            back = tp("teleport", {"to": "kerbol", "watchS": 20})
            bs = back.get("sameFrame") or {}
            wb = wait_watch(35)
            otb = tp("last").get("originTrack") or {}
            errs = errors_since(mark)
            log("p011.reverse", {"teleport": back, "watch": wb, "originTrack": otb, "errors": errs})
            soi = [e.get("text") for e in bs.get("events", []) if e.get("kind") == "soi"]
            verdict("p011.reverse.orbit", back.get("ok") and (back.get("check") or {}).get("pass"), back.get("reason") or (back.get("check") or {}).get("maxPosRel"))
            verdict("p011.reverse.oneSoiEvent", bs.get("soiEvents") == 1 and soi and soi[0].endswith("PGSlot00 -> Sun"), soi)
            verdict("p011.reverse.starSameFrame", bs.get("sunLightTarget") == "Sun", bs.get("sunLightTarget"))
            verdict("p011.reverse.origin", origin_ok(otb), origin_detail(back, otb))
            verdict("p011.reverse.noExceptions", not exceptions(errs), exceptions(errs)[:3])
    # Recentre calls right after the teleport, in the same frame (step 2 picks the one that works).
    for mode in ("driver", "setOffset", "precise"):
        kerbin_orbit()
        mark = ksp.mark("p4-p011-recentre-" + mode)
        t = tp("teleport", {"to": "proxy", "ecc": 1.3, "watchS": 20, "recentre": mode})
        w = wait_watch(35)
        ot = tp("last").get("originTrack") or {}
        rc = t.get("recentre") or {}
        b, a = rc.get("before") or {}, rc.get("after") or {}
        errs = errors_since(mark)
        log("p011.recentre." + mode, {"ok": t.get("ok"), "reason": t.get("reason"), "recentre": rc, "sameFrame": t.get("sameFrame"),
                                      "after": t.get("after"), "originTrack": ot, "watch": w, "errors": errs})
        now_ok = nz(a.get("originDistanceM"), 1e9) <= 20 and nz(a.get("orbitOriginDistanceM"), 1e9) <= 20
        verdict("p011.recentre.%s" % mode, t.get("ok") and now_ok and origin_ok(ot),
                "%s: transform %s -> %s m, orbit state %s -> %s m in the same frame; %s origin shift(s), last %s m; Krakensbane %s m/s; "
                "terrain shader offset %s m; then %s" % (
                    mode, b.get("originDistanceM"), a.get("originDistanceM"), b.get("orbitOriginDistanceM"), a.get("orbitOriginDistanceM"),
                    rc.get("originShifts"), rc.get("lastShiftM"), rc.get("frameVel"), rc.get("terrainShaderOffset"), origin_detail(t, ot)))
        verdict("p011.recentre.%s.noExceptions" % mode, not exceptions(errs), exceptions(errs)[:3])
    record("p011", "recentre: the call whose p011.recentre.<mode> passes is the one step 2 needs (driver = orbitDriver.updateFromParameters)")
    to_ts(save=True)


# ------------------------------------------------------------------ P0.12

def skip_row(v):
    """One /skip-check row, short."""
    out = {k: v.get(k) for k in ("name", "class", "orbitKind", "bodyBefore", "bodyNow", "situationBefore", "situation", "posErrM", "budgetM",
                                 "posErrS", "utUlps", "dSmaRel", "dEcc", "loadedAtSkip", "pass") if v.get(k) is not None}
    if v.get("reasons"):
        out["reasons"] = v["reasons"]
    return out

def skip_failures(c):
    """The failing vessels of a /skip-check, one line each, or a summary when none fails."""
    failed = c.get("failed") or []
    if failed:
        return "; ".join("%s: %s (%s)" % (f.get("name"), f.get("class"), ", ".join(f.get("reasons") or [])) for f in failed[:8])
    wd = c.get("worstDrift") or {}
    return "none failed; classes %s; worst drift %s: %s m of a %s m budget (%s s along the orbit)" % (
        json.dumps(c.get("classes"), sort_keys=True), wd.get("name"), wd.get("posErrM"), wd.get("budgetM"), wd.get("posErrS"))

def p012(raw=False):
    """The time skip in flight (decides B): the traveller and a kerbal on EVA beside it, packed, then 1 day, 100 years,
    1e10 s. Every vessel gets a class from /skip-check: drift within a budget relative to its orbit size and to UT
    (max(1 m, 1e-9 SMA) + speed x max(1e-6 s, 1e-10 x UT)), or a named error (gone, SOI change other than an escape,
    situation change, SMA/ECC change, position beyond the budget); vessels whose periapsis was already in the air or below
    the surface are recorded, not counted. p012raw: the same without packing, to document the refusal. The skip is
    discarded at the end (the save on disk is reloaded). The crew comes from the stock roster (hired when none is free)."""
    tag = "p012raw" if raw else "p012"
    ensure_save(); materialize(L)
    crew, hired = ensure_crew(1)
    if not crew:
        verdict(tag + ".crew", False, "no Available crew, and hiring gave none")
        return
    if hired:
        log(tag + ".hired", hired)
    pid = fresh(tag, "Kerbal X", "VAB", crew=crew)
    ksp.save("persistent")  # the skip below is discarded by reloading this
    ksp.eva("out", crew[0]); time.sleep(6)
    st = state()
    loaded = [v.get("name") for v in st.get("vessels", []) if v.get("loaded")]
    mark = ksp.mark("p4-" + tag)
    steps = [("1day", DAY_S)] if raw else [("1day", DAY_S), ("100y", 100 * YEAR_S), ("1e10", 1e10)]
    for label, dt in steps:
        if not raw:
            tp("pack", {"hold": 1500})
        r = tp("skip", {"dt": dt, "force": "true" if raw else "false"})
        time.sleep(2)
        c = tp("skip-check")
        rows = c.get("vessels") or []
        lrows = [v for v in rows if v.get("loadedAtSkip")]
        log("%s.%s" % (tag, label), {"skip": r, "loadedAtStart": loaded, "loaded": [skip_row(v) for v in lrows], "failed": c.get("failed"),
                                     "classes": c.get("classes"), "worstDrift": c.get("worstDrift"), "budget": c.get("budget"),
                                     "packedPass": c.get("packedPass"), "loadedPass": c.get("loadedPass"),
                                     "vessels": [skip_row(v) for v in rows], "worldBefore": c.get("worldBefore"), "worldNow": c.get("worldNow")})
        detail = json.dumps([{k: v.get(k) for k in ("name", "class", "posErrM", "budgetM", "posErrS", "reasons")} for v in lrows])
        if raw:
            record("%s.%s" % (tag, label), "unpacked vessels: %s" % detail)
        else:
            verdict("%s.%s.loadedVessels" % (tag, label), r.get("ok") and lrows and c.get("loadedPass"), r.get("reason") or detail)
            verdict("%s.%s.allVessels" % (tag, label), r.get("ok") and c.get("packedPass"), r.get("reason") or skip_failures(c))
    if not raw:
        tp("pack", {"hold": 1})
        time.sleep(10)
        st = state()
        unpacked = [(v.get("name"), v.get("packed")) for v in st.get("vessels", []) if v.get("loaded")]
        errs = errors_since(mark)
        log(tag + ".unpack", {"loadedBefore": loaded, "after": unpacked, "active": st.get("active"), "errors": errs})
        verdict(tag + ".cleanUnpack", unpacked and all(p is False for _, p in unpacked) and len(unpacked) == len(loaded),
                "%s (loaded before the skips: %s)" % (unpacked, loaded))
        verdict(tag + ".noExceptions", not exceptions(errs), exceptions(errs)[:3])
    discard()


# ------------------------------------------------------------------ P0.13

def reload_problems(a):
    """What keeps the active vessel from a soft reload (as the reload route's preflight): in orbit or escaping, above the
    air with its periapsis clear of it, above the rotating-frame altitude, clear to save."""
    f = a.get("frame") or {}
    probs = []
    if a.get("situation") not in ("ORBITING", "ESCAPING"):
        probs.append("situation %s" % a.get("situation"))
    if f.get("inAtmosphere") or f.get("periapsisClearOfAir") is False:
        probs.append("in or into the air (PeA %s m)" % f.get("peA"))
    if f.get("aboveRotatingFrame") is False:
        probs.append("below the rotating-frame altitude (%s m)" % f.get("rotatingFrameAltitude"))
    if f.get("clearToSave") not in (None, "CLEAR"):
        probs.append("not clear to save (%s)" % f.get("clearToSave"))
    if not a:
        probs.append("no active vessel in /state")
    return probs

def p013():
    """The soft reload (decides C): the traveller's proto edited and the flight reloaded on it, one day later, on the
    arrival hyperbola; rot written for the new body, then rot reset. Baseline: stock's switch to an unloaded vessel.
    Both vessels start on checked circular Kerbin orbits (150 km: above the air and the rotating frame), half an orbit
    apart; before each reload the traveller is checked again (and put back in Kerbin orbit if it is not ready)."""
    ensure_save(); materialize(L)
    other = fresh("p013-other", mna=180)
    to_ts(save=True)
    trav = fresh("p013")
    prev = last_arrival()
    mark = ksp.mark("p4-p013-switch")
    s = tp("switch", {"pid": other})
    sw = wait_arrival(prev) if s.get("ok") else None
    ws = wait_watch() if sw else {}
    errs = errors_since(mark)
    log("p013.switch", {"call": s, "arrival": sw, "watch": ws, "errors": errs})
    verdict("p013.switch.ran", s.get("ok") and sw is not None and sw.get("pidMatches") and ws.get("unpackMs") is not None,
            s.get("reason") or "load %s ms, control after %s ms (target %s)" % ((sw or {}).get("loadMs"), ws.get("unpackMs"), s.get("target")))
    record("p013.switch", "stock switch: load %s ms, control after %s ms" % ((sw or {}).get("loadMs"), ws.get("unpackMs")))
    to_ts(save=True)
    ksp.fly_vessel(trav); time.sleep(6)
    for rot, to in (("write", "proxy"), ("reset", "kerbol")):
        a = wait_unpacked(20)
        probs = reload_problems(a)
        fixed = None
        if probs:
            fixed = kerbin_orbit()
            a = active()
            probs = reload_problems(a)
        prev = last_arrival()
        mark = ksp.mark("p4-p013-" + rot)
        r = tp("reload", {"to": to, "dt": DAY_S, "rot": rot})
        arr = (wait_arrival(prev) or {}) if r.get("ok") else {}
        w = wait_watch() if arr else {}
        time.sleep(2)
        chk = arr.get("check") or {}
        errs = errors_since(mark)
        log("p013.%s" % rot, {"before": {"situation": a.get("situation"), "frame": a.get("frame"), "orbit": a.get("orbit"), "problems": probs,
                                         "putBackInOrbit": fixed and {k: fixed.get(k) for k in ("problems", "orbit")}},
                              "reload": r, "arrival": arr, "watch": w, "state": state().get("active"), "errors": errs})
        verdict("p013.%s.ready" % rot, r.get("ok") and not probs, r.get("reason") or "; ".join(probs) or
                "%s, PeA %s m, clear to save" % (a.get("situation"), (a.get("frame") or {}).get("peA")))
        verdict("p013.%s.sameVessel" % rot, arr.get("pidMatches") and arr.get("persistentIdMatches"), "%s %s" % (arr.get("pidMatches"), arr.get("persistentIdMatches")))
        verdict("p013.%s.orbit" % rot, chk.get("pass"), "posRel %s velRel %s" % (chk.get("maxPosRel"), chk.get("maxVelRel")))
        diff = arr.get("utMinusPlan")
        verdict("p013.%s.clock" % rot, diff is not None and 0 <= diff < 1.0, "UT - plan = %s s at GUI ready" % diff)
        if rot == "write":
            verdict("p013.write.attitude", (arr.get("attitudeErrDeg") is not None and arr["attitudeErrDeg"] <= 1) and (arr.get("rotErrDeg") or 0) <= 1,
                    "world %s deg, rot %s deg" % (arr.get("attitudeErrDeg"), arr.get("rotErrDeg")))
        verdict("p013.%s.engageToControl" % rot, nz(w.get("unpackMs"), 1e9) <= 4500, "%s ms (stock switch %s ms)" % (w.get("unpackMs"), ws.get("unpackMs")))
        verdict("p013.%s.noExceptions" % rot, not exceptions(errs), exceptions(errs)[:3])
        shot("p013-" + rot)
    to_ts(save=True)


# ------------------------------------------------------------------ P0.14

def p014():
    """L → G with two hops (research 25 §3.1 A2): from a 2-radius orbit of an L planet, hop to a Kerbol holding orbit at
    5e11 m, re-skin, insert into G. Then with a kerbal on EVA beside the traveller: the gate must refuse and name it."""
    ensure_save()
    ensure_L_vessels()
    materialize(L)
    crew, _ = ensure_crew(1)
    pid = launch("Kerbal X", "VAB", crew=crew)
    pg("/orbit-planet-slot", {"slot": 1}); time.sleep(6)
    tp("rename", {"name": "P4T-p014"})
    in_L = [v["pid"] for v in state().get("vessels", []) if v.get("star") == "PGSlot00" and v["pid"] != pid and v.get("type") != "SpaceObject"]
    mark = ksp.mark("p4-p014")
    r = until_ready("trip", {"star": G, "mode": "scene"})
    w = wait_watch()
    errs = errors_since(mark)
    gal = galaxy()
    parked = {p["pid"] for p in gal.get("parked") or [] if p.get("system") == L}
    st = state()
    tele = r.get("teleport") or {}
    log("p014.trip", {"result": r, "watch": w, "parkedFromL": len(parked), "inL": len(in_L), "active": st.get("active"), "errors": errs})
    hop = [e.get("text") for e in (r.get("hop") or {}).get("events", []) if e.get("kind") == "soi"]
    ins = [e.get("text") for e in (tele.get("sameFrame") or {}).get("events", []) if e.get("kind") == "soi"]
    verdict("p014.ok", r.get("ok"), r.get("reason") or r.get("failed") or "")
    verdict("p014.hopSoi", len(hop) == 1 and hop[0].endswith("-> Sun"), hop)
    verdict("p014.insertSoi", len(ins) == 1 and ins[0].endswith("Sun -> PGSlot00"), ins)
    verdict("p014.LParked", set(in_L) <= parked and pid not in parked, "%d of %d parked; traveller parked: %s" % (len(set(in_L) & parked), len(in_L), pid in parked))
    verdict("p014.orbit", (tele.get("check") or {}).get("pass"), (tele.get("check") or {}).get("maxPosRel"))
    verdict("p014.noExceptions", not exceptions(errs), exceptions(errs)[:3])
    # Back to L, then the neighbour case.
    r2 = until_ready("trip", {"star": L, "mode": "scene"})
    log("p014.back", {"ok": r2.get("ok"), "reason": r2.get("reason"), "ms": r2.get("ms")})
    wait_watch()
    pg("/orbit-planet-slot", {"slot": 1}); time.sleep(8)
    ksp.eva("out", crew[0]); time.sleep(6)
    r3 = until_ready("trip", {"star": G, "mode": "scene"})
    gate = r3.get("gate") or {}
    log("p014.neighbour", {"result": r3})
    verdict("p014.gateRefuses", r3.get("ok") is False and gate.get("canTravel") is False and gate.get("nearbyVessels"),
            "%s; nearby %s" % (r3.get("reason"), gate.get("nearbyVessels")))
    ksp.eva("board"); time.sleep(4)
    to_ts(save=True)


# ------------------------------------------------------------------ P0.15

def p015():
    """Failure in flight: a trip home → G that fails at each step (after parking, half-way through a split apply, after
    the apply, after the restore, before the commit) and recovers by loading the pre-trip backup. Each time: L loaded,
    every vessel where it was, the traveller at its origin, crew unchanged, nothing duplicated. Then F9 before and after a
    successful trip."""
    ensure_save()
    ensure_L_vessels()
    materialize(L)
    trav = fresh("p015")
    for fail in ("park", "apply-half", "apply", "restore", "commit"):
        kerbin_orbit(); time.sleep(2)
        ksp.save("persistent")
        before = snapshot()
        prev = last_arrival()
        mark = ksp.mark("p4-p015-" + fail)
        body = {"star": G, "mode": "scene", "failAt": fail, "recover": "backup"}
        if fail == "apply-half":
            body["split"] = "true"
        r = until_ready("trip", body)
        arr = wait_arrival(prev) or {}
        time.sleep(4)
        if r.get("running"):
            r = tp("last").get("trip") or r  # the split apply failed and recovered after the call returned
        after = snapshot()
        diffs = same_world(before, after, trav)
        a = state().get("active") or {}
        errs = errors_since(mark)
        log("p015." + fail, {"trip": {k: r.get(k) for k in ("ok", "failed", "failedAt", "injected", "recovering", "ms", "phase")},
                             "arrival": arr, "diffs": diffs, "traveller": {k: a.get(k) for k in ("pid", "mainBody", "situation")}, "errors": errs})
        verdict("p015.%s.injected" % fail, r.get("injected") and r.get("recovering"), r.get("failed"))
        verdict("p015.%s.preTripState" % fail, not diffs and a.get("pid") == trav and a.get("mainBody") == "Kerbin", diffs or a.get("mainBody"))
        verdict("p015.%s.noExceptions" % fail, not exceptions(errs), exceptions(errs)[:3])
    # F9 to quicksaves made before and after a trip.
    kerbin_orbit(); ksp.save("persistent")
    tp("quicksave", {"name": "p4-p015-before"})
    before = snapshot()
    r = until_ready("trip", {"star": G, "mode": "scene"})
    wait_watch(30)
    tp("quicksave", {"name": "p4-p015-after"})
    after_trip = snapshot()
    for name, want in (("p4-p015-before", before), ("p4-p015-after", after_trip)):
        prev = last_arrival()
        mark = ksp.mark("p4-p015-f9-" + name)
        q = tp("f9", {"name": name})
        arr = wait_arrival(prev) or {}
        time.sleep(4)
        now = snapshot()
        diffs = same_world(want, now, None)
        errs = errors_since(mark)
        log("p015.f9." + name, {"f9": q, "arrival": arr, "diffs": diffs, "errors": errs})
        verdict("p015.f9.%s" % name, q.get("ok") and not diffs, diffs or q.get("reason"))
        verdict("p015.f9.%s.noExceptions" % name, not exceptions(errs), exceptions(errs)[:3])
    log("p015.trip", {k: r.get(k) for k in ("ok", "ms", "reason")})
    to_ts(save=True)


def p015quit():
    """KSP closed by the bridge in the middle of a split apply (slots applied one per two seconds), then relaunched: the
    save on disk must be the pre-trip one (L loaded, every vessel where it was, nothing duplicated)."""
    if not ALLOW_RESTART:
        raise SystemExit("p015quit closes and relaunches KSP: pass --allow-restart.")
    from kab import instances
    ensure_save()
    ensure_L_vessels()
    materialize(L)
    trav = fresh("p015quit")
    ksp.save("persistent")
    before = snapshot()
    r = until_ready("trip", {"star": G, "mode": "scene", "split": "true", "splitDelayFrames": 100, "recover": "none"})
    time.sleep(6)
    mid = tp("last").get("trip") or {}
    log("p015quit.mid", {"start": {k: r.get(k) for k in ("ok", "running", "phase")}, "perSlot": mid.get("perSlot")})
    gone = instances.terminate(ksp, save_first=False)
    time.sleep(5)
    up = instances.launch(ksp)
    ensure_save()
    after = snapshot()
    diffs = same_world(before, after, trav)
    log("p015quit", {"terminated": gone, "relaunched": up, "diffs": diffs, "current": after["current"]})
    verdict("p015quit.preTripState", up and not diffs, diffs)


# ------------------------------------------------------------------ P0.16

def p016():
    """CommNet after an in-flight re-skin (Almost-Stock): each shown slot's occluder radius against what CommNet would build
    from the new radius, without and with CommNetNetwork.Reset()."""
    ensure_save(); materialize(L)
    trav = fresh("p016")
    out = {}
    for reset in ("false", "true"):
        star = G if reset == "false" else L
        r = until_ready("reskin-inflight", {"star": star, "commnetReset": reset})
        slots = state().get("slots") or []
        occ = [{"slot": s.get("internalName"), **(s.get("occluder") or {})} for s in slots if s.get("occluder")]
        out[reset] = {"ok": r.get("ok"), "occluders": occ}
        bad = [o for o in occ if not o.get("matches")]
        if reset == "true":
            verdict("p016.occludersAfterReset", r.get("ok") and occ and not bad, bad[:4])
        else:
            record("p016.noReset", "%d of %d occluders keep the old radius" % (len(bad), len(occ)))
    log("p016", out)
    to_ts(save=True)


def p016looks():
    """On a Looks install (KAB_KSP_DIR pointing at Looks-Scatterer or Looks-EVE, with its own pgtravel save): an in-flight
    re-skin to a system with air and clouds, then a vessel at 3 radii from such a planet. Scatterer and EVE must show the new
    planet (screenshots; /clouds state); no exceptions."""
    ensure_save(); materialize(L)
    trav = fresh("p016looks")
    mark = ksp.mark("p4-p016looks")
    r = until_ready("reskin-inflight", {"star": AIR})
    air = [s for s in status().get("slots", []) if not s.get("parked") and s.get("atmosphere") and not s.get("isStar")]
    if not r.get("ok") or not air:
        verdict("p016looks.setup", False, r.get("reason") or "no slot with air")
        return
    s = air[0]
    pg("/orbit-planet-slot", {"slot": s["slot"], "altitude": 2 * s["radius"]}); time.sleep(10)
    clouds = pg("/clouds")
    for hdg, pitch, dist in ((0, -20, 30), (180, -5, 40)):
        pg("/flight-camera", {"headingDeg": hdg, "pitchDeg": pitch, "distance": dist}); time.sleep(4)
        shot("p016looks-%s-h%d" % (s["internalName"], hdg))
    errs = errors_since(mark)
    log("p016looks", {"reskin": r.get("ms"), "slot": s.get("displayName"), "clouds": clouds, "errors": errs})
    verdict("p016looks.noExceptions", not exceptions(errs), exceptions(errs)[:3])
    record("p016looks", "check the shots: the planet's own radius and colours, not the previous planet's")
    kerbin_orbit()
    until_ready("reskin-inflight", {"star": L})
    to_ts(save=True)


# ------------------------------------------------------------------ main

PROBE_FUNCS = {
    "setupL": setupL, "careersetup": careersetup, "clean": clean,
    "p01": p01, "p02": p02, "p02c": lambda: p02(career=True), "p03": p03, "p04": p04, "p05": p05, "p06": p06, "p07": p07,
    "p08": p08, "p09": p09, "p09c": lambda: p09(career=True), "p010": p010, "p011": p011, "p012": p012,
    "p012raw": lambda: p012(raw=True), "p013": p013, "p014": p014, "p015": p015, "p015quit": p015quit, "p016": p016,
    "p016looks": p016looks,
}

if __name__ == "__main__":
    if not PROBES or any(p not in PROBE_FUNCS for p in PROBES):
        print(__doc__)
        bad = [p for p in PROBES if p not in PROBE_FUNCS]
        if bad:
            print("Unknown probe(s):", ", ".join(bad))
        sys.exit(2)
    st = ksp.state()
    if st.get("save") in FORBIDDEN:
        raise SystemExit("Refusing to run: the loaded save is " + str(st.get("save")) + ". Load pgtravel (or go to the main menu) first.")
    for name in PROBES:
        print("=== " + name, flush=True)
        # A rerun replaces the probe's verdicts; the earlier ones move to staleVerdicts (their keys may have changed).
        old = {k: v for k, v in (R.get("verdicts") or {}).items() if k.startswith(name + ".")}
        for k in old:
            del R["verdicts"][k]
        if old:
            R.setdefault("staleVerdicts", {}).update(old)
        t0 = time.time()
        try:
            PROBE_FUNCS[name]()
        except SystemExit:
            raise
        except Exception as e:
            log(name + ".error", repr(e))
            verdict(name + ".ran", False, repr(e))
            try:
                tp("reset", {}, tries=3)
            except Exception:
                pass
        R.setdefault("timings", {})[name] = round(time.time() - t0, 1)
        save_results()
    fails = [k for k, v in (R.get("verdicts") or {}).items() if not v["pass"] and any(k.startswith(p + ".") for p in PROBES)]
    print("DONE; %d FAIL in this run%s" % (len(fails), (": " + ", ".join(fails[:20])) if fails else ""), flush=True)
