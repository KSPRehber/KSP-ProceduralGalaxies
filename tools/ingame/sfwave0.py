"""Surface features wave 0 in game (docs/surface-features-plan.md, Wave 0 "In game"): wave 0 must change nothing a player
sees or a save holds. The round compares the build of `main` with the wave-0 build on one install, from one save that
main's build made (a save from before wave 0), through the dev routes of src/ProceduralGalaxies/Dev/ (AgentBridgeHost.cs
/status /ground-check /materialize /land-on-planet-slot; TemplateProbe.cs /terrain-at; RingProbe.cs /glow /glow-spot
/clouds /scatter /map-camera /flight-camera; TextureProbe.cs /tex/groundmap /tex/pqs; CentreProbe.cs /centre/ui;
TravelProbe.cs /travel/probe/skip and rename).

Install: a reflink copy of a clean install (SF-1) whose GameData/ProceduralGalaxies is a symlink to the build under test.
Both builds need PGAgentBridge=true (a git-ignored ProceduralGalaxies.csproj.user). Environment: KAB_KSP_DIR,
KAB_COMPAT_DATA, KAB_LAUNCH_LOG (the bridge), PG_TEST_OUT (results), SFW0_MAIN_MOD and SFW0_SF_MOD (each build's
GameData/ProceduralGalaxies). The build under test is told by where the symlink points; results go to
PG_TEST_OUT/<main|sf>/. Saves: sfw0pre (made by `setup` from pgbase on main's build; frozen in PG_TEST_OUT/saves/) and
copies of it per case and build (sfw0g-*, sfw0l-*, sfw0p-*, sfw0m6). The script never loads pgtest or pgrings.

Vessels in sfw0pre (Bug-E Buggy, brakes on): SFW0-glow at a glowing lava spot near midnight on PG 420.0.0-31 b (a tidally
locked lava world), SFW0-day on its day side, SFW0-e on PG 420.0.0-31 e (group 0, stored); SFW0-park on PG 420.0.-2-300
c I, parked (PARKED/SYSTEM without mapperVersion) when PG 420.0.0-643 (clouds on d and c) replaced its system in group 1.

Usage: python3 sfwave0.py <case> [<case> ...]
  use main|sf    KSP closed: point the install's symlink at that build; settings.cfg windowed (1024 x 576)
  launch, quit   start KSP through the bridge (settings checked first) / quit it from the main menu
  setup          main's build: sfw0pre as above, frozen to PG_TEST_OUT/saves/sfw0pre
  ground         check 1 (each build): a copy of sfw0pre loaded; a save right after the load (loaded.sfs); each stored
                 vessel flown on rails (stock's unpack hold from the first frames), so it sits where the save has it:
                 its altitude, the PQS height under it and the ray down to the terrain collider; then let go and settled
                 (LANDED); PG 420.0.-2-300 loaded back (SFW0-park restored from PARKED, its system generated again at the
                 parked pin), SFW0-park the same; terrain grids of every live solid slot; then 643 back in group 1
                 (SFW0-park parked again), save, main-menu reload, save again (end.sfs); KSP.log exceptions
  fields         check 2 (offline, after ground on both builds): mapperVersion and surfaceVersion in the frozen save, in
                 main's and in the wave-0 build's saves; MATERIALIZED bodies equal across builds but for mapperVersion
  mapper6        check 3 (wave-0 build, after ground): the wave-0 end save with group 0's MATERIALIZED edited to
                 mapperVersion = 6, loaded; its vessels parked by loading another system; PARKED/SYSTEM keeps 6 through
                 a save and a reload; the system loaded again regenerates at mapper 5 (same ground, vessel on it)
  looks          check 4 (each build): pictures at fixed cameras and fixed clocks, UI hidden, vessels kept on rails: the
                 clock set (/travel/probe/skip) just before each picture, taken three times (a and b a frame apart, c a
                 second later; a and b are compared across builds, a/b and a/c give the floor): SFW0-glow's night glow,
                 SFW0-day's and SFW0-e's ground close-ups (ground map, rocks), the cloud layers of 643 d and c and the
                 lava world from the night side in the Tracking Station; /glow /tex/groundmap /scatter /clouds
  looks2         the looks round again from a fresh load (shots2/): what differs between two loads of one build (the
                 rover's centre of mass, which the flight camera follows, moves a few cm between loads; the star's
                 corona moves with real time)
  pqs            check 5 (each build): PGTerrainMod's quad build time on the lava world, five flights of 40 s
  compare        the verdicts across builds into PG_TEST_OUT/results.json: altitudes on rails and the ground under them,
                 terrain grids; pictures per pixel, per 8 x 8 block and tile-aligned, main against wave 0 for each pair
                 of loads, judged against the same build loaded twice (looks2) and against one frame and one second of
                 clock (a cross pair above every within-build pair is listed under aboveNoise); dev-route numbers
Order: use main, launch, setup, quit, launch, ground, looks, looks2, pqs, quit; use sf, launch, ground, looks, looks2,
pqs, mapper6, quit; fields, compare. A case can be run again on its own (KSP running with the build it needs).
Each check prints PASS or FAIL.
"""
import hashlib, json, os, re, shutil, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out", "sfwave0"))
sys.path.insert(0, HERE)
from pgtest import ksp, pg as _pg  # noqa: E402

SEED = "92678FBC1719A9CB"
S = lambda s: "G" + SEED + "/S" + s
LAVA_SYS = S("420.0.0/31")      # b: a tidally locked lava world (slot 1); e: airless, rocky (slot 3)
PARK_SYS = S("420.0.-2/300")    # c I (slot 60 in group 1): an airless 143 km moon, SFW0-park's
CLOUD_SYS = S("420.0.0/643")    # d (slot 41): scattered clouds; c (slot 50): an ocean planet under a deck
OTHER_SYS = S("420.0.0/2")      # mapper6: the system loaded into group 0 to park the lava system's vessels
SLOT_LAVA, SLOT_E, SLOT_PARK = 1, 3, 60
CLOUD_SLOTS = (41, 50)
BASE, PRE = "pgbase", "sfw0pre"
OWNER_SAVES = ("pgtest", "pgrings")
VESSELS = ("SFW0-glow", "SFW0-day", "SFW0-e")
PARKED_VESSEL = "SFW0-park"
CRAFT = "Bug-E Buggy"
ALT_TOL = 0.01                  # m: the same ground
# The ray down to the terrain collider (/ground-check groundRay) starts at the vessel's centre of mass (Vessel.CoMD). A
# vessel on rails keeps its saved altitude to the bit, but its CoMD (worldSurfacePos + rotation x localCoM) moves a few
# cm between loads of the same save in the same build, so the ray is reported, not held to ALT_TOL; the collider it hits
# (quad name and level) must be the same.
BODY_OF = {"SFW0-glow": "PGSlot%02d" % SLOT_LAVA, "SFW0-day": "PGSlot%02d" % SLOT_LAVA, "SFW0-e": "PGSlot%02d" % SLOT_E,
           PARKED_VESSEL: "PGSlot%02d" % SLOT_PARK}

MOD_LINK = os.path.join(ksp.root, "GameData", "ProceduralGalaxies")
MODS = {"main": os.environ.get("SFW0_MAIN_MOD"), "sf": os.environ.get("SFW0_SF_MOD")}


def build():
    target = os.path.realpath(MOD_LINK)
    for name, path in MODS.items():
        if path and os.path.realpath(path) == target:
            return name
    return "unknown"


BUILD = build()
BOUT = os.path.join(OUT, BUILD)
os.makedirs(os.path.join(BOUT, "shots"), exist_ok=True)
R = {}


def results_path(case):
    return os.path.join(BOUT, "sfwave0-%s.json" % case)


def log(key, value):
    R[key] = value
    text = json.dumps(value, default=str)
    print(key, text[:600], flush=True)


def verdict(key, ok, detail):
    R.setdefault("verdicts", {})[key] = {"ok": bool(ok), "detail": detail}
    print(("PASS " if ok else "FAIL ") + key + ": " + str(detail)[:500], flush=True)


