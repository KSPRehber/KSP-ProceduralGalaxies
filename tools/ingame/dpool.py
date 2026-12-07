"""Double pool in game (docs/double-pool-plan.md §7, "In-game tests"), steps 2 to 5, through the dev routes of
src/ProceduralGalaxies/Dev/AgentBridgeHost.cs (/materialize, /park and /restore with a group, /status with galaxy.groups,
galaxy.here, galaxy.lastGroups, galaxy.lastVesselCheck, pool.groups and the star block), TemplateProbe.cs (/verify-applied,
/probe-focus), TravelProbe.cs (/travel/probe/state, roster, hire, teleport, rename), MapProbe.cs (/gmap, /gmap/view,
/gmap/click, /gmap/handoff, /gmap/load, /gmap/load-group, /gmap/unload, /nav with its where-you-are fields and check,
/target, /focus-vessel) and TravelRoutes.cs (/travel, /travel/plan, /travel/start, /travel/fail, /travel/reskin-path).

Save: pgdouble only (copied from pgtravel when missing; step 0's dpoolmem.py uses it too). The script never loads pgtest or
pgrings and refuses to run while either is loaded. It writes two more files in saves/pgdouble: dpool-a.sfs and dpool-b.sfs.

Writes dpool.json and screenshots (shots/) to PG_TEST_OUT (default tools/ingame/out/dpool). Each check prints PASS or FAIL;
RECORD lines are for a person to judge. Log errors are stored with their first stack frames.

Usage: python3 dpool.py <case> [<case> ...] [--switch-save]
  load-ts   a Tracking Station load into group 1 by dev route: with L in group 0, POST /materialize {star: G, group: 1}. G is
            in group 1 (its star in PGSlot40, its vessels restored); group 0 untouched: its slots' skins, its vessels, its
            parked vessels and its map targets; /verify-applied clean for both groups; the other group's system refused
            (DP4) both ways; /park and /restore per group; G replaced in group 1 by X and back (its vessels parked and
            restored, group 0 untouched each time); the sky: group 1's view built only once the camera looks there (DP10)
  light     in the Tracking Station with L in group 0 and G in group 1: focus Kerbin, then each group's star and a planet of
            each group, and back. Each time Sun.sun and the flare's star are the focused system's star, the flare is set for
            that group's star spec, the luminosity is that group's star's, and the flare's AU follows it
  migrate   v3 saves (the v2 part ran in step 1): with L in group 0 and G in group 1, vessels in both (an orbiter and a landed
            rover are made in group 1 when missing), saved as dpool-a; its GROUP node checked in the file; reloaded: the same
            skins and every vessel confirmed. Then G in group 0 and L in group 1 (both through parking: a system parked out of
            one group comes back in the other), saved as dpool-b. Then dpool-a, dpool-b and dpool-a again loaded over each
            other: each time the groups as the file says, the same skins, every vessel confirmed in its group, none parked
  where     step 3 (P4's D3): with L in group 0 and G in group 1, where you are (/nav: here, the panels' origin, where a trip
            starts, CannotTarget) is Kerbol, L and G as the Tracking Station focuses Kerbin, PGSlot00 and PGSlot40; the galaxy
            map's ring, route and Current start there and both systems carry the "loaded in KSP" marker; in flight in group 1
            it is G, in map view on L's star it is L while a trip still starts from G; in flight in group 0 L; at Kerbin home
  load      step 4: in flight in group 0 (P4T-L-orbit in orbit, then P4T-L-lander landed), from the galaxy map (open, view,
            double-click, no question): X replaces G in group 1 (G's vessels parked, the notice names G and its vessels), then
            G replaces X (its vessels back, no notice). Each time group 0 untouched: its vessels, its slots, the target, the
            active vessel's orbit or landing spot, no sphere of group 0 reset, no PQS restart; revert blocked. Then in the
            Tracking Station by POST /gmap/load (SystemLoader's own path, as the Tracking Station list uses): the empty group,
            then the one holding no vessels, then the one loaded longer ago (with the notice), never the map target's group,
            and the sticky group (Q7) once both are emptied; it ends with L in group 0 and G in group 1, every vessel back
  map       hand-offs into both loaded systems (the map draws each from KSP's bodies, zooming in hands over to KSP's map on
            that group's star, zooming out comes back to it) from the Tracking Station and from flight in group 0; R1
            screenshots from flight in group 0, KSP's map close on group 1's smallest moon and orbiter, and on group 0's as a
            baseline (RECORD: judge jitter and missing lines by eye)
  trips     step 5, with L in group 0 (the plan's Y), G in group 1 (X) and the filler X (S420.0.0/136) loaded nowhere (the
            plan's G, here NEW), flying the crewed traveller DP5-trav (made at Kerbin when missing). Eight trips in a row:
            home -> L, L -> G (an Insert between the groups: 2e13 m), G -> home, home -> L, L -> NEW (a re-skin in scene: NEW
            replaces G in group 1, G's vessels parked, no hop, no reload), NEW -> home, home -> G (a re-skin at home into
            group 1, NEW holding no vessels: G's vessels restored), G -> home. Each: the kind, the groups and what is replaced
            as planned; same pid and persistentId; REF the ProxyStar of the destination's group (or Kerbol) and PG_BODY right,
            live and in the commit save; the orbit equal to the plan to 1e-9; the clock exact; parked and restored counts;
            each group's system after; the group not re-skinned untouched (its vessels, no sphere reset); home vessels
            untouched; the TRAVELLER record (format 3: group, loadedAtDeparture, otherAtDeparture); revert blocked; no
            exceptions or PQS restarts. Then a failure injected at each step reloads pg-before-trip with the world as before:
            backup, pack, skip, insert, commit on L -> G, and backup, pack, park, apply, terrain, restore, skip, insert,
            commit on L -> NEW. Then the gate in group 1: a trip from group 1 is planned; refused with a kerbal on EVA beside
            the vessel, and during time warp. Ends at Kerbin with L in group 0 and G in group 1
Order: load-ts, light, migrate, where, load, map, trips (each sets up what it needs; where, load, map and trips need
p4step2.py's setup vessels in L, P4T2-home at Kerbin, and make the group 1 vessels when missing).
"""
import json, os, re, shutil, sys, time
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out", "dpool"))
os.makedirs(OUT + "/shots", exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg

SAVE = "pgdouble"
SOURCE = "pgtravel"
FORBIDDEN = ("pgtest", "pgrings")
SEED = "92678FBC1719A9CB"
S = lambda s: "G" + SEED + "/S" + s
L = S("420.0.-2/300")       # p4step2's loaded system (3 planets, 1 moon) with the P4T-L- vessels
G = S("420.0.0/2")          # p4step2's other system with solid planets
X = S("420.0.0/1062")       # fillers, to move systems between groups; both hold no vessels in pgdouble (136 has two)
Y = S("420.0.0/0")
GROUP_SIZE = 40             # PoolTable.GroupSize; the script assumes no PG_POOL_SLOTS override
PROXY = {0: "PGSlot00", 1: "PGSlot40"}
G1_ORBIT, G1_ROVER = "DP2-G1-orbit", "DP2-G1-rover"
SWITCH_SAVE = "--switch-save" in sys.argv
CASES = [a for a in sys.argv[1:] if not a.startswith("--")]

R = {}
JSON = os.path.join(OUT, "dpool.json")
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

def status():
    return call("/status")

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

def guard():
    st = ksp.state()
    if st.get("save") in FORBIDDEN:
        raise SystemExit("Refusing: the loaded save is " + str(st.get("save")) + ".")
    ksp.guard_save([SAVE])

def ensure_save():
    saves = os.path.join(ksp.root, "saves")
    if not os.path.isdir(os.path.join(saves, SAVE)):
        if not os.path.isdir(os.path.join(saves, SOURCE)):
            raise SystemExit("No save '" + SOURCE + "' to copy '" + SAVE + "' from.")
        shutil.copytree(os.path.join(saves, SOURCE), os.path.join(saves, SAVE),
                        ignore=shutil.ignore_patterns("*.kabbackup-*", "pg-before-trip*"))
        print("copied saves/" + SOURCE + " to saves/" + SAVE, flush=True)
    st = ksp.state()
    if st.get("gameLoaded") and st.get("save") != SAVE and not SWITCH_SAVE:
        raise SystemExit("The loaded save is " + str(st.get("save")) + ": leave it yourself (or pass --switch-save) first.")
    if st.get("save") != SAVE or not st.get("gameLoaded"):
        if st.get("scene") == "FLIGHT":
            scene("TRACKSTATION", save=False); time.sleep(4)
        ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(6)
    guard()
    to_ts()

def load_file(name):
    """Loads saves/pgdouble/<name>.sfs into the Tracking Station and waits for the pool."""
    if scene_now() == "FLIGHT":
        scene("TRACKSTATION", save=True); time.sleep(4)
    ksp.load_save(SAVE, scene="TRACKSTATION", file=name)
    for _ in range(60):
        try:
            st = status()
            if st.get("scene") == "TRACKSTATION" and st.get("poolReady") and st.get("galaxy"):
                break
        except Exception:
            pass
        time.sleep(2)
    time.sleep(6)
    guard()

ERROR_KEYS = ("Exception", "dT is NaN", "NaN Orbit", " threw: ")

def errors_since(mark, limit=25):
    """Error lines in the log since `mark`, each with its first two stack frames; repeats folded (as p4step2.py)."""
    try:
        text = ksp.log_since(mark)
    except Exception as e:
        return ["log unreadable: %s" % e]
    lines = text.splitlines()
    order, counts = [], {}
    for i, line in enumerate(lines):
        if not (line.startswith("[ERR") or line.startswith("[EXC") or any(k in line for k in ERROR_KEYS)):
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
    return [e for e in errs if "Exception" in e or e.startswith("[EXC")]

def close(a, b, rel=1e-9):
    return a is not None and b is not None and abs(a - b) <= rel * max(abs(b), 1e-300)

def same_sma(a, b):
    """Equal orbit sizes; none on both sides (a landed vessel whose orbit snapshot has no size) is equal too."""
    return (a is None and b is None) or close(a, b, 1e-9)


# ------------------------------------------------------------------ the save file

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

def read_sfs(name):
    """(GalaxyScenario node, {pid: VESSEL node}) of saves/pgdouble/<name>.sfs."""
    path = os.path.join(ksp.root, "saves", SAVE, name + ".sfs")
    root = parse_cfg(open(path, encoding="utf-8", errors="replace").read())
    game = (children(root, "GAME") or [root])[0]
    scen = next((s for s in children(game, "SCENARIO") if value(s, "name") == "GalaxyScenario"), None)
    fs = (children(game, "FLIGHTSTATE") or [None])[0]
    vessels = {value(v, "pid"): v for v in children(fs, "VESSEL")} if fs else {}
    return scen, vessels

def file_groups(scen):
    """Each group's keys as the file holds them: group 0 at the top level, the others in GROUP nodes."""
    out = {}
    for g, node in [(0, scen)] + [(int(value(n, "index") or -1), n) for n in children(scen, "GROUP")]:
        slotmap = children(node, "SLOTMAP")
        mat = children(node, "MATERIALIZED")
        out[g] = {"currentSystem": value(node, "currentSystem"), "loadOrder": value(node, "loadOrder"),
                  "slots": [int(value(s, "index")) for s in children(slotmap[0], "SLOT")] if slotmap else [],
                  "bodySlots": [int(value(b, "slot")) for b in children(mat[0], "BODY")] if mat else [],
                  "materialized": value(mat[0], "system") if mat else None}
    return out

def file_vessels_by_group(vessels, stock_bodies):
    """pid -> group of each pool vessel in the file: by its PG_SLOT, else by its REF (slot = REF - the stock body count)."""
    out = {}
    for pid, v in vessels.items():
        orbit = (children(v, "ORBIT") or [None])[0]
        slot = value(orbit, "PG_SLOT") if orbit else None
        body = value(orbit, "PG_BODY") if orbit else None
        if not body or body.startswith("stock/"):
            continue
        if slot is None and value(orbit, "REF") is not None:
            slot = int(value(orbit, "REF")) - stock_bodies
        if slot is not None and int(slot) >= 0:
            out[pid] = int(slot) // GROUP_SIZE
    return out


# ------------------------------------------------------------------ world snapshots

def galaxy(st=None):
    return (st or status()).get("galaxy") or {}

def groups(st=None):
    return {g["group"]: g for g in galaxy(st).get("groups") or []}

def systems():
    gs = groups()
    return gs.get(0, {}).get("system"), gs.get(1, {}).get("system")

def slot_rows(st, group=None):
    """Every shown slot (of one group, or all): what it shows and its live values."""
    return {s["slot"]: {k: s.get(k) for k in ("live", "saved", "radius", "gravParameter", "soi", "sma", "referenceBody", "mapTarget", "parked")}
            for s in st.get("slots") or [] if (group is None or s.get("group") == group) and not s.get("parked")}

def vessels_by_group(st=None):
    """pid -> {group, name, mainBody, sma, situation} for every vessel in a generated system (/status galaxy.groups:
    the protos by REF outside flight)."""
    out = {}
    for g, info in groups(st).items():
        for v in info.get("vessels") or []:
            out[v["pid"]] = {"group": g, "name": v.get("name"), "mainBody": v.get("body"), "sma": v.get("sma"), "situation": v.get("situation")}
    return out

def parked_by_system(st=None):
    by = {}
    for p in galaxy(st).get("parked") or []:
        by[p.get("system")] = by.get(p.get("system"), 0) + 1
    return by

def verify():
    return call("/verify-applied")

def materialize(star, group, settle=8):
    """POST /materialize into a group; returns (reply, seconds)."""
    to_ts()
    t0 = time.time()
    r = call("/materialize", {"star": star, "group": group})
    took = round(time.time() - t0, 2)
    time.sleep(settle)
    return r, took

def filler(*avoid):
    """X or Y, whichever neither group shows and is not in `avoid`."""
    return next(f for f in (X, Y) if f not in avoid and f not in systems())

def arrange(w0, w1):
    """Group 0 shows w0 and group 1 shows w1, moving systems out of the way through the fillers X and Y (never L or G)."""
    s0, s1 = systems()
    if s0 == w0 and s1 == w1:
        return
    if s1 == w0:
        materialize(filler(w0, w1), 1)
    if systems()[0] == w1:
        materialize(filler(w0, w1), 0)
    if systems()[0] != w0:
        materialize(w0, 0)
    if systems()[1] != w1:
        materialize(w1, 1)
    log("arrange", {"want": [w0, w1], "now": list(systems())})

def first_planet(group, st=None):
    """The first shown solid planet slot of a group (Planet or OceanPlanet role)."""
    for s in (st or status()).get("slots") or []:
        if s.get("group") == group and not s.get("parked") and s.get("role") in ("Planet", "OceanPlanet"):
            return s
    return None

def wait_unpacked(timeout=30):
    t0, a = time.time(), {}
    while time.time() - t0 < timeout:
        a = (status() or {}).get("activeVessel") or {}
        if a.get("packed") is False:
            return a
        time.sleep(1)
    return a

def calm_landed(timeout=120):
    calm = 0
    for _ in range(timeout // 2):
        time.sleep(2)
        v = (status() or {}).get("activeVessel") or {}
        calm = calm + 1 if v.get("situation") == "LANDED" and v.get("packed") is False and (v.get("srfSpeed") or 1) < 0.2 else 0
        if calm >= 3:
            return v
    return (status() or {}).get("activeVessel")

def make_group1_vessels():
    """An orbiter and a landed rover around group 1's first solid planet, when missing (live or parked)."""
    names = {v.get("name") for v in vessels_by_group().values()} | {p.get("name") for p in galaxy().get("parked") or []}
    made = {}
    planet = first_planet(1)
    if planet is None:
        raise RuntimeError("Group 1 shows no solid planet to put vessels around.")
    for name, landed in ((G1_ORBIT, False), (G1_ROVER, True)):
        if name in names:
            continue
        to_sc()
        ksp.launch_craft("Bug-E Buggy", facility="SPH"); time.sleep(8)
        pg("/orbit-planet-slot", {"slot": planet["slot"]}); time.sleep(6)
        wait_unpacked()
        v = None
        if landed:
            pg("/land-on-planet-slot", {"slot": planet["slot"], "lat": 7, "lon": 23, "height": 10})
            ksp.group("brakes", True)
            v = calm_landed()
        made[name] = {"pid": tp("rename", {"name": name}).get("pid"), "slot": planet["slot"],
                      "situation": (v or (status() or {}).get("activeVessel") or {}).get("situation")}
        to_ts(save=True)
    log("group1Vessels", {"made": made, "planet": planet.get("internalName")})
    return made


# ------------------------------------------------------------------ load-ts

def load_ts():
    """A Tracking Station load into group 1 by dev route; group 0 untouched."""
    ensure_save()
    # L in group 0, and anything but G in group 1, so that G's load below is a real load.
    if systems()[1] in (L, G):
        materialize(filler(L, G), 1)
    if systems()[0] != L:
        materialize(L, 0)
    st0 = status()
    g0_slots = slot_rows(st0, 0)
    g0_vessels = {p: v for p, v in vessels_by_group().items() if v["group"] == 0}
    parked0 = parked_by_system(st0)
    v0 = verify()
    log("loadts.before", {"systems": list(systems()), "group0Slots": len(g0_slots), "group0Vessels": len(g0_vessels),
                          "parked": parked0, "verifyProblems": v0.get("problems")})
    verdict("loadts.before.group0", groups(st0)[0].get("system") == L and g0_slots, "group 0 shows %s" % groups(st0)[0].get("system"))

    mark = ksp.mark("dpool-loadts")
    r, took = materialize(G, 1)
    st = status()
    gs = groups(st)
    errs = errors_since(mark)
    log("loadts.load", {"reply": r, "seconds": took, "groups": gs, "pool": (st.get("pool") or {}).get("groups"), "errors": errs})
    verdict("loadts.ok", r.get("ok") and r.get("group") == 1, r.get("message") or r.get("reason"))
    proxy1 = next((s for s in st.get("slots") or [] if s.get("internalName") == PROXY[1]), {})
    verdict("loadts.group1", gs[1].get("system") == G and proxy1.get("live") == G and not proxy1.get("parked"),
            "group 1 %s, PGSlot40 shows %s" % (gs[1].get("system"), proxy1.get("live")))
    shown1 = slot_rows(st, 1)
    verdict("loadts.group1Slots", len(shown1) == gs[1].get("bodies") and all(40 <= s < 80 for s in shown1)
            and all(v.get("mapTarget") for v in shown1.values()),
            "%d shown of %s bodies; not map targets: %s" % (len(shown1), gs[1].get("bodies"), [s for s, v in shown1.items() if not v.get("mapTarget")]))
    after0 = slot_rows(st, 0)
    diff0 = [s for s in set(g0_slots) | set(after0) if g0_slots.get(s) != after0.get(s)]
    verdict("loadts.group0Skins", not diff0, "changed group 0 slots: %s" % diff0[:6])
    verdict("loadts.group0MapTargets", all(after0.get(s, {}).get("mapTarget") == g0_slots[s].get("mapTarget") for s in g0_slots),
            [s for s in g0_slots if after0.get(s, {}).get("mapTarget") != g0_slots[s].get("mapTarget")])
    now0 = {p: v for p, v in vessels_by_group().items() if v["group"] == 0}
    vdiff = [p for p in set(g0_vessels) | set(now0) if (g0_vessels.get(p) or {}).get("mainBody") != (now0.get(p) or {}).get("mainBody")
             or not same_sma((now0.get(p) or {}).get("sma"), (g0_vessels.get(p) or {}).get("sma"))]
    verdict("loadts.group0Vessels", not vdiff and len(now0) == len(g0_vessels), "%d before, %d after; differ: %s" % (len(g0_vessels), len(now0), vdiff[:4]))
    parked1 = parked_by_system(st)
    verdict("loadts.group0Parked", parked1.get(L, 0) == parked0.get(L, 0), "L parked %s -> %s" % (parked0.get(L, 0), parked1.get(L, 0)))
    verdict("loadts.group1Restored", parked1.get(G, 0) == 0, "G still parked: %s" % parked1.get(G, 0))
    v1 = verify()
    verdict("loadts.verify", not v1.get("problems") and len(v1.get("groups") or []) == 2,
            "%s; groups %s" % ((v1.get("problems") or [])[:4], [(g.get("group"), g.get("system")) for g in v1.get("groups") or []]))
    verdict("loadts.noExceptions", not exceptions(errs), exceptions(errs)[:3])
    shot("loadts-group1")

    # DP4: a system the other group shows is refused, and nothing changes.
    before = slot_rows(status())
    ra = call("/materialize", {"star": L, "group": 1})
    rb = call("/materialize", {"star": G, "group": 0})
    time.sleep(3)
    verdict("loadts.dp4", ra.get("ok") is False and rb.get("ok") is False and slot_rows(status()) == before and systems() == (L, G),
            "L into 1: %s; G into 0: %s" % (ra.get("reason") or ra.get("message"), rb.get("reason") or rb.get("message")))

    # /park and /restore per group: group 1's vessels only.
    g1 = {p for p, v in vessels_by_group().items() if v["group"] == 1}
    pk = call("/park", {"group": 1}); time.sleep(2)
    mid = vessels_by_group()
    rs = call("/restore", {"group": 1}); time.sleep(2)
    end = vessels_by_group()
    log("loadts.parkRestore", {"park": pk, "restore": rs, "group1Before": len(g1)})
    verdict("loadts.parkGroup1", pk.get("ok") and not any(v["group"] == 1 for v in mid.values())
            and {p for p, v in mid.items() if v["group"] == 0} == set(now0), pk.get("message") or pk.get("reason"))
    verdict("loadts.restoreGroup1", rs.get("ok") and {p for p, v in end.items() if v["group"] == 1} == g1, rs.get("message") or rs.get("reason"))

    # G replaced in group 1 and back: its vessels parked and restored, group 0 untouched each time.
    for star, key in ((X, "replace"), (G, "back")):
        mark = ksp.mark("dpool-loadts-" + key)
        r, took = materialize(star, 1)
        st = status()
        errs = errors_since(mark)
        by = parked_by_system(st)
        now = vessels_by_group()
        log("loadts." + key, {"reply": r.get("message") or r.get("reason"), "seconds": took, "parked": by, "errors": errs})
        ok_group = groups(st)[1].get("system") == star
        if key == "replace":
            ok_park = by.get(G, 0) >= len(g1) and not any(v["group"] == 1 and p in g1 for p, v in now.items())
        else:
            ok_park = by.get(G, 0) == 0 and {p for p, v in now.items() if v["group"] == 1} == g1
        verdict("loadts." + key, r.get("ok") and ok_group and ok_park, "group 1 %s; G parked %s" % (groups(st)[1].get("system"), by.get(G, 0)))
        verdict("loadts." + key + ".group0", slot_rows(st, 0) == after0 and {p for p, v in now.items() if v["group"] == 0} == set(now0),
                "group 0 slots or vessels changed")
        verdict("loadts." + key + ".noExceptions", not exceptions(errs), exceptions(errs)[:3])

    # DP10: group 1's sky is built only once the camera looks at group 1 (group 0's is held).
    sky = call("/p5/sky-status")
    if not (sky.get("enabled") and sky.get("shadersReady")):
        record("loadts.sky", "sky off or shaders missing (%s, %s); not checked" % (sky.get("enabled"), sky.get("shadersReady")))
        return
    call("/probe-focus", {"body": "Kerbin"}); time.sleep(3)
    s_home = call("/p5/sky-status")
    held0 = (s_home.get("foreign") or {}).get("want") == L
    verdict("loadts.sky.lazy", held0 and (s_home.get("foreign1") or {}).get("want") is None,
            "foreign %s, foreign1 %s" % ((s_home.get("foreign") or {}).get("want"), (s_home.get("foreign1") or {}).get("want")))
    call("/probe-focus", {"body": PROXY[1]})
    s1 = {}
    for _ in range(60):
        s1 = call("/p5/sky-status")
        if (s1.get("foreign1") or {}).get("ready"):
            break
        time.sleep(1)
    time.sleep(2)
    s1 = call("/p5/sky-status")
    verdict("loadts.sky.group1", (s1.get("foreign1") or {}).get("want") == G and s1.get("shown") == "foreign1",
            "foreign1 %s ready %s; shown %s" % ((s1.get("foreign1") or {}).get("want"), (s1.get("foreign1") or {}).get("ready"), s1.get("shown")))
    shot("loadts-sky-group1")
    call("/probe-focus", {"body": PROXY[0]}); time.sleep(3)
    s0 = call("/p5/sky-status")
    verdict("loadts.sky.group0", s0.get("shown") == "foreign" and (s0.get("foreign1") or {}).get("want") == G,
            "shown %s; foreign1 kept %s" % (s0.get("shown"), (s0.get("foreign1") or {}).get("want")))
    call("/probe-focus", {"body": "Kerbin"}); time.sleep(2)


# ------------------------------------------------------------------ light

def light():
    """Sun.sun, the flare's star spec and luminosity per focused group in the Tracking Station."""
    ensure_save()
    arrange(L, G)
    st = status()
    gs = groups(st)
    lum = {0: gs[0].get("starLuminosityW"), 1: gs[1].get("starLuminosityW")}
    log("light.stars", {g: {k: gs[g].get(k) for k in ("system", "name", "starLuminosityW", "starTemperatureK")} for g in (0, 1)})
    call("/probe-focus", {"body": "Kerbin"}); time.sleep(3)
    base = status().get("star") or {}
    log("light.home", {k: base.get(k) for k in ("mapStar", "mapFlareFor", "sunLightTarget", "flareTarget", "flareAU", "flareMultiplier",
                                                  "flareColor", "stockLuminosity", "solarLuminosity", "sceneStar")})
    verdict("light.home", base.get("mapStar") == "Sun" and base.get("sunLightTarget") == "Sun" and base.get("mapFlareFor") == "Sun",
            "map star %s, Sun.sun %s, flare for %s" % (base.get("mapStar"), base.get("sunLightTarget"), base.get("mapFlareFor")))
    stock_l, base_au = base.get("stockLuminosity"), base.get("flareAU")
    p0, p1 = first_planet(0, st), first_planet(1, st)
    steps = [(PROXY[0], 0, L), (p0 and p0["internalName"], 0, L), (PROXY[1], 1, G), (p1 and p1["internalName"], 1, G), (PROXY[0], 0, L)]
    au = {}
    for i, (body, group, system) in enumerate(steps):
        if body is None:
            record("light.step%d" % i, "group %d has no shown solid planet; skipped" % group)
            continue
        call("/probe-focus", {"body": body}); time.sleep(3)
        s = status().get("star") or {}
        key = "light.%d.%s" % (i, body)
        log(key, {k: s.get(k) for k in ("mapStar", "mapStarGroup", "mapStarLuminosityW", "mapFlareFor", "sunLightTarget", "flareTarget",
                                        "flareAU", "flareMultiplier", "flareColor", "sceneStar", "solarLuminosity")})
        verdict(key + ".sun", s.get("sunLightTarget") == PROXY[group] and s.get("flareTarget") == PROXY[group] and s.get("mapStar") == PROXY[group]
                and s.get("mapStarGroup") == group,
                "Sun.sun %s, flare %s, map star %s (group %s)" % (s.get("sunLightTarget"), s.get("flareTarget"), s.get("mapStar"), s.get("mapStarGroup")))
        verdict(key + ".flareKey", s.get("mapFlareFor") == system, "flare set for %s (want %s)" % (s.get("mapFlareFor"), system))
        verdict(key + ".luminosity", close(s.get("mapStarLuminosityW"), lum[group]),
                "%s W (group %d's star: %s W)" % (s.get("mapStarLuminosityW"), group, lum[group]))
        if stock_l and base_au and lum[group]:
            want = base_au * (lum[group] / stock_l) ** 0.5
            verdict(key + ".flareAU", close(s.get("flareAU"), want, 1e-5), "%s (want %s)" % (s.get("flareAU"), want))
        au.setdefault(group, s.get("flareAU"))
        shot("light-%d-%s" % (i, body))
    if lum[0] and lum[1] and not close(lum[0], lum[1], 1e-6):
        verdict("light.flareDiffers", au.get(0) is not None and au.get(1) is not None and not close(au[0], au[1], 1e-6),
                "flare AU group 0 %s, group 1 %s" % (au.get(0), au.get(1)))
    else:
        record("light.flareDiffers", "the two stars have the same luminosity (%s, %s); not checked" % (lum[0], lum[1]))
    call("/probe-focus", {"body": "Kerbin"}); time.sleep(3)
    back = status().get("star") or {}
    verdict("light.homeAgain", back.get("mapStar") == "Sun" and back.get("mapFlareFor") == "Sun" and close(back.get("flareAU"), base_au, 1e-9),
            "map star %s, flare for %s, AU %s (was %s)" % (back.get("mapStar"), back.get("mapFlareFor"), back.get("flareAU"), base_au))
    record("light.scene", "in the Tracking Station the scene star stays %s and solarLuminosity %s (flight only)" % (back.get("sceneStar"), back.get("solarLuminosity")))


# ------------------------------------------------------------------ migrate

def skins(st):
    """Every shown slot's skin: what it shows and its size, mass and orbit (to compare a reload with the save)."""
    return {s: {k: v[k] for k in ("live", "radius", "gravParameter", "sma", "referenceBody")} for s, v in slot_rows(st).items()}

def check_file(name, want0, want1):
    scen, vessels = read_sfs(name)
    fg = file_groups(scen)
    by = file_vessels_by_group(vessels, status().get("stockBodyCount") or 17)
    counts = {g: sum(1 for x in by.values() if x == g) for g in (0, 1)}
    log("migrate.file." + name, {"poolVersion": value(scen, "poolVersion"), "groups": fg, "vessels": counts})
    g1 = fg.get(1) or {}
    verdict("migrate.file." + name, value(scen, "poolVersion") == "3" and (fg.get(0) or {}).get("currentSystem") == want0
            and g1.get("currentSystem") == want1 and g1.get("materialized") == want1 and g1.get("slots")
            and all(40 <= s < 80 for s in g1.get("slots") + g1.get("bodySlots")) and all(s < 40 for s in fg[0].get("slots") + fg[0].get("bodySlots"))
            and g1.get("loadOrder") is not None,  # group 0's is absent while it is 0 (loaded before the double pool)
            "group 0 %s (order %s), GROUP 1 %s (order %s, slots %s-%s)" % (fg.get(0, {}).get("currentSystem"), fg.get(0, {}).get("loadOrder"),
                                                                         g1.get("currentSystem"), g1.get("loadOrder"),
                                                                         min(g1.get("slots") or [0]), max(g1.get("slots") or [0])))
    return by, counts

def check_loaded(key, name, want0, want1, by_file, counts, skins_want=None):
    """After loading <name>: the groups as the file says, the same skins, every vessel confirmed in its group, none parked."""
    st = status()
    gs = groups(st)
    lvc = galaxy(st).get("lastVesselCheck") or {}
    live = vessels_by_group()
    v = verify()
    log(key, {"groups": {g: gs[g].get("system") for g in gs}, "lastVesselCheck": lvc, "verifyProblems": v.get("problems"),
              "vessels": {g: sum(1 for x in live.values() if x["group"] == g) for g in (0, 1)}})
    verdict(key + ".groups", gs[0].get("system") == want0 and gs[1].get("system") == want1, "%s / %s" % (gs[0].get("system"), gs[1].get("system")))
    verdict(key + ".verify", not v.get("problems"), (v.get("problems") or [])[:4])
    if skins_want is not None:
        now = skins(st)
        diff = [s for s in set(now) | set(skins_want) if now.get(s) != skins_want.get(s)]
        verdict(key + ".sameSkins", not diff, "slots differing from the saved session: %s" % sorted(diff)[:8])
    conf = lvc.get("confirmedByGroup") or []
    verdict(key + ".confirmed", lvc.get("parked") == 0 and len(conf) >= 2 and conf[0] == counts[0] and conf[1] == counts[1],
            "confirmed by group %s (file has %s), parked %s" % (conf, [counts[0], counts[1]], lvc.get("parked")))
    wrong = [p for p, g in by_file.items() if (live.get(p) or {}).get("group") != g]
    verdict(key + ".vesselGroups", not wrong, "%d of %d pool vessels not live in their group: %s" % (len(wrong), len(by_file), wrong[:4]))

def migrate():
    """v3 saves: both groups loaded, saved, reloaded; and switching between two v3 saves with the groups swapped."""
    ensure_save()
    arrange(L, G)
    make_group1_vessels()
    to_ts()
    arrange(L, G)
    st = status()
    skins_a = skins(st)
    ksp.save("dpool-a"); time.sleep(2)
    by_a, counts_a = check_file("dpool-a", L, G)
    verdict("migrate.a.vesselsInBoth", counts_a[0] > 0 and counts_a[1] > 0, "pool vessels by group in dpool-a: %s" % counts_a)

    mark = ksp.mark("dpool-migrate-reload")
    load_file("dpool-a")
    check_loaded("migrate.reloadA", "dpool-a", L, G, by_a, counts_a, skins_a)
    errs = errors_since(mark)
    verdict("migrate.reloadA.noExceptions", not exceptions(errs), exceptions(errs)[:3])

    # B: G in group 0 and L in group 1, each through parking (parked out of one group, restored in the other).
    g_pids = {p for p, g in by_a.items() if g == 1}
    l_pids = {p for p, g in by_a.items() if g == 0}
    materialize(filler(L, G), 1)            # G leaves group 1: its vessels are parked
    materialize(G, 0)                       # L leaves group 0: its vessels are parked; G's come back in group 0
    live = vessels_by_group()
    verdict("migrate.g1to0", all((live.get(p) or {}).get("group") == 0 for p in g_pids),
            "G's vessels now in group %s" % sorted({(live.get(p) or {}).get("group") for p in g_pids}, key=str))
    materialize(L, 1)                       # X leaves group 1; L's vessels come back in group 1
    live = vessels_by_group()
    verdict("migrate.l0to1", all((live.get(p) or {}).get("group") == 1 for p in l_pids),
            "L's vessels now in group %s" % sorted({(live.get(p) or {}).get("group") for p in l_pids}, key=str))
    v = verify()
    verdict("migrate.b.verify", not v.get("problems") and systems() == (G, L), "%s; %s" % (systems(), (v.get("problems") or [])[:3]))
    skins_b = skins(status())
    ksp.save("dpool-b"); time.sleep(2)
    by_b, counts_b = check_file("dpool-b", G, L)

    # Switch: dpool-a over dpool-b, dpool-b over dpool-a, dpool-a again.
    for i, (name, w0, w1, by, counts, sk) in enumerate((("dpool-a", L, G, by_a, counts_a, skins_a), ("dpool-b", G, L, by_b, counts_b, skins_b),
                                                        ("dpool-a", L, G, by_a, counts_a, skins_a))):
        key = "migrate.switch%d.%s" % (i, name)
        mark = ksp.mark("dpool-" + key)
        load_file(name)
        check_loaded(key, name, w0, w1, by, counts, sk)
        errs = errors_since(mark)
        try:
            text = ksp.log_since(mark)
        except Exception:
            text = ""
        hid = re.findall(r"Pool: group (\d) shows \S+, which this save puts in group (\d); hiding group", text)
        log(key + ".log", {"hidden": hid, "vesselCheck": re.findall(r"Pool vessel check: [^\n]*", text)[-2:], "errors": errs})
        verdict(key + ".hidFirst", len(hid) >= 1, "groups hidden before the re-apply: %s" % hid)
        verdict(key + ".noExceptions", not exceptions(errs), exceptions(errs)[:3])
        shot("migrate-" + key)


# ------------------------------------------------------------------ steps 3 and 4: shared helpers

HOME = S("420.0.0/2147483647")                      # HomeSystem.Id: Kerbol's synthetic VBID (star index int.MaxValue)
L_ORBIT, L_ROVER, L_LANDER = "P4T-L-orbit", "P4T-L-rover", "P4T-L-lander"   # p4step2.py setup's vessels in L (pgtravel)
HOME_PROBE = "P4T2-home"                            # p4step2.py's probe in a 300 km Kerbin orbit
SPHERES_LINE = re.compile(r"ResetAndWait on group (\d+)'s spheres: ([^\n]*)")
LOAD_LINE = re.compile(r"Load: .* loaded into slot group (\d) in flight in \d+ ms; the vessel is in group (-?\d+); was (\S+); "
                       r"packed (\d+), parked (\d+) of (\d+), restored (\d+) of (\d+), (\d+) spheres reset")

def nav(body=None):
    return call("/nav", body) if body else call("/nav")

def cannot(star):
    return nav({"check": star}).get("cannotTarget")

def gmap():
    return call("/gmap")

def gmap_settle(t=60):
    time.sleep(0.5)
    s = {}
    for _ in range(t * 2):
        s = gmap()
        if not s.get("open") or (not s.get("flying") and not s.get("workerBusy") and not s.get("pendingUploads")):
            return s
        time.sleep(0.5)
    return s

def group_of(star):
    """The slot group showing `star`'s system, or None."""
    return next((g for g, info in groups().items() if info.get("system") == star), None)

def gmap_load(star, timeout=90):
    """The galaxy map's own path: open, look at the star, click and double-click it; wait until a group shows it. Returns the
    map's state right after the double-click (its note, its pending load, no question) and the seconds waited."""
    call("/gmap", {"action": "open"}); gmap_settle()
    # A dim star is drawn, and so can be picked, only close up: zoom in until a click selects it.
    for width in (20, 2, 0.2):
        call("/gmap/view", {"star": star, "width": width, "pitchDeg": 70}); time.sleep(3)
        call("/gmap/click", {}); time.sleep(0.3)
        if gmap().get("selected") == star:
            break
    call("/gmap/click", {"double": "true"}); time.sleep(1)
    s = gmap()
    t0 = time.time()
    while time.time() - t0 < timeout and group_of(star) is None:
        time.sleep(0.5)
    took = round(time.time() - t0, 1)
    gmap_settle(); time.sleep(2)
    after = gmap()
    call("/gmap", {"action": "close"}); time.sleep(1)
    return s, after, took

def probe_vessels():
    return tp("state").get("vessels") or []

def find_vessel(name):
    return next((v for v in probe_vessels() if v.get("name") == name), None)

def fly(name):
    """The named vessel as the active one (from the Tracking Station), off rails."""
    st = status()
    a = st.get("activeVessel") or {}
    if st.get("scene") == "FLIGHT" and a.get("name") == name:
        return wait_unpacked()
    to_ts(save=True)
    v = find_vessel(name)
    if v is None:
        raise RuntimeError("%s is not in the flight state (parked, or p4step2.py setup has not run on pgtravel)" % name)
    ksp.fly_vessel(v["pid"]); time.sleep(6)
    return wait_unpacked(30)

def active():
    return status().get("activeVessel") or {}

def target():
    return call("/target")

def group_vessels(g, st=None):
    """pid -> mainBody of the live vessels in group g (/status galaxy.groups: live in flight, protos by REF elsewhere)."""
    return {v["pid"]: v.get("body") for v in (groups(st).get(g) or {}).get("vessels") or []}

def pqs_restarts(errs):
    return [e for e in errs if "PQS" in e and "Restarted" in e]


# ------------------------------------------------------------------ where (step 3)

def where():
    """Step 3 (P4's D3): the panels' origin, the destination check, the map's ring, route and Current measure from where you
    are: the map target's star in the Tracking Station, the vessel's star in flight, the map target's in map view (where a
    trip would start stays the vessel's), home at Kerbin."""
    ensure_save()
    arrange(L, G)
    make_group1_vessels()
    to_ts()
    arrange(L, G)
    call("/nav", {"clear": "true"})

    def check(key, want, group, trip=None, origin=None):
        n = nav()
        trip = trip or want
        origin = want if origin is None else origin
        log(key, {k: n.get(k) for k in ("hereStar", "hereGroup", "there", "here", "tripFrom", "tripStar", "originStar", "originLabel")})
        origin_ok = (n.get("originStar") is None and (n.get("originLabel") or "").startswith("Distances from the centre")) if origin == HOME \
            else n.get("originStar") == origin
        verdict(key + ".here", n.get("here") == want and n.get("hereGroup") == group and n.get("tripFrom") == trip,
                "here %s (group %s), trip from %s; want %s (group %s), trip from %s" % (n.get("here"), n.get("hereGroup"), n.get("tripFrom"),
                                                                                    want, group, trip))
        verdict(key + ".origin", origin_ok, "panels measure from %s (%s)" % (n.get("originStar"), n.get("originLabel")))
        reasons = {s: cannot(s) for s in (HOME, L, G)}
        verdict(key + ".cannotTarget", reasons[trip] is not None and "already" in reasons[trip]
                and all(reasons[s] is None for s in (HOME, L, G) if s != trip), reasons)

    # The Tracking Station: the map target's star.
    for body, want, group in (("Kerbin", HOME, -1), (PROXY[0], L, 0), (PROXY[1], G, 1)):
        call("/probe-focus", {"body": body}); time.sleep(2)
        check("where.ts." + body, want, group)

    # The galaxy map from there (focus in group 1): the ring, the route and Current start at G; both systems carry the
    # "loaded in KSP" marker (Q9).
    call("/nav", {"destination": X})
    call("/gmap", {"action": "open"}); gmap_settle()
    s = gmap()
    verdict("where.ts.map", s.get("here") == G and s.get("routeFrom") == G and s.get("hereGroup") == 1,
            "here %s (group %s), route from %s" % (s.get("here"), s.get("hereGroup"), s.get("routeFrom")))
    f_here = call("/gmap/view", {"current": "true", "width": 3000, "pitchDeg": 90}).get("focus")
    f_g = call("/gmap/view", {"star": G, "width": 3000, "pitchDeg": 90}).get("focus")
    verdict("where.ts.mapCurrent", f_here is not None and f_here == f_g, "Current %s, G %s" % (f_here, f_g))
    time.sleep(3); gmap_settle(); time.sleep(1)
    s = gmap()
    markers = s.get("loadedMarkers") or []
    verdict("where.ts.loadedMarkers", L in markers and G in markers, "markers on screen: %s" % markers)
    shot("where-ts-map")
    call("/gmap", {"action": "close"}); time.sleep(1)

    # Flight in group 1.
    fly(G1_ORBIT)
    check("where.flight.group1", G, 1)
    # Map view on L's star: where you are follows the map (the panels, the ring); a trip still starts from G.
    call("/map", {"on": "true"}); time.sleep(2)
    call("/probe-focus", {"body": PROXY[0]}); time.sleep(2)
    check("where.flight.mapView", L, 0, trip=G)
    call("/focus-vessel", {"name": G1_ORBIT}); time.sleep(1)
    call("/map", {"on": "false"}); time.sleep(2)
    # The galaxy map opened in flight (map view off): the route and the ring from the vessel's system.
    call("/gmap", {"action": "open"}); gmap_settle()
    s = gmap()
    verdict("where.flight.map", s.get("here") == G and s.get("routeFrom") == G, "here %s, route from %s" % (s.get("here"), s.get("routeFrom")))
    call("/gmap/view", {"current": "true", "width": 3000, "pitchDeg": 90}); time.sleep(3); gmap_settle()
    shot("where-flight-map")
    call("/gmap", {"action": "close"}); time.sleep(1)

    # Flight in group 0, then at home.
    fly(L_ORBIT)
    check("where.flight.group0", L, 0)
    fly(HOME_PROBE)
    check("where.flight.home", HOME, -1)
    call("/nav", {"clear": "true"})
    to_ts(save=True)


# ------------------------------------------------------------------ load (step 4)

def load():
    """Step 4: loads into the other slot group. In flight in group 0 (in orbit, and landed): from the galaxy map, X replaces
    G in group 1 (G's vessels parked, a notice, no question), then G replaces X (its vessels back); group 0 untouched each
    time. In the Tracking Station (POST /gmap/load, SystemLoader's own path): the empty group, else the one holding no
    vessels, else the one loaded longer ago; never the map target's group; the group a system last used when it is empty."""
    ensure_save()
    to_ts()
    arrange(L, G)
    make_group1_vessels()
    to_ts()
    arrange(L, G)
    g1 = set(group_vessels(1))
    g0 = set(group_vessels(0))
    log("load.setup", {"systems": list(systems()), "group0Vessels": len(g0), "group1Vessels": len(g1), "lastGroups": galaxy().get("lastGroups")})
    verdict("load.setup", systems() == (L, G) and g0 and g1, "groups %s; vessels %d / %d" % (systems(), len(g0), len(g1)))

    for variant, vessel, tgt in (("orbit", L_ORBIT, L_ROVER), ("landed", L_LANDER, L_ORBIT)):
        key = "load." + variant
        to_ts()
        if systems() != (L, G):
            arrange(L, G)
        a0 = fly(vessel)
        a0 = active()
        if variant == "landed" and a0.get("situation") != "LANDED":
            a0 = calm_landed() or a0
        t = call("/target", {"vessel": tgt}); time.sleep(1)
        log(key + ".start", {"active": {k: a0.get(k) for k in ("name", "mainBody", "situation", "latitude", "longitude", "altitude", "sma")},
                             "target": t.get("target"), "groups": list(systems())})
        st0 = status()
        before0 = group_vessels(0, st0)
        slots0 = slot_rows(st0, 0)
        parked0 = parked_by_system(st0)
        g_name = (groups(st0).get(1) or {}).get("name") or ""

        for step, star, leaves in (("x", X, G), ("g", G, X)):
            k = key + "." + step
            pre = active()   # the vessel just before this load (a landed one creeps on its own between loads)
            mark = ksp.mark("dpool-" + k)
            t_load = time.time()
            asked, after_map, took = gmap_load(star)
            st = status()
            errs = errors_since(mark)
            try:
                text = ksp.log_since(mark)
            except Exception:
                text = ""
            m = LOAD_LINE.search(text)
            line = m.groups() if m else None
            sp = SPHERES_LINE.search(text)
            reset = [n.strip() for n in sp.group(2).split(",")] if sp and sp.group(2).strip() != "none" else []
            a = st.get("activeVessel") or {}
            by = parked_by_system(st)
            log(k, {"asked": {q: asked.get(q) for q in ("systemNote", "load", "loadConfirm", "lastNotice")}, "seconds": took, "loadLine": line,
                    "groups": list(systems()), "parked": by, "notice": after_map.get("lastNotice"), "noticeAge": after_map.get("lastNoticeAgeS"),
                    "active": {q: a.get(q) for q in ("name", "mainBody", "situation", "latitude", "longitude", "altitude", "sma", "srfSpeed")},
                    "errors": errs})
            verdict(k + ".group1", group_of(star) == 1 and group_of(L) == 0, "groups now %s" % (systems(),))
            verdict(k + ".noQuestion", "loadConfirm" not in asked and took < 60, "no question asked; loaded in %s s" % took)
            verdict(k + ".flightLine", line is not None and line[0] == "1" and line[1] == "0",
                    "log: %s" % (line,) if line else "no 'loaded into slot group' line in the log")
            if step == "x":
                verdict(k + ".parked", by.get(G, 0) == parked0.get(G, 0) + len(g1) and not (set(group_vessels(1, st)) & g1),
                        "G parked %s (was %s, + %d)" % (by.get(G, 0), parked0.get(G, 0), len(g1)))
                notice = after_map.get("lastNotice") or ""
                count_ok = ("its vessel is parked" in notice) if len(g1) == 1 else ("its %d vessels are parked" % len(g1)) in notice
                # New since this load by its age (two loads that park the same vessels give the same text).
                age = after_map.get("lastNoticeAgeS")
                fresh = age is not None and age <= time.time() - t_load + 1
                verdict(k + ".notice", fresh and "left KSP" in notice and g_name.split("^")[0] in notice and count_ok,
                        "%s (age %s s)" % (notice, None if age is None else round(age, 1)))
            else:
                verdict(k + ".restored", by.get(G, 0) == 0 and set(group_vessels(1, st)) == g1,
                        "G parked %s; group 1 vessels %d of %d" % (by.get(G, 0), len(set(group_vessels(1, st)) & g1), len(g1)))
                verdict(k + ".noNotice", "Load: notice:" not in text, "X had no vessels: nothing to say")
            now0 = group_vessels(0, st)
            verdict(k + ".group0Vessels", now0 == before0, "%d before, %d after; changed %s" %
                    (len(before0), len(now0), [p for p in set(before0) | set(now0) if before0.get(p) != now0.get(p)][:4]))
            after_slots = slot_rows(st, 0)
            verdict(k + ".group0Slots", after_slots == slots0, "changed group 0 slots: %s" % [s for s in slots0 if after_slots.get(s) != slots0[s]][:6])
            tt = target()
            verdict(k + ".targetKept", tt.get("target") == t.get("target") and tt.get("targetGroup") == 0, "%s -> %s" % (t.get("target"), tt.get("target")))
            same_body = a.get("name") == a0.get("name") and a.get("mainBody") == a0.get("mainBody")
            if variant == "landed":
                # Packed for the apply and put down again after the unpack hold. The lander also creeps (a few mm/s on its
                # slope), so allow about 0.2 m on this ~240 km planet (5e-5 degrees), not centimetres.
                still = a.get("situation") == "LANDED" and abs((a.get("latitude") or 0) - (pre.get("latitude") or 0)) < 5e-5 \
                    and abs((a.get("longitude") or 0) - (pre.get("longitude") or 0)) < 5e-5 and abs((a.get("altitude") or 0) - (pre.get("altitude") or 0)) < 1.0
            else:
                still = close(a.get("sma"), pre.get("sma"), 1e-6)
            verdict(k + ".vesselStill", same_body and still, "%s %s lat %s lon %s alt %s sma %s" %
                    (a.get("mainBody"), a.get("situation"), a.get("latitude"), a.get("longitude"), a.get("altitude"), a.get("sma")))
            group0_reset = [n for n in reset if n.startswith("PGSlot") and n[6:].isdigit() and int(n[6:]) < GROUP_SIZE]
            verdict(k + ".spheres", sp is not None and sp.group(1) == "1" and not group0_reset and not pqs_restarts(errs),
                    "reset: group %s %s; group 0 spheres reset: %s; PQS restarts: %s" % (sp.group(1) if sp else "?", reset, group0_reset,
                                                                                         pqs_restarts(errs)[:3]))
            verdict(k + ".revertBlocked", galaxy(st).get("canRevertToLaunch") is False, galaxy(st).get("canRevertToLaunch"))
            verdict(k + ".noExceptions", not exceptions(errs), exceptions(errs)[:3])
            shot("load-%s-%s" % (variant, step))
        call("/target", {"clear": "true"})
    to_ts(save=True)

    # The Tracking Station, through SystemLoader's own path (the Tracking Station list's entry uses it too).
    arrange(L, G)
    call("/probe-focus", {"body": "Kerbin"}); time.sleep(2)

    def ts_load(k, star, want_group, want_replaced, want_parked, notice):
        mark = ksp.mark("dpool-" + k)
        r = call("/gmap/load", {"star": star})
        time.sleep(3)
        errs = errors_since(mark)
        log(k, {"reply": r, "groups": list(systems()), "errors": errs})
        verdict(k, r.get("ok") and r.get("group") == want_group and r.get("replaced") == want_replaced and r.get("parked") == want_parked
                and (r.get("notice") is not None) == notice,
                "group %s (want %s), replaced %s (want %s), parked %s (want %s), notice %s" %
                (r.get("group"), want_group, r.get("replaced"), want_replaced, r.get("parked"), want_parked, r.get("notice")))
        verdict(k + ".noExceptions", not exceptions(errs), exceptions(errs)[:3])
        return r

    # a) An empty group: group 1 emptied (G's vessels parked) takes X.
    u = call("/gmap/unload", {"group": 1}); time.sleep(2)
    log("load.ts.unload1", u)
    ts_load("load.ts.empty", X, 1, None, 0, False)
    # b) A group holding no vessels: X's (loaded after L) takes Y, not L's (L has vessels).
    ts_load("load.ts.noVessels", Y, 1, X, 0, False)
    # c) G back into group 1 (Y has no vessels), its vessels restored; then both groups hold vessels and X goes into the
    #    one loaded longer ago, with a notice.
    r = ts_load("load.ts.gBack", G, 1, Y, 0, False)
    verdict("load.ts.gBack.restored", r.get("restored") == len(g1) and set(group_vessels(1)) == g1, "restored %s of %d" % (r.get("restored"), len(g1)))
    orders = {g: info.get("loadOrder") for g, info in groups().items()}
    older = min((0, 1), key=lambda g: orders.get(g) or 0)
    held = len(group_vessels(older))
    ts_load("load.ts.older", X, older, systems()[older], held, held > 0)
    # d) Never the map target's group: focus group 0's star (X now, no vessels); Y goes into group 1 although group 0 holds none.
    s0, s1 = systems()
    call("/probe-focus", {"body": PROXY[0]}); time.sleep(2)
    held1 = len(group_vessels(1))
    ts_load("load.ts.neverHere", Y, 1, s1, held1, held1 > 0)
    call("/probe-focus", {"body": "Kerbin"}); time.sleep(2)
    # e) Sticky (Q7): both groups emptied; G goes back into group 1 (the rule alone would take group 0), L into group 0.
    last = galaxy().get("lastGroups") or {}
    log("load.ts.lastGroups", last)
    call("/gmap/unload", {"group": 0}); call("/gmap/unload", {"group": 1}); time.sleep(2)
    verdict("load.ts.sticky.recorded", last.get(G) == 1 and last.get(L) == 0, "LASTGROUP: G %s, L %s" % (last.get(G), last.get(L)))
    ts_load("load.ts.sticky", G, 1, None, 0, False)
    ts_load("load.ts.stickyL", L, 0, None, 0, False)
    verdict("load.ts.end", systems() == (L, G) and set(group_vessels(0)) == g0 and set(group_vessels(1)) == g1,
            "groups %s; group 0 vessels %d of %d, group 1 %d of %d" % (systems(), len(set(group_vessels(0)) & g0), len(g0),
                                                                      len(set(group_vessels(1)) & g1), len(g1)))
    to_ts(save=True)


# ------------------------------------------------------------------ map (step 4)

def smallest_body(group, st=None):
    """The smallest shown moon of a group (else its smallest shown solid body): R1's close-zoom subject."""
    rows = [s for s in (st or status()).get("slots") or [] if s.get("group") == group and not s.get("parked") and s.get("radius")
            and s.get("role") in ("Moon", "Planet", "OceanPlanet")]
    moons = [s for s in rows if s.get("role") == "Moon"]
    pick = moons or rows
    return min(pick, key=lambda s: s["radius"]) if pick else None

def map_case():
    """Hand-offs into both loaded systems from the Tracking Station and from flight; R1 screenshots at close zoom on a small
    moon and on a vessel of the other group, seen from flight in group 0."""
    ensure_save()
    arrange(L, G)
    make_group1_vessels()
    to_ts()
    arrange(L, G)
    call("/gmap/handoff", {"enabled": "true"})

    def handoffs(where_):
        for star, group in ((L, 0), (G, 1)):
            key = "map.%s.%d" % (where_, group)
            mark = ksp.mark("dpool-" + key)
            call("/gmap", {"action": "open"}); gmap_settle()
            call("/gmap/view", {"star": star, "width": 3e-4, "pitchDeg": 45}); time.sleep(4); gmap_settle(); time.sleep(1)
            s = gmap()
            verdict(key + ".view", s.get("systemView") == star and s.get("systemViewFromKsp") and s.get("systemViewGroup") == group,
                    "view %s from KSP %s group %s" % (s.get("systemView"), s.get("systemViewFromKsp"), s.get("systemViewGroup")))
            h = call("/gmap/handoff", {"direction": "in"}); time.sleep(3)
            st = status()
            star_block = st.get("star") or {}
            verdict(key + ".handoff", h.get("ok") is not False and not gmap().get("open") and star_block.get("mapStarGroup") == group,
                    "%s; KSP's map target %s; map star %s (group %s)" % (h.get("reason") or "handed off", h.get("stockTarget"),
                                                                         star_block.get("mapStar"), star_block.get("mapStarGroup")))
            shot("map-%s-%d-ksp" % (where_, group))
            out = call("/gmap/handoff", {"direction": "out"}); time.sleep(2); gmap_settle()
            s2 = gmap()
            verdict(key + ".back", s2.get("open") and star in (s2.get("lock") or ""), "%s; lock %s" % (out.get("reason") or "opened", s2.get("lock")))
            call("/gmap", {"action": "close"}); time.sleep(1)
            errs = errors_since(mark)
            verdict(key + ".noExceptions", not exceptions(errs), exceptions(errs)[:3])

    handoffs("ts")
    fly(L_ORBIT)
    handoffs("flight")

    # R1: from flight in group 0, KSP's map close on group 1's smallest moon and on its orbiter (2e13 m from the floating
    # origin), with group 0's as the baseline. Judged by eye: jitter, missing or jumping icons, orbit lines.
    if not (status().get("activeVessel") or {}).get("name") == L_ORBIT:
        fly(L_ORBIT)
    call("/map", {"on": "true"}); time.sleep(3)
    st = status()
    for group, vessel in ((1, G1_ORBIT), (0, L_ROVER)):
        moon = smallest_body(group, st)
        if moon:
            # Scaled-space units are 1/6000 of a metre-scale body: about four radii away.
            r = call("/probe-focus", {"body": moon["internalName"], "distance": moon["radius"] / 6000.0 * 4})
            time.sleep(4)
            shot("map-r1-group%d-moon" % group)
            record("map.r1.group%d.moon" % group, "%s (r %.0f km) at %s: look at map-r1-group%d-moon.png for jitter and missing lines"
                   % (moon["internalName"], moon["radius"] / 1000, r.get("message"), group))
        f = call("/focus-vessel", {"name": vessel, "distance": 2})
        time.sleep(4)
        shot("map-r1-group%d-vessel" % group)
        record("map.r1.group%d.vessel" % group, "%s (%s, group %s) at distance %s: look at map-r1-group%d-vessel.png"
               % (vessel, f.get("mainBody"), f.get("group"), f.get("distance"), group))
    call("/focus-vessel", {"name": L_ORBIT}); time.sleep(1)
    call("/map", {"on": "false"}); time.sleep(2)
    to_ts(save=True)


# ------------------------------------------------------------------ trips (step 5)

TRAV = "DP5-trav"           # the crewed traveller of the trips case (a Kerbal X made at Kerbin when missing)
NEW = X                     # the plan's "G": a system no group shows (the filler X, never L or G)
KERBIN_ALT = 150_000        # above Kerbin's rotating-frame altitude (100 km)
JUMP_S = 21_600             # TravelSettings.JumpDurationS; read back from /travel
STOCK_SUN = "stock/Sun"     # the PG_BODY stamp of an orbit around Kerbol (VbidStamping.StockPrefix + bodyName)

def travel():
    return call("/travel")

def roster():
    return tp("roster").get("crew", [])

def ensure_crew(n=1):
    def free():
        return [c["name"] for c in roster() if c.get("status") == "Available" and c.get("type") == "Crew"][:n]
    have = free()
    if len(have) < n:
        tp("hire", {"count": n - len(have), "trait": "Pilot"})
        have = free()
    return have

def kerbin_orbit(alt=KERBIN_ALT, mna=0.0):
    """The active vessel on a circular Kerbin orbit (stock SetShipOrbit through the probe's teleport), off rails."""
    t = tp("teleport", {"shape": "circular", "body": "Kerbin", "altitudeM": alt, "meanAnomalyDeg": mna, "watchS": 5})
    wait_unpacked(30)
    time.sleep(1)
    return t

def proxy_index(group):
    """The body index of a group's ProxyStar slot (the REF of an arrival there)."""
    g = next((x for x in (status().get("pool") or {}).get("groups") or [] if x.get("group") == group), {})
    return g.get("proxyIndex")

def flight_file(name="persistent"):
    """(UT, {pid: VESSEL node}) of saves/pgdouble/<name>.sfs."""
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
    ut, vessels = flight_file(name)
    v = vessels.get(pid)
    orbit = (children(v, "ORBIT") or [None])[0] if v else None
    return {"ut": ut, "found": v is not None, "ref": value(orbit, "REF") if orbit else None,
            "pgBody": value(orbit, "PG_BODY") if orbit else None, "pgSlot": value(orbit, "PG_SLOT") if orbit else None,
            "sit": value(v, "sit") if v else None, "persistentId": value(v, "persistentId") if v else None}

def world():
    """Every vessel (body, star, situation, orbit), each group's system, what is parked by system, the crew."""
    vessels = {v["pid"]: {k: v.get(k) for k in ("name", "mainBody", "star", "situation", "sma", "ecc", "persistentId", "type")}
               for v in probe_vessels() if v.get("type") != "SpaceObject"}
    gal = galaxy()
    by = {}
    for p in gal.get("parked") or []:
        by[p.get("system")] = by.get(p.get("system"), 0) + 1
    return {"systems": list(systems()), "vessels": vessels, "parked": sorted(p.get("pid") for p in gal.get("parked") or []),
            "bySystem": by, "crew": {c["name"]: c.get("status") for c in roster()}}

def in_group(snap, group, but=None):
    """pid -> vessel row for the vessels around a group's star (its ProxyStar slot), except `but`."""
    return {p: v for p, v in snap["vessels"].items() if v.get("star") == PROXY.get(group) and p != but}

def vessel_diffs(a, b, but=None):
    """Vessels of `a` missing from `b`, or on another body, or (in orbit) on another orbit; vessels new in `b`."""
    diffs = []
    for pid, v in a.items():
        if pid == but:
            continue
        w = b.get(pid)
        if w is None:
            diffs.append("%s (%s) gone" % (pid[:8], v.get("name")))
            continue
        if w.get("mainBody") != v.get("mainBody") or w.get("situation") != v.get("situation"):
            diffs.append("%s (%s): %s %s -> %s %s" % (pid[:8], v.get("name"), v.get("mainBody"), v.get("situation"), w.get("mainBody"), w.get("situation")))
        elif v.get("situation") in ("ORBITING", "ESCAPING") and v.get("sma") and w.get("sma") and not close(w["sma"], v["sma"], 1e-6):
            diffs.append("%s (%s) sma %s -> %s" % (pid[:8], v.get("name"), v["sma"], w["sma"]))
    for pid in set(b) - set(a):
        if pid != but:
            diffs.append("%s (%s) appeared" % (pid[:8], b[pid].get("name")))
    return diffs

def plan_trip(star, timeout=180):
    """POST /travel/plan, then GET /travel until the destination is generated (re-skin trips)."""
    t0 = time.time()
    r = call("/travel/plan", {"star": star})
    while (r.get("pending") or (r.get("check") or {}).get("pending")) and time.time() - t0 < timeout:
        time.sleep(1)
        r = travel()
    return r

def wait_trip(timeout=240):
    """GET /travel until the last trip has arrived, recovered or failed (across a reload)."""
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

def trav_start():
    """DP5-trav flying on a 150 km Kerbin orbit, L in group 0, G in group 1 with its vessels, NEW loaded nowhere."""
    ensure_save()
    to_ts()
    v = find_vessel(TRAV)
    if v is None:
        parked = next((p for p in galaxy().get("parked") or [] if p.get("name") == TRAV), None)
        if parked is not None:
            # Left in a system that has since left KSP (an earlier run that stopped half-way): load that system to fly it.
            call("/gmap/load", {"star": parked.get("system")}); time.sleep(4)
        else:
            crew = ensure_crew(1)
            to_sc()
            ksp.launch_craft("Kerbal X", facility="VAB", crew=crew); time.sleep(8)
            kerbin_orbit()
            log("trips.made", {"traveller": tp("rename", {"name": TRAV}).get("pid"), "crew": crew})
            to_ts(save=True)
    a = fly(TRAV)
    if a.get("mainBody") != "Kerbin" or abs((a.get("altitude") or 0) - KERBIN_ALT) > 5_000:
        kerbin_orbit()
    to_ts(save=True)
    arrange(L, G)
    make_group1_vessels()
    to_ts()
    arrange(L, G)
    call("/gmap/load-group", {"group": "auto"})        # the group rule, not p4step2.py's pin
    call("/travel/reskin-path", {"path": "scene"})     # Q5: re-skin trips in scene
    call("/travel/fail", {"step": "none"})
    fly(TRAV)
    return (travel().get("active") or {}).get("pid")

def trip(key, star, kind, dest_group, systems_after, replaced=None):
    """One trip of the traveller to `star` (a VBID or "kerbol") with step 5's checks. dest_group: the group showing the
    destination after the trip (-1 home); systems_after: [group 0's, group 1's] after; replaced: what a re-skin replaces."""
    home = star == "kerbol"
    reskin = kind == "ReskinInsert"
    t = plan_trip(star)
    chk = t.get("check") or {}
    before = world()
    a0 = travel().get("active") or {}
    pid, here = a0.get("pid"), a0.get("group")
    log(key + ".plan", {k: chk.get(k) for k in ("kind", "canStart", "reasons", "route", "hereGroup", "destinationGroup", "tripGroup",
                                                 "replaces", "replacedName", "replacesOrigin", "path", "toPark", "plan")})
    verdict(key + ".kind", chk.get("kind") == kind and chk.get("hereGroup") == here and chk.get("destinationGroup") == dest_group
            and (not reskin or (chk.get("replaces") == replaced and chk.get("replacesOrigin") is False and chk.get("path") == "scene")),
            "%s, from group %s to group %s, replaces %s, %s (want %s to group %s, replacing %s, in scene)" %
            (chk.get("kind"), chk.get("hereGroup"), chk.get("destinationGroup"), chk.get("replaces"), chk.get("path"), kind, dest_group, replaced))
    verdict(key + ".gate", chk.get("canStart"), "; ".join(chk.get("reasons") or []))
    if not chk.get("canStart"):
        return None
    want_ref = 0 if home else proxy_index(dest_group)        # Kerbol is body 0
    mark = ksp.mark("dpool-" + key)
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
    after = world()
    errs = errors_since(mark)
    saved = saved_traveller(pid)
    try:
        text = ksp.log_since(mark)
    except Exception:
        text = ""
    spheres = SPHERES_LINE.findall(text)
    log(key, {"start": {k: r.get(k) for k in ("ok", "reason", "state")}, "last": last, "active": ta, "saved": saved, "errors": errs,
              "systemsBefore": before["systems"], "systemsAfter": after["systems"], "parkedBefore": before["bySystem"],
              "parkedAfter": after["bySystem"], "spheres": spheres})
    jump = t.get("jumpDurationS") or JUMP_S
    vals, orb = last.get("values") or {}, last.get("arrivalOrbit") or {}
    verdict(key + ".arrived", last.get("state") == "arrived", last.get("failure") or last.get("state"))
    verdict(key + ".inScene", last.get("mode") == "scene" and not last.get("hopBody") and last.get("loadMs") is None and last.get("reloadIndex", -1) < 0,
            "mode %s, hop %s, reload %s ms" % (last.get("mode"), last.get("hopBody"), last.get("loadMs")))
    verdict(key + ".sameVessel", last.get("pidMatches") and last.get("persistentIdMatches") and a.get("pid") == pid and
            str(ta.get("persistentId")) == str(a0.get("persistentId")),
            "pid %s, persistentId %s -> %s" % (last.get("pidMatches"), a0.get("persistentId"), ta.get("persistentId")))
    verdict(key + ".ref", want_ref is not None and last.get("refIndex") == want_ref and orb.get("ref") == want_ref and ta.get("ref") == want_ref
            and str(saved.get("ref")) == str(want_ref) and last.get("arrivalGroup") == dest_group,
            "want %s (group %s); planned %s, insert %s, live %s, saved %s, arrival group %s" %
            (want_ref, dest_group, last.get("refIndex"), orb.get("ref"), ta.get("ref"), saved.get("ref"), last.get("arrivalGroup")))
    want_stamp = STOCK_SUN if home else star
    verdict(key + ".pgBody", last.get("expectedStamp") == want_stamp and saved.get("pgBody") == want_stamp and ta.get("stampNow") == want_stamp,
            "want %s; planned %s, saved %s, live %s" % (want_stamp, last.get("expectedStamp"), saved.get("pgBody"), ta.get("stampNow")))
    verdict(key + ".orbit", close(orb.get("sma"), vals.get("sma")) and close(orb.get("ecc"), vals.get("ecc")) and close(orb.get("peR"), vals.get("periapsisM")),
            "sma %s / %s, ecc %s / %s, peR %s / %s" % (orb.get("sma"), vals.get("sma"), orb.get("ecc"), vals.get("ecc"), orb.get("peR"), vals.get("periapsisM")))
    live = ta.get("orbit") or {}
    verdict(key + ".settled", close(live.get("sma"), vals.get("sma"), 1e-6) and close(live.get("ecc"), vals.get("ecc"), 1e-6),
            "unpacked: sma %s ecc %s (plan %s, %s)" % (live.get("sma"), live.get("ecc"), vals.get("sma"), vals.get("ecc")))
    dep, arr = last.get("departureUt"), last.get("plannedArrivalUt")
    skip_ok = dep is not None and arr is not None and abs((arr - dep) - jump) <= 1e-6 + 4e-16 * abs(arr)
    clock_ok = last.get("skippedTo") == arr and last.get("skippedFrom") == dep
    saved_ut_ok = saved.get("ut") is not None and arr is not None and abs(saved["ut"] - arr) <= 1e-3
    verdict(key + ".clock", skip_ok and clock_ok and saved_ut_ok,
            "arrival - departure = %s (jump %s); skipped %s -> %s; commit save UT %s" %
            (None if dep is None or arr is None else arr - dep, jump, last.get("skippedFrom"), last.get("skippedTo"), saved.get("ut")))
    verdict(key + ".groups", after["systems"] == systems_after, "%s -> %s (want %s)" % (before["systems"], after["systems"], systems_after))
    if reskin:
        g = dest_group
        moved = in_group(before, g, pid)
        parked_ok = last.get("parked") == last.get("expectedToPark") == len(moved) and last.get("reskinGroup") == g and \
            after["bySystem"].get(replaced, 0) == before["bySystem"].get(replaced, 0) + (last.get("parked") or 0)
        verdict(key + ".parked", parked_ok, "parked %s of %s in group %s (%d there before); %s now parked in %s" %
                (last.get("parked"), last.get("expectedToPark"), last.get("reskinGroup"), len(moved), after["bySystem"].get(replaced, 0), replaced))
        dest_parked = before["bySystem"].get(star, 0)
        verdict(key + ".restored", last.get("restored") == last.get("expectedToRestore") == dest_parked and after["bySystem"].get(star, 0) == 0
                and len(in_group(after, g, pid)) == dest_parked,
                "restored %s of %s (parked there before: %d; left: %s; now in group %d: %d)" %
                (last.get("restored"), last.get("expectedToRestore"), dest_parked, after["bySystem"].get(star, 0), g, len(in_group(after, g, pid))))
        verdict(key + ".spheres", len(spheres) == 1 and spheres[0][0] == str(g) and not pqs_restarts(errs),
                "ResetAndWait lines %s (want one, group %d)" % (spheres, g))
        other = 1 - g
        od = vessel_diffs(in_group(before, other, pid), in_group(after, other, pid))
        verdict(key + ".otherGroupUntouched", not od and after["systems"][other] == before["systems"][other], od[:4] or after["systems"][other])
    else:
        verdict(key + ".nothingParked", after["bySystem"] == before["bySystem"] and after["parked"] == before["parked"] and not spheres,
                "%s -> %s; spheres reset %s" % (before["bySystem"], after["bySystem"], spheres))
        od = vessel_diffs(before["vessels"], after["vessels"], pid)
        verdict(key + ".othersUntouched", not od, od[:4])
    hd = vessel_diffs({p: v for p, v in before["vessels"].items() if v.get("star") == "Sun"},
                      {p: v for p, v in after["vessels"].items() if v.get("star") == "Sun"}, pid)
    verdict(key + ".homeUntouched", not hd, hd[:4])
    rec = t.get("record") or {}
    trip_group = dest_group if dest_group >= 0 else here
    want_loaded = before["systems"][trip_group] if trip_group is not None and trip_group >= 0 else None
    want_other = before["systems"][1 - trip_group] if trip_group is not None and trip_group >= 0 else None
    want_dest = HOME if home else star
    verdict(key + ".record", rec.get("version") == "3" and rec.get("phase") == "Arrived" and rec.get("kind") == kind and rec.get("vesselPid") == pid
            and rec.get("destination") == want_dest and rec.get("group") == str(trip_group) and rec.get("loadedAtDeparture") == want_loaded
            and rec.get("otherAtDeparture") == want_other,
            {k: rec.get(k) for k in ("version", "phase", "kind", "group", "loadedAtDeparture", "otherAtDeparture", "destination", "origin")})
    verdict(key + ".revertBlocked", t.get("revertBlocked") is True and t.get("canRevertToLaunch") is False,
            "revertBlocked %s, canRevertToLaunch %s" % (t.get("revertBlocked"), t.get("canRevertToLaunch")))
    verdict(key + ".noExceptions", not exceptions(errs), exceptions(errs)[:3])
    verdict(key + ".noPqsRestarts", not pqs_restarts(errs), pqs_restarts(errs)[:3])
    verdict(key + ".unpacked", a.get("packed") is False and a.get("pid") == pid, "packed %s" % a.get("packed"))
    record(key, "trip %s ms; steps %s" % (last.get("totalMs"), last.get("stepMs")))
    shot("trips-" + key.split(".", 1)[-1])
    return t

def trip_fail(key, star, step):
    """A trip to `star` that throws at `step` and must reload pg-before-trip: the world as before, the traveller where it was."""
    a0 = travel().get("active") or {}
    pid, body = a0.get("pid"), a0.get("mainBody")
    t = plan_trip(star)
    if not (t.get("check") or {}).get("canStart"):
        verdict(key + ".gate", False, "; ".join((t.get("check") or {}).get("reasons") or []))
        return
    before = world()
    mark = ksp.mark("dpool-" + key)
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
    after = world()
    errs = errors_since(mark)
    diffs = vessel_diffs(before["vessels"], after["vessels"], pid)
    if after["systems"] != before["systems"]:
        diffs.append("groups %s -> %s" % (before["systems"], after["systems"]))
    if after["parked"] != before["parked"]:
        diffs.append("parked %d -> %d" % (len(before["parked"]), len(after["parked"])))
    dup = set(after["vessels"]) & set(after["parked"])
    if dup:
        diffs.append("duplicated: %s" % sorted(dup)[:4])
    if after["crew"] != before["crew"]:
        diffs.append("crew %s" % {k: (before["crew"].get(k), after["crew"].get(k)) for k in set(before["crew"]) | set(after["crew"])
                                  if before["crew"].get(k) != after["crew"].get(k)})
    log(key, {"fail": f, "start": {k: r.get(k) for k in ("ok", "reason", "state")},
              "last": {k: last.get(k) for k in ("state", "mode", "kind", "reskinGroup", "failAt", "failedStep", "failure", "injected", "recovering",
                                                "recovered", "backupFile", "departureUt", "arrivedUt", "arrivedBody", "pidMatches",
                                                "persistentIdMatches", "stepMs")},
              "diffs": diffs, "active": {k: a.get(k) for k in ("pid", "mainBody", "situation", "packed")}, "errors": errs})
    verdict(key + ".injected", last.get("injected") and (last.get("failedStep") or "").lower() == step, "%s at %s" % (last.get("failure"), last.get("failedStep")))
    verdict(key + ".recovered", last.get("state") == "recovered" and last.get("pidMatches") and last.get("persistentIdMatches"),
            "%s, flight on %s" % (last.get("state"), last.get("arrivedBody")))
    verdict(key + ".preTripState", not diffs and a.get("pid") == pid and a.get("mainBody") == body, diffs[:4] or a.get("mainBody"))
    d = (last.get("arrivedUt") or 0) - (last.get("departureUt") or 0)
    verdict(key + ".clockBack", 0 <= d < 60, "UT after the reload - departure = %s s" % d)
    verdict(key + ".noExceptions", not exceptions(errs), exceptions(errs)[:3])

def gate_row(chk, row_id):
    return next((r for r in chk.get("rows") or [] if r.get("id") == row_id), {})

def trips():
    """Step 5: the trips between home and the two groups, the re-skin of the there group in scene, failures, the gate."""
    pid = trav_start()
    log("trips.start", {"traveller": pid, "systems": list(systems()), "lastGroups": galaxy().get("lastGroups")})
    verdict("trips.start", pid is not None and systems() == (L, G) and NEW not in systems(), "groups %s, traveller %s" % (systems(), pid))

    # The plan's Y -> X, X -> home, home -> Y and Y -> G, from home, then back to where it started.
    trip("trips.homeToY", L, "Insert", 0, [L, G])
    trip("trips.YToX", G, "Insert", 1, [L, G])                       # 2e13 m, from PGSlot00's system to PGSlot40's
    trip("trips.XToHome", "kerbol", "Insert", -1, [L, G])
    trip("trips.homeToY2", L, "Insert", 0, [L, G])
    trip("trips.YToNew", NEW, "ReskinInsert", 1, [L, NEW], replaced=G)   # NEW replaces G in the there group; no hop
    trip("trips.newToHome", "kerbol", "Insert", -1, [L, NEW])
    # At home: no empty group, and NEW's group holds no vessels (the traveller left), so G goes back into group 1.
    trip("trips.homeToX", G, "ReskinInsert", 1, [L, G], replaced=NEW)
    trip("trips.XToHome2", "kerbol", "Insert", -1, [L, G])

    # Failures: each step on an Insert between the groups and on a re-skin of the there group, from L.
    trip("trips.fails.toY", L, "Insert", 0, [L, G])
    for step in ("backup", "pack", "skip", "insert", "commit"):
        trip_fail("trips.fails.YToX." + step, G, step)
    for step in ("backup", "pack", "park", "apply", "terrain", "restore", "skip", "insert", "commit"):
        trip_fail("trips.fails.YToNew." + step, NEW, step)
    call("/travel/fail", {"step": "none"})
    v = world()
    verdict("trips.fails.end", v["systems"] == [L, G] and not v["bySystem"].get(NEW), "groups %s, parked %s" % (v["systems"], v["bySystem"]))

    # The gate, in group 1 (on the arrival orbit at G's star, far from any body): a trip from there is planned; refused in
    # time warp and with a kerbal on EVA beside the vessel. Nothing starts.
    kerbin_orbit()
    trip("trips.gate.toX", G, "Insert", 1, [L, G])
    chk = plan_trip("kerbol").get("check") or {}
    log("trips.gate.fromGroup1", {k: chk.get(k) for k in ("kind", "canStart", "reasons", "hereGroup", "origin")})
    verdict("trips.gate.fromGroup1", chk.get("canStart") and chk.get("hereGroup") == 1 and chk.get("origin") == G,
            "%s from group %s (%s): %s" % (chk.get("kind"), chk.get("hereGroup"), chk.get("origin"), "; ".join(chk.get("reasons") or [])))
    try:
        ksp.warp(index=2); time.sleep(3)
        chk = plan_trip(NEW).get("check") or {}
        row = gate_row(chk, "WarpAtOne")
        r = call("/travel/start", {})
        log("trips.gate.warp", {"canStart": chk.get("canStart"), "row": row, "start": r.get("reason"), "replaces": chk.get("replaces")})
        verdict("trips.gate.warp", chk.get("canStart") is False and row.get("passed") is False and r.get("ok") is False, row.get("detail"))
    finally:
        ksp.warp(index=0); time.sleep(3)
    wait_unpacked(30)
    try:
        ksp.eva("out"); time.sleep(6)
        chk = plan_trip("kerbol").get("check") or {}
        row = gate_row(chk, "NoNearbyVessels")
        r = call("/travel/start", {})
        log("trips.gate.neighbour", {"canStart": chk.get("canStart"), "row": row, "start": r.get("reason")})
        verdict("trips.gate.neighbour", chk.get("canStart") is False and row.get("passed") is False and r.get("ok") is False, row.get("detail"))
    finally:
        try:
            ksp.eva("board"); time.sleep(4)
        except Exception as e:
            print("board failed:", e, flush=True)
    wait_unpacked(30)
    v = world()
    last_dest = (travel().get("last") or {}).get("destination")
    verdict("trips.gate.nothingChanged", v["systems"] == [L, G] and not v["bySystem"].get(NEW) and last_dest == G,
            "groups %s; last trip to %s (want the gate's trip to G)" % (v["systems"], last_dest))
    kerbin_orbit()
    to_ts(save=True)


# ------------------------------------------------------------------ step 6: options and shared helpers

STEP6_USAGE = """
Step 6 (docs/double-pool-plan.md §6 measurements 3-5 and §7 mem, career, mods). These cases need the dev routes of
src/ProceduralGalaxies/Dev/DpoolProbe.cs (/perf, /perf/gc, /career/subject, /compat/eve, /compat/scatterer): build the plugin
with PGAgentBridge=true from a branch that has them (mem falls back to the bridge's frames block without them).
  mem       on pgdouble (Almost-Stock), flying p4step2.py's vessels in L (group 0). ts: in the Tracking Station, memory after a
            forced GC with group 1 empty, loaded with the measured system (and its sky built), and empty again: the cost of
            a second live system (budget 250 MB). frames: group 1 empty, then loaded; in each, in orbit (P4T-L-orbit) and
            landed (P4T-L-lander): frame interval p50/p95, physics-step script time (FixedUpdate) and update time over
            --frame-s; in orbit also three timed forced GCs and the longest frame over --gc-s (budget: frame time within 2 %).
            preloads: --preloads loads into group 1 from flight in group 0 (POST /gmap/load, the map's in-flight path),
            cycling --preload-stars, Mono and Unity after a forced GC after each; the slope of the second half must be at most
            0.5 MB per preload (the P0.9 method); then once more after a scene change. trips: the traveller DP5-trav (as
            trips) flies home -> L, then --rounds rounds of L -> G -> home -> L (the plan's Y -> X -> home -> Y, insert
            trips), Mono and Unity after a forced GC in the Tracking Station after each round; the slope must stay under
            --trip-slope-mb per round. Ends with L in group 0 and G in group 1. Prints a summary table; numbers in dpool.json
            under mem.*. About 35 min with the defaults, about 10 with --quick
  career    on saves/pgcareer, a new career game this case makes through the bridge's New Game (actions/new-game, from the
            main menu: it saves and leaves pgdouble first; never pgtest or pgrings) with the galaxy seed of pgdouble, density
            100 %. Progress for Kerbin, the Mun and Minmus is marked complete so stock offers contracts beyond Kerbin.
            contracts: with L in group 0 and group 1 empty, then with G in group 1 and a vessel (DP6-career-orbit) put in orbit
            of its first planet: --career-days days pass at the Space Center, the save is written, and no contract in it
            may name a pool body (slots 40-79 and the rest); the home guards' lists hold none either. progress: a progress
            tree for every body (97), the group 1 planet's orbit as reached, the R6 numbers (bodies, the ExplorationContract
            threshold). subjects (R5, Q7): a crew report subject for a planet of L shown in group 0 (data submitted), the same
            planet shown in group 1 (another subject: PGSlot4x, no science yet), the sticky group (both groups empty: L
            goes back into group 1, the same subject as there), and back in group 0 when group 1 is taken (the first subject
            with its science). About 10 min
  mods      on the Looks installs: run with KAB_KSP_DIR (and KAB_COMPAT_DATA) set to Looks-EVE or Looks-Scatterer. When the
            install has no saves/pgdouble, Almost-Stock's is copied in first (or PG_DPOOL_SOURCE=<save folder>), and the
            script says so. Systems with air: Y (S420.0.0/0) in group 0, G (S420.0.0/2) and then S420.0.0/643 in group 1.
            EVE (R3): group 0 alone emits layers for its bodies only; a rover (DP6-mods-rover) landed under group 0's clouds;
            G loaded into group 1 from flight: group 1's layers appear, group 0's are rebuilt the same (names, altitudes,
            their own live textures, the right body), the rover's planet keeps its layers, no failure or exception; again
            with S420.0.0/643 replacing G; shots before and after (RECORD: judge by eye). Scatterer (R4): every pool slot's
            planets-list entry names its group's star (PGSlot00 or PGSlot40) with that star's colour, off in the Tracking
            Station; in orbit of a group 0 planet the sky manager's sun is PGSlot00; S420.0.0/643 preloaded into group 1
            leaves it so and re-colours group 1's entries; the vessel moved in the same scene to a group 1 planet gets a sky
            whose sun is PGSlot40 (else a fresh flight there). About 10 min per install
Options (--name=value, or DPOOL_<NAME> in the environment with dashes as underscores; --quick or DPOOL_QUICK=1 for a short run):
  --frame-s=60 (quick 10)  --gc-s=300 (quick 30)  --settle-s=20 (quick 8)  --preloads=20 (quick 6)  --rounds=4 (quick 2)
  --mem-star=420.0.0/717 (the largest system of sector 420.0.0, 29 bodies; L, G, X, Y or any sector/index or VBID)
  --preload-stars=420.0.0/717,G  --mem-parts=ts,frames,preloads,trips  --trip-slope-mb=10  --career-days=30 (quick 10)
"""
__doc__ += STEP6_USAGE

QUICK = "--quick" in sys.argv or os.environ.get("DPOOL_QUICK") == "1"
MB = 1024 * 1024
LARGEST = S("420.0.0/717")          # step 0's largest system in sector 420.0.0 (29 bodies)
CAREER = "pgcareer"
AIR0, AIR1, AIR2 = Y, G, S("420.0.0/643")   # systems with air and clouds (lookseve.py); Y holds no vessels in pgdouble

def opt(name, default, quick=None):
    """A step 6 option: --name=value, else DPOOL_NAME, else the default (the quick one with --quick)."""
    flag = "--" + name + "="
    text = next((a[len(flag):] for a in sys.argv[1:] if a.startswith(flag)), None)
    if text is None:
        text = os.environ.get("DPOOL_" + name.upper().replace("-", "_"))
    base = quick if QUICK and quick is not None else default
    if text is None or text == "":
        return base
    if isinstance(base, list):
        return [x.strip() for x in text.split(",") if x.strip()]
    return type(base)(text)

def star_arg(text):
    """L, G, X or Y, a full VBID, or a sector/index such as 420.0.0/717."""
    named = {"L": L, "G": G, "X": X, "Y": Y}
    return named.get(text) or (text if text.startswith("G") else S(text))

def has_route(path):
    """Whether this build answers GET `path` (an older build has no such route: one 404, no retries)."""
    for _ in range(5):
        try:
            pg(path)
            return True
        except Exception as e:
            if "404" in str(e) or "not_found" in str(e):
                return False
            time.sleep(2)
    return False

def mem_gc():
    """Mono used and heap, Unity allocated and reserved (MB) after two forced collections (as dpoolmem.py)."""
    call("/gc", {}); time.sleep(1)
    m = call("/gc", {}).get("memory") or {}
    return {k: round(m[k] / MB, 1) for k in ("monoUsed", "monoHeap", "unityAllocated", "unityReserved") if m.get(k) is not None}

def slope(ys):
    """Least-squares slope of ys against 0, 1, 2 ...; None for fewer than two values."""
    ys = [y for y in ys if y is not None]
    n = len(ys)
    if n < 2:
        return None
    mx, my = (n - 1) / 2.0, sum(ys) / float(n)
    return sum((x - mx) * (y - my) for x, y in enumerate(ys)) / sum((x - mx) ** 2 for x in range(n))

def pct(a, b):
    """b against a in per cent (None when either is missing)."""
    return None if a in (None, 0) or b is None else round(100.0 * (b - a) / a, 2)

def air_planet(group, st=None):
    """The first shown solid planet with air of a group (a Planet before an OceanPlanet)."""
    rows = [s for s in (st or status()).get("slots") or [] if s.get("group") == group and not s.get("parked") and s.get("atmosphere")]
    return next((s for s in rows if s.get("role") == "Planet"), None) or next((s for s in rows if s.get("role") == "OceanPlanet"), None)

def land_spot(slot):
    """A dry spot within 40° of the equator on a slot's terrain (as lookseve.py)."""
    pts = call("/terrain-at", {"slot": slot, "grid": 12}).get("points") or []
    return next((p for p in pts if abs(p.get("lat", 90)) < 40 and p.get("biome") != "Water"), {"lat": 7, "lon": 23})

def noon(slot, lon):
    """Moves the clock so that `lon` on the slot's body is at noon (Tracking Station or Space Center; daylight shots)."""
    for _ in range(5):
        r = call("/noon-at", {"slot": slot, "lon": lon}); time.sleep(1.5)
        if (r.get("offDeg") or 0) < 3 or r.get("tidallyLocked"):
            break

def launch_buggy(name):
    """A Bug-E Buggy from the runway, renamed `name`; earlier DP6- test vessels of the shown systems removed first."""
    to_sc()
    try:
        call("/remove-vessels", {"prefix": "DP6-"})
    except Exception as e:
        print("remove-vessels failed:", e, flush=True)
    ksp.launch_craft("Bug-E Buggy", facility="SPH"); time.sleep(8)
    tp("rename", {"name": name})

def log_lines(mark, pattern):
    try:
        return re.findall(pattern, ksp.log_since(mark))
    except Exception:
        return []


# ------------------------------------------------------------------ mem (§6 measurements 3-5)

def sample(seconds, perf):
    """Frame interval (and with /perf the physics-step and update script times and Mono collections) over `seconds`."""
    paused = bool(ksp.state().get("paused"))
    if perf:
        call("/perf/start", {})
        time.sleep(seconds)
        r = call("/perf/stop", {})
        r["paused"] = paused or bool(ksp.state().get("paused"))
        try:
            r["bridge"] = {k: ksp.frames().get(k) for k in ("meanMs", "p50Ms", "p95Ms", "p99Ms", "maxMs", "fps")}
        except Exception:
            pass
        return r
    # Without the route: the bridge's frames block (its last 600 frames), polled every 3 s; percentiles are medians of
    # the windows' percentiles, the maximum is exact as long as 600 frames last longer than 3 s.
    windows, t0 = [], time.time()
    while time.time() - t0 < seconds:
        time.sleep(3)
        try:
            windows.append(ksp.frames())
        except Exception:
            pass
    med = lambda k: sorted(w.get(k) or 0 for w in windows)[len(windows) // 2] if windows else None
    return {"approx": True, "paused": paused, "seconds": seconds,
            "frames": {"count": len(windows), "meanMs": med("meanMs"), "p50Ms": med("p50Ms"), "p95Ms": med("p95Ms"), "p99Ms": med("p99Ms"),
                       "maxMs": max((w.get("maxMs") or 0) for w in windows) if windows else None}}

def gc_times(perf, n=3):
    """n forced collections: their duration in ms (/perf/gc), or without it the round trip of POST /gc (two collections)."""
    out = []
    for _ in range(n):
        if perf:
            out.append(round(call("/perf/gc", {}).get("collectMs") or 0, 1))
        else:
            t0 = time.time()
            call("/gc", {})
            out.append(round((time.time() - t0) * 1000, 1))
        time.sleep(1)
    return out

def set_group1(star):
    """In the Tracking Station: L in group 0 and group 1 empty (star None: its vessels parked) or showing `star`."""
    to_ts()
    if star is None:
        if systems()[1] is not None:
            call("/gmap/unload", {"group": 1}); time.sleep(3)
        if systems()[0] != L:
            materialize(L, 0)
    else:
        arrange(L, star)

def mem_ts(star1):
    """A second live system's cost in the Tracking Station: empty, loaded (and its sky built), empty again, after GCs."""
    call("/probe-focus", {"body": "Kerbin"}); time.sleep(2)
    set_group1(None); time.sleep(6)
    e1 = mem_gc()
    set_group1(star1); time.sleep(12)
    ld = mem_gc()
    call("/probe-focus", {"body": PROXY[1]})
    sky = {}
    for _ in range(40):
        sky = call("/p5/sky-status")
        if not sky.get("enabled") or (sky.get("foreign1") or {}).get("ready"):
            break
        time.sleep(1)
    time.sleep(2)
    ld_sky = mem_gc()
    call("/probe-focus", {"body": "Kerbin"}); time.sleep(2)
    set_group1(None); time.sleep(6)
    e2 = mem_gc()
    base = {k: (e1[k] + e2[k]) / 2 for k in e1 if k in e2}
    cost = {k: round(ld[k] - base[k], 1) for k in base if k in ld}
    cost_sky = {k: round(ld_sky[k] - base[k], 1) for k in base if k in ld_sky}
    out = {"star": star1, "bodies": None, "emptyBefore": e1, "loaded": ld, "loadedWithSky": ld_sky, "emptyAfter": e2,
           "costMB": cost, "costWithSkyMB": cost_sky, "leftMB": {k: round(e2[k] - e1[k], 1) for k in e1 if k in e2},
           "skyBuilt": bool((sky.get("foreign1") or {}).get("ready"))}
    log("mem.ts", out)
    total = (cost_sky.get("unityAllocated") or 0) + max(cost_sky.get("monoUsed") or 0, 0)
    verdict("mem.budget.memory", total <= 250, "group 1 loaded costs %.1f MB (Unity %s, Mono %s, its sky %s) in the Tracking Station; budget 250 MB"
            % (total, cost_sky.get("unityAllocated"), cost_sky.get("monoUsed"), "built" if out["skyBuilt"] else "not built"))
    return out

def mem_frames(perf, star1, frame_s, gc_s, settle_s):
    """Flight in group 0 with group 1 empty, then loaded: frame and step times in orbit and landed; GC pauses in orbit."""
    out = {}
    for state, star in (("empty", None), ("loaded", star1)):
        set_group1(star)
        st = status()
        out[state] = {"groups": list(systems()), "group1Bodies": (groups(st).get(1) or {}).get("bodies"),
                      "group1Vessels": len(group_vessels(1, st))}
        for situation, vessel in (("orbit", L_ORBIT), ("landed", L_LANDER)):
            key = "mem.%s.%s" % (state, situation)
            a = fly(vessel)
            if situation == "landed":
                a = calm_landed() or a
            time.sleep(settle_s)
            m = mem_gc()
            s = sample(frame_s, perf)
            row = {"vessel": a.get("name"), "situation": a.get("situation"), "groups": out[state]["groups"], "memory": m,
                   "seconds": frame_s, "frames": s.get("frames"), "fixed": s.get("fixed"), "update": s.get("update"),
                   "gcCollections": s.get("gcCollections"), "paused": s.get("paused"), "approx": s.get("approx", False),
                   "cap": {k: s.get(k) for k in ("targetFrameRate", "vSyncCount", "fixedDeltaTime", "timeScale")}, "bridge": s.get("bridge")}
            if situation == "orbit":
                row["gcMs"] = gc_times(perf)
                long_ = sample(gc_s, perf)
                row["long"] = {"seconds": gc_s, "frames": long_.get("frames"), "gcCollections": long_.get("gcCollections"),
                               "paused": long_.get("paused")}
            log(key, row)
            out[state][situation] = row
        to_ts(save=True)
    return out

def mem_preloads(n, stars, settle_s):
    """n loads into group 1 from flight in group 0 (P4T-L-orbit): Mono and Unity after a GC after each; then a scene change."""
    to_ts()
    arrange(L, G)
    call("/gmap/load-group", {"group": "auto"})
    fly(L_ORBIT)
    # Start with a system group 1 does not show, so that every load re-skins.
    cycle = [star_arg(s) for s in stars]
    while cycle and cycle[0] == systems()[1]:
        cycle = cycle[1:] + cycle[:1]
    before = mem_gc()
    rows = []
    for i in range(n):
        star = cycle[i % len(cycle)]
        t0 = time.time()
        r = call("/gmap/load", {"star": star, "group": 1})
        took = round(time.time() - t0, 2)
        time.sleep(settle_s)
        row = {"n": i + 1, "star": star, "ok": r.get("ok"), "reason": r.get("reason"), "ms": r.get("ms"), "seconds": took,
               "parked": r.get("parked"), "restored": r.get("restored")}
        row.update(mem_gc())
        rows.append(row)
        log("mem.preloads", rows)
        if not r.get("ok"):
            break
    half = rows[len(rows) // 2:]
    fit = {"monoPerPreloadMB": slope([r.get("monoUsed") for r in half]), "unityPerPreloadMB": slope([r.get("unityAllocated") for r in half]),
           "monoAllMB": slope([r.get("monoUsed") for r in rows]), "before": before, "preloads": len(rows)}
    to_ts(save=True)
    fit["afterSceneChange"] = mem_gc()
    log("mem.preloads.fit", fit)
    ok_all = len(rows) == n and all(r.get("ok") for r in rows)
    verdict("mem.preloads.ok", ok_all, "%d of %d loads into group 1 from flight; %s" % (sum(1 for r in rows if r.get("ok")), n,
                                                                                        next((r.get("reason") for r in rows if not r.get("ok")), "all loaded")))
    mono = fit["monoPerPreloadMB"]
    verdict("mem.preloads.slope", mono is not None and mono <= 0.5,
            "Mono %s MB per preload over the second half (budget 0.5), Unity %s; Mono %s MB before, %s after the last, %s after a scene change"
            % (None if mono is None else round(mono, 2), None if fit["unityPerPreloadMB"] is None else round(fit["unityPerPreloadMB"], 2),
               before.get("monoUsed"), rows[-1].get("monoUsed") if rows else None, fit["afterSceneChange"].get("monoUsed")))
    return {"rows": rows, "fit": fit}

def soak_trip(star):
    """One trip of the traveller to `star` (a VBID or "kerbol"), without step 5's checks: arrived or not, and its time."""
    t = plan_trip(star)
    chk = t.get("check") or {}
    if not chk.get("canStart"):
        return {"star": star, "ok": False, "reason": "; ".join(chk.get("reasons") or [])}
    t0 = time.time()
    r = call("/travel/start", {})
    if not r.get("ok"):
        return {"star": star, "ok": False, "reason": r.get("reason")}
    t = travel() if r.get("state") == "arrived" else wait_trip()
    last = t.get("last") or {}
    wait_unpacked(40)
    time.sleep(1)
    return {"star": star, "ok": last.get("state") == "arrived", "state": last.get("state"), "kind": last.get("kind"),
            "ms": last.get("totalMs"), "seconds": round(time.time() - t0, 1), "reason": last.get("failure")}

def mem_trips(rounds, slope_mb):
    """The traveller home -> L, then rounds of L -> G -> home -> L; Mono and Unity after a GC in the Tracking Station."""
    trav_start()
    first = soak_trip(L)
    rows = []
    for k in range(rounds):
        trips_ = [soak_trip(G), soak_trip("kerbol"), soak_trip(L)]
        flight = mem_gc()
        to_ts(save=True)
        row = {"round": k + 1, "trips": trips_, "inFlight": flight, "ts": mem_gc()}
        rows.append(row)
        log("mem.trips.rounds", rows)
        verdict("mem.trips.round%d.arrived" % (k + 1), all(t.get("ok") for t in trips_),
                "; ".join("%s %s" % (t.get("star"), t.get("state") or t.get("reason")) for t in trips_))
        if not all(t.get("ok") for t in trips_):
            break
        fly(TRAV)
    if scene_now() != "FLIGHT":
        fly(TRAV)
    home = soak_trip("kerbol")
    kerbin_orbit()
    to_ts(save=True)
    mono = [r["ts"].get("monoUsed") for r in rows]
    fit = {"first": first, "home": home, "monoMB": mono, "unityMB": [r["ts"].get("unityAllocated") for r in rows],
           "monoPerRoundMB": slope(mono), "unityPerRoundMB": slope([r["ts"].get("unityAllocated") for r in rows])}
    log("mem.trips.fit", fit)
    s = fit["monoPerRoundMB"]
    verdict("mem.trips.flat", s is not None and s <= slope_mb and len(rows) == rounds,
            "Mono after a GC in the Tracking Station per round: %s MB; %s MB per round (at most %s; P4 step 2: 1264, 1321, 1237, 1263)"
            % (mono, None if s is None else round(s, 1), slope_mb))
    return {"rows": rows, "fit": fit}

def dig(row, *path):
    for p in path:
        row = row.get(p) if isinstance(row, dict) else None
    return row

def mem_summary(res, conf):
    """The table printed at the end of mem (also stored as mem.summary) and the frame-time budget verdicts."""
    fr = res.get("frames") or {}
    e, l = fr.get("empty") or {}, fr.get("loaded") or {}
    rows = []

    def add(what, a, b, change=None, unit=""):
        rows.append({"what": what, "empty": a, "loaded": b, "change": change, "unit": unit})

    med = lambda v: sorted(v)[len(v) // 2] if v else None
    for situation in ("orbit", "landed"):
        for block, label in (("frames", "frame interval"), ("fixed", "physics step"), ("update", "Update to LateUpdate")):
            for q in ("p50Ms", "p95Ms"):
                a, b = dig(e, situation, block, q), dig(l, situation, block, q)
                if a is not None or b is not None:
                    add("%s, %s %s (ms)" % (situation, label, q[:3]), a, b, pct(a, b), "%")
    a, b = med(dig(e, "orbit", "gcMs")), med(dig(l, "orbit", "gcMs"))
    add("forced GC, median of 3 (ms)", a, b, pct(a, b), "%")
    a, b = dig(e, "orbit", "long", "frames", "maxMs"), dig(l, "orbit", "long", "frames", "maxMs")
    add("longest frame in %s s (ms)" % conf.get("gcS"), a, b, pct(a, b), "%")
    add("frames over 50 ms in %s s" % conf.get("gcS"), dig(e, "orbit", "long", "frames", "over50"), dig(l, "orbit", "long", "frames", "over50"))
    add("Mono collections in %s s" % conf.get("gcS"), dig(e, "orbit", "long", "gcCollections"), dig(l, "orbit", "long", "gcCollections"))
    ts = res.get("ts") or {}
    for k, label in (("unityAllocated", "Unity allocated, Tracking Station (MB)"), ("monoUsed", "Mono used, Tracking Station (MB)")):
        add(label, dig(ts, "emptyBefore", k), dig(ts, "loadedWithSky", k), dig(ts, "costWithSkyMB", k), "MB")
    for k, label in (("unityAllocated", "Unity allocated, in orbit (MB)"), ("monoUsed", "Mono used, in orbit (MB)")):
        a, b = dig(e, "orbit", "memory", k), dig(l, "orbit", "memory", k)
        add(label, a, b, None if a is None or b is None else round(b - a, 1), "MB")
    pre = dig(res, "preloads", "fit") or {}
    trp = dig(res, "trips", "fit") or {}
    soak = [("preloads: Mono per preload, second half (MB)", pre.get("monoPerPreloadMB")),
            ("preloads: Unity per preload, second half (MB)", pre.get("unityPerPreloadMB")),
            ("preloads: Mono after the last, then after a scene change (MB)",
             [(dig(res, "preloads", "rows") or [{}])[-1].get("monoUsed"), dig(pre, "afterSceneChange", "monoUsed")]),
            ("trips: Mono per round, Tracking Station (MB)", trp.get("monoMB")),
            ("trips: Mono slope (MB per round)", trp.get("monoPerRoundMB"))]

    def fmt(v):
        if isinstance(v, list):
            return ", ".join(fmt(x) for x in v)
        return "-" if v is None else ("%.2f" % v if isinstance(v, float) else str(v))

    print("\nmem summary: group 1 empty against group 1 showing %s%s" % (conf.get("star"), "" if conf.get("perf") else " (frame times approximate: no /perf route)"), flush=True)
    print("%-48s %12s %12s %12s" % ("", "empty", "loaded", "change"), flush=True)
    for r in rows:
        ch = "-" if r["change"] is None else ("%+.2f %s" % (r["change"], r["unit"])).strip()
        print("%-48s %12s %12s %12s" % (r["what"], fmt(r["empty"]), fmt(r["loaded"]), ch), flush=True)
    for what, v in soak:
        if v is not None:
            print("%-48s %s" % (what, fmt(v)), flush=True)
    log("mem.summary", {"rows": rows, "soak": {w: v for w, v in soak}, "config": conf})
    # Budget: frame time within 2 % with group 1 loaded. A capped frame rate hides CPU cost: the step and update times show it.
    for situation in ("orbit", "landed"):
        f0, f1 = dig(e, situation, "frames"), dig(l, situation, "frames")
        if not f0 or not f1:
            continue
        cap = dig(e, situation, "cap") or {}
        capped = (cap.get("targetFrameRate") or 0) > 0 or (cap.get("vSyncCount") or 0) > 0
        d50, d95 = pct(f0.get("p50Ms"), f1.get("p50Ms")), pct(f0.get("p95Ms"), f1.get("p95Ms"))
        verdict("mem.budget.frames.%s" % situation, d50 is not None and d95 is not None and d50 <= 2 and d95 <= 2,
                "p50 %s -> %s ms (%s %%), p95 %s -> %s ms (%s %%)%s; physics step p50 %s %%, update p50 %s %%"
                % (fmt(f0.get("p50Ms")), fmt(f1.get("p50Ms")), d50, fmt(f0.get("p95Ms")), fmt(f1.get("p95Ms")), d95,
                   " (frame rate capped: targetFrameRate %s, vSync %s)" % (cap.get("targetFrameRate"), cap.get("vSyncCount")) if capped else "",
                   pct(dig(e, situation, "fixed", "p50Ms"), dig(l, situation, "fixed", "p50Ms")),
                   pct(dig(e, situation, "update", "p50Ms"), dig(l, situation, "update", "p50Ms"))))
    paused = ["%s %s" % (k, s) for k, v in (("empty", e), ("loaded", l)) for s in ("orbit", "landed") if dig(v, s, "paused")]
    if paused:
        verdict("mem.notPaused", False, "KSP was paused during %s: those frame numbers mean nothing" % paused)

def mem():
    """§6 measurements 3-5 with both groups: frame and step times, GC pauses, memory, preload and trip soaks."""
    ensure_save()
    perf = has_route("/perf")
    star1 = star_arg(opt("mem-star", "420.0.0/717"))
    conf = {"perf": perf, "quick": QUICK, "star": star1, "frameS": opt("frame-s", 60, 10), "gcS": opt("gc-s", 300, 30),
            "settleS": opt("settle-s", 20, 8), "preloads": opt("preloads", 20, 6), "rounds": opt("rounds", 4, 2),
            "preloadStars": [star_arg(s) for s in opt("preload-stars", ["420.0.0/717", "G"])],
            "parts": opt("mem-parts", ["ts", "frames", "preloads", "trips"]), "tripSlopeMB": opt("trip-slope-mb", 10.0),
            "install": ksp.root}
    log("mem.config", conf)
    if not perf:
        record("mem.perf", "this build has no /perf route (Dev/DpoolProbe.cs): frame times come from the bridge's 600-frame window "
                           "polled every 3 s, there are no step times, and a GC is timed by the round trip of POST /gc")
    to_ts()
    arrange(L, G)
    make_group1_vessels()
    to_ts()
    arrange(L, G)
    res = {}
    if "ts" in conf["parts"]:
        res["ts"] = mem_ts(star1)
    if "frames" in conf["parts"]:
        res["frames"] = mem_frames(perf, star1, conf["frameS"], conf["gcS"], conf["settleS"])
    if "preloads" in conf["parts"]:
        res["preloads"] = mem_preloads(conf["preloads"], conf["preloadStars"], min(conf["settleS"], 6))
    if "trips" in conf["parts"]:
        res["trips"] = mem_trips(conf["rounds"], conf["tripSlopeMB"])
    to_ts(save=True)
    arrange(L, G)
    mem_summary(res, conf)


# ------------------------------------------------------------------ career (§7, R5, R6)

# Every key the 1.12.5 contracts (Contracts, FinePrint, SentinelMission) save a body under, by index or by name.
BODY_KEYS = ("body", "bodyName", "targetBody", "TargetBody", "deliveryBody", "finalBody", "focusBody", "FocusBody", "innerBody", "outerBody")
SLOT_NAME = re.compile(r"^PGSlot(\d\d)$")

def career_save():
    """saves/pgcareer loaded in the Tracking Station: made with the bridge's New Game when missing (from the main menu,
    after saving and leaving pgdouble), with pgdouble's galaxy seed and 100 % density."""
    saves = os.path.join(ksp.root, "saves")
    st = ksp.state()
    if st.get("save") in FORBIDDEN:
        raise SystemExit("Refusing: the loaded save is " + str(st.get("save")) + ".")
    if st.get("gameLoaded") and st.get("save") not in (SAVE, CAREER) and not SWITCH_SAVE:
        raise SystemExit("The loaded save is " + str(st.get("save")) + ": leave it yourself (or pass --switch-save) first.")
    if not os.path.isdir(os.path.join(saves, CAREER)):
        if st.get("gameLoaded"):
            if st.get("scene") == "FLIGHT":
                scene("TRACKSTATION", save=True); time.sleep(4)
            scene("MAINMENU", save=True); time.sleep(4)
        ksp.new_game(CAREER, "CAREER"); time.sleep(6)
        ksp.guard_save([CAREER])
        g = call("/galaxy", {"seed": SEED, "densityPerMille": 1000})
        if not g.get("ok"):
            raise SystemExit("The new career game did not take the galaxy seed: " + str(g.get("reason")) + " (saves/pgcareer is left as made).")
        time.sleep(2)
        ksp.save("persistent")
        print("made saves/pgcareer: a new career game (the bridge's New Game, Normal) with galaxy seed " + SEED, flush=True)
        log("career.made", {"galaxy": g})
    elif st.get("save") != CAREER or not st.get("gameLoaded"):
        if st.get("scene") == "FLIGHT":
            scene("TRACKSTATION", save=True); time.sleep(4)
        ksp.load_save(CAREER, scene="TRACKSTATION"); time.sleep(6)
    ksp.guard_save([CAREER])
    st = ksp.state()
    if st.get("gameMode") != "CAREER":
        raise SystemExit("saves/pgcareer is not a career game (mode %s). Move it away and run career again to make a new one." % st.get("gameMode"))
    seed = galaxy().get("seed")
    if seed != SEED:
        raise SystemExit("saves/pgcareer has galaxy seed %s, not %s. Move it away and run career again to make a new one." % (seed, SEED))
    to_ts()

def contract_targets(stock):
    """Every contract in saves/pgcareer/persistent.sfs with the bodies its nodes name (by index or by name)."""
    path = os.path.join(ksp.root, "saves", CAREER, "persistent.sfs")
    root = parse_cfg(open(path, encoding="utf-8", errors="replace").read())
    game = (children(root, "GAME") or [root])[0]
    cs = next((s for s in children(game, "SCENARIO") if value(s, "name") == "ContractSystem"), None)
    out = []

    def walk(node, refs):
        for k, v in node["values"]:
            if k in BODY_KEYS and v != "":
                for part in v.split(","):
                    part = part.strip()
                    slot = None
                    if part.lstrip("-").isdigit():
                        i = int(part)
                        slot = i - stock if i >= stock else None
                    else:
                        m = SLOT_NAME.match(part)
                        slot = int(m.group(1)) if m else None
                    refs.append({"key": k, "value": part, "slot": slot, "group": None if slot is None else slot // GROUP_SIZE})
        for _, sub in node["nodes"]:
            walk(sub, refs)

    for holder in children(cs, "CONTRACTS") if cs else []:
        for c in children(holder, "CONTRACT"):
            refs = []
            walk(c, refs)
            out.append({"type": value(c, "type"), "state": value(c, "state"), "refs": refs})
    return out

def warp_days(days):
    """Lets `days` Kerbin days pass at the Space Center, five at a time, so stock's contract system offers and expires."""
    to_sc()
    left = days
    while left > 0:
        step = min(5, left)
        ut0 = ksp.state().get("ut") or 0
        target = ut0 + step * 21600
        ksp.warp(seconds=step * 21600)
        t0 = time.time()
        while time.time() - t0 < 120 and (ksp.state().get("ut") or 0) < target - 1:
            time.sleep(2)
        time.sleep(4)
        left -= step

def career_contracts(key, days, stock):
    """Days pass; the save's contracts and the home guards' lists must name no pool body."""
    warp_days(days)
    ksp.save("persistent"); time.sleep(2)
    cons = contract_targets(stock)
    pool = [{"type": c["type"], "state": c["state"], "ref": r} for c in cons for r in c["refs"] if r["slot"] is not None]
    named = {}
    for c in cons:
        for r in c["refs"]:
            named[r["value"]] = named.get(r["value"], 0) + 1
    states = {}
    for c in cons:
        states[c["state"]] = states.get(c["state"], 0) + 1
    log(key, {"contracts": len(cons), "byState": states, "withBodies": sum(1 for c in cons if c["refs"]), "bodiesNamed": named,
              "types": sorted({c["type"] for c in cons if c["type"]}), "poolTargets": pool})
    verdict(key + ".noGroup1", not [p for p in pool if p["ref"]["group"] == 1],
            "%d contracts (%s), %d name a body (%s); pool targets: %s" % (len(cons), states, sum(1 for c in cons if c["refs"]), named, pool[:4]))
    verdict(key + ".noPool", not pool, pool[:4])
    hg = call("/home-guards")
    lists = {k: v for k, v in hg.items() if k not in ("ok", "message", "enabled", "hits")}
    leaks = {k: v for k, v in lists.items() if "PGSlot" in json.dumps(v)}
    log(key + ".guards", {"lists": lists, "hits": hg.get("hits"), "enabled": hg.get("enabled")})
    verdict(key + ".guards", hg.get("enabled") and not leaks, "pool bodies in %s" % leaks if leaks else "hits %s" % hg.get("hits"))

def career_progress(stock):
    """A vessel in orbit of group 1's first planet: its progress tree and orbit node; every body has a tree; the R6 numbers."""
    p = first_planet(1)
    if p is None:
        verdict("career.progress.setup", False, "group 1 shows no solid planet")
        return
    name = p["internalName"]
    flown = None
    try:
        launch_buggy("DP6-career-orbit")
        flown = call("/orbit-planet-slot", {"slot": p["slot"]}).get("message")
        time.sleep(8)
        wait_unpacked()
        time.sleep(4)
    except Exception as e:
        flown = "launch or orbit failed: %r" % e
    a = active()
    tree = next(iter(tp("progress", {"body": name}).get("trees") or []), {})
    log("career.progress.flight", {"slot": name, "displayName": p.get("displayName"), "flown": flown,
                                   "vessel": {k: a.get(k) for k in ("name", "mainBody", "situation")}, "tree": tree})
    record("career.progress.flight", "%s (%s): a vessel %s; its progress orbit %s, flyby %s" %
           (name, p.get("displayName"), a.get("situation") or flown, tree.get("orbit"), tree.get("flyby")))
    if tree.get("orbit") not in ("reached", "complete"):
        tp("progress", {"body": name, "action": "reach", "part": "orbit"})   # so the next contracts round sees a reached group 1 body
    to_sc(save=True)
    allp = tp("progress", {"all": "true"})
    trees = allp.get("trees") or []
    st = status()
    count = st.get("bodyCount")
    reached = [t["body"] for t in trees if t.get("reached")]
    log("career.progress", {"treeCount": allp.get("treeCount"), "bodyCount": count, "reached": reached,
                            "explorationThreshold": (count or 0) // 2, "slot": name})
    verdict("career.progress.trees", allp.get("treeCount") == count and any(t.get("body") == name for t in trees),
            "%s progress trees for %s bodies; %s has one" % (allp.get("treeCount"), count, name))
    verdict("career.progress.group1Reached", name in reached, "%s reached: %s" % (name, name in reached))
    record("career.progress.r6", "%s bodies: ExplorationContract's threshold is %d reached bodies (28 in stock); reached now: %d (%s)"
           % (count, (count or 0) // 2, len(reached), ", ".join(reached[:12])))

def career_subjects():
    """R5 and Q7: a planet of L keys its science on the slot it is shown in; the sticky group brings back the same subject."""
    to_ts()
    call("/probe-focus", {"body": "Kerbin"}); time.sleep(2)
    if systems()[1] is not None:
        call("/gmap/unload", {"group": 1}); time.sleep(2)
    if group_of(L) != 0:
        materialize(L, 0)
    p = first_planet(0)
    if p is None:
        verdict("career.subjects.setup", False, "L shows no solid planet in group 0")
        return
    planet = p["live"]

    def where_planet():
        return next((s for s in status().get("slots") or [] if s.get("live") == planet and not s.get("parked")), {})

    def subj(slot_name, submit=0):
        return call("/career/subject", {"body": slot_name, "experiment": "crewReport", "situation": "InSpaceLow", "submit": submit})

    def load(star, group=None):
        r = call("/gmap/load", {"star": star} if group is None else {"star": star, "group": group})
        time.sleep(3)
        return r

    a = subj(p["internalName"], submit=8)
    a = subj(p["internalName"])
    log("career.subjects.group0", a)
    # L out of group 0 (X takes it), then back by the load rule: group 1 is the only empty group.
    load(X, 0)
    r1 = load(L)
    p1 = where_planet()
    b = subj(p1.get("internalName") or "")
    log("career.subjects.group1", {"load": {k: r1.get(k) for k in ("ok", "group", "reason")}, "slot": p1.get("internalName"), "subject": b})
    verdict("career.r5.otherSlot", r1.get("group") == 1 and b.get("id") and b.get("id") != a.get("id")
            and b.get("id") == (a.get("id") or "").replace(p["internalName"], p1.get("internalName") or "?") and (b.get("science") or 0) == 0
            and (a.get("science") or 0) > 0,
            "group 0: %s (%s science); group 1: %s (%s science)" % (a.get("id"), a.get("science"), b.get("id"), b.get("science")))
    record("career.r5", "%s keys its crew report on %s in group 0 and on %s in group 1: science for it can be collected twice (R5)"
           % (p.get("displayName"), p["internalName"], p1.get("internalName")))
    # Sticky (Q7): both groups emptied; L goes back into group 1, its last group, though group 0 is free too.
    last = (galaxy().get("lastGroups") or {}).get(L)
    call("/gmap/unload", {"group": 1}); call("/gmap/unload", {"group": 0}); time.sleep(2)
    r2 = load(L)
    p2 = where_planet()
    c = subj(p2.get("internalName") or "")
    log("career.subjects.sticky", {"lastGroup": last, "load": {k: r2.get(k) for k in ("ok", "group", "reason")}, "slot": p2.get("internalName"), "subject": c})
    verdict("career.q7.sticky", last == 1 and r2.get("group") == 1 and c.get("id") == b.get("id"),
            "last group %s; loaded into %s; subject %s (want %s)" % (last, r2.get("group"), c.get("id"), b.get("id")))
    # Group 1 taken (Y): L goes into group 0 and finds its first subject with its science.
    call("/gmap/unload", {"group": 1}); time.sleep(2)
    load(Y, 1)
    r3 = load(L)
    p3 = where_planet()
    d = subj(p3.get("internalName") or "")
    log("career.subjects.back", {"load": {k: r3.get(k) for k in ("ok", "group", "reason")}, "slot": p3.get("internalName"), "subject": d})
    verdict("career.q7.backInGroup0", r3.get("group") == 0 and d.get("id") == a.get("id") and d.get("science") == a.get("science"),
            "loaded into %s; subject %s with %s science (want %s with %s)" % (r3.get("group"), d.get("id"), d.get("science"), a.get("id"), a.get("science")))

def career():
    """Career checks on pgcareer: contracts with group 1 empty and loaded, progress for group 1, science subjects (R5, Q7)."""
    if not has_route("/compat/eve"):
        raise SystemExit("This build has no step 6 dev routes (Dev/DpoolProbe.cs): build the plugin with PGAgentBridge=true from this branch.")
    career_save()
    mark = ksp.mark("dpool-career")
    days = opt("career-days", 30, 10)
    st = status()
    stock = st.get("stockBodyCount") or 17
    log("career.setup", {"bodyCount": st.get("bodyCount"), "stockBodyCount": stock, "groups": list(systems()), "days": days})
    for body, parts in (("Kerbin", ("orbit",)), ("Mun", ("flyby", "orbit", "landing")), ("Minmus", ("flyby", "orbit"))):
        for part in parts:
            tp("progress", {"body": body, "action": "complete", "part": part})
    to_ts()
    call("/probe-focus", {"body": "Kerbin"}); time.sleep(2)
    if systems()[1] is not None:
        call("/gmap/unload", {"group": 1}); time.sleep(2)
    if systems()[0] != L:
        materialize(L, 0)
    career_contracts("career.contracts.group1Empty", days, stock)
    to_ts()
    if systems()[1] != G:
        materialize(G, 1)
    career_progress(stock)
    career_contracts("career.contracts.group1Loaded", days, stock)
    career_subjects()
    to_ts(save=True)
    errs = errors_since(mark)
    log("career.errors", errs)
    verdict("career.noExceptions", not exceptions(errs), exceptions(errs)[:3])
    # Back to pgdouble, so that the other cases run without --switch-save.
    if os.path.isdir(os.path.join(ksp.root, "saves", SAVE)):
        ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(6)


# ------------------------------------------------------------------ mods (§7, R3 EVE, R4 Scatterer)

def mods_save():
    """pgdouble in this install: copied from Almost-Stock's saves (or PG_DPOOL_SOURCE) when missing, then loaded."""
    dst = os.path.join(ksp.root, "saves", SAVE)
    if not os.path.isdir(dst):
        src = os.environ.get("PG_DPOOL_SOURCE") or os.path.join(os.path.dirname(ksp.root.rstrip("/")), "Almost-Stock", "saves", SAVE)
        if not os.path.isfile(os.path.join(src, "persistent.sfs")):
            raise SystemExit("This install (%s) has no saves/%s and there is none at %s to copy. Run dpool.py on Almost-Stock first "
                             "(it makes pgdouble from pgtravel), or set PG_DPOOL_SOURCE to a pgdouble save folder." % (ksp.root, SAVE, src))
        shutil.copytree(src, dst, ignore=shutil.ignore_patterns("*.kabbackup-*", "pg-before-trip*", "dpool-a*", "dpool-b*", "quicksave*"))
        print("copied %s to %s: this install had no %s save" % (src, dst, SAVE), flush=True)
        log("mods.copied", {"from": src, "to": dst, "at": time.strftime("%Y-%m-%d %H:%M:%S")})
    ensure_save()

def eve_state():
    e = call("/compat/eve")
    by = {}
    for o in e.get("objects") or []:
        if o.get("alive"):
            by.setdefault(o.get("body"), []).append(o)
    return e, by

def eve_in_group(by, group):
    return {b: objs for b, objs in by.items() if objs and objs[0].get("group") == group}

def eve_sig(by, group):
    """What a group's layers must keep when the other group's clouds are emitted: per body, each layer's name, altitude and
    texture name (the texture object itself is new at every emit)."""
    return {b: sorted([o.get("name") or "", round(float(o.get("altitude") or 0), 1), o.get("texture") or ""] for o in objs)
            for b, objs in eve_in_group(by, group).items()}

def eve_problems(by, group=None):
    """Layers not built right: the body did not resolve to itself, the texture is missing, destroyed or another slot's, no shell."""
    out = []
    for b, objs in by.items():
        for o in objs:
            if o.get("group") is None or (group is not None and o.get("group") != group):
                continue   # a stock body's layers (a config pack) are not ours
            if o.get("resolved") != b:
                out.append("%s resolved to %s" % (b, o.get("resolved")))
            if not o.get("textureAlive"):
                out.append("%s: texture gone" % b)
            elif "/%s/" % b not in (o.get("texture") or ""):
                out.append("%s: texture %s" % (b, o.get("texture")))
            if o.get("layer2D") and not o.get("mesh"):
                out.append("%s: no shell mesh" % b)
    return out

def eve_wait(pred, timeout=90):
    """Polls /compat/eve until pred(e, by) holds and the layers stay the same for 3 s (EVE's settle and the texture worker)."""
    t0, last, same = time.time(), None, 0
    e, by = eve_state()
    while time.time() - t0 < timeout:
        e, by = eve_state()
        sig = json.dumps([eve_sig(by, 0), eve_sig(by, 1)], sort_keys=True)
        same = same + 1 if sig == last else 0
        last = sig
        if pred(e, by) and same >= 3:
            break
        time.sleep(1)
    return e, by

def eve_shots(tag):
    for hdg, pitch, dist in ((0, -6, 12), (120, 30, 40)):
        call("/flight-camera", {"headingDeg": hdg, "pitchDeg": pitch, "distance": dist}); time.sleep(3)
        shot("mods-eve-%s-h%d" % (tag, hdg))

def mods_eve():
    """R3: group 1's clouds emitted while the player is under group 0's; group 0's rebuilt the same."""
    to_ts()
    call("/probe-focus", {"body": "Kerbin"}); time.sleep(2)
    if systems()[1] is not None:
        call("/gmap/unload", {"group": 1}); time.sleep(2)
    if systems()[0] != AIR0:
        materialize(AIR0, 0)
    e0, by0 = eve_wait(lambda e, by: eve_in_group(by, 0))
    log("mods.eve.ts", {"eve": {k: e0.get(k) for k in ("present", "active", "emitted", "setupMs", "failure", "stubBodies", "reason")},
                        "bodies": {b: len(o) for b, o in by0.items()}})
    if (e0.get("objects") is None or e0.get("reason")) and not by0:
        verdict("mods.eve.ts.group0", False, e0.get("reason") or "no live EVE layers")
        return
    verdict("mods.eve.ts.group0", eve_in_group(by0, 0) and not eve_in_group(by0, 1) and not eve_problems(by0) and not e0.get("failure"),
            "group 0 bodies with layers %s; group 1 %s; problems %s; failure %s" % (sorted(eve_in_group(by0, 0)), sorted(eve_in_group(by0, 1)),
                                                                                  eve_problems(by0)[:4], e0.get("failure")))
    p = air_planet(0)
    if p is None:
        verdict("mods.eve.setup", False, "group 0 shows no planet with air")
        return
    spot = land_spot(p["slot"])
    noon(p["slot"], spot["lon"])
    launch_buggy("DP6-mods-rover")
    call("/orbit-planet-slot", {"slot": p["slot"]}); time.sleep(6)
    wait_unpacked()
    call("/land-on-planet-slot", {"slot": p["slot"], "lat": spot["lat"], "lon": spot["lon"], "height": 10})
    ksp.group("brakes", True)
    a0 = calm_landed() or {}
    e1, by1 = eve_wait(lambda e, by: eve_in_group(by, 0), 30)
    sig0 = eve_sig(by1, 0)
    eve_shots("before")
    log("mods.eve.landed", {"planet": p["internalName"], "displayName": p.get("displayName"), "spot": spot,
                            "vessel": {k: a0.get(k) for k in ("name", "mainBody", "situation", "latitude", "longitude")},
                            "layers": by1.get(p["internalName"])})
    for step, star in (("preload", AIR1), ("replace", AIR2)):
        key = "mods.eve." + step
        before1 = eve_sig(by1, 1)
        mark = ksp.mark("dpool-" + key)
        r = call("/gmap/load", {"star": star, "group": 1})
        e2, by2 = eve_wait(lambda e, by: eve_in_group(by, 1) and eve_sig(by, 1) != before1)
        errs = errors_since(mark)
        setup = log_lines(mark, r"EVE: (\d+) generated cloud layers applied in (\d+) ms")
        a = active()
        log(key, {"load": {k: r.get(k) for k in ("ok", "reason", "group", "ms", "parked", "restored")}, "setups": setup,
                  "eve": {k: e2.get(k) for k in ("active", "emitted", "setupMs", "failure")},
                  "group0": sorted(eve_in_group(by2, 0)), "group1": sorted(eve_in_group(by2, 1)), "errors": errs})
        verdict(key + ".loaded", r.get("ok") and group_of(star) == 1 and group_of(AIR0) == 0,
                "%s; groups %s" % (r.get("reason") or "loaded into group %s" % r.get("group"), systems()))
        verdict(key + ".group1Emitted", eve_in_group(by2, 1) and not eve_problems(by2, 1),
                "group 1 bodies with layers %s; problems %s" % (sorted(eve_in_group(by2, 1)), eve_problems(by2, 1)[:4]))
        g0 = eve_sig(by2, 0)
        verdict(key + ".group0Same", g0 == sig0 and not eve_problems(by2, 0),
                "changed: %s; problems %s" % ([b for b in set(g0) | set(sig0) if g0.get(b) != sig0.get(b)][:4], eve_problems(by2, 0)[:4]))
        mine = by2.get(p["internalName"]) or []
        still = a.get("situation") == "LANDED" and abs((a.get("latitude") or 0) - (a0.get("latitude") or 0)) < 5e-5 \
            and abs((a.get("longitude") or 0) - (a0.get("longitude") or 0)) < 5e-5
        verdict(key + ".overTheRover", mine and all(o.get("textureAlive") and o.get("mesh") for o in mine) and still,
                "%d layers over %s; the rover %s at %s, %s" % (len(mine), p["internalName"], a.get("situation"), a.get("latitude"), a.get("longitude")))
        verdict(key + ".noFailure", e2.get("active") and not e2.get("failure"), e2.get("failure"))
        verdict(key + ".noExceptions", not exceptions(errs), exceptions(errs)[:3])
        record(key + ".setup", "EVE setups during the load: %s (layers, ms)" % setup)
        eve_shots("after-" + step)
        by1 = by2
    record("mods.eve.look", "compare shots/mods-eve-before-*.png with mods-eve-after-*.png: the clouds over the rover should look the same")
    to_ts(save=True)

def scat_rows():
    s = call("/compat/scatterer")
    return s, {r.get("name"): r for r in s.get("slots") or []}

def colour_close(a, b, tol=2e-3):
    try:
        x = [float(v) for v in str(a).split(",")]
        y = [float(v) for v in str(b).split(",")]
    except ValueError:
        return False
    return len(x) == len(y) == 3 and all(abs(p - q) <= tol for p, q in zip(x, y))

def scat_wait(name, timeout=240):
    """Polls /compat/scatterer until the slot's sky manager is up (a first visit builds its tables: minutes)."""
    t0 = time.time()
    s, rows = scat_rows()
    while time.time() - t0 < timeout and not (rows.get(name) or {}).get("managerSun"):
        time.sleep(5)
        s, rows = scat_rows()
    return rows.get(name) or {}, s, rows

def scat_shots(tag):
    for hdg in (0, 180):
        call("/flight-camera", {"headingDeg": hdg, "pitchDeg": -25, "distance": 25}); time.sleep(3)
        shot("mods-scat-%s-h%d" % (tag, hdg))

def scat_entries(key, rows, scene_name):
    """Every non-star slot's entry names its group's star; shown slots with air carry their group's star colour."""
    wrong = [r["name"] for r in rows.values() if r.get("configSun") != r.get("wantSun") or (r.get("liveSun") is not None and r.get("liveSun") != r.get("wantSun"))]
    air = [r for r in rows.values() if r.get("atmosphere")]
    colour = [r["name"] for r in air if not colour_close(r.get("configSunColor"), r.get("wantSunColor"))
              or (r.get("liveSunColor") is not None and not colour_close(r.get("liveSunColor"), r.get("wantSunColor")))]
    verdict(key + ".sun", rows and not wrong, "%d slots; naming another star: %s" % (len(rows), wrong[:6]))
    verdict(key + ".colour", air and not colour, "%d shown slots with air; colour not their star's: %s" % (len(air), colour[:6]))
    if scene_name == "TRACKSTATION":
        on = [r["name"] for r in rows.values() if (r.get("liveLoadDistance") or 0) > 0]
        verdict(key + ".offInTs", not on, "entries on in the Tracking Station: %s" % on[:6])
    return air

def mods_scatterer():
    """R4: each planet's Scatterer sun is its own group's star, in the Tracking Station, in flight, and after a preload."""
    to_ts()
    call("/probe-focus", {"body": "Kerbin"}); time.sleep(2)
    arrange(AIR0, AIR1)
    s, rows = scat_rows()
    log("mods.scat.ts", {"scatterer": {k: s.get(k) for k in ("present", "active", "failure", "atmoNodes", "instance", "liveEntries")},
                         "air": [r for r in rows.values() if r.get("atmosphere")]})
    air = scat_entries("mods.scat.ts", rows, "TRACKSTATION")
    cols = {r.get("group"): r.get("wantSunColor") for r in air}
    record("mods.scat.ts.colours", "group 0's star colour %s, group 1's %s%s" % (cols.get(0), cols.get(1),
                                                                               " (the same: the colour check cannot tell the groups apart)" if cols.get(0) == cols.get(1) else ""))
    p0 = air_planet(0)
    if p0 is None:
        verdict("mods.scat.setup", False, "group 0 shows no planet with air")
        return
    mark = ksp.mark("dpool-mods-scat")
    launch_buggy("DP6-mods-orbiter")
    call("/orbit-planet-slot", {"slot": p0["slot"]}); time.sleep(6)
    wait_unpacked()
    m0, s, rows = scat_wait(p0["internalName"])
    log("mods.scat.group0", {"planet": p0["internalName"], "row": m0})
    verdict("mods.scat.group0.sun", m0.get("managerSun") == PROXY[0] and m0.get("managerParent") == p0["internalName"],
            "%s: sky manager sun %s, parent %s (want %s)" % (p0["internalName"], m0.get("managerSun"), m0.get("managerParent"), PROXY[0]))
    scat_entries("mods.scat.flight", rows, "FLIGHT")
    scat_shots("group0")
    # A preload into group 1 from flight: group 0's sky stays as it is; group 1's entries take the new star.
    r = call("/gmap/load", {"star": AIR2, "group": 1}); time.sleep(5)
    s, rows = scat_rows()
    m0b = rows.get(p0["internalName"]) or {}
    log("mods.scat.preload", {"load": {k: r.get(k) for k in ("ok", "reason", "group", "ms")}, "group0Row": m0b,
                              "group1Air": [x for x in rows.values() if x.get("atmosphere") and x.get("group") == 1]})
    verdict("mods.scat.preload.loaded", r.get("ok") and group_of(AIR2) == 1, r.get("reason") or "loaded into group %s" % r.get("group"))
    verdict("mods.scat.preload.group0Kept", m0b.get("managerSun") == PROXY[0] and m0b.get("managerParent") == p0["internalName"],
            "%s: sun %s, parent %s" % (p0["internalName"], m0b.get("managerSun"), m0b.get("managerParent")))
    air1 = [x for x in scat_entries("mods.scat.preload", rows, "FLIGHT") if x.get("group") == 1]
    off = [x["name"] for x in air1 if not (x.get("liveLoadDistance") or 0) > 0]
    verdict("mods.scat.preload.group1On", air1 and not off, "group 1 slots with air %s; off in flight: %s" % ([x["name"] for x in air1], off))
    # The same scene, moved to a group 1 planet (2e13 m): Scatterer reads its new Atmo node (ScattererAtmo's M1-VERIFY).
    p1 = air_planet(1)
    if p1 is None:
        verdict("mods.scat.group1.setup", False, "group 1 shows no planet with air")
        return
    call("/orbit-planet-slot", {"slot": p1["slot"]}); time.sleep(6)
    wait_unpacked()
    m1, s, rows = scat_wait(p1["internalName"])
    same_scene = m1.get("managerSun") == PROXY[1] and m1.get("managerParent") == p1["internalName"]
    log("mods.scat.group1.sameScene", {"planet": p1["internalName"], "row": m1})
    verdict("mods.scat.group1.sameScene", same_scene, "%s: sky manager sun %s, parent %s (want %s)" % (p1["internalName"], m1.get("managerSun"),
                                                                                                   m1.get("managerParent"), PROXY[1]))
    scat_shots("group1-same-scene")
    if not same_scene:
        launch_buggy("DP6-mods-orbiter")
        call("/orbit-planet-slot", {"slot": p1["slot"]}); time.sleep(6)
        wait_unpacked()
        m1, s, rows = scat_wait(p1["internalName"])
        log("mods.scat.group1.newScene", {"planet": p1["internalName"], "row": m1})
        verdict("mods.scat.group1.sun", m1.get("managerSun") == PROXY[1] and m1.get("managerParent") == p1["internalName"],
                "%s: sky manager sun %s, parent %s (want %s)" % (p1["internalName"], m1.get("managerSun"), m1.get("managerParent"), PROXY[1]))
        scat_shots("group1-new-scene")
    errs = errors_since(mark)
    scat = [x for x in errs if "catterer" in x]
    log("mods.scat.errors", errs)
    verdict("mods.scat.noExceptions", not exceptions(errs), exceptions(errs)[:3])
    record("mods.scat.look", "shots/mods-scat-*.png: the lit side of each planet faces its own group's star; Scatterer lines in the log: %s" % scat[:3])
    to_ts(save=True)

def mods():
    """R3 on Looks-EVE, R4 on Looks-Scatterer (whichever this install has; both on Looks-Volumetric)."""
    if not has_route("/compat/eve"):
        raise SystemExit("This build has no step 6 dev routes (Dev/DpoolProbe.cs): build the plugin with PGAgentBridge=true from this branch.")
    mods_save()
    c = call("/clouds")
    eve, scat = c.get("eve") or {}, c.get("scatterer") or {}
    log("mods.install", {"root": ksp.root, "eve": eve, "scatterer": scat})
    if not eve.get("present") and not scat.get("present"):
        verdict("mods.install", False, "neither EVE nor Scatterer in %s: set KAB_KSP_DIR and KAB_COMPAT_DATA to Looks-EVE or Looks-Scatterer" % ksp.root)
        return
    if eve.get("present"):
        if eve.get("volumetricBuild"):
            record("mods.eve.build", "EVE's volumetric build loads layers near the camera only: its object list says less than 1.11's")
        mods_eve()
    if scat.get("present"):
        mods_scatterer()


# ------------------------------------------------------------------ split (step 7)

SPLIT_MAX_WORK_MS = 20.0    # step 7's target: no frame with more than about 20 ms of the load's own work
SPLIT_FRAME_SLACK_MS = 20.0 # the longest frame interval while a load runs may pass the quiet baseline's longest by this much
BUSY_MESSAGE = "A system is loading into KSP. Wait a moment."

def split_state():
    return call("/split-load")

def split_wait(timeout=120):
    """GET /split-load until no split load runs; returns (the last job, seconds waited)."""
    t0 = time.time()
    s = split_state()
    while time.time() - t0 < timeout and s.get("busy"):
        time.sleep(0.5)
        s = split_state()
    return s.get("last") or {}, round(time.time() - t0, 1)

def split_sample(seconds):
    """A quiet /perf sample (the frame intervals and update times with nothing loading)."""
    call("/perf/start", {})
    time.sleep(seconds)
    return call("/perf/stop", {})

def split_load(star, group=None, perf=True, after_s=4):
    """POST /gmap/load {star, split: true} (SystemLoader's split path, the one the galaxy map and the Tracking Station list
    use), with /perf from the request to the frame after the job, and a second sample of `after_s` s after it (the texture
    jobs start at the job's record frame). Only GET /split-load is polled while it runs: /status is heavy."""
    body = {"star": star, "split": "true"}
    if group is not None:
        body["group"] = group
    if perf:
        call("/perf/start", {})
    r = call("/gmap/load", body)
    job, took = split_wait() if r.get("ok") else ({}, 0)
    time.sleep(0.3)
    p = call("/perf/stop", {}) if perf else {}
    post = split_sample(after_s) if perf and after_s else {}
    return r, job, p, post, took

def split_job_row(job):
    return {k: job.get(k) for k in ("state", "failedAt", "group", "slotsDone", "slotsTotal", "hidden", "frames", "units", "workMs", "maxWorkMs",
                                    "maxWorkAt", "longestFrameMs", "longestFrameAt", "wallMs", "terrainWallMs", "parked", "expectedToPark",
                                    "restored", "expectedToRestore", "spheresReset", "activePackedFrames", "savesRefused", "savesDuringJob",
                                    "unitMaxMs", "error")}

def split_frames(p):
    f = (p or {}).get("frames") or {}
    return {k: f.get(k) for k in ("count", "p50Ms", "p95Ms", "p99Ms", "maxMs", "over33", "over50")}

def split_check_job(k, r, job, p, base, star, want_group, frame_verdict=True):
    """The verdicts every split load shares: it ran as a split load and finished; its own work never passed the target in
    one frame; no frame much longer than the quiet baseline (a RECORD with frame_verdict False: in the Tracking Station a frame
    in which vessels go or come costs 70-130 ms in stock code, after a one-frame load too); nothing written to disk during it.
    Each long frame is shown with its scripts' time (Update to LateUpdate) and whether a Mono collection fell into it."""
    verdict(k + ".started", r.get("ok") and r.get("pending") and r.get("split"),
            "reply ok %s, pending %s, split %s, reason %s" % (r.get("ok"), r.get("pending"), r.get("split"), r.get("reason")))
    verdict(k + ".done", job.get("state") == "Done" and job.get("group") == want_group and group_of(star) == want_group
            and job.get("slotsDone") == job.get("slotsTotal") and (job.get("slotsTotal") or 0) > 0,
            "state %s (failed at %s: %s); group %s, %s of %s slots" % (job.get("state"), job.get("failedAt"), job.get("error"), job.get("group"),
                                                                     job.get("slotsDone"), job.get("slotsTotal")))
    verdict(k + ".longestWork", (job.get("maxWorkMs") or 1e9) <= SPLIT_MAX_WORK_MS,
            "longest frame of work %.1f ms at %s (target %.0f); %s frames, %.0f ms of work, wall %.0f ms" %
            (job.get("maxWorkMs") or -1, job.get("maxWorkAt"), SPLIT_MAX_WORK_MS, job.get("frames"), job.get("workMs") or -1, job.get("wallMs") or -1))
    pm, bm = split_frames(p).get("maxMs"), split_frames(base).get("maxMs")
    longest = [(round(x.get("ms") or 0), x.get("frame"), "gc" if x.get("collection") else "", round(x.get("updateMs") or -1))
               for x in (p or {}).get("longest") or []][:5]
    detail = "longest frame %s ms while loading, %s ms quiet (slack %.0f); the job saw %.1f ms at %s, ran frames %s-%s; longest (ms, " \
             "frame, collection, scripts ms): %s" % (pm, bm, SPLIT_FRAME_SLACK_MS, job.get("longestFrameMs") or -1, job.get("longestFrameAt"),
                                                    job.get("startFrame"), job.get("endFrame"), longest)
    if frame_verdict:
        verdict(k + ".longestFrame", pm is not None and bm is not None and pm <= bm + SPLIT_FRAME_SLACK_MS, detail)
    else:
        record(k + ".longestFrame", detail)
    for line in job.get("longFrames") or []:
        record(k + ".longWork", line)
    verdict(k + ".noSaves", job.get("savesDuringJob") == 0, "%s saves written during the job" % job.get("savesDuringJob"))

def split():
    """Step 7, the split load (docs/double-pool-plan.md, "Step 7 as built"). In flight in group 0 (P4T-L-orbit, in orbit at
    1x), through POST /gmap/load {split: true} with /perf around each load: X replaces G in group 1 (G's vessels parked),
    then G comes back (its vessels restored). Each: it ran as a split load and finished; no frame of its own work over 20 ms
    and no frame interval more than 20 ms over a quiet sample's longest; the active vessel never packed and still on its
    orbit; nothing packed; group 0 untouched as in `load` (its vessels, its slots, the target, no sphere of group 0 reset,
    no PQS restart); parked and restored counts; revert blocked; no save written; no exceptions. Then the one-frame path for
    comparison (RECORD: its longest frame). Then a save while a split load runs (stretched with idle frames): stock's
    quicksave refused with the message, quicksave.sfs unchanged, clear-to-save not CLEAR (the autosave waits). Then the
    Tracking Station: X into group 1 by a split load (its longest frame a RECORD: there a frame in which vessels go or come
    costs 70-130 ms in stock code, after a one-frame load too), and Fly on G's parked orbiter in our list loads G (a split
    load) and flies it. Ends in the Tracking Station with L in group 0 and G in group 1, every vessel back. Each long frame is
    listed with its scripts' time and whether a Mono collection fell into it; every frame of the job's own work over 20 ms is
    a RECORD (.longWork)."""
    ensure_save()
    to_ts()
    arrange(L, G)
    make_group1_vessels()
    to_ts()
    arrange(L, G)
    g1 = set(group_vessels(1))
    g0 = set(group_vessels(0))
    st0 = call("/split-load", {"mode": "split", "budgetMs": 10, "delayFrames": 0})
    log("split.setup", {"systems": list(systems()), "group0Vessels": len(g0), "group1Vessels": len(g1), "splitLoad": st0})
    verdict("split.setup", systems() == (L, G) and g0 and g1 and st0.get("mode") == "split" and st0.get("whyNot") is None,
            "groups %s; vessels %d / %d; split load %s (%s)" % (systems(), len(g0), len(g1), st0.get("mode"), st0.get("whyNot")))

    fly(L_ORBIT)
    a0 = active()
    t = call("/target", {"vessel": L_ROVER}); time.sleep(1)
    g_name = (groups().get(1) or {}).get("name") or ""
    log("split.start", {"active": {k: a0.get(k) for k in ("name", "mainBody", "situation", "sma", "packed")}, "target": t.get("target")})

    for step, star in (("x", X), ("g", G)):
        k = "split." + step
        st = status()
        before0 = group_vessels(0, st)
        slots0 = slot_rows(st, 0)
        parked0 = parked_by_system(st)
        pre = active()
        base = split_sample(3)
        mark = ksp.mark("dpool-" + k)
        r, job, p, post, took = split_load(star)
        st = status()
        errs = errors_since(mark)
        try:
            text = ksp.log_since(mark)
        except Exception:
            text = ""
        m = LOAD_LINE.search(text)
        line = m.groups() if m else None
        sp = SPHERES_LINE.search(text)
        reset = [n.strip() for n in sp.group(2).split(",")] if sp and sp.group(2).strip() != "none" else []
        a = st.get("activeVessel") or {}
        by = parked_by_system(st)
        log(k, {"reply": {q: r.get(q) for q in ("ok", "pending", "split", "group", "reason")}, "job": split_job_row(job), "seconds": took,
                "frames": split_frames(p), "quiet": split_frames(base), "afterTextures": split_frames(post), "update": (p or {}).get("update"),
                "outcome": {q: (job.get("outcome") or {}).get(q) for q in ("packed", "parked", "restored", "notice", "ms", "frames", "longestWorkMs", "wallMs")},
                "loadLine": line, "groups": list(systems()), "parked": by,
                "active": {q: a.get(q) for q in ("name", "mainBody", "situation", "sma", "packed")}, "errors": errs})
        split_check_job(k, r, job, p, base, star, 1)
        record(k + ".afterTextures", "longest frame %s ms in the %s s after the job (texture jobs and their uploads, as after a one-frame load)"
               % (split_frames(post).get("maxMs"), 4))
        outcome = job.get("outcome") or {}
        verdict(k + ".noPack", outcome.get("packed") == 0 and line is not None and line[3] == "0" and line[0] == "1" and line[1] == "0",
                "packed %s; log: %s" % (outcome.get("packed"), line))
        verdict(k + ".unpacked", job.get("activePackedFrames") == 0 and a.get("packed") is False,
                "active vessel packed on %s frames of the job; packed now %s" % (job.get("activePackedFrames"), a.get("packed")))
        if step == "x":
            verdict(k + ".parked", job.get("parked") == len(g1) == job.get("expectedToPark") and by.get(G, 0) == parked0.get(G, 0) + len(g1)
                    and not (set(group_vessels(1, st)) & g1),
                    "parked %s of %s (want %d); G parked %s (was %s)" % (job.get("parked"), job.get("expectedToPark"), len(g1), by.get(G, 0), parked0.get(G, 0)))
            notice = outcome.get("notice") or ""
            verdict(k + ".notice", "left KSP" in notice and g_name.split("^")[0] in notice, notice)
        else:
            verdict(k + ".restored", job.get("restored") == len(g1) == job.get("expectedToRestore") and by.get(G, 0) == 0
                    and set(group_vessels(1, st)) == g1,
                    "restored %s of %s (want %d); G parked %s; group 1 vessels %d of %d" %
                    (job.get("restored"), job.get("expectedToRestore"), len(g1), by.get(G, 0), len(set(group_vessels(1, st)) & g1), len(g1)))
        now0 = group_vessels(0, st)
        verdict(k + ".group0Vessels", now0 == before0, "%d before, %d after; changed %s" %
                (len(before0), len(now0), [q for q in set(before0) | set(now0) if before0.get(q) != now0.get(q)][:4]))
        after_slots = slot_rows(st, 0)
        verdict(k + ".group0Slots", after_slots == slots0, "changed group 0 slots: %s" % [s for s in slots0 if after_slots.get(s) != slots0[s]][:6])
        tt = target()
        verdict(k + ".targetKept", tt.get("target") == t.get("target") and tt.get("targetGroup") == 0, "%s -> %s" % (t.get("target"), tt.get("target")))
        verdict(k + ".vesselStill", a.get("name") == a0.get("name") and a.get("mainBody") == a0.get("mainBody") and close(a.get("sma"), pre.get("sma"), 1e-6),
                "%s %s %s sma %s (before %s)" % (a.get("name"), a.get("mainBody"), a.get("situation"), a.get("sma"), pre.get("sma")))
        group0_reset = [n for n in reset if n.startswith("PGSlot") and n[6:].isdigit() and int(n[6:]) < GROUP_SIZE]
        verdict(k + ".spheres", sp is not None and sp.group(1) == "1" and not group0_reset and not pqs_restarts(errs),
                "reset: group %s %s; group 0 spheres reset: %s; PQS restarts: %s" % (sp.group(1) if sp else "?", reset, group0_reset, pqs_restarts(errs)[:3]))
        verdict(k + ".revertBlocked", galaxy(st).get("canRevertToLaunch") is False, galaxy(st).get("canRevertToLaunch"))
        verdict(k + ".noExceptions", not exceptions(errs), exceptions(errs)[:3])
        shot("split-%s" % step)

    # The one-frame path, for comparison (it packs, so the vessel must be clear to save: in orbit at 1x it is).
    cmp = {}
    for step, star in (("x", X), ("g", G)):
        base = split_sample(3)
        call("/perf/start", {})
        r = call("/gmap/load", {"star": star})
        time.sleep(1)
        p = call("/perf/stop", {})
        cmp[step] = {"ok": r.get("ok"), "reason": r.get("reason"), "ms": r.get("ms"), "packed": r.get("packed"), "frames": split_frames(p), "quiet": split_frames(base)}
        wait_unpacked(30)
    log("split.compare.oneframe", cmp)
    record("split.compare.oneframe", "longest frame of the one-frame load: X %s ms (apply %s ms), G %s ms (apply %s ms)" %
           (cmp["x"]["frames"].get("maxMs"), cmp["x"].get("ms"), cmp["g"]["frames"].get("maxMs"), cmp["g"].get("ms")))
    verdict("split.compare.back", systems() == (L, G), "groups %s" % (systems(),))

    # A save while a split load runs: stretched with idle frames so the attempt lands inside the job.
    call("/split-load", {"delayFrames": 8})
    mark = ksp.mark("dpool-split.save")
    r = call("/gmap/load", {"star": X, "split": "true"})
    tried, s = {}, {}
    t0 = time.time()
    while time.time() - t0 < 60:
        s = split_state()
        j = s.get("job") or {}
        if not s.get("busy"):
            break
        if j.get("state") in ("Slots", "Hide", "Spheres", "Restore"):
            tried = call("/split-load/try-save", {})
            break
        time.sleep(0.2)
    job, _ = split_wait()
    call("/split-load", {"delayFrames": 0})
    errs = errors_since(mark)
    log("split.save", {"reply": {q: r.get(q) for q in ("ok", "pending", "reason")}, "tried": tried, "job": split_job_row(job), "errors": errs})
    verdict("split.save.refused", tried.get("ok") and tried.get("quicksaveRefused") and not tried.get("quicksaveWritten"),
            "tried in step %s: refused %s, written %s (%s)" % (tried.get("step"), tried.get("quicksaveRefused"), tried.get("quicksaveWritten"), tried.get("reason")))
    verdict("split.save.clearToSave", tried.get("clearToSave") not in (None, "CLEAR") and tried.get("message") == BUSY_MESSAGE,
            "clear to save: %s, '%s'" % (tried.get("clearToSave"), tried.get("message")))
    verdict("split.save.job", job.get("state") == "Done" and (job.get("savesRefused") or 0) >= 1 and job.get("savesDuringJob") == 0 and group_of(X) == 1,
            "state %s, saves refused %s, written %s" % (job.get("state"), job.get("savesRefused"), job.get("savesDuringJob")))
    verdict("split.save.noExceptions", not exceptions(errs), exceptions(errs)[:3])
    # G back for the Tracking Station part (its vessels restored).
    r, job, p, post, took = split_load(G, perf=False)
    verdict("split.save.back", job.get("state") == "Done" and systems() == (L, G) and set(group_vessels(1)) == g1,
            "state %s; groups %s; group 1 vessels %d of %d" % (job.get("state"), systems(), len(set(group_vessels(1)) & g1), len(g1)))
    call("/target", {"clear": "true"})
    to_ts(save=True)

    # The Tracking Station: X into group 1 by a split load (the focus on Kerbin, so either group may go; group 1 is pinned).
    call("/probe-focus", {"body": "Kerbin"}); time.sleep(2)
    k = "split.ts"
    base = split_sample(3)
    mark = ksp.mark("dpool-" + k)
    r, job, p, post, took = split_load(X, group=1)
    errs = errors_since(mark)
    by = parked_by_system()
    log(k, {"reply": {q: r.get(q) for q in ("ok", "pending", "split", "group", "reason")}, "job": split_job_row(job), "frames": split_frames(p),
            "quiet": split_frames(base), "afterTextures": split_frames(post), "parked": by, "errors": errs})
    split_check_job(k, r, job, p, base, X, 1, frame_verdict=False)
    verdict(k + ".parked", job.get("parked") == len(g1) and by.get(G, 0) >= len(g1), "parked %s (want %d); G parked %s" % (job.get("parked"), len(g1), by.get(G, 0)))
    verdict(k + ".noExceptions", not exceptions(errs), exceptions(errs)[:3])

    # Fly on G's parked orbiter in our list: G loads by a split load, then stock's fly.
    rows = [row for row in (call("/ts-list", {"scope": "parked", "star": "all", "body": "all"}).get("rows") or [])
            if row.get("kind") == "Vessel" and row.get("parked")]
    pick = next((row for row in rows if row.get("name") == G1_ORBIT), None)
    k = "split.tsFly"
    if pick is None:
        verdict(k, False, "%s is not among the parked rows: %s" % (G1_ORBIT, [row.get("name") for row in rows][:8]))
        to_ts(save=True)
        return
    mark = ksp.mark("dpool-" + k)
    call("/ts-list", {"scope": "all", "star": pick.get("starKey"), "select": pick.get("key")}); time.sleep(1)
    f = call("/ts-list", {"fly": True})
    t0, flew = time.time(), None
    while time.time() - t0 < 120:
        time.sleep(3)
        try:
            s = ksp.state()
            av = s.get("activeVessel") or {}
            if s.get("scene") == "FLIGHT" and (av.get("pid") or av.get("id")):
                flew = av
                break
        except Exception:
            pass
    last = split_state().get("last") or {}
    errs = errors_since(mark)
    want = str(pick.get("key")).replace("-", "")
    got = str((flew or {}).get("pid") or (flew or {}).get("id") or "").replace("-", "")
    log(k, {"pick": pick, "fly": {q: f.get(q) for q in ("ok", "reason", "flyBusy")}, "flew": flew, "job": split_job_row(last), "errors": errs})
    verdict(k + ".flew", flew is not None and got == want, "flying %s (%s), wanted %s (%s); took %.0f s" %
            ((flew or {}).get("name"), got, pick.get("name"), want, time.time() - t0))
    verdict(k + ".splitLoad", last.get("state") == "Done" and last.get("group") == 1 and last.get("restored") == len(g1)
            and (last.get("outcome") or {}).get("star") == G and (last.get("maxWorkMs") or 1e9) <= SPLIT_MAX_WORK_MS,
            "last job: %s, group %s, restored %s of %d, longest frame of work %s ms" %
            (last.get("state"), last.get("group"), last.get("restored"), len(g1), last.get("maxWorkMs")))
    verdict(k + ".noExceptions", not exceptions(errs), exceptions(errs)[:3])
    if flew:
        wait_unpacked(30)
        shot("split-ts-fly")
    # Just after it unpacks, stock may still say "under acceleration" and refuse to save: try again for a while.
    for attempt in range(8):
        try:
            to_ts(save=True)
            break
        except Exception as e:
            if attempt == 7:
                raise
            print("leaving flight refused (%s); trying again" % e, flush=True)
            time.sleep(4)
    verdict("split.end", systems() == (L, G) and set(group_vessels(0)) == g0 and set(group_vessels(1)) == g1,
            "groups %s; group 0 vessels %d of %d, group 1 %d of %d" % (systems(), len(set(group_vessels(0)) & g0), len(g0),
                                                                      len(set(group_vessels(1)) & g1), len(g1)))


# ------------------------------------------------------------------ main

def load_warp():
    """Loads in flight during time warp (owner, 2026-12-06: "Why do we have to get TW to 1x on load"). In orbit in group 0
    (L's P4T-L-orbit): X replaces G in group 1 at 100x rails warp, which goes on through the load; then G comes back at 3x
    physics warp, which the load stops by itself. Each time: the load worked, no exceptions, and once warp is stopped the
    vessel is unpacked on the same orbit. Uses SystemLoader's own path (POST /gmap/load), the one the galaxy map calls."""
    ensure_save()
    to_ts()
    arrange(L, G)
    fly(L_ORBIT)
    a0 = active()
    for step, star, mode, index in (("rails", X, "rails", 4), ("physics", G, "physics", 2)):
        k = "loadwarp." + step
        ksp.warp(mode=mode, index=index); time.sleep(4)
        w0 = ksp.state().get("warp") or {}
        mark = ksp.mark("dpool-" + k)
        r = call("/gmap/load", {"star": star})
        time.sleep(3)
        w1 = ksp.state().get("warp") or {}
        errs = errors_since(mark)
        log(k, {"reply": r, "warpBefore": w0, "warpAfter": w1, "errors": errs})
        verdict(k + ".loaded", r.get("ok") and group_of(star) == 1 and group_of(L) == 0,
                "%s -> group %s; %s; groups %s" % (r.get("name"), r.get("group"), r.get("reason") or r.get("notice"), systems()))
        if step == "rails":
            verdict(k + ".warpKept", (w0.get("rate") or 1) > 1 and abs((w1.get("rate") or 1) - (w0.get("rate") or 1)) < 1e-3
                    and not r.get("warpStopped"), "rate %s -> %s, stopped %s" % (w0.get("rate"), w1.get("rate"), r.get("warpStopped")))
        else:
            verdict(k + ".warpStopped", (w0.get("rate") or 1) > 1 and r.get("warpStopped") and (w1.get("rate") or 1) <= 1.0001,
                    "rate %s -> %s, stopped %s" % (w0.get("rate"), w1.get("rate"), r.get("warpStopped")))
        verdict(k + ".noExceptions", not exceptions(errs), exceptions(errs)[:3])
        ksp.warp(stop=True); time.sleep(4)
        a = wait_unpacked(30)
        verdict(k + ".vesselStill", a.get("name") == a0.get("name") and a.get("mainBody") == a0.get("mainBody")
                and a.get("situation") == "ORBITING" and a.get("packed") is False and close(a.get("sma"), a0.get("sma"), 1e-5),
                "%s %s %s packed %s sma %s (was %s)" % (a.get("name"), a.get("mainBody"), a.get("situation"), a.get("packed"),
                                                        a.get("sma"), a0.get("sma")))
    to_ts(save=True)


CASE_FUNCS = {"load-ts": load_ts, "light": light, "migrate": migrate, "where": where, "load": load, "load-warp": load_warp, "map": map_case, "trips": trips}
CASE_FUNCS.update({"mem": mem, "career": career, "mods": mods})   # step 6
CASE_FUNCS.update({"split": split})   # step 7

if __name__ == "__main__":
    if not CASES or any(c not in CASE_FUNCS for c in CASES):
        print(__doc__)
        bad = [c for c in CASES if c not in CASE_FUNCS]
        if bad:
            print("Unknown case(s):", ", ".join(bad))
        sys.exit(2)
    st = ksp.state()
    if st.get("save") in FORBIDDEN:
        raise SystemExit("Refusing to run: the loaded save is " + str(st.get("save")) + ". Load pgdouble (or go to the main menu) first.")
    for name in CASES:
        print("=== " + name, flush=True)
        prefix = name.replace("-", "")
        old = {k: v for k, v in (R.get("verdicts") or {}).items() if k.startswith(prefix + ".")}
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
            log(prefix + ".error", repr(e))
            verdict(prefix + ".ran", False, repr(e))
        R.setdefault("timings", {})[name] = round(time.time() - t0, 1)
        save_results()
    fails_ = [k for k, v in (R.get("verdicts") or {}).items() if not v["pass"] and any(k.startswith(c.replace("-", "") + ".") for c in CASES)]
    print("DONE; %d FAIL in this run%s" % (len(fails_), (": " + ", ".join(fails_[:20])) if fails_ else ""), flush=True)
