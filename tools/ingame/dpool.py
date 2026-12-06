"""Double pool in game (docs/double-pool-plan.md §7, "In-game tests"), step 2's cases, through the dev routes of
src/ProceduralGalaxies/Dev/AgentBridgeHost.cs (/materialize, /park and /restore with a group, /status with galaxy.groups,
galaxy.lastVesselCheck, pool.groups and the star block), TemplateProbe.cs (/verify-applied, /probe-focus) and
TravelProbe.cs (/travel/probe/state, rename).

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
Order: load-ts, light, migrate (each sets up what it needs).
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
X = S("420.0.0/136")        # fillers, to move systems between groups (p5step4's systems)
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


# ------------------------------------------------------------------ main

CASE_FUNCS = {"load-ts": load_ts, "light": light, "migrate": migrate}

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