def write(case):
    with open(results_path(case) + ".tmp", "w") as f:
        f.write(json.dumps(R, indent=1, default=str))
    os.replace(results_path(case) + ".tmp", results_path(case))


# ------------------------------------------------------------------ bridge helpers

def pg(path, body=None, method=None, tries=60):
    """A pg route; retries while the game is busy (scene loads)."""
    for i in range(tries):
        try:
            return _pg(path, body, method)
        except Exception as e:
            if i == tries - 1 or not any(k in str(e) for k in ("busy", "504", "timed out", "Connection", "connect")):
                raise
            time.sleep(2)


def tp(cmd, body=None):
    return pg("/travel/probe/" + cmd, body)


def state():
    return ksp.state()


def scene_now():
    return state().get("scene")


def scene(name, save=None):
    for attempt in range(10):
        try:
            r = ksp.change_scene(name, save=save) if save is not None else ksp.change_scene(name)
            time.sleep(4)
            return r
        except Exception as e:
            if "busy" not in str(e) or attempt == 9:
                raise
            time.sleep(3)


def to_ts(save=False):
    sc = scene_now()
    if sc == "FLIGHT":
        scene("TRACKSTATION", save=save)
    elif sc != "TRACKSTATION":
        scene("TRACKSTATION")
    time.sleep(2)


def to_sc(save=False):
    sc = scene_now()
    if sc == "FLIGHT":
        scene("SPACECENTER", save=save)
    elif sc != "SPACECENTER":
        scene("SPACECENTER")


def to_menu(save=False):
    st = state()
    if st.get("scene") == "MAINMENU":
        return
    if st.get("gameLoaded") and st.get("save") in OWNER_SAVES:
        raise SystemExit("Refusing: the loaded save is " + st.get("save"))
    if st.get("scene") == "FLIGHT":
        scene("TRACKSTATION", save=save)
    scene("MAINMENU", save=save)
    time.sleep(3)


def status():
    return pg("/status")


def galaxy():
    return status().get("galaxy") or {}


def slot_row(n):
    return next((x for x in status().get("slots") or [] if x.get("slot") == n), {})


def vessels():
    return {v.get("name"): v for v in ksp.vessels() if v.get("name")}


def saves_dir():
    return os.path.join(ksp.root, "saves")


def guard(name):
    st = state()
    if st.get("save") in OWNER_SAVES:
        raise SystemExit("Refusing: the loaded save is " + str(st.get("save")))
    ksp.guard_save([name])


def load(name):
    if name in OWNER_SAVES:
        raise SystemExit("Refusing to load " + name)
    if state().get("gameLoaded"):
        to_menu(save=False)
    ksp.load_save(name, scene="TRACKSTATION")
    time.sleep(8)
    guard(name)


def copy_save(src_dir, name):
    """saves/<name> as a fresh copy of the folder src_dir (persistent.sfs, loadmeta, Ships); the game must not have it loaded."""
    if name in OWNER_SAVES:
        raise SystemExit("Refusing to write " + name)
    st = state()
    if st.get("gameLoaded") and st.get("save") == name:
        to_menu(save=False)
    dst = os.path.join(saves_dir(), name)
    if os.path.isdir(dst):
        shutil.rmtree(dst)
    shutil.copytree(src_dir, dst, ignore=shutil.ignore_patterns("*.kabbackup-*", "Backup", "quicksave*"))
    return dst


def frozen(name=PRE):
    return os.path.join(OUT, "saves", name)


def errors_since(mark):
    """Exceptions and errors in KSP.log since `mark`, each with its first stack frames; `ours` when a frame or the line
    names ProceduralGalaxies. KSP.log is buffered: a closing marker is written first and waited for (ksp.mark), so every
    line logged before it is in the file."""
    try:
        end = ksp.mark(mark.split("#")[0] + "-end")
        text = ksp.log_since(mark, until=end)
    except Exception as e:
        return {"unreadable": str(e)}
    lines = text.splitlines()
    out, seen = [], {}
    for i, line in enumerate(lines):
        exc = "Exception" in line or line.startswith("[EXC")
        if not (exc or line.startswith("[ERR")):
            continue
        frames = []
        for nxt in lines[i + 1:i + 12]:
            s = nxt.strip()
            if not s.startswith("at ") and not re.match(r"^[\w.<>`]+[:.][\w<>`]+ ?\(", s):
                break
            frames.append(s[:160])
        key = line.strip()[:240]
        if key in seen:
            out[seen[key]]["count"] += 1
            continue
        ours = "ProceduralGalaxies" in line or any("ProceduralGalaxies" in f for f in frames)
        seen[key] = len(out)
        out.append({"line": key, "exception": exc, "ours": ours, "frames": frames[:4], "count": 1})
    return {"entries": out, "exceptions": [e for e in out if e["exception"]], "oursExceptions": [e for e in out if e["exception"] and e["ours"]]}


def hide_ui(hidden=True):
    try:
        pg("/centre/ui", {"hidden": "true" if hidden else "false"})
    except Exception as e:
        print("ui", e, flush=True)


SHOTS = ["shots"]  # the folder under PG_TEST_OUT/<build>/ for this run's pictures (looks: shots, looks2: shots2)


def shot(name):
    path = os.path.join(BOUT, SHOTS[0], name + ".png")
    os.makedirs(os.path.dirname(path), exist_ok=True)
    ksp.screenshot(path, width=1024)
    return path


def skip_to(ut):
    """The clock to `ut` (Tracking Station; refused when ut is not ahead)."""
    r = tp("skip", {"ut": repr(float(ut))})
    time.sleep(1.5)
    return r


# ------------------------------------------------------------------ vessels on the ground

def wait_flight(timeout=90):
    t0 = time.time()
    while time.time() - t0 < timeout:
        st = state()
        if st.get("scene") == "FLIGHT" and (st.get("activeVessel") or {}).get("name"):
            return st
        time.sleep(1)
    raise RuntimeError("no flight scene")


def ground(n=1, gap=1.0):
    """/ground-check n times, gap s apart."""
    rows = []
    for i in range(n):
        if i:
            time.sleep(gap)
        g = pg("/ground-check")
        g.pop("farColliders", None)
        rows.append(g)
    return rows


def settle(timeout=240, still=0.02):
    """The active vessel landed, unpacked and still (three readings 2 s apart under `still` m/s)."""
    calm, g, t0 = 0, {}, time.time()
    while time.time() - t0 < timeout:
        time.sleep(2)
        g = pg("/ground-check")
        ok = g.get("situation") in ("LANDED", "SPLASHED") and g.get("packed") is False and (g.get("srfSpeed") or 1) < still
        calm = calm + 1 if ok else 0
        if calm >= 3:
            g["settleS"] = round(time.time() - t0, 1)
            return g
    g = dict(g)
    g["unsettled"] = True
    return g


def fly(name):
    to_ts(save=False)
    ksp.fly_vessel(name)
    wait_flight()
    try:
        ksp.group("brakes", True)
    except Exception:
        pass


