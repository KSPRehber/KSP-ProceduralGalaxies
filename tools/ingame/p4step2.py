"""P4 step 2 in game: the travel transaction (docs/p4-plan.md step 2), through the dev routes of
src/ProceduralGalaxies/Dev/TravelRoutes.cs (/travel, /travel/plan, /travel/start, /travel/fail) and the read and set-up
routes of Dev/TravelProbe.cs (/travel/probe/state, roster, teleport, rename, hire).

Save: pgtravel only (a copy of pgrings that the lead makes, as for p4step0.py). The script never loads pgtest or pgrings
and refuses to run while either is loaded.

Writes p4step2.json and screenshots (shots/) to PG_TEST_OUT (default tools/ingame/out/p4step2). Each check prints PASS or
FAIL; RECORD lines are for a person to judge. Log errors are stored with their first stack frames.

Usage: python3 p4step2.py <case> [<case> ...] [--rounds N] [--switch-save]
  setup     L (G92678FBC1719A9CB/S420.0.-2/300) loaded with its three P4T-L vessels (an orbiting probe, a landed rover, a
            crewed landed lander), a home probe P4T2-home in a 300 km Kerbin orbit, and the crewed traveller P4T2-trav
  trips     the four trip kinds of one loaded system in a row, each checked: home -> L (Insert, in scene), L -> home
            (Insert, in scene), home -> G (ReskinInsert in scene: L's vessels parked), G -> L (ReskinInsert of the
            traveller's own system: the hop and the soft reload). --rounds N repeats the four (default 1). The checks per
            trip: same pid and persistentId; REF and PG_BODY (live and in the commit save); SMA, eccentricity and periapsis
            equal to the plan to 1e-9 relative; the skip equal to the jump duration; parked and restored counts; home vessels
            untouched; the TRAVELLER record; revert blocked; no exceptions; no PQS restarts
  fails     one injected failure per step, each recovering from the pre-trip backup: backup, pack, skip, insert, commit on
            home -> L; hop, park, apply, terrain, restore, insert, commit on L -> G. Each time: the traveller back where it
            was, L loaded, every vessel where it was, nothing duplicated, crew unchanged
            trips and fails pin trip loads to slot group 0 (POST /gmap/load-group), as mapload pins map loads: since double
            pool step 5 a re-skin trip goes into the other slot group (home -> G into the empty group 1, G -> L then an Insert),
            and these cases test one group: a re-skin that parks L, and the fallback that re-skins the traveller's own group
            (dpool.py trips tests the two groups)
  gate      the gate refusing: below Kerbin's rotating-frame altitude (85 km), and with a kerbal on EVA beside the vessel
  mapload   the galaxy map's load in flight (SystemLoader in flight): with the traveller at Kerbin, load G (L's vessels
            parked), then L again (restored). Since double pool step 4 a load at home goes into the empty slot group 1; this
            case pins loads to group 0 (POST /gmap/load-group) so it still tests parking and restoring in flight, and leaves
            group 1 empty for the trips (dpool.py load tests the group rule)
  clean     removes the P4T2- test vessels of the loaded system (Space Center)
Order: setup, trips, fails, gate, mapload.
"""
import json, os, re, sys, time
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out", "p4step2"))
os.makedirs(OUT + "/shots", exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg, status

SAVE = "pgtravel"
FORBIDDEN = ("pgtest", "pgrings")
SEED = "92678FBC1719A9CB"
S = lambda s: "G" + SEED + "/S" + s
L = S("420.0.-2/300")                                   # loaded system: 3 planets, 1 moon (p5step7c's A, p4step0's L)
G = S("420.0.0/2")                                      # another system with solid planets (p4step0's G)
TRAVELLER = "P4T2-trav"
HOME_PROBE = "P4T2-home"
KERBIN_ALT = 150_000                                    # above Kerbin's rotating-frame altitude (100 km)
HOME_ALT = 300_000
JUMP_S = 21_600                                         # TravelSettings.JumpDurationS (one KSP day); read back from /travel
REL = 1e-9
def _rounds():
    for i, a in enumerate(sys.argv):
        if a.startswith("--rounds="):
            return int(a.split("=", 1)[1])
        if a == "--rounds" and i + 1 < len(sys.argv):
            return int(sys.argv[i + 1])
    return 1

ROUNDS = max(1, _rounds())
SWITCH_SAVE = "--switch-save" in sys.argv
CASES = [a for i, a in enumerate(sys.argv[1:], 1) if not a.startswith("--") and sys.argv[i - 1] != "--rounds"]

R = {}
JSON = os.path.join(OUT, "p4step2.json")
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

def call(path, body=None, method=None, tries=90):
    """A pg route; retries while the game does not answer (scene loads)."""
    for attempt in range(tries):
        try:
            return pg(path, body, method=method) or {}
        except Exception:
            if attempt == tries - 1:
                raise
            time.sleep(2)

def travel():
    return call("/travel")

_ROOT = None

def root_build():
    """Real-scale builds put an invisible root above Kerbol (flying plan FD17). Then every trip reloads flight (FD19), and a
    home ship beyond Kerbol's SOI orbits the root as a gap ship that is carried when the root moves (FD18)."""
    global _ROOT
    if _ROOT is None:
        try:
            o = call("/origin", tries=3)
            _ROOT = bool(o.get("exists")) and o.get("treeRoot") == "PGOrigin"
        except Exception:
            _ROOT = False
    return _ROOT


def gap_rows():
    """Gap ships' states relative to their nearest star (the root's dev route), by pid; empty without the root."""
    if not root_build():
        return {}
    rows = {}
    for g in (call("/origin").get("gap") or []):
        if g.get("relPos") is not None:
            rows[g["pid"]] = {k: g.get(k) for k in ("name", "relStar", "relUt", "relPos", "relVel")}
    return rows


def gap_diffs(a, b):
    """Gap ships carried across a trip keep their place and velocity relative to their star (FD17/FD18): the state before,
    moved on in a straight line to the later time, must land where the ship is after (no gravity matters out there)."""
    diffs, checked = [], 0
    for pid, x in (a.get("gap") or {}).items():
        y = (b.get("gap") or {}).get(pid)
        if y is None or x.get("relStar") != y.get("relStar"):
            continue
        dt = y["relUt"] - x["relUt"]
        pred = [x["relPos"][i] + x["relVel"][i] * dt for i in range(3)]
        err = sum((pred[i] - y["relPos"][i]) ** 2 for i in range(3)) ** 0.5
        dist = sum(c * c for c in y["relPos"]) ** 0.5
        dv = sum((x["relVel"][i] - y["relVel"][i]) ** 2 for i in range(3)) ** 0.5
        checked += 1
        if err > max(1e3, 1e-4 * dist) or dv > max(0.05, 2e-11 * abs(dt)):   # the root's pull: about 1e-11 m/s2 at 1e13 m
            diffs.append("%s (%s) off by %.4g m at %.4g m from %s, velocity off %.4g m/s over %.4g s" %
                         (pid[:8], x.get("name"), err, dist, y.get("relStar"), dv, dt))
    return diffs, checked

def tp(path, body=None, method=None):
    return call("/travel/probe/" + path, body, method)

def scene(name, save=None):
    """Scene change that waits out the bridge's "game busy" replies."""
    for attempt in range(10):
        try:
            return ksp.change_scene(name, save=save) if save is not None else ksp.change_scene(name)
        except Exception as e:
            if "busy" not in str(e) or attempt == 9:
                raise
            time.sleep(3)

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

def guard(name=SAVE):
    st = ksp.state()
    if st.get("save") in FORBIDDEN:
        raise SystemExit("Refusing: the loaded save is " + str(st.get("save")) + ".")
    ksp.guard_save([name])

def ensure_save():
    names = [s.get("name") for s in (ksp.saves().get("saves") or [])]
    if SAVE not in names:
        raise SystemExit("No save '" + SAVE + "'. Copy saves/pgrings to saves/pgtravel first.")
    st = ksp.state()
    if st.get("gameLoaded") and st.get("save") != SAVE and not SWITCH_SAVE:
        raise SystemExit("The loaded save is " + str(st.get("save")) + ": leave it yourself (or pass --switch-save) first.")
    if st.get("save") != SAVE or not st.get("gameLoaded"):
        if st.get("scene") == "FLIGHT":
            scene("TRACKSTATION", save=False); time.sleep(4)
        ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(6)
    guard()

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

def state():
    return tp("state")

def active():
    return state().get("active") or {}

def launch(craft="Bug-E Buggy", facility="SPH", crew=None):
    to_sc()
    ksp.launch_craft(craft, facility=facility, crew=crew); time.sleep(8)
    return status()["activeVessel"]["pid"]

def wait_unpacked(timeout=30):
    t0, a = time.time(), {}
    while time.time() - t0 < timeout:
        a = active()
        if a.get("packed") is False:
            return a
        time.sleep(1)
    return a

def kerbin_orbit(alt=KERBIN_ALT, mna=0.0):
    """The active vessel on a circular Kerbin orbit (stock SetShipOrbit through the probe's teleport), off rails."""
    t = tp("teleport", {"shape": "circular", "body": "Kerbin", "altitudeM": alt, "meanAnomalyDeg": mna, "watchS": 5})
    wait_unpacked(30)
    time.sleep(1)
    return t

def calm_landed(timeout=120):
    calm = 0
    for _ in range(timeout // 2):
        time.sleep(2)
        v = (status() or {}).get("activeVessel") or {}
        calm = calm + 1 if v.get("situation") == "LANDED" and v.get("packed") is False and (v.get("srfSpeed") or 1) < 0.2 else 0
        if calm >= 3:
            return v
    return (status() or {}).get("activeVessel")

def available_crew(n=1):
    return [c["name"] for c in tp("roster").get("crew", []) if c.get("status") == "Available" and c.get("type") == "Crew"][:n]

def ensure_crew(n=1, trait="Pilot"):
    have = available_crew(n)
    if len(have) < n:
        tp("hire", {"count": n - len(have), "trait": trait})
        have = available_crew(n)
    return have

ERROR_KEYS = ("Exception", "dT is NaN", "NaN Orbit", " threw: ")

def errors_since(mark, limit=25):
    """Error lines in the log since `mark`, each with its first two stack frames; repeats folded (as p4step0.py)."""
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
            m = re.match(r"(\S+) \(.*\) (\[0x[0-9a-f]+\])$", s)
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
    # The injected failures are logged as warnings ("Trip: Injected failure at ..."), never as exceptions.
    return [e for e in errs if "Exception" in e or e.startswith("[EXC")]

def pqs_restarts(errs):
    return [e for e in errs if "PQS" in e and "Restarted" in e]


# ------------------------------------------------------------------ the commit save

def parse_cfg(text):
    """KSP ConfigNode text as {"values": [(key, value)], "nodes": [(name, node)]}."""
    root = {"values": [], "nodes": []}
    stack, name = [root], None
    for raw in text.splitlines():
        line = raw.strip()
        if not line or line.startswith("//"):
            continue
        while line:
            if line.startswith("{"):
                node = {"values": [], "nodes": []}
                stack[-1]["nodes"].append((name or "", node))
                stack.append(node)
                name, line = None, line[1:].strip()
            elif line.startswith("}"):
                if len(stack) > 1:
                    stack.pop()
                line = line[1:].strip()
            elif "=" in line:
                k, v = line.split("=", 1)
                stack[-1]["values"].append((k.strip(), v.strip()))
                line = ""
            elif "{" in line:
                head, rest = line.split("{", 1)
                name, line = head.strip(), "{" + rest
            else:
                name, line = line, ""
    return root

def value(node, key):
    return next((v for k, v in node["values"] if k == key), None)

def children(node, name):
    return [n for k, n in node["nodes"] if k == name]

def sfs(name="persistent"):
    """The flight state of saves/pgtravel/<name>.sfs: (UT, {pid: VESSEL node})."""
    path = os.path.join(ksp.root, "saves", SAVE, name + ".sfs")
    try:
        root = parse_cfg(open(path, encoding="utf-8", errors="replace").read())
    except OSError as e:
        return None, {"error": str(e)}
    game = (children(root, "GAME") or [root])[0]
    fs = (children(game, "FLIGHTSTATE") or [None])[0]
    if fs is None:
        return None, {}
    ut = value(fs, "UT")
    return (float(ut) if ut else None), {value(v, "pid"): v for v in children(fs, "VESSEL")}

def saved_traveller(pid, name="persistent"):
    ut, vessels = sfs(name)
    v = vessels.get(pid)
    orbit = (children(v, "ORBIT") or [None])[0] if v else None
    return {"ut": ut, "found": v is not None, "ref": value(orbit, "REF") if orbit else None,
            "pgBody": value(orbit, "PG_BODY") if orbit else None, "sit": value(v, "sit") if v else None,
            "persistentId": value(v, "persistentId") if v else None}


# ------------------------------------------------------------------ world snapshots

def snapshot():
    """Every vessel (body, situation, orbit), what is parked, the crew: for "nothing moved, nothing duplicated"."""
    st, gal = state(), galaxy()
    vessels = {v["pid"]: {k: v.get(k) for k in ("name", "mainBody", "star", "situation", "sma", "ecc", "persistentId", "type")}
               for v in st.get("vessels", []) if v.get("type") != "SpaceObject"}
    parked = [p.get("pid") for p in gal.get("parked") or []]
    by_system = {}
    for p in gal.get("parked") or []:
        by_system[p.get("system")] = by_system.get(p.get("system"), 0) + 1
    crew = {c["name"]: c.get("status") for c in tp("roster").get("crew", [])}
    return {"current": gal.get("currentSystem"), "vessels": vessels, "parked": parked, "bySystem": by_system, "crew": crew, "ut": st.get("ut"),
            "gap": gap_rows()}

def home_vessels(snap, traveller):
    # With the moving root, a ship orbiting the root itself is a gap ship: carried when the root moves, so its orbit about
    # the root changes by design; gap_diffs checks it instead (relative to its star).
    return {pid: v for pid, v in snap["vessels"].items() if pid != traveller and v.get("star") == "Sun" and v.get("mainBody") != "PGOrigin"}

def home_diffs(a, b, traveller):
    """Home vessels before and after a trip: same set, same body and situation, same orbit (on rails nothing changes)."""
    diffs = []
    ha, hb = home_vessels(a, traveller), home_vessels(b, traveller)
    for pid in set(ha) | set(hb):
        x, y = ha.get(pid), hb.get(pid)
        if x is None and y is not None and (a["vessels"].get(pid) or {}).get("situation") == "ESCAPING":
            # P4 step 3: over a long skip a vessel escaping another star can leave its sphere and orbit the Sun: physics,
            # not the trip. Recorded, not a difference.
            print("RECORD homeDiffs: %s (%s) escaped %s and orbits the Sun now" % (pid[:8], y.get("name"), a["vessels"][pid].get("star")), flush=True)
            continue
        if y is None and x.get("situation") == "ESCAPING" and (b["vessels"].get(pid) or {}).get("star") in ("PGSlot00", "PGSlot40"):
            # P4 step 8 (O19d, flying across the gap is allowed): over a long skip a vessel escaping Kerbol can enter a loaded
            # ProxyStar's sphere and become a vessel of that system. Physics, not the trip: recorded, not a difference.
            w = b["vessels"][pid]
            print("RECORD homeDiffs: %s (%s) left Kerbol's sphere and orbits %s now (%s)" % (pid[:8], x.get("name"), w.get("mainBody"), w.get("situation")), flush=True)
            continue
        if y is None and (b["vessels"].get(pid) or {}).get("mainBody") == "PGOrigin":
            # The moving root (FD18): a home ship that left Kerbol's SOI during a long skip now orbits the root, a gap ship.
            # Physics, not the trip; gap_diffs checks it from then on.
            print("RECORD homeDiffs: %s (%s) left Kerbol's sphere and is a gap ship now" % (pid[:8], x.get("name")), flush=True)
            continue
        if x is None or y is None:
            diffs.append("%s %s" % (pid[:8], "appeared" if x is None else "gone"))
            continue
        for k in ("mainBody", "situation"):
            if x.get(k) != y.get(k):
                diffs.append("%s (%s) %s: %s -> %s" % (pid[:8], x.get("name"), k, x.get(k), y.get(k)))
        if x.get("situation") in ("ORBITING", "ESCAPING") and x.get("sma") and y.get("sma"):
            if abs(y["sma"] - x["sma"]) > 1e-6 * abs(x["sma"]) or abs((y.get("ecc") or 0) - (x.get("ecc") or 0)) > 1e-6:
                diffs.append("%s (%s) orbit: sma %s -> %s, ecc %s -> %s" % (pid[:8], x.get("name"), x["sma"], y["sma"], x.get("ecc"), y.get("ecc")))
    return diffs

def same_world(a, b, traveller, traveller_too=True):
    """Differences between two snapshots (bodies, parked, crew); the traveller's body too unless told not to."""
    diffs = []
    if a["current"] != b["current"]:
        diffs.append("loaded %s -> %s" % (a["current"], b["current"]))
    for pid, v in a["vessels"].items():
        if pid == traveller and not traveller_too:
            continue
        w = b["vessels"].get(pid)
        if w is None:
            diffs.append("%s (%s) missing" % (pid[:8], v.get("name")))
        elif w.get("mainBody") != v.get("mainBody"):
            diffs.append("%s (%s): %s -> %s" % (pid[:8], v.get("name"), v.get("mainBody"), w.get("mainBody")))
    for pid in set(b["vessels"]) - set(a["vessels"]):
        diffs.append("%s (%s) appeared" % (pid[:8], b["vessels"][pid].get("name")))
    if sorted(a["parked"]) != sorted(b["parked"]):
        diffs.append("parked %d -> %d" % (len(a["parked"]), len(b["parked"])))
    dup = set(b["vessels"]) & set(b["parked"])
    if dup or len(set(b["parked"])) != len(b["parked"]):
        diffs.append("duplicated: %s" % sorted(dup))
    if a["crew"] != b["crew"]:
        diffs.append("crew %s" % {k: (a["crew"].get(k), b["crew"].get(k)) for k in set(a["crew"]) | set(b["crew"]) if a["crew"].get(k) != b["crew"].get(k)})
    return diffs


# ------------------------------------------------------------------ the traveller

def find(name):
    """(pid, where): a vessel by name in the flight state ("flight") or parked ("parked:<system>")."""
    for v in state().get("vessels", []):
        if v.get("name") == name:
            return v["pid"], "flight"
    for p in galaxy().get("parked") or []:
        if p.get("name") == name:
            return p.get("pid"), "parked:" + str(p.get("system"))
    return None, None

def fly(name):
    pid, where = find(name)
    if pid is None or where != "flight":
        raise RuntimeError("%s is not in the flight state (%s)" % (name, where))
    a = active() if scene_now() == "FLIGHT" else {}
    if a.get("pid") != pid:
        to_ts(save=True)
        ksp.fly_vessel(pid); time.sleep(6)
    wait_unpacked(30)
    return pid

def start_position():
    """The traveller at home on a 150 km Kerbin orbit, L loaded, saved. Brings it back from wherever the last run left it."""
    ensure_save()
    pid, where = find(TRAVELLER)
    if pid is None:
        raise SystemExit("No %s: run setup first." % TRAVELLER)
    if where.startswith("parked:"):
        materialize(where.split(":", 1)[1])          # its system again, so it is in the flight state
    fly(TRAVELLER)
    if (active().get("star") != "Sun") or abs((active().get("altitude") or 0) - KERBIN_ALT) > 5_000:
        kerbin_orbit()
    to_ts(save=True)
    materialize(L)
    fly(TRAVELLER)
    clear_nodes()
    return pid

def plan(star, timeout=180, how="Jump"):
    """POST /travel/plan (as a jump or, P4 step 3, a cruise), then GET /travel until the destination is generated (re-skin trips)."""
    t0 = time.time()
    r = call("/travel/plan", {"star": star, "mode": how.lower()})
    while (r.get("pending") or (r.get("check") or {}).get("pending")) and time.time() - t0 < timeout:
        time.sleep(1)
        r = travel()
    return r

def wait_trip(timeout=240):
    """GET /travel until the last trip has arrived, recovered or failed (across the reload)."""
    t0, last = time.time(), {}
    while time.time() - t0 < timeout:
        try:
            if scene_now() == "FLIGHT":
                t = pg("/travel") or {}
                last = t.get("last") or {}
                if not t.get("busy") and last.get("state") in ("arrived", "recovered", "failed"):
                    return t
        except Exception:
            pass
        time.sleep(2)
    return {"last": last, "timeout": True}

def close(a, b, rel=REL):
    return a is not None and b is not None and abs(a - b) <= rel * max(abs(b), 1e-300)


# ------------------------------------------------------------------ cases

def setup():
    ensure_save()
    materialize(L)
    names = {v.get("name") for v in state().get("vessels", [])} | {p.get("name") for p in galaxy().get("parked") or []}
    made = {}
    if "P4T-L-orbit" not in names:
        launch()
        pg("/orbit-planet-slot", {"slot": 1}); time.sleep(6)
        made["L-orbit"] = tp("rename", {"name": "P4T-L-orbit"}).get("pid")
        to_ts(save=True)
    if "P4T-L-rover" not in names:
        launch()
        pg("/orbit-planet-slot", {"slot": 1}); time.sleep(6)
        pg("/land-on-planet-slot", {"slot": 1, "lat": 7, "lon": 23, "height": 10})
        ksp.group("brakes", True)
        v = calm_landed()
        made["L-rover"] = {"pid": tp("rename", {"name": "P4T-L-rover"}).get("pid"), "situation": (v or {}).get("situation")}
        to_ts(save=True)
    if "P4T-L-lander" not in names:
        crew = ensure_crew(1)
        launch("Kerbal X", "VAB", crew=crew)
        pg("/orbit-planet-slot", {"slot": 1}); time.sleep(6)
        pg("/land-on-planet-slot", {"slot": 1, "lat": 12, "lon": 40, "height": 10})
        v = calm_landed()
        made["L-lander"] = {"pid": tp("rename", {"name": "P4T-L-lander"}).get("pid"), "crew": crew, "situation": (v or {}).get("situation")}
        to_ts(save=True)
    if HOME_PROBE not in names:
        launch()
        kerbin_orbit(HOME_ALT, mna=90)
        made["home"] = tp("rename", {"name": HOME_PROBE}).get("pid")
        to_ts(save=True)
    if TRAVELLER not in names:
        crew = ensure_crew(1)
        launch("Kerbal X", "VAB", crew=crew)
        kerbin_orbit()
        made["traveller"] = {"pid": tp("rename", {"name": TRAVELLER}).get("pid"), "crew": crew}
        to_ts(save=True)
    log("setup", {"made": made, "current": current(),
                  "vessels": [{k: v.get(k) for k in ("name", "situation", "mainBody", "crew")} for v in state().get("vessels", [])
                              if (v.get("name") or "").startswith(("P4T-L-", "P4T2-"))]})


def clear_nodes():
    """Deletes the active vessel's maneuver nodes: since P4 step 6 every arrival leaves a capture node (O17), and the gate
    wants none before the next trip, as a player would delete or fly it."""
    try:
        tp("node", {"clear": True, "dv": "0,0,0"})
    except Exception as e:
        print("clear_nodes:", e, flush=True)

def check_trip(key, star, kind, mode, how="Jump"):
    """One trip of the active vessel (the traveller) to `star`, with every step 2 check. Returns the arrival's /travel.
    how: "Jump" (a fixed skip) or "Cruise" (P4 step 3: the skip is the plan's coast plus distance over cruise speed)."""
    if mode == "scene" and root_build():
        print("RECORD %s: the moving root makes every trip reload flight (flying plan FD19), so expect mode reload" % key, flush=True)
        mode = "reload"
    clear_nodes()
    t = plan(star, how=how)
    chk = t.get("check") or {}
    before = snapshot()
    a0 = active()
    pid = a0.get("pid")
    in_pool_before = [p for p, v in before["vessels"].items() if v.get("star") == "PGSlot00" and p != pid]
    dest_parked_before = before["bySystem"].get(star, 0)
    log(key + ".plan", {"kind": chk.get("kind"), "canStart": chk.get("canStart"), "reasons": chk.get("reasons"), "rows": chk.get("rows"),
                        "plan": chk.get("plan"), "toPark": chk.get("toPark"), "exit": chk.get("exit")})
    verdict(key + ".kind", chk.get("kind") == kind, "%s (want %s)" % (chk.get("kind"), kind))
    verdict(key + ".gate", chk.get("canStart"), "; ".join(chk.get("reasons") or []))
    if not chk.get("canStart"):
        return None
    mark = ksp.mark("p4s2-" + key)
    r = call("/travel/start", {})
    if not r.get("ok"):
        log(key, {"start": r})
        verdict(key + ".arrived", False, r.get("reason"))
        return None
    t = travel() if r.get("state") == "arrived" else wait_trip()
    last = t.get("last") or {}
    time.sleep(2)
    a = wait_unpacked(40)
    ta = travel().get("active") or {}
    after = snapshot()
    errs = errors_since(mark)
    saved = saved_traveller(pid)
    log(key, {"start": {k: r.get(k) for k in ("ok", "reason", "state")}, "last": last, "active": a, "stampNow": ta.get("stampNow"), "saved": saved,
              "errors": errs, "parkedBefore": before["bySystem"], "parkedAfter": after["bySystem"], "inPoolBefore": len(in_pool_before)})
    # The skip to expect: a jump's fixed time, or the cruise's planned duration as the trip computed it at the start.
    jump = (t.get("jumpDurationS") or JUMP_S) if how == "Jump" else last.get("durationS")
    vals, orb = last.get("values") or {}, last.get("arrivalOrbit") or {}
    verdict(key + ".arrived", last.get("state") == "arrived", last.get("failure") or last.get("state"))
    verdict(key + ".mode", last.get("mode") == mode, last.get("mode"))
    if how != "Jump":
        verdict(key + ".travel", last.get("travel") == how, last.get("travel"))
    verdict(key + ".sameVessel", last.get("pidMatches") and last.get("persistentIdMatches") and a.get("pid") == pid and
            a.get("persistentId") == a0.get("persistentId"), "pid %s, persistentId %s -> %s" % (last.get("pidMatches"), a0.get("persistentId"), a.get("persistentId")))
    verdict(key + ".ref", orb.get("ref") == last.get("refIndex") and a.get("ref") == last.get("refIndex") and str(saved.get("ref")) == str(last.get("refIndex")),
            "insert %s, live %s, saved %s, want %s" % (orb.get("ref"), a.get("ref"), saved.get("ref"), last.get("refIndex")))
    verdict(key + ".pgBody", saved.get("pgBody") == last.get("expectedStamp") and ta.get("stampNow") == last.get("expectedStamp"),
            "saved %s, live %s, want %s" % (saved.get("pgBody"), ta.get("stampNow"), last.get("expectedStamp")))
    verdict(key + ".orbit", close(orb.get("sma"), vals.get("sma")) and close(orb.get("ecc"), vals.get("ecc")) and close(orb.get("peR"), vals.get("periapsisM")),
            "sma %s / %s, ecc %s / %s, peR %s / %s" % (orb.get("sma"), vals.get("sma"), orb.get("ecc"), vals.get("ecc"), orb.get("peR"), vals.get("periapsisM")))
    dep, arr = last.get("departureUt"), last.get("plannedArrivalUt")
    # arrival = departure + jump in doubles: equal to the jump within the rounding of a UT near 1e6-1e9 s.
    skip_ok = dep is not None and arr is not None and jump is not None and abs((arr - dep) - jump) <= 1e-6 + 4e-16 * abs(arr)
    if mode == "scene":
        clock_ok = last.get("skippedTo") == arr and last.get("skippedFrom") == dep
        clock = "skipped %s -> %s" % (last.get("skippedFrom"), last.get("skippedTo"))
    else:
        d = (last.get("arrivedUt") or 0) - (arr or 0)
        clock_ok = 0 <= d < 1.0
        clock = "UT at GUI ready - planned arrival = %s s" % d
    # In scene the commit is the last save. After a reload the game saves again once the scene is up (about 0.3 s after
    # arrival), so the file then holds a slightly later UT.
    if mode == "scene":
        saved_ut_ok = saved.get("ut") is not None and arr is not None and abs(saved["ut"] - arr) <= 1e-3
    else:
        saved_ut_ok = saved.get("ut") is not None and arr is not None and 0 <= saved["ut"] - arr < 1.0
    verdict(key + ".skip", skip_ok and clock_ok and saved_ut_ok,
            "arrival - departure = %s (jump %s); %s; commit save UT %s" % (None if dep is None or arr is None else arr - dep, jump, clock, saved.get("ut")))
    if kind == "ReskinInsert":   # in scene or by reload (double pool step 5): group 0 re-skinned, its vessels parked
        origin_loaded = before["current"]
        parked_ok = last.get("parked") == last.get("expectedToPark") == len(in_pool_before) and \
            after["bySystem"].get(origin_loaded, 0) == before["bySystem"].get(origin_loaded, 0) + last.get("parked", 0)
        verdict(key + ".parked", parked_ok, "parked %s of %s (in the loaded system before: %d); %s parked in %s now" %
                (last.get("parked"), last.get("expectedToPark"), len(in_pool_before), after["bySystem"].get(origin_loaded, 0), origin_loaded))
        restored_ok = last.get("restored") == last.get("expectedToRestore") == dest_parked_before and after["bySystem"].get(star, 0) == 0
        verdict(key + ".restored", restored_ok, "restored %s of %s (parked there before: %d; left: %s)" %
                (last.get("restored"), last.get("expectedToRestore"), dest_parked_before, after["bySystem"].get(star, 0)))
        verdict(key + ".terrain", (last.get("pqsReset") or 0) > 0, "%s spheres reset, CommNet reset %s" % (last.get("pqsReset"), last.get("commNetReset")))
        verdict(key + ".loaded", after["current"] == star, after["current"])
    else:
        verdict(key + ".nothingParked", after["bySystem"] == before["bySystem"] and after["current"] == before["current"],
                "%s -> %s" % (before["bySystem"], after["bySystem"]))
    hd = home_diffs(before, after, pid)
    verdict(key + ".homeUntouched", not hd, hd[:4])
    if root_build():
        gd, gn = gap_diffs(before, after)
        verdict(key + ".gapCarried", not gd, "%d gap ship(s) compared; %s" % (gn, gd[:3]))
    rec = t.get("record") or {}
    want_dest = last.get("destination") if star == "kerbol" else star
    verdict(key + ".record", rec.get("phase") == "Arrived" and rec.get("kind") == kind and rec.get("vesselPid") == pid and rec.get("destination") == want_dest and
            rec.get("mode") == how, {k: rec.get(k) for k in ("phase", "kind", "mode", "vesselPid", "destination", "origin")})
    verdict(key + ".revertBlocked", t.get("revertBlocked") is True and t.get("canRevertToLaunch") is False,
            "revertBlocked %s, canRevertToLaunch %s" % (t.get("revertBlocked"), t.get("canRevertToLaunch")))
    verdict(key + ".noExceptions", not exceptions(errs), exceptions(errs)[:3])
    verdict(key + ".noPqsRestarts", not pqs_restarts(errs), pqs_restarts(errs)[:3])
    verdict(key + ".unpacked", a.get("packed") is False and a.get("pid") == pid, "packed %s" % a.get("packed"))
    record(key, "trip %s ms (load %s ms); steps %s" % (last.get("totalMs"), last.get("loadMs"), last.get("stepMs")))
    shot("trip-" + key)
    return t


def pin_group0():
    """Trip and map loads into slot group 0 (double pool steps 4 and 5): this script tests one loaded system."""
    call("/gmap/load-group", {"group": 0})
    call("/travel/reskin-path", {"path": "scene"})

def unpin():
    try:
        call("/gmap/load-group", {"group": "auto"}, tries=3)
    except Exception as e:
        print("unpin failed:", e, flush=True)


def trips():
    pid = start_position()
    log("trips.start", {"traveller": pid, "current": current()})
    pin_group0()
    try:
        for n in range(ROUNDS):
            p = "trips%d." % (n + 1) if ROUNDS > 1 else "trips."
            if n > 0:
                kerbin_orbit()
            check_trip(p + "homeToL", L, "Insert", "scene")
            check_trip(p + "LToHome", "kerbol", "Insert", "scene")
            # Double pool step 5: a re-skin runs in scene (Q5); pinned to group 0 it parks L's vessels, as before.
            check_trip(p + "homeToG", G, "ReskinInsert", "scene")
            # From G to L with loads pinned to group 0, the traveller's own: the fallback, with the hop and the reload.
            check_trip(p + "LToG", L, "ReskinInsert", "reload")
            hop = (R.get(p + "LToG") or {}).get("last", {}).get("hopBody")
            verdict(p + "LToG.hop", hop == "Sun", "the traveller left the loaded system for %s" % hop)
    finally:
        unpin()
    kerbin_orbit()
    to_ts(save=True)


def fail_case(key, star, step, origin_body):
    """A trip to `star` that throws at `step` and must reload the pre-trip backup: the world as before."""
    pid = active().get("pid")
    clear_nodes()
    ksp.save("persistent")
    t = plan(star)
    if not (t.get("check") or {}).get("canStart"):
        verdict(key + ".gate", False, "; ".join((t.get("check") or {}).get("reasons") or []))
        return
    before = snapshot()
    mark = ksp.mark("p4s2-" + key)
    f = call("/travel/fail", {"step": step})
    r = call("/travel/start", {})
    if not r.get("ok"):
        call("/travel/fail", {"step": "none"})
        log(key, {"fail": f, "start": r})
        verdict(key + ".injected", False, r.get("reason"))
        return
    t = wait_trip()
    last = t.get("last") or {}
    time.sleep(3)
    a = wait_unpacked(40)
    after = snapshot()
    diffs = same_world(before, after, pid)
    errs = errors_since(mark)
    log(key, {"fail": f, "start": {k: r.get(k) for k in ("ok", "reason", "state")},
              "last": {k: last.get(k) for k in ("state", "failAt", "failedStep", "failure", "injected", "recovering", "recovered", "backupFile",
                                                "departureUt", "arrivedUt", "arrivedBody", "pidMatches", "persistentIdMatches", "stepMs")},
              "diffs": diffs, "active": {k: a.get(k) for k in ("pid", "mainBody", "situation", "packed")}, "errors": errs})
    verdict(key + ".injected", last.get("injected") and (last.get("failedStep") or "").lower() == step, "%s at %s" % (last.get("failure"), last.get("failedStep")))
    verdict(key + ".recovered", last.get("state") == "recovered" and last.get("pidMatches") and last.get("persistentIdMatches"),
            "%s, flight on %s" % (last.get("state"), last.get("arrivedBody")))
    verdict(key + ".preTripState", not diffs and a.get("pid") == pid and a.get("mainBody") == origin_body, diffs or a.get("mainBody"))
    d = (last.get("arrivedUt") or 0) - (last.get("departureUt") or 0)
    verdict(key + ".clockBack", 0 <= d < 60, "UT after the reload - departure = %s s" % d)
    verdict(key + ".noExceptions", not exceptions(errs), exceptions(errs)[:3])


def fails():
    start_position()
    call("/travel/fail", {"step": "none"})
    pin_group0()   # L -> G re-skins L's group, the traveller's own: the hop and the reload path
    try:
        for step in ("backup", "pack", "skip", "insert", "commit"):
            fail_case("fails.homeToL." + step, L, step, "Kerbin")
        # L -> G: the traveller in orbit of L's first planet slot, away from P4T-L-orbit (same default orbit, other anomaly).
        pg("/orbit-planet-slot", {"slot": 1, "meanAnomalyDeg": 137}); time.sleep(6)
        wait_unpacked(30)
        body = active().get("mainBody")
        for step in ("hop", "park", "apply", "terrain", "restore", "insert", "commit"):
            fail_case("fails.LToG." + step, G, step, body)
    finally:
        call("/travel/fail", {"step": "none"})
        unpin()
    kerbin_orbit()
    to_ts(save=True)


def gate():
    """The gate refuses below the rotating-frame altitude and with a loaded neighbour (an EVA kerbal)."""
    start_position()
    kerbin_orbit(85_000)
    t = plan(L)
    chk = t.get("check") or {}
    row = next((r for r in chk.get("rows") or [] if r.get("id") == "AboveRotatingFrame"), {})
    log("gate.altitude", {"canStart": chk.get("canStart"), "row": row, "reasons": chk.get("reasons")})
    verdict("gate.altitude", chk.get("canStart") is False and row.get("passed") is False, row.get("detail"))
    r = call("/travel/start", {})
    verdict("gate.altitude.startRefused", r.get("ok") is False, r.get("reason"))
    kerbin_orbit()
    try:
        ksp.eva("out"); time.sleep(6)
        t = plan(L)
        chk = t.get("check") or {}
        row = next((r for r in chk.get("rows") or [] if r.get("id") == "NoNearbyVessels"), {})
        log("gate.neighbour", {"canStart": chk.get("canStart"), "row": row, "active": (t.get("active") or {}).get("name")})
        verdict("gate.neighbour", chk.get("canStart") is False and row.get("passed") is False, row.get("detail"))
    finally:
        try:
            ksp.eva("board"); time.sleep(4)
        except Exception as e:
            print("board failed:", e, flush=True)
    to_ts(save=True)


def gmap_settle(t=60):
    time.sleep(0.5)
    s = {}
    for _ in range(t * 2):
        s = pg("/gmap")
        if not s.get("open") or (not s.get("flying") and not s.get("workerBusy") and not s.get("pendingUploads")):
            return s
        time.sleep(0.5)
    return s

def gmap_load(star, timeout=90):
    pg("/gmap", {"action": "open"}); gmap_settle()
    pg("/gmap/view", {"star": star, "width": 20, "pitchDeg": 70}); time.sleep(3)
    pg("/gmap/click", {}); time.sleep(0.3)
    pg("/gmap/click", {"double": "true"}); time.sleep(4); gmap_settle()
    s = pg("/gmap")   # nothing is asked before a load since double pool step 4 (the notice comes after)
    t0 = time.time()
    while time.time() - t0 < timeout and current() != star:
        time.sleep(0.5)
    took = round(time.time() - t0, 1)
    gmap_settle(); time.sleep(2)
    pg("/gmap", {"action": "close"}); time.sleep(1)
    return s, took


def mapload():
    """The galaxy map's load in flight with the traveller at Kerbin: G (L's vessels parked), then L (restored), in group 0."""
    pid = start_position()
    call("/gmap/load-group", {"group": 0})
    try:
        maploads(pid)
    finally:
        call("/gmap/load-group", {"group": "auto"})
    to_ts(save=True)


def maploads(pid):
    for star, key in ((G, "mapload.G"), (L, "mapload.L")):
        before = snapshot()
        a0 = active()
        mark = ksp.mark("p4s2-" + key)
        ask, took = gmap_load(star)
        after = snapshot()
        a = active()
        errs = errors_since(mark)
        in_pool_before = [p for p, v in before["vessels"].items() if v.get("star") == "PGSlot00"]
        log(key, {"ask": {k: ask.get(k) for k in ("systemNote", "load", "loadConfirm")}, "seconds": took, "before": before["bySystem"],
                  "after": after["bySystem"], "current": after["current"], "errors": errs,
                  "traveller": {k: a.get(k) for k in ("pid", "mainBody", "orbit")}})
        verdict(key + ".loaded", after["current"] == star, "%s in %s s" % (after["current"], took))
        verdict(key + ".parked", after["bySystem"].get(before["current"], 0) == before["bySystem"].get(before["current"], 0) + len(in_pool_before),
                "%d vessels were in %s; parked there now %s" % (len(in_pool_before), before["current"], after["bySystem"].get(before["current"], 0)))
        verdict(key + ".restored", after["bySystem"].get(star, 0) == 0, "left parked in %s: %s" % (star, after["bySystem"].get(star, 0)))
        o0, o1 = a0.get("orbit") or {}, a.get("orbit") or {}
        verdict(key + ".travellerUntouched", a.get("pid") == pid and a.get("mainBody") == "Kerbin" and close(o1.get("sma"), o0.get("sma"), 1e-6),
                "%s, sma %s -> %s" % (a.get("mainBody"), o0.get("sma"), o1.get("sma")))
        verdict(key + ".homeUntouched", not home_diffs(before, after, pid), home_diffs(before, after, pid)[:4])
        verdict(key + ".revertBlocked", (travel().get("canRevertToLaunch") is False), travel().get("canRevertToLaunch"))
        verdict(key + ".noExceptions", not exceptions(errs), exceptions(errs)[:3])
        shot(key)


def clean():
    ensure_save()
    to_sc()
    r = pg("/remove-vessels", {"prefix": "P4T2-"})
    log("clean", {"removed": r.get("removed"), "vessels": r.get("vessels")})


# ------------------------------------------------------------------ main

CASE_FUNCS = {"setup": setup, "trips": trips, "fails": fails, "gate": gate, "mapload": mapload, "clean": clean}

if __name__ == "__main__":
    if not CASES or any(c not in CASE_FUNCS for c in CASES):
        print(__doc__)
        bad = [c for c in CASES if c not in CASE_FUNCS]
        if bad:
            print("Unknown case(s):", ", ".join(bad))
        sys.exit(2)
    st = ksp.state()
    if st.get("save") in FORBIDDEN:
        raise SystemExit("Refusing to run: the loaded save is " + str(st.get("save")) + ". Load pgtravel (or go to the main menu) first.")
    for name in CASES:
        print("=== " + name, flush=True)
        # A rerun replaces the case's verdicts (trips also writes trips<N>. with --rounds); the earlier ones move to staleVerdicts.
        old = {k: v for k, v in (R.get("verdicts") or {}).items() if re.match(re.escape(name) + r"\d*\.", k)}
        for k in old:
            del R["verdicts"][k]
        if old:
            R.setdefault("staleVerdicts", {}).update(old)
        t0 = time.time()
        try:
            CASE_FUNCS[name]()
        except SystemExit:
            raise
        except Exception as e:
            log(name + ".error", repr(e))
            verdict(name + ".ran", False, repr(e))
            try:
                call("/travel/fail", {"step": "none"}, tries=3)
            except Exception:
                pass
        R.setdefault("timings", {})[name] = round(time.time() - t0, 1)
        save_results()
    fails_ = [k for k, v in (R.get("verdicts") or {}).items() if not v["pass"] and any(k.startswith(c) for c in CASES)]
    print("DONE; %d FAIL in this run%s" % (len(fails_), (": " + ", ".join(fails_[:20])) if fails_ else ""), flush=True)