def measure(name, body=None, release=True):
    """Flies `name` on rails (fly_on_rails: stock's unpack hold from the first frames of the flight scene), so it sits
    exactly where the save has it; once the terrain under it is built, three /ground-check readings: its altitude, the PQS
    height under it (terrainAlt) and the ray from it down to the terrain collider (groundRay), all deterministic for the
    same ground. Then the hold is let go (stock's ground positioning puts it on the collider and physics takes over) and it
    must settle LANDED. A wheeled vessel settles a few cm differently on each load (two loads in the same build: up to
    7 cm settled), so settled altitudes are reported, not compared to 0.01 m."""
    rails = fly_on_rails(name)
    t0, rows = time.time(), []
    while time.time() - t0 < 60:
        g = pg("/ground-check")
        if (body is None or g.get("body") == body) and g.get("groundRay") is not None and g.get("terrainAlt") is not None:
            break
        time.sleep(1)
    time.sleep(5)
    held = ground(3)
    s = {}
    if release:
        tp("pack", {"hold": 1})
        s = settle()
        rows = ground(3)
    else:
        rows = held
    alts = [r.get("altitude") for r in rows]
    v = (state().get("activeVessel") or {})
    h = held[-1]
    return {"vessel": name, "body": rows[-1].get("body"), "rails": rails, "released": release,
            "held": {"packed": [r.get("packed") for r in held], "altitude": h.get("altitude"), "terrainAlt": h.get("terrainAlt"),
                     "groundRay": h.get("groundRay"), "rayHit": h.get("rayHit"), "aboveTerrain": h["altitude"] - h["terrainAlt"] if h.get("terrainAlt") is not None else None,
                     "altitudes": [r.get("altitude") for r in held], "terrainAlts": [r.get("terrainAlt") for r in held], "groundRays": [r.get("groundRay") for r in held]},
            "settle": s, "altitudes": alts, "altitude": sum(alts) / len(alts), "terrainAlt": rows[-1].get("terrainAlt"),
            "groundRay": rows[-1].get("groundRay"), "situation": rows[-1].get("situation"), "srfSpeed": rows[-1].get("srfSpeed"),
            "lat": v.get("lat"), "lon": v.get("lon"), "ut": state().get("ut")}


def terrain_grid(slot, n=24):
    """/terrain-at over an n x 2n grid: heights, stock altitudes and biomes, and a digest of them."""
    r = pg("/terrain-at", {"slot": slot, "grid": n})
    if not r.get("ok"):
        return {"ok": False, "reason": r.get("reason")}
    pts = r.get("points") or []
    text = "\n".join("%r %r %s" % (p["fieldHeight"], p["stockAltitude"], p["biome"]) for p in pts)
    return {"ok": True, "body": r.get("body"), "points": len(pts), "digest": hashlib.sha256(text.encode()).hexdigest()[:20],
            "worstDifference": r.get("worstDifference"), "biomeMismatches": r.get("biomeMismatches"),
            "heights": [p["fieldHeight"] for p in pts], "stock": [p["stockAltitude"] for p in pts]}


def terrain_at(slot, lat, lon):
    r = pg("/terrain-at", {"slot": slot, "lat": repr(lat), "lon": repr(lon)})
    p = (r.get("points") or [{}])[0]
    return {"fieldHeight": p.get("fieldHeight"), "stockAltitude": p.get("stockAltitude"), "biome": p.get("biome")}


def solid_slots():
    out = []
    for x in status().get("slots") or []:
        t = ((x.get("pqs") or {}).get("terrain") or {})
        if not x.get("parked") and t.get("field") not in (None, "smooth") and x.get("role") in ("Planet", "Moon", "OceanPlanet"):
            out.append(x["slot"])
    return out


def land(name, slot, lat, lon, tries=3):
    """A buggy launched at the Space Center, renamed `name`, landed at (lat, lon) on `slot` and still; another spot when
    it tips or will not settle."""
    for attempt in range(tries):
        to_sc(save=True)
        ksp.launch_craft(CRAFT, facility="SPH")
        wait_flight()
        time.sleep(4)
        tp("rename", {"name": name})
        pg("/orbit-planet-slot", {"slot": slot})
        time.sleep(6)
        la, lo = lat + 0.05 * attempt, lon + 0.05 * attempt
        pg("/land-on-planet-slot", {"slot": slot, "lat": repr(la), "lon": repr(lo), "height": 3})
        ksp.group("brakes", True)
        s = settle()
        if not s.get("unsettled") and s.get("situation") == "LANDED":
            v = state().get("activeVessel") or {}
            return {"name": name, "slot": slot, "lat": la, "lon": lo, "settle": s, "pid": v.get("pid"), "landedLat": v.get("lat"),
                    "landedLon": v.get("lon")}
        print("landing", name, "attempt", attempt, "unsettled:", s, flush=True)
        to_sc(save=False)
        pg("/remove-vessels", {"prefix": name})
    raise RuntimeError(name + " did not settle")


def materialize(star, group):
    to_ts(save=True)
    r = pg("/materialize", {"star": star, "group": group})
    time.sleep(12)
    return r


# ------------------------------------------------------------------ saves on disk

def parse_cfg(text):
    """KSP ConfigNode text as nested {"name", "values": [(k, v)], "nodes": [...]}."""
    root = {"name": "root", "values": [], "nodes": []}
    stack, pending = [root], None
    for raw in text.splitlines():
        line = raw.strip()
        if not line:
            continue
        if line == "{":
            node = {"name": pending, "values": [], "nodes": []}
            stack[-1]["nodes"].append(node)
            stack.append(node)
            pending = None
        elif line == "}":
            stack.pop()
        elif "=" in line:
            k, v = line.split("=", 1)
            stack[-1]["values"].append((k.strip(), v.strip()))
        else:
            pending = line
    return root


def node(n, name):
    return next((c for c in n["nodes"] if c["name"] == name), None)


def nodes(n, name):
    return [c for c in n["nodes"] if c["name"] == name]


def value(n, key):
    return next((v for k, v in n["values"] if k == key), None)


def galaxy_node(path):
    root = parse_cfg(open(path).read())
    game = node(root, "GAME")
    return next((s for s in nodes(game, "SCENARIO") if value(s, "name") == "GalaxyScenario"), None)


def pins_of(path):
    """Per MATERIALIZED (group 0 at the top, others in GROUP) and per PARKED/SYSTEM: the system and its version values."""
    g = galaxy_node(path)
    mats = []
    for m in nodes(g, "MATERIALIZED"):
        mats.append({"group": 0, "system": value(m, "system"), "mapperVersion": value(m, "mapperVersion"),
                     "generatorVersion": value(m, "generatorVersion"), "bodies": len(nodes(m, "BODY"))})
    for grp in nodes(g, "GROUP"):
        for m in nodes(grp, "MATERIALIZED"):
            mats.append({"group": value(grp, "index") or value(grp, "group"), "system": value(m, "system"),
                         "mapperVersion": value(m, "mapperVersion"), "generatorVersion": value(m, "generatorVersion"),
                         "bodies": len(nodes(m, "BODY"))})
    parked = []
    p = node(g, "PARKED")
    for s in nodes(p, "SYSTEM") if p else []:
        parked.append({"system": value(s, "id"), "surfaceVersion": value(s, "surfaceVersion"), "mapperVersion": value(s, "mapperVersion"),
                       "vessels": [value(v, "name") for v in nodes(s, "VESSEL")]})
    return {"materialized": mats, "parked": parked}


def materialized_text(path):
    """{system: the MATERIALIZED block's text with mapperVersion lines removed} (bodies as stored)."""
    text = open(path).read()
    out = {}
    for m in re.finditer(r"\n(\t+)MATERIALIZED\n\1\{\n(.*?)\n\1\}\n", text, re.S):
        body = m.group(2)
        sysm = re.search(r"^\t+system = (.*)$", body, re.M)
        out[sysm.group(1) if sysm else "?"] = "\n".join(l for l in body.splitlines() if not l.strip().startswith("mapperVersion ="))
    return out


def save_file(name):
    """The loaded game saved as saves/<save>/<name>.sfs (Tracking Station), copied to the build's results."""
    sv = state().get("save")
    ksp.save(name)
    time.sleep(2)
    src = os.path.join(saves_dir(), sv, name + ".sfs")
    dst = os.path.join(BOUT, "%s-%s.sfs" % (sv, name))
    shutil.copy2(src, dst)
    return dst


# ------------------------------------------------------------------ cases

def case_use(which):
    from kab import instances as I
    if which not in MODS or not MODS[which]:
        raise SystemExit("use main|sf, with SFW0_MAIN_MOD and SFW0_SF_MOD set")
    if I.host_pids(ksp):
        raise SystemExit("KSP is running from " + ksp.root + ": quit it first")
    if not os.path.islink(MOD_LINK):
        raise SystemExit(MOD_LINK + " is not a symlink")
    os.remove(MOD_LINK)
    os.symlink(MODS[which], MOD_LINK)
    print("GameData/ProceduralGalaxies ->", os.readlink(MOD_LINK), flush=True)
    windowed()


def windowed():
    """settings.cfg windowed at 1024 x 576 (KSP rewrites it on exit)."""
    path = os.path.join(ksp.root, "settings.cfg")
    text = open(path).read()
    new = re.sub(r"(?m)^FULLSCREEN = .*$", "FULLSCREEN = False", text)
    new = re.sub(r"(?m)^SCREEN_RESOLUTION_WIDTH = .*$", "SCREEN_RESOLUTION_WIDTH = 1024", new)
    new = re.sub(r"(?m)^SCREEN_RESOLUTION_HEIGHT = .*$", "SCREEN_RESOLUTION_HEIGHT = 576", new)
    if new != text:
        open(path, "w").write(new)
        print("settings.cfg set windowed 1024 x 576", flush=True)


def case_launch():
    from kab import instances as I
    windowed()
    if I.host_pids(ksp):
        print("already running", flush=True)
        return
    print("launching", ksp.root, "build", BUILD, flush=True)
    if not I.launch(ksp, wait=600):
        raise SystemExit("the bridge did not come up")


def case_quit():
    from kab import instances as I
    if not I.host_pids(ksp):
        return
    if state().get("gameLoaded"):
        to_menu(save=False)
    try:
        ksp.act("actions/quit", {"save": False})
    except Exception as e:
        print("quit:", e, flush=True)
    for _ in range(60):
        time.sleep(2)
        if not I.host_pids(ksp):
            print("KSP closed", flush=True)
            return
    raise SystemExit("KSP did not close")


def case_setup():
    if BUILD != "main":
        raise SystemExit("setup makes the pre-wave-0 save: main's build only (installed: %s)" % BUILD)
    R.clear()
    to_menu(save=False)
    copy_save(os.path.join(saves_dir(), BASE), PRE)
    ksp.load_save(PRE, scene="TRACKSTATION")
    time.sleep(8)
    guard(PRE)
    log("galaxy", pg("/galaxy", {"seed": SEED}))
    # SFW0-park on PG 420.0.-2-300 c I (group 1), then parked when 643 replaces its system there.
    log("park.load", materialize(PARK_SYS, 1))
    log("park.landed", land(PARKED_VESSEL, SLOT_PARK, 12.0, 40.0))
    log("park.ground", ground(1)[0])
    log("park.parkedBy", materialize(CLOUD_SYS, 1))
    # The lava world: SFW0-glow at a glowing spot by midnight, SFW0-day on its day side; SFW0-e on e.
    log("lava.load", materialize(LAVA_SYS, 0))
    g = next((x for x in pg("/glow").get("slots") or [] if x["slot"] == "PGSlot%02d" % SLOT_LAVA), {})
    log("lava.glow", g)
    to_sc(save=True)
    spot = pg("/glow-spot", {"slot": SLOT_LAVA, "lat": g.get("midnightLat", 0), "lon": g.get("midnightLon", 0), "radiusDeg": 25, "min": 0.6})
    log("lava.spot", spot)
    lat, lon = (spot["lat"] + 0.02, spot["lon"]) if spot.get("ok") else (g.get("midnightLat", 0), g.get("midnightLon", 0))
    log("glow.landed", land("SFW0-glow", SLOT_LAVA, round(lat, 4), round(lon, 4)))
    noon_lat, noon_lon = -g.get("midnightLat", 0), ((g.get("midnightLon", 0) + 180 + 180) % 360) - 180
    log("day.landed", land("SFW0-day", SLOT_LAVA, round(noon_lat + 8, 4), round(noon_lon + 35, 4)))
    log("e.landed", land("SFW0-e", SLOT_E, 20.0, 30.0))
    to_ts(save=True)
    log("galaxyState", {k: galaxy().get(k) for k in ("currentSystem", "groups", "parkedCount", "parked")})
    log("vessels", {n: {k: v.get(k) for k in ("pid", "persistentId", "body", "situation", "lat", "lon", "alt")} for n, v in vessels().items()
                    if n.startswith("SFW0")})
    log("ut", state().get("ut"))
    to_menu(save=True)
    dst = frozen()
    if os.path.isdir(dst):
        shutil.rmtree(dst)
    shutil.copytree(os.path.join(saves_dir(), PRE), dst, ignore=shutil.ignore_patterns("*.kabbackup-*", "Backup", "quicksave*"))
    log("frozen", {"path": dst, "pins": pins_of(os.path.join(dst, "persistent.sfs"))})
    write("setup")


def saved_vessels(path):
    """name -> (lat, lon, alt, sit) of a save's vessels: the flight state's and the parked ones (PARKED/SYSTEM)."""
    root = parse_cfg(open(path).read())
    fs = node(node(root, "GAME"), "FLIGHTSTATE")
    vs = list(nodes(fs, "VESSEL"))
    g = galaxy_node(path)
    p = node(g, "PARKED") if g else None
    for s in nodes(p, "SYSTEM") if p else []:
        vs += [dict(v, parked=value(s, "id")) for v in nodes(s, "VESSEL")]
    out = {}
    for v in vs:
        out[value(v, "name")] = {"lat": float(value(v, "lat")), "lon": float(value(v, "lon")), "alt": float(value(v, "alt")), "sit": value(v, "sit"),
                                 "parkedUnder": v.get("parked")}
    return out


def case_ground():
    R.clear()
    R["build"] = BUILD
    name = "sfw0g-" + BUILD
    copy_save(frozen(), name)
    mark = ksp.mark("sfw0-ground-" + BUILD)
    load(name)
    R["loadedUt"] = state().get("ut")
    # A save straight after the load: the pins as this build read them from a save made before wave 0.
    log("loadedSave", save_file("loaded"))
    log("loadedPins", pins_of(R["loadedSave"]))
    saved = saved_vessels(os.path.join(frozen(), "persistent.sfs"))
    R["saved"] = {n: saved.get(n) for n in VESSELS + (PARKED_VESSEL,)}
    grids = {}
    for s in solid_slots():
        grids[s] = terrain_grid(s)
    log("grids.loaded", {s: {k: g.get(k) for k in ("body", "points", "digest", "worstDifference")} for s, g in grids.items()})
    R["gridHeights"] = {s: g.get("heights") for s, g in grids.items()}
    at = {}
    for n, slot in (("SFW0-glow", SLOT_LAVA), ("SFW0-day", SLOT_LAVA), ("SFW0-e", SLOT_E)):
        at[n] = terrain_at(slot, saved[n]["lat"], saved[n]["lon"])
    for n in VESSELS:
        m = measure(n, BODY_OF[n])
        m["groundAtSaved"] = at[n]
        log("measure." + n, m)
    # SFW0-park: its system loaded back into group 1 (generated again at the pin it was parked with).
    log("park.load", materialize(PARK_SYS, 1))
    g = terrain_grid(SLOT_PARK)
    R["gridHeights"][SLOT_PARK] = g.get("heights")
    log("grids.park", {k: g.get(k) for k in ("body", "points", "digest", "worstDifference")})
    at_p = terrain_at(SLOT_PARK, saved[PARKED_VESSEL]["lat"], saved[PARKED_VESSEL]["lon"])
    m = measure(PARKED_VESSEL, BODY_OF[PARKED_VESSEL])
    m["groundAtSaved"] = at_p
    log("measure." + PARKED_VESSEL, m)
    # Parked again (643 back in group 1), saved, the main menu, loaded, saved: the pins written by this build.
    log("park.again", materialize(CLOUD_SYS, 1))
    to_ts(save=True)
    log("parkedSave", save_file("parked"))
    to_menu(save=True)
    load(name)
    log("endSave", save_file("end"))
    log("endPins", pins_of(R["endSave"]))
    log("errors", errors_since(mark))
    for n in VESSELS + (PARKED_VESSEL,):
        m = R["measure." + n]
        d = m["altitude"] - saved[n]["alt"]
        verdict("ground.%s.settled" % n, m["situation"] == "LANDED" and not m["settle"].get("unsettled") and m.get("groundRay") is not None,
                "%s, settled in %s s, ground ray %s" % (m["situation"], m["settle"].get("settleS"), m.get("groundRay")))
        R.setdefault("altVsSaved", {})[n] = d
        h = m["held"]
        verdict("ground.%s.heldWhereSaved" % n, all(h["packed"]) and not m["rails"]["lostRace"] and abs(h["altitude"] - saved[n]["alt"]) <= ALT_TOL,
                "on rails: altitude %.4f (saved %.4f), PQS height under it %.4f, collider %.4f m below its centre of mass; settled %.4f (%+.4f m)" % (
                    h["altitude"], saved[n]["alt"], h["terrainAlt"], h["groundRay"], m["altitude"], d))
    verdict("ground.noExceptionsOurs", not R["errors"].get("oursExceptions"), [e["line"] for e in R["errors"].get("oursExceptions", [])][:4])
    write("ground")
    to_menu(save=False)


def case_mapper6():
    if BUILD != "sf":
        raise SystemExit("mapper6 runs on the wave-0 build (installed: %s)" % BUILD)
    R.clear()
    R["build"] = BUILD
    src = os.path.join(BOUT, "sfw0g-sf-end.sfs")
    if not os.path.isfile(src):
        raise SystemExit("run ground on the wave-0 build first (" + src + ")")
    name = "sfw0m6"
    to_menu(save=False)
    copy_save(frozen(), name)
    text = open(src).read()
    # Group 0's MATERIALIZED (the lava system, holding SFW0-glow, -day and -e): mapperVersion 5 -> 6, by hand.
    m = re.search(r"\n(\t+)MATERIALIZED\n\1\{\n\t+system = " + re.escape(LAVA_SYS) + r"\n(?:.*\n)*?\t+mapperVersion = 5\n", text)
    if not m:
        raise SystemExit("no MATERIALIZED " + LAVA_SYS + " with mapperVersion = 5 in " + src)
    edited = text[:m.start()] + m.group(0).replace("mapperVersion = 5", "mapperVersion = 6") + text[m.end():]
    path = os.path.join(saves_dir(), name, "persistent.sfs")
    open(path, "w").write(edited)
    shutil.copy2(path, os.path.join(BOUT, "sfw0m6-edited.sfs"))
    log("edited", pins_of(path))
    mark = ksp.mark("sfw0-mapper6")
    load(name)
    log("loadedPins", pins_of(save_file("loaded")))
    grids0 = {s: terrain_grid(s) for s in (SLOT_LAVA, SLOT_E)}
    log("grids.stored", {s: g.get("digest") for s, g in grids0.items()})
    spots = saved_vessels(path)
    slot_of = {"SFW0-e": SLOT_E, "SFW0-day": SLOT_LAVA}
    before = {}
    for n in slot_of:
        # Kept on rails and left unsaved: parked below exactly where the edited save has it.
        before[n] = measure(n, BODY_OF[n], release=False)
        before[n]["groundAtSaved"] = terrain_at(slot_of[n], spots[n]["lat"], spots[n]["lon"])
    log("before", before)
    # Park: another system into group 0 parks the lava system's vessels with the stored pin (surface 4, mapper 6). Left
    # without saving, so they are parked where the edited save has them.
    to_ts(save=False)
    log("other.load", materialize(OTHER_SYS, 0))
    to_ts(save=True)
    log("parkedPins", pins_of(save_file("parked")))
    to_menu(save=True)
    load(name)
    log("reloadedPins", pins_of(save_file("reloaded")))
    # The lava system loaded again: generated with the parked pin, mapper 6 unsupported here, so mapper 5.
    log("lava.load", materialize(LAVA_SYS, 0))
    grids1 = {s: terrain_grid(s) for s in (SLOT_LAVA, SLOT_E)}
    log("grids.regenerated", {s: g.get("digest") for s, g in grids1.items()})
    after = {}
    for n in slot_of:
        after[n] = measure(n, BODY_OF[n])
        after[n]["groundAtSaved"] = terrain_at(slot_of[n], spots[n]["lat"], spots[n]["lon"])
    log("after", after)
    to_ts(save=True)
    log("endPins", pins_of(save_file("end")))
    log("errors", errors_since(mark))
    pk = next((p for p in R["parkedPins"]["parked"] if p["system"] == LAVA_SYS), {})
    rp = next((p for p in R["reloadedPins"]["parked"] if p["system"] == LAVA_SYS), {})
    verdict("mapper6.loadedKeeps6", any(x["system"] == LAVA_SYS and x["mapperVersion"] == "6" for x in R["loadedPins"]["materialized"]),
            R["loadedPins"]["materialized"])
    verdict("mapper6.parkedPin", pk.get("mapperVersion") == "6" and pk.get("surfaceVersion") == "4" and len(pk.get("vessels") or []) == 3, pk)
    verdict("mapper6.parkedPinAfterReload", rp.get("mapperVersion") == "6" and rp.get("surfaceVersion") == "4", rp)
    em = next((x for x in R["endPins"]["materialized"] if x["system"] == LAVA_SYS), {})
    verdict("mapper6.regeneratedAt5", em.get("mapperVersion") == "5" and not any(p["system"] == LAVA_SYS for p in R["endPins"]["parked"]), em)
    verdict("mapper6.sameTerrain", all(grids0[s]["digest"] == grids1[s]["digest"] for s in grids0),
            {s: (grids0[s]["digest"], grids1[s]["digest"]) for s in grids0})
    for n in before:
        # Parked where the edited save has it (never off rails, never saved), so after the regeneration it is on rails at the
        # same spot: the same altitude, and the regenerated ground under it must be the stored one.
        hb, ha = before[n]["held"], after[n]["held"]
        dh = {k: ha[k] - hb[k] for k in ("altitude", "terrainAlt", "groundRay")}
        d = after[n]["altitude"] - before[n]["altitude"]
        # The collider ray starts at the vessel's centre of mass, which on rails moves a few cm between loads (see ALT_TOL).
        verdict("mapper6.%s.sameGround" % n, after[n]["situation"] == "LANDED" and after[n]["groundAtSaved"] == before[n]["groundAtSaved"] and
                abs(dh["altitude"]) <= ALT_TOL and abs(dh["terrainAlt"]) <= ALT_TOL and ha["rayHit"]["name"] == hb["rayHit"]["name"],
                "on rails, stored -> regenerated: altitude %.4f -> %.4f, PQS ground %.4f -> %.4f (%+.6f m), collider ray %.4f -> %.4f; "
                "field height at the saved spot %s -> %s; then let go: %s, settled at %.4f (%+.4f m; physics)" % (
                    hb["altitude"], ha["altitude"], hb["terrainAlt"], ha["terrainAlt"], dh["terrainAlt"], hb["groundRay"], ha["groundRay"],
                    before[n]["groundAtSaved"]["fieldHeight"], after[n]["groundAtSaved"]["fieldHeight"], after[n]["situation"], after[n]["altitude"], d))
    verdict("mapper6.noExceptions", not R["errors"].get("exceptions"), [e["line"] for e in R["errors"].get("exceptions", [])][:4])
    write("mapper6")
    to_menu(save=False)


CAMS = {  # vessel -> [(view, heading, pitch, distance)]
    "SFW0-glow": [("glow-near", 0, 10, 30), ("glow-wide", 120, 25, 120)],
    "SFW0-day": [("day-near", 30, 12, 25), ("day-wide", 200, 30, 150)],
    "SFW0-e": [("e-near", 30, 12, 25), ("e-wide", 200, 30, 150)],
}
MAP_CAMS = [("clouds-d-h35", 41, 2.6, 35, 15), ("clouds-d-h200", 41, 2.6, 200, 15), ("clouds-c-h35", 50, 2.6, 35, 15),
            ("lava-night", SLOT_LAVA, 4, 180, 10)]
FLY_WAIT = 40          # s from the flight scene to the first camera (terrain, ground map, rocks)
UT_STEP = 900          # s of game time between the planned clocks of the pictures
HOLD = 500000          # physics ticks of stock's unpack hold: the vessel stays on rails for the whole visit
VIEW_AT = 150          # s after the planned clock of a flight: its first picture (the flight starts at about +10 s)
VIEW_STEP = 30         # s between pictures of one visit


def scatter_of(slot):
    return next((x for x in pg("/scatter").get("slots") or [] if x.get("slot") == "PGSlot%02d" % slot), {})


def fly_on_rails(name, keep=15.0):
    """Flies `name` and keeps every loaded vessel on rails: /travel/probe/pack (stock's unpack hold) asked every frame or
    two from the moment the flight scene answers, for `keep` s. A vessel that never went off rails stays exactly where the
    save has it, so the camera that follows it is where it was in the other build. `lostRace` lists vessels the hold found
    already off rails (packed again where physics had moved them)."""
    import threading
    to_ts(save=False)
    calls, lost, stop, first = [0], [], [False], []

    def poll():
        while not stop[0]:
            try:
                r = _pg("/travel/probe/pack", {"hold": HOLD})
                if r.get("ok"):
                    calls[0] += 1
                    if not first:
                        first.append(time.time())
                    lost.extend(r.get("packed") or [])
                    if time.time() - first[0] > keep:
                        return
            except Exception:
                pass
            time.sleep(0.03)

    th = threading.Thread(target=poll, daemon=True)
    th.start()
    fly(name)
    th.join(timeout=keep + 60)
    stop[0] = True
    return {"holdCalls": calls[0], "lostRace": lost}


def ground_map_idle(timeout=60):
    """/tex/groundmap until nothing is queued or running (the close-up ground map baked around the camera)."""
    t0, g = time.time(), {}
    while time.time() - t0 < timeout:
        g = pg("/tex/groundmap")
        if not g.get("queued") and not g.get("running") and not any(l.get("pending") for l in g.get("levels") or []):
            break
        time.sleep(1)
    g["waitS"] = round(time.time() - t0, 1)
    g.pop("levels", None)
    return g


def clock_shots(view, ut, row):
    """The clock set to `ut` (every loaded vessel on rails, or the Tracking Station), then three pictures: a and b in
    frames right after the jump has been drawn (0.3 s), c a second later. Across builds a is compared with a and b with b
    (the same clock to a frame or two); a/b and a/c within a build are the floor: a frame, and a second, of the clock."""
    r = tp("skip", {"ut": repr(float(ut))})
    if not r.get("ok") and scene_now() == "FLIGHT":
        tp("pack", {"hold": HOLD})
        r = tp("skip", {"ut": repr(float(ut))})
    time.sleep(0.3)
    shot(view + "-a")
    shot(view + "-b")
    time.sleep(1)
    shot(view + "-c")
    row[view] = {"skip": {k: r.get(k) for k in ("ok", "reason", "from", "to")}, "utAfterC": state().get("ut")}


def saved_ut(path):
    return float(value(node(node(parse_cfg(open(path).read()), "GAME"), "FLIGHTSTATE"), "UT"))


def case_looks(run=""):
    """`run` "" (shots/, sfwave0-looks.json) or "2" (shots2/, sfwave0-looks2.json): the same round from a fresh load of
    the save, the control for what differs between two loads of the same build."""
    R.clear()
    R["build"] = BUILD
    R["run"] = run
    SHOTS[0] = "shots" + run
    name = "sfw0l-" + BUILD
    copy_save(frozen(), name)
    mark = ksp.mark("sfw0-looks%s-%s" % (run, BUILD))
    load(name)
    # Every clock is counted from the save's UT, so both builds and both runs take each picture at the same UT.
    ut0 = saved_ut(os.path.join(frozen(), "persistent.sfs"))
    R["ut0"] = ut0
    R["utAtLoad"] = state().get("ut")
    slots = {"SFW0-glow": SLOT_LAVA, "SFW0-day": SLOT_LAVA, "SFW0-e": SLOT_E}
    for i, (vessel, views) in enumerate(CAMS.items()):
        # The flight starts a few seconds after T (load time); the pictures are at T + VIEW_AT + VIEW_STEP j, small jumps
        # on rails (a long one heats the parts on rails until they glow).
        t_i = ut0 + UT_STEP * (i + 1)
        to_ts(save=False)
        row = {"clock": {k: v for k, v in skip_to(t_i).items() if k in ("ok", "reason", "from", "to")}}
        row["rails"] = fly_on_rails(vessel)
        hide_ui(True)
        time.sleep(FLY_WAIT)
        row["groundMapIdle"] = ground_map_idle()
        row.update({"ground": ground(1)[0], "glow": pg("/glow"), "scatter": scatter_of(slots[vessel]),
                    "pqs": ((slot_row(slots[vessel]).get("pqs") or {}).get("terrain") or {})})
        for j, (view, h, p, d) in enumerate(views):
            row[view + ".camera"] = pg("/flight-camera", {"headingDeg": h, "pitchDeg": p, "distance": d})
            time.sleep(4)
            ground_map_idle(20)
            clock_shots(view, t_i + VIEW_AT + VIEW_STEP * j, row)
        row["groundEnd"] = ground(1)[0]
        row["groundMap"] = pg("/tex/groundmap")
        row["groundMap"].pop("levels", None)
        row["scatterAfter"] = scatter_of(slots[vessel])
        hide_ui(False)
        log("flight." + vessel, row)
    to_ts(save=False)
    t_map = ut0 + UT_STEP * (len(CAMS) + 1)
    maps = {"clock": {k: v for k, v in skip_to(t_map).items() if k in ("ok", "reason", "from", "to")}}
    hide_ui(True)
    for j, (view, slot, radii, h, p) in enumerate(MAP_CAMS):
        maps[view + ".camera"] = pg("/map-camera", {"body": "PGSlot%02d" % slot, "distanceRadii": radii, "headingDeg": h, "pitchDeg": p,
                                                   "sunRelative": "true"})
        time.sleep(3)
        clock_shots(view, t_map + 30 + VIEW_STEP * j, maps)
    hide_ui(False)
    log("map", maps)
    log("clouds", pg("/clouds"))
    log("glowMap", pg("/glow"))
    log("errors", errors_since(mark))
    verdict("looks.noExceptionsOurs", not R["errors"].get("oursExceptions"), [e["line"] for e in R["errors"].get("oursExceptions", [])][:4])
    for v in CAMS:
        r = R["flight." + v]
        verdict("looks.%s.onRails" % v, not r["rails"]["lostRace"] and r["groundEnd"].get("packed") is True, r["rails"])
    write("looks" + run)
    to_menu(save=False)


def case_pqs(rounds=5):
    """PGTerrainMod's quad build time on the lava world: per round its counters zeroed in the Tracking Station, SFW0-day
    flown, 40 s of quad builds around it, then the quads built and their mean build time (/tex/pqs)."""
    R.clear()
    R["build"] = BUILD
    name = "sfw0p-" + BUILD
    copy_save(frozen(), name)
    load(name)
    rows = []
    for i in range(rounds):
        to_ts(save=False)
        pg("/tex/pqs", {"slot": SLOT_LAVA, "reset": "true"})
        fly("SFW0-day")
        time.sleep(40)
        p = pg("/tex/pqs", {"slot": SLOT_LAVA})
        rows.append({"round": i, "quadsBuilt": p.get("quadsBuilt"), "usPerQuad": p.get("quadMeanUs"), "quadNodes": p.get("quadNodes")})
        print("pqs round", i, rows[-1], flush=True)
    to_ts(save=False)
    log("rounds", rows)
    us = sorted(r["usPerQuad"] for r in rows if r["usPerQuad"])
    log("usPerQuad", {"median": us[len(us) // 2] if us else None, "min": us[0] if us else None, "max": us[-1] if us else None})
    write("pqs")
    to_menu(save=False)


# ------------------------------------------------------------------ offline: fields and compare

def load_json(build, case):
    p = os.path.join(OUT, build, "sfwave0-%s.json" % case)
    return json.load(open(p)) if os.path.isfile(p) else None


def case_fields():
    R.clear()
    pre = pins_of(os.path.join(frozen(), "persistent.sfs"))
    log("pre", pre)
    verdict("fields.preHasNoMapperVersion", all(m["mapperVersion"] is None for m in pre["materialized"]) and
            all(p["mapperVersion"] is None for p in pre["parked"]) and any(p["surfaceVersion"] for p in pre["parked"]), pre)
    for b in ("main", "sf"):
        for f in ("loaded", "parked", "end"):
            p = os.path.join(OUT, b, "sfw0g-%s-%s.sfs" % (b, f))
            if os.path.isfile(p):
                log("%s.%s" % (b, f), pins_of(p))
    if "sf.loaded" in R:
        x = R["sf.loaded"]
        verdict("fields.sf.preSaveLoadsAt5", all(m["mapperVersion"] == "5" for m in x["materialized"]) and
                all(p["mapperVersion"] == "5" and p["surfaceVersion"] for p in x["parked"]) and x["parked"], x)
    for f in ("parked", "end"):
        if "sf." + f in R:
            x = R["sf." + f]
            park = next((p for p in x["parked"] if p["system"] == PARK_SYS), {})
            verdict("fields.sf.%s.parkedSystem" % f, park.get("surfaceVersion") == "4" and park.get("mapperVersion") == "5", park)
            verdict("fields.sf.%s.materialized" % f, x["materialized"] and all(m["mapperVersion"] == "5" for m in x["materialized"]), x["materialized"])
    if "main.end" in R:
        x = R["main.end"]
        verdict("fields.main.writesNone", all(m["mapperVersion"] is None for m in x["materialized"]) and all(p["mapperVersion"] is None for p in x["parked"]), x)
    # What a save holds besides the new field: the MATERIALIZED records of both builds, mapperVersion lines removed.
    for f in ("loaded", "parked", "end"):
        a = os.path.join(OUT, "main", "sfw0g-main-%s.sfs" % f)
        b = os.path.join(OUT, "sf", "sfw0g-sf-%s.sfs" % f)
        if os.path.isfile(a) and os.path.isfile(b):
            ta, tb = materialized_text(a), materialized_text(b)
            same = {s: ta.get(s) == tb.get(s) for s in sorted(set(ta) | set(tb))}
            verdict("fields.materializedEqual.%s" % f, all(same.values()), same)
    write_top("fields")


def pixdiff(a, b, k=8, tile=32, r=3):
    """Two pictures compared per pixel (the channels' largest difference, 0-255); as means of k x k blocks; and aligned:
    each tile x tile tile of b against a shifted by up to r px, the best shift kept. A camera a few cm off moves fine
    ground texture by a pixel or two (large per pixel, small per block and once aligned); a change of glow, clouds,
    lighting, rocks or ground colour stays."""
    from PIL import Image
    import numpy as np
    A = np.asarray(Image.open(a).convert("RGB"), dtype=np.float32)
    B = np.asarray(Image.open(b).convert("RGB"), dtype=np.float32)
    if A.shape != B.shape:
        return {"shape": [list(A.shape), list(B.shape)]}
    d = np.abs(A - B)
    m = d.max(axis=2)
    h, w, c = A.shape
    blk = lambda x: x[:h // k * k, :w // k * k].reshape(h // k, k, w // k, k, c).mean(axis=(1, 3))
    mb = np.abs(blk(A) - blk(B)).max(axis=2)
    H, W = (h - 2 * r) // tile, (w - 2 * r) // tile
    best, aligned = None, None
    for dy in range(-r, r + 1):
        for dx in range(-r, r + 1):
            x = np.abs(A[r + dy:r + dy + H * tile, r + dx:r + dx + W * tile] - B[r:r + H * tile, r:r + W * tile]).max(axis=2)
            s = x.reshape(H, tile, W, tile).sum(axis=(1, 3))
            if best is None:
                best, aligned = s, x
            else:
                better = s < best
                best = np.where(better, s, best)
                aligned = np.where(np.repeat(np.repeat(better, tile, 0), tile, 1), x, aligned)
    return {"pixels": int(m.size), "differing": int((m > 0).sum()), "over2": int((m > 2).sum()), "over8": int((m > 8).sum()),
            "maxDiff": int(m.max()), "meanAbs": round(float(d.mean()), 5),
            "blocks": int(mb.size), "blocksOver2": int((mb > 2).sum()), "blocksOver4": int((mb > 4).sum()), "blockMax": round(float(mb.max()), 2),
            "alignedOver8": int((aligned > 8).sum()), "alignedOver24": int((aligned > 24).sum())}


def diff_image(a, b, out):
    from PIL import Image
    import numpy as np
    A = np.asarray(Image.open(a).convert("RGB"), dtype=np.int16)
    B = np.asarray(Image.open(b).convert("RGB"), dtype=np.int16)
    d = np.clip(np.abs(A - B).max(axis=2) * 16, 0, 255).astype(np.uint8)
    Image.fromarray(d).save(out)


def write_top(case):
    path = os.path.join(OUT, "results.json")
    top = json.load(open(path)) if os.path.isfile(path) else {}
    top[case] = dict(R)
    with open(path + ".tmp", "w") as f:
        f.write(json.dumps(top, indent=1, default=str))
    os.replace(path + ".tmp", path)


def case_compare():
    R.clear()
    gm, gs = load_json("main", "ground"), load_json("sf", "ground")
    if gm and gs:
        for n in VESSELS + (PARKED_VESSEL,):
            a, b = gm["measure." + n], gs["measure." + n]
            ha, hb = a["held"], b["held"]
            dh = {k: hb[k] - ha[k] for k in ("altitude", "terrainAlt", "groundRay", "aboveTerrain")}
            d = b["altitude"] - a["altitude"]
            same_ground = a["groundAtSaved"] == b["groundAtSaved"]
            verdict("ground.%s.altitude" % n, abs(dh["altitude"]) <= ALT_TOL and abs(dh["terrainAlt"]) <= ALT_TOL and b["situation"] == "LANDED" and
                    all(hb["packed"]) and (ha.get("rayHit") or {}).get("name") == (hb.get("rayHit") or {}).get("name"),
                    "on rails (main / wave 0): altitude %.4f / %.4f, PQS ground %.4f / %.4f (%+.6f m), collider ray %.4f / %.4f (%+.6f m); "
                    "settled %.4f / %.4f (%+.4f m; physics); saved %.4f" % (
                        ha["altitude"], hb["altitude"], ha["terrainAlt"], hb["terrainAlt"], dh["terrainAlt"], ha["groundRay"], hb["groundRay"],
                        dh["groundRay"], a["altitude"], b["altitude"], d, gm["saved"][n]["alt"]))
            verdict("ground.%s.sameGroundAtSavedSpot" % n, same_ground, {"main": a["groundAtSaved"], "sf": b["groundAtSaved"]})
            R.setdefault("altitudes", {})[n] = {"heldMain": ha, "heldSf": hb, "heldDelta": dh, "settledMain": a["altitude"], "settledSf": b["altitude"],
                                                "settledDelta": d, "saved": gm["saved"][n]["alt"], "groundAtSaved": a["groundAtSaved"]}
        hm, hs = gm.get("gridHeights") or {}, gs.get("gridHeights") or {}
        for s in sorted(set(hm) | set(hs), key=int):
            verdict("ground.grid.slot%s" % s, hm.get(s) is not None and hm.get(s) == hs.get(s),
                    "%s points, identical %s" % (len(hm.get(s) or []), hm.get(s) == hs.get(s)))
        pa, pb = gm.get("grids.park") or {}, gs.get("grids.park") or {}
        verdict("ground.grid.parkedSystemRestored", pa.get("digest") is not None and pa.get("digest") == pb.get("digest"),
                "%s: digest %s / %s" % (pa.get("body"), pa.get("digest"), pb.get("digest")))
    lm, ls = load_json("main", "looks"), load_json("sf", "looks")
    if lm and ls:
        cdir = os.path.join(OUT, "compare")
        os.makedirs(cdir, exist_ok=True)
        views = [v for vs in CAMS.values() for v, _, _, _ in vs] + [v for v, _, _, _, _ in MAP_CAMS]
        metrics = ("over8", "blocksOver4", "alignedOver8")
        for v in views:
            sh = lambda b, run="", x="a": os.path.join(OUT, b, "shots" + run, "%s-%s.png" % (v, x))
            if not (os.path.isfile(sh("main")) and os.path.isfile(sh("sf"))):
                continue
            # Across builds: each load of main against each load of the wave-0 build (looks and looks2: same save, camera
            # and clock). Within a build, the controls: its two loads, and one frame (a/b) and one second (a/c) of clock.
            runs = {b: [x for x in ("", "2") if os.path.isfile(sh(b, x))] for b in ("main", "sf")}
            cross = {"main%s.vs.sf%s" % (x or "1", y or "1"): pixdiff(sh("main", x), sh("sf", y)) for x in runs["main"] for y in runs["sf"]}
            cross["main.vs.sf.b"] = pixdiff(sh("main", "", "b"), sh("sf", "", "b"))
            within = {}
            for b in ("main", "sf"):
                if len(runs[b]) == 2:
                    within[b + ".load1.vs.load2"] = pixdiff(sh(b), sh(b, "2"))
                within[b + ".a.vs.b"] = pixdiff(sh(b), sh(b, "", "b"))
                within[b + ".a.vs.c"] = pixdiff(sh(b), sh(b, "", "c"))
            if cross["main1.vs.sf1"].get("differing"):
                diff_image(sh("main"), sh("sf"), os.path.join(cdir, "%s-main-vs-sf-x16.png" % v))
            for b in ("main", "sf"):
                if len(runs[b]) == 2:
                    diff_image(sh(b), sh(b, "2"), os.path.join(cdir, "%s-%s-load1-vs-load2-x16.png" % (v, b)))
            exact = any(x.get("differing") == 0 for x in cross.values())
            lo = {m: min(x[m] for x in cross.values()) for m in metrics}
            hi = {m: max(x[m] for x in within.values()) for m in metrics}
            # Any cross pair above the worst within-build pair, for the report (looked at by hand: where, and whether
            # it is the same kind of difference as between two loads).
            above = [{"pair": k, "metric": m, "value": x[m], "noise": hi[m]} for k, x in cross.items() for m in metrics if x[m] > hi[m]]
            R.setdefault("pixels", {})[v] = {"across": cross, "within": within, "aboveNoise": above}
            if above:
                print("NOTE looks.%s: above the worst within-build pair: %s" % (v, above), flush=True)
            verdict("looks.%s.pixels" % v, exact or all(lo[m] <= hi[m] for m in metrics),
                    "main vs wave 0 (a, first loads): %s px differ, %s over 8, %s of %s 8x8 blocks over 4, %s over 8 once aligned; "
                    "best of %d cross pairs %s; worst within a build %s (two loads of main: %s; of wave 0: %s)" % (
                        cross["main1.vs.sf1"]["differing"], cross["main1.vs.sf1"]["over8"], cross["main1.vs.sf1"]["blocksOver4"],
                        cross["main1.vs.sf1"]["blocks"], cross["main1.vs.sf1"]["alignedOver8"], len(cross), lo, hi,
                        {m: (within.get("main.load1.vs.load2") or {}).get(m) for m in metrics},
                        {m: (within.get("sf.load1.vs.load2") or {}).get(m) for m in metrics}))
        R["numbers"] = looks_numbers(lm, ls)
    pm, ps = load_json("main", "pqs"), load_json("sf", "pqs")
    if pm and ps:
        R["pqs"] = {"main": [(r["quadsBuilt"], r["usPerQuad"]) for r in pm["rounds"]], "sf": [(r["quadsBuilt"], r["usPerQuad"]) for r in ps["rounds"]],
                    "medianMain": pm["usPerQuad"]["median"], "medianSf": ps["usPerQuad"]["median"]}
        a, b = pm["usPerQuad"]["median"], ps["usPerQuad"]["median"]
        spread = max(pm["usPerQuad"]["max"] - pm["usPerQuad"]["min"], ps["usPerQuad"]["max"] - ps["usPerQuad"]["min"])
        verdict("pqs.sameQuadTime", a and b and abs(b - a) <= max(spread, 0.05 * a),
                "median us per quad: main %.1f, wave 0 %.1f (%+.1f %%); spread within a build %.1f us" % (a, b, 100 * (b - a) / a, spread))
    write_top("compare")


def looks_numbers(lm, ls):
    """Dev-route numbers of the looks round that do not depend on timing, per build: each must be equal. (Counts of
    quads, rocks and pebble cells built depend on frame timing and are left out.)"""
    out = {}
    sub = lambda d, keys: {k: (d or {}).get(k) for k in keys}
    for v in CAMS:
        a, b = lm.get("flight." + v) or {}, ls.get("flight." + v) or {}
        pick = lambda r: {
            "groundOnRails": sub(r.get("ground"), ("body", "situation", "packed", "altitude", "terrainAlt")),
            "colliderUnder": sub((r.get("ground") or {}).get("rayHit"), ("name", "quadLevel", "quadSphere")),
            "terrain": sub(r.get("pqs"), ("field", "minHeight", "maxHeight", "biomes", "style", "version", "features", "landforms", "featureProbes", "ocean")),
            "glow": [sub(x, ("slot", "overlayFade", "terrainFade", "pqsActive", "farShown")) for x in (r.get("glow") or {}).get("slots") or []],
            "groundMap": sub(r.get("groundMap"), ("enabled", "status", "body", "face", "size", "texelM", "levelCount", "supersampleFromLevel", "neededLevel")),
            "scatter": sub(r.get("scatterAfter"), ("slot", "asset", "style", "density")),
            # (biomeSamples, cellsBuilt and rocksBuilt count up over the PQS mod's life, under a time budget: left out.)
            "rockFields": sub((r.get("scatterAfter") or {}).get("rockFields"), ("max", "plainColour", "rockFamily", "dustFamily", "textures")),
        }
        pa, pb = pick(a), pick(b)
        out[v] = {"main": pa, "sf": pb, "equal": {k: pa[k] == pb[k] for k in pa}}
        verdict("looks.numbers." + v, all(out[v]["equal"].values()), {k: x for k, x in out[v]["equal"].items()})
    lay = lambda r: [sub(x, ("slot", "kind", "coverage", "altitude", "opacity", "fade")) for x in (r.get("clouds") or {}).get("layers") or []]
    ca, cb = lay(lm), lay(ls)
    out["clouds"] = {"main": ca, "sf": cb, "equal": ca == cb}
    verdict("looks.numbers.clouds", ca == cb, ca)
    return out


CASES = {"setup": case_setup, "ground": case_ground, "mapper6": case_mapper6, "looks": case_looks, "looks2": lambda: case_looks("2"), "pqs": case_pqs,
         "fields": case_fields, "compare": case_compare, "launch": case_launch, "quit": case_quit}

if __name__ == "__main__":
    args = sys.argv[1:]
    if not args:
        raise SystemExit(__doc__)
    print("install", ksp.root, "build", BUILD, "->", os.path.realpath(MOD_LINK), flush=True)
    i = 0
    while i < len(args):
        a = args[i]
        if a == "use":
            case_use(args[i + 1])
            i += 2
            continue
        if a not in CASES:
            raise SystemExit("unknown case " + a)
        CASES[a]()
        i += 1
    print("DONE", flush=True)
