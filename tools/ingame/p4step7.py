"""P4 step 7 in game: crew, career and CommNet (docs/p4-plan.md step 7), on a career copy.

Save: pgtravelcareer only, a copy of saves/pgcareer (dpool.py's career game, with pgrings' galaxy seed) that `setup` makes
fresh each time. The script never loads pgtest or pgrings and refuses to run while either is loaded.

Writes p4step7.json and shots/ to PG_TEST_OUT (default tools/ingame/out/p4step7). Each check prints PASS or FAIL; RECORD
lines are for a person to judge.

Usage: python3 p4step7.py <case> [<case> ...] [--switch-save]
  setup      copies pgcareer to pgtravelcareer (replacing an older copy), loads it with L in slot group 0 and group 1 empty,
             adds the crewed traveller P4T7-trav on a 150 km Kerbin orbit
  records    progress records per system (owner O12): a probe orbits L's first planet (a World First, paid); G loaded into group
             0: L's record is kept in PARKED, the slot is blank, and a probe orbiting G's planet in the same slot is paid again;
             save and reload; L loaded into group 1: its record follows its planet to the other group's slot; group 1 unloaded;
             L back in group 0: L's record on the slot again and G's kept; save and reload. After each change: stock's trees
             are the bodies' own and in its achievement tree, none duplicated
  trip       a crewed trip home -> G that parks L (loads pinned to group 0), then back home: the confirm window names L's
             suborbital vessel (problem 8); G's star gets its own flyby record (paid); the crew stays Assigned with the same
             experience (O13: shared XP); CommNet is stock (O15): no link to KSC in G, a link again at home
  contracts  after the two systems, days pass at the Space Center: no contract and no home-guard list names a pool body (O14)
Order: setup records trip contracts.
"""
import json, os, re, shutil, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
os.environ.setdefault("PG_TEST_OUT", os.path.join(HERE, "out", "p4step7"))
sys.path.insert(0, HERE)
import p4step2 as s2   # noqa: E402

OUT = os.environ["PG_TEST_OUT"]
os.makedirs(OUT + "/shots", exist_ok=True)
s2.OUT = OUT
s2.JSON = os.path.join(OUT, "p4step7.json")
s2.R = {}
log, verdict, record, call, tp, travel, active = s2.log, s2.verdict, s2.record, s2.call, s2.tp, s2.travel, s2.active
ksp, status, pg = s2.ksp, s2.status, s2.pg
CASES = [a for a in sys.argv[1:] if not a.startswith("--")]

SOURCE = "pgcareer"
SAVE = "pgtravelcareer"
L, G = s2.L, s2.G
TRAVELLER = "P4T7-trav"
FALLING = "P4T7-L-falling"
GROUP_SIZE = 40
BODY_KEYS = ("body", "bodyName", "targetBody", "TargetBody", "deliveryBody", "finalBody", "focusBody", "FocusBody", "innerBody", "outerBody")
SLOT_NAME = re.compile(r"^PGSlot(\d\d)$")

# p4step2's helpers on this script's save.
s2.SAVE = SAVE


def guard(name=SAVE):
    st = ksp.state()
    if st.get("save") in s2.FORBIDDEN:
        raise SystemExit("Refusing: the loaded save is " + str(st.get("save")) + ".")
    ksp.guard_save([name])


s2.guard = guard


def saves_dir():
    return os.path.join(ksp.root, "saves")


def ui(**body):
    r = call("/travel/ui", body) if body else call("/travel/ui")
    if body.get("click") and not r.get("clicked"):
        print("click %r refused: %s" % (body["click"], r.get("reason")), flush=True)
    return r


def wait_tab(pred, timeout=15):
    t0, p = time.time(), {}
    while time.time() - t0 < timeout:
        time.sleep(0.5)
        p = ui().get("panel") or {}
        if pred(p):
            return p
    return p


def world():
    return tp("world")


def funds():
    return world().get("funds")


def progress():
    return tp("progress", {"all": "true"})


def tree(p, body):
    return next((t for t in p.get("trees") or [] if t.get("body") == body), {})


def parked_records(p, system):
    return next((x.get("bodies") or [] for x in p.get("parked") or [] if x.get("system") == system), [])


def record_of(p, system, body_id):
    return next((b for b in parked_records(p, system) if b.get("id") == body_id), None)


def slots(group=None):
    return [s for s in status().get("slots", []) if group is None or s.get("group") == group]


def slot_showing(vbid):
    return next((s for s in slots() if s.get("live") == vbid), None)


def first_planet(group):
    """The group's first shown slot that is not a star (its planet slot 1 or 41 when the system has a solid planet)."""
    shown = [s for s in slots(group) if not s.get("parked") and s.get("role") not in ("ProxyStar", "CompanionStar")]
    shown.sort(key=lambda s: s.get("slot"))
    return shown[0] if shown else None


def systems():
    g = s2.galaxy()
    return {int(x.get("group")): x.get("system") for x in g.get("groups") or [] if x.get("group") is not None}


def group_system(group):
    for s in slots(group):
        if s.get("role") == "ProxyStar":
            return s.get("live")
    return None


def materialize(star, group):
    s2.to_ts()
    if group_system(group) == star:
        return "already"
    r = pg("/materialize", {"star": star, "group": group})
    time.sleep(10)
    return r.get("message") or r.get("reason")


def unload(group):
    s2.to_ts()
    r = call("/gmap/unload", {"group": group})
    time.sleep(4)
    return r


def reload_save():
    s2.to_ts(save=True)
    s2.scene("MAINMENU", save=True); time.sleep(4)
    ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(8)
    guard()


def consistent(key, p):
    """Every tree stock holds is its body's own (CelestialBody.progressTree) and in the achievement tree; one per body."""
    rows = p.get("trees") or []
    bad = [t.get("body") for t in rows if not (t.get("bodyTree") and t.get("inTree"))]
    verdict(key + ".treesWired", not bad and p.get("achievementBodyTrees") == p.get("treeCount") and len(rows) == p.get("treeCount"),
            "%d trees, %s in the achievement tree; not wired: %s" % (p.get("treeCount"), p.get("achievementBodyTrees"), bad[:5]))


def save_root(name="persistent"):
    path = os.path.join(saves_dir(), SAVE, name + ".sfs")
    root = s2.parse_cfg(open(path, encoding="utf-8", errors="replace").read())
    return (s2.children(root, "GAME") or [root])[0]


def saved_progress(name="persistent"):
    """From the save file: ProgressTracking's Progress/<PGSlotNN> nodes (body -> orbit vessel name or "reached") and
    GalaxyScenario's PARKED/SYSTEM/PROGRESS (system -> body VBID -> orbit vessel name or "reached")."""
    game = save_root(name)
    out = {"progress": {}, "parked": {}}
    for sc in s2.children(game, "SCENARIO"):
        if s2.value(sc, "name") == "ProgressTracking":
            for pn in s2.children(sc, "Progress"):
                for nm, node in pn["nodes"]:
                    if nm.startswith("PGSlot"):
                        orbit = (s2.children(node, "Orbit") or [None])[0]
                        v = (s2.children(orbit, "vessel") or [None])[0] if orbit else None
                        out["progress"][nm] = s2.value(v, "name") if v else "reached"
        if s2.value(sc, "name") == "GalaxyScenario":
            for pk in s2.children(sc, "PARKED"):
                for sysn in s2.children(pk, "SYSTEM"):
                    sid = s2.value(sysn, "id")
                    for pr in s2.children(sysn, "PROGRESS"):
                        for b in s2.children(pr, "BODY"):
                            t = (s2.children(b, "TREE") or [None])[0]
                            orbit = (s2.children(t, "Orbit") or [None])[0] if t else None
                            v = (s2.children(orbit, "vessel") or [None])[0] if orbit else None
                            out["parked"].setdefault(sid, {})[s2.value(b, "id")] = s2.value(v, "name") if v else "reached"
    return out


def orbit_probe(name, slot):
    """A Bug-E Buggy from the runway put on an orbit of `slot` (stock SetShipOrbit), off rails; funds before and after the
    orbit (the World First is paid when stock's progress sees the orbit)."""
    s2.to_sc()
    ksp.launch_craft("Bug-E Buggy", facility="SPH"); time.sleep(8)
    tp("rename", {"name": name})
    before = funds()
    r = pg("/orbit-planet-slot", {"slot": slot})
    time.sleep(8)
    s2.wait_unpacked(30)
    time.sleep(6)
    after = funds()
    return {"orbit": r.get("message") or r.get("reason"), "fundsBefore": before, "fundsAfter": after,
            "active": {k: active().get(k) for k in ("name", "mainBody", "situation")}}


# ------------------------------------------------------------------ setup

def setup():
    st = ksp.state()
    if st.get("save") in s2.FORBIDDEN:
        raise SystemExit("Refusing: the loaded save is " + str(st.get("save")) + ".")
    if st.get("gameLoaded") and st.get("save") not in (SAVE, SOURCE, s2.SAVE, "pgtravel") and "--switch-save" not in sys.argv:
        raise SystemExit("The loaded save is " + str(st.get("save")) + ": leave it yourself (or pass --switch-save) first.")
    src = os.path.join(saves_dir(), SOURCE)
    dst = os.path.join(saves_dir(), SAVE)
    if not os.path.isfile(os.path.join(src, "persistent.sfs")):
        raise SystemExit("No saves/" + SOURCE + ": run dpool.py career first (it makes the career game).")
    if st.get("gameLoaded"):
        if st.get("scene") == "FLIGHT":
            s2.scene("TRACKSTATION", save=False); time.sleep(4)
        s2.scene("MAINMENU", save=False); time.sleep(4)
    if os.path.isdir(dst):
        shutil.rmtree(dst)
    shutil.copytree(src, dst, ignore=shutil.ignore_patterns("*.kabbackup-*", "pg-before-trip*", "quicksave*"))
    ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(8)
    guard()
    w = world()
    if w.get("mode") != "CAREER":
        raise SystemExit("saves/%s is not a career game (%s)." % (SAVE, w.get("mode")))
    had = group_system(1)
    if had:
        unload(1)
        p = progress()
        kept = parked_records(p, had)
        log("setup.unload1", {"system": had, "kept": kept, "last": p.get("last")})
        # pgcareer's group 1 shows G with dpool's DP6-career-orbit record on its first planet: parked with G now.
        verdict("setup.group1Kept", any(b.get("orbitVessel") for b in kept) and not [t for t in p.get("trees") or []
                if t.get("reached") and SLOT_NAME.match(t.get("body") or "") and int(t["body"][6:]) >= GROUP_SIZE], kept)
    materialize(L, 0)
    crew = s2.ensure_crew(1)
    s2.launch("Kerbal X", "VAB", crew=crew)
    s2.kerbin_orbit()
    pid = tp("rename", {"name": TRAVELLER}).get("pid")
    s2.to_ts(save=True)
    p = progress()
    log("setup", {"systems": {0: group_system(0), 1: group_system(1)}, "traveller": pid, "crew": crew, "funds": funds(),
                  "pgSlotTrees": [t for t in p.get("trees") or [] if t.get("reached")], "parked": p.get("parked"), "last": p.get("last")})
    verdict("setup.loaded", group_system(0) == L and group_system(1) is None and pid is not None,
            "group 0 %s, group 1 %s, traveller %s" % (group_system(0), group_system(1), pid))


# ------------------------------------------------------------------ records (O12)

def records():
    s2.ensure_save()
    s2.unpin()
    mark = ksp.mark("p4s7-records")
    if group_system(1):
        unload(1)
    materialize(L, 0)
    lp = first_planet(0)
    slot, name, l_body = lp["slot"], lp["internalName"], lp["live"]
    p0 = progress()
    log("records.start", {"slot": name, "body": l_body, "tree": tree(p0, name), "parked": p0.get("parked")})
    verdict("records.startBlank", not tree(p0, name).get("reached"), tree(p0, name))

    # 1. A World First in L.
    o = orbit_probe("P4T7-L-orbit", slot)
    p1 = progress()
    t1 = tree(p1, name)
    log("records.L", {"orbit": o, "tree": t1})
    verdict("records.L.reached", t1.get("orbit") in ("reached", "complete") and t1.get("orbitVessel") == "P4T7-L-orbit", t1)
    verdict("records.L.paid", (o["fundsAfter"] or 0) > (o["fundsBefore"] or 0), "funds %s -> %s" % (o["fundsBefore"], o["fundsAfter"]))
    consistent("records.L", p1)

    # 2. G into group 0: L's record goes with L; G's own records (kept when setup unloaded group 1) come back.
    s2.to_ts(save=True)
    g_before = {b.get("id"): b.get("orbitVessel") for b in parked_records(progress(), G)}
    m = materialize(G, 0)
    p2 = progress()
    kept = record_of(p2, L, l_body)
    same = tree(p2, name)
    back = {}
    for body_id, vessel in g_before.items():
        sl = slot_showing(body_id)
        t = tree(p2, sl["internalName"]) if sl else {}
        back[body_id] = {"slot": sl and sl.get("internalName"), "reached": t.get("reached"), "orbitVessel": t.get("orbitVessel"), "kept": vessel}
    log("records.G", {"materialize": m, "sameSlot": same, "kept": kept, "GBack": back, "last": p2.get("last")})
    verdict("records.G.loaded", group_system(0) == G, "group 0 %s" % group_system(0))
    verdict("records.G.slotNotL", same.get("orbitVessel") != "P4T7-L-orbit", same)
    verdict("records.G.LKept", kept is not None and kept.get("slot") == name and "Orbit" in (kept.get("parts") or []) and kept.get("orbitVessel") == "P4T7-L-orbit", kept)
    verdict("records.G.ownBack", bool(back) and all(b["slot"] and b["reached"] and b["orbitVessel"] == b["kept"] for b in back.values())
            and not parked_records(p2, G), back if back else "G had no kept records (setup unloads group 1, which showed G)")
    consistent("records.G", p2)
    # A World First in G, paid again: the same slot as L's planet when G's body there has no orbit record yet, else another.
    shown = [sl for sl in slots(0) if not sl.get("parked") and sl.get("role") not in ("ProxyStar", "CompanionStar")]
    shown.sort(key=lambda sl: (sl.get("internalName") != name, sl.get("slot")))
    gp = next((sl for sl in shown if tree(p2, sl["internalName"]).get("orbit") == "no"), None)
    if gp is None:
        verdict("records.G.target", False, "no G body without an orbit record")
        return
    record("records.G.target", "a probe orbits %s (%s; the same slot as L's planet: %s)" % (gp["internalName"], gp.get("displayName"), gp["internalName"] == name))
    o = orbit_probe("P4T7-G-orbit", gp["slot"])
    p3 = progress()
    t3 = tree(p3, gp["internalName"])
    log("records.G.flight", {"orbit": o, "tree": t3})
    verdict("records.G.reached", t3.get("orbit") in ("reached", "complete") and t3.get("orbitVessel") == "P4T7-G-orbit", t3)
    verdict("records.G.paidAgain", (o["fundsAfter"] or 0) > (o["fundsBefore"] or 0), "funds %s -> %s" % (o["fundsBefore"], o["fundsAfter"]))
    g_slot, g_body = gp["internalName"], gp["live"]

    # 3. Save and reload: both kept as they were.
    reload_save()
    p4 = progress()
    f4 = saved_progress()
    log("records.reload1", {"tree": tree(p4, g_slot), "kept": record_of(p4, L, l_body), "file": f4})
    verdict("records.reload1.G", tree(p4, g_slot).get("orbitVessel") == "P4T7-G-orbit" and f4["progress"].get(g_slot) == "P4T7-G-orbit",
            "live %s, file %s" % (tree(p4, g_slot).get("orbitVessel"), f4["progress"].get(g_slot)))
    verdict("records.reload1.LKept", (record_of(p4, L, l_body) or {}).get("orbitVessel") == "P4T7-L-orbit" and
            f4["parked"].get(L, {}).get(l_body) == "P4T7-L-orbit", "live %s, file %s" % (record_of(p4, L, l_body), f4["parked"].get(L)))
    consistent("records.reload1", p4)

    # 4. L into group 1: its record follows its planet to the other group.
    m = materialize(L, 1)
    s1 = slot_showing(l_body)
    p5 = progress()
    t5 = tree(p5, s1["internalName"]) if s1 else {}
    log("records.Lgroup1", {"materialize": m, "slot": s1 and s1.get("internalName"), "tree": t5, "groupSlotTree": tree(p5, g_slot),
                            "parked": p5.get("parked"), "last": p5.get("last")})
    verdict("records.Lgroup1.follows", s1 is not None and s1.get("group") == 1 and t5.get("orbitVessel") == "P4T7-L-orbit",
            "%s: %s" % (s1 and s1.get("internalName"), t5))
    verdict("records.Lgroup1.GStays", tree(p5, g_slot).get("orbitVessel") == "P4T7-G-orbit", tree(p5, g_slot))
    verdict("records.Lgroup1.taken", record_of(p5, L, l_body) is None, record_of(p5, L, l_body))
    consistent("records.Lgroup1", p5)

    # 5. Group 1 unloaded: L's record kept again, its slots blank.
    u = unload(1)
    p6 = progress()
    blank = [t.get("body") for t in p6.get("trees") or [] if t.get("reached") and SLOT_NAME.match(t.get("body") or "")
             and int(t["body"][6:]) >= GROUP_SIZE]
    log("records.unload1", {"unload": u, "kept": record_of(p6, L, l_body), "reachedInGroup1": blank, "last": p6.get("last")})
    verdict("records.unload1.kept", (record_of(p6, L, l_body) or {}).get("orbitVessel") == "P4T7-L-orbit", record_of(p6, L, l_body))
    verdict("records.unload1.group1Blank", not blank, blank)

    # 6. L back in group 0: L's record on the slot, G's kept.
    m = materialize(L, 0)
    p7 = progress()
    s7 = slot_showing(l_body)
    t7 = tree(p7, s7["internalName"]) if s7 else {}
    g_kept = record_of(p7, G, g_body)
    log("records.Lback", {"materialize": m, "slot": s7 and s7.get("internalName"), "tree": t7, "GKept": g_kept, "last": p7.get("last")})
    verdict("records.Lback.restored", s7 is not None and s7.get("group") == 0 and t7.get("orbitVessel") == "P4T7-L-orbit", t7)
    verdict("records.Lback.GKept", (g_kept or {}).get("orbitVessel") == "P4T7-G-orbit", g_kept)
    consistent("records.Lback", p7)

    # 7. Save and reload again.
    reload_save()
    p8 = progress()
    f8 = saved_progress()
    s8 = slot_showing(l_body)
    log("records.reload2", {"tree": tree(p8, s8["internalName"]) if s8 else None, "file": f8})
    verdict("records.reload2.L", s8 is not None and tree(p8, s8["internalName"]).get("orbitVessel") == "P4T7-L-orbit" and
            f8["progress"].get(s8["internalName"]) == "P4T7-L-orbit", f8["progress"])
    verdict("records.reload2.GKept", f8["parked"].get(G, {}).get(g_body) == "P4T7-G-orbit", f8["parked"].get(G))
    errs = s2.errors_since(mark)
    log("records.errors", errs)
    verdict("records.noExceptions", not s2.exceptions(errs), s2.exceptions(errs)[:3])
    s2.shot("records-end")


# ------------------------------------------------------------------ trip (problem 8, O13, O15)

def crew_rows(names):
    """Status, applied experience and career log (XP is applied on recovery; the flight log grows on the way, as in stock)."""
    return {c["name"]: {k: c.get(k) for k in ("status", "experience", "experienceLevel", "careerLog")}
            for c in tp("roster").get("crew", []) if c["name"] in names}


def flight_logs(names):
    return {c["name"]: c.get("flightLog") for c in tp("roster").get("crew", []) if c["name"] in names}


def commnet():
    return (active() or {}).get("commNet") or {}


def trip():
    s2.ensure_save()
    mark = ksp.mark("p4s7-trip")
    if group_system(1):
        unload(1)
    materialize(L, 0)
    lp = first_planet(0)
    # A probe falling onto L's first planet, left there: parked by the trip as it is.
    names = {v.get("name") for v in s2.state().get("vessels", [])}
    if FALLING not in names:
        s2.to_sc()
        ksp.launch_craft("Bug-E Buggy", facility="SPH"); time.sleep(8)
        tp("rename", {"name": FALLING})
        pg("/orbit-planet-slot", {"slot": lp["slot"]}); time.sleep(6)
        # A suborbital ellipse (periapsis at half the radius, under the ground), started at apoapsis above any atmosphere:
        # in free fall, so the game can be saved, and minutes from the ground.
        radius = lp.get("radius") or 300_000
        ra = radius + max(0.6 * radius, (lp.get("atmosphereDepth") or 0) + 50_000)
        t = tp("teleport", {"shape": "ellipse", "body": lp["internalName"], "apoapsisRadiusM": ra, "periapsisRadiusM": 0.5 * radius, "watchS": 5})
        s2.wait_unpacked(30)
        time.sleep(3)
        fall = {"teleport": t.get("message") or t.get("reason"), **{k: active().get(k) for k in ("name", "situation", "altitude", "mainBody")}}
        s2.to_ts(save=True)
    else:
        fall = "already there"
    s2.fly(TRAVELLER)
    s2.clear_nodes()
    a0 = active()
    crew_names = a0.get("crewNames") or []
    before_crew = crew_rows(crew_names)
    cn_home = commnet()
    f0 = funds()
    log("trip.start", {"falling": fall, "crew": before_crew, "commNetHome": cn_home, "funds": f0, "vessels": [
        {k: v.get(k) for k in ("name", "situation", "mainBody")} for v in s2.state().get("vessels", []) if (v.get("name") or "").startswith("P4T7")]})
    verdict("trip.crewed", len(crew_names) >= 1 and all(r.get("status") == "Assigned" for r in before_crew.values()), before_crew)
    record("trip.commNetHome", "at home on a 150 km Kerbin orbit the traveller's link: %s (Kerbin can block KSC from there)" % cn_home)
    s2.pin_group0()
    try:
        call("/nav", {"destination": G})
        ui(open="true", mode="jump")
        p = wait_tab(lambda p: p.get("reviewEnabled"), 120)
        ui(click="Review trip")
        time.sleep(1.5)
        c = ui().get("confirm") or {}
        warnings = c.get("warnings") or []
        log("trip.confirm", c)
        named = [w for w in warnings if w.startswith(FALLING) and "suborbital path" in w]
        verdict("trip.suborbitalNamed", bool(named), warnings)
        verdict("trip.parkingWarning", any("will be parked in the save" in w for w in warnings), warnings)
        s2.shot("confirm-suborbital")
        r = ui(click="Engage jump")
        t = s2.wait_trip(240)
        last = t.get("last") or {}
        time.sleep(3)
        a = s2.wait_unpacked(40)
        time.sleep(4)
        p = progress()
        star = tree(p, "PGSlot00")
        cn_g = commnet()
        f1 = funds()
        during = crew_rows(crew_names)
        record("trip.flightLog", "the crew's flight log in G (stock adds entries keyed by slot name; O13 shared XP): %s" % flight_logs(crew_names))
        log("trip.G", {"click": r.get("clicked"), "last": {k: last.get(k) for k in ("state", "kind", "mode", "destination", "failure")},
                       "active": {k: a.get(k) for k in ("mainBody", "star", "situation")}, "starTree": star, "commNet": cn_g, "funds": f1,
                       "crew": during, "parked": p.get("parked"), "lastRecords": p.get("last")})
        verdict("trip.arrived", last.get("state") == "arrived" and last.get("destination") == G and group_system(0) == G,
                "%s to %s; group 0 %s" % (last.get("state"), last.get("destination"), group_system(0)))
        verdict("trip.starFlyby", star.get("flyby") in ("reached", "complete") and star.get("bodyTree") and star.get("inTree"), star)
        verdict("trip.starPaid", (f1 or 0) > (f0 or 0), "funds %s -> %s" % (f0, f1))
        verdict("trip.LRecordsKept", any(b.get("orbitVessel") == "P4T7-L-orbit" for b in parked_records(p, L)), parked_records(p, L))
        verdict("trip.commNetG", cn_g.get("connected") is False, cn_g)
        record("trip.commNetG", "in G the traveller's link: %s (stock CommNet; control from its crew: %s)" % (cn_g.get("connected"), cn_g.get("control")))
        verdict("trip.crewDuring", during == before_crew, {"before": before_crew, "during": during})
        consistent("trip.G", p)
        s2.shot("trip-G")
        ui(clearNodes="true", open="false")
    finally:
        s2.unpin()
    # Home again (an Insert: G stays loaded).
    t = s2.check_trip("trip.home", "kerbol", "Insert", "scene")
    s2.clear_nodes()
    s2.kerbin_orbit(2_000_000)   # high above Kerbin, where a ground station is in view most of the orbit
    time.sleep(6)
    cn_back = commnet()
    after = crew_rows(crew_names)
    log("trip.home.after", {"commNet": cn_back, "crew": after})
    record("trip.commNetBack", "back home on a 2 000 km Kerbin orbit the traveller's link: %s" % cn_back)
    verdict("trip.commNetBack", cn_back.get("network") is True and isinstance(cn_back.get("connected"), bool), cn_back)
    verdict("trip.crewAfter", after == before_crew, {"before": before_crew, "after": after})
    s2.kerbin_orbit()
    s2.to_ts(save=True)
    materialize(L, 0)
    errs = s2.errors_since(mark)
    log("trip.errors", errs)
    verdict("trip.noExceptions", not s2.exceptions(errs), s2.exceptions(errs)[:3])


# ------------------------------------------------------------------ contracts (O14)

def contract_targets(stock):
    game = save_root()
    cs = next((s for s in s2.children(game, "SCENARIO") if s2.value(s, "name") == "ContractSystem"), None)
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
                        mm = SLOT_NAME.match(part)
                        slot = int(mm.group(1)) if mm else None
                    refs.append({"key": k, "value": part, "slot": slot})
        for _, sub in node["nodes"]:
            walk(sub, refs)

    for holder in s2.children(cs, "CONTRACTS") if cs else []:
        for c in s2.children(holder, "CONTRACT"):
            refs = []
            walk(c, refs)
            out.append({"type": s2.value(c, "type"), "state": s2.value(c, "state"), "refs": refs})
    return out


def warp_days(days):
    s2.to_sc()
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


def contracts():
    s2.ensure_save()
    mark = ksp.mark("p4s7-contracts")
    stock = status().get("stockBodyCount") or 17
    # Two systems loaded: L in group 0 (after the trip case) and G into group 1.
    if group_system(0) != L:
        materialize(L, 0)
    if group_system(1) != G:
        materialize(G, 1)
    warp_days(30)
    ksp.save("persistent"); time.sleep(2)
    cons = contract_targets(stock)
    pool = [{"type": c["type"], "state": c["state"], "ref": r} for c in cons for r in c["refs"] if r["slot"] is not None]
    states = {}
    for c in cons:
        states[c["state"]] = states.get(c["state"], 0) + 1
    hg = call("/home-guards")
    lists = {k: v for k, v in hg.items() if k not in ("ok", "message", "enabled", "hits")}
    leaks = {k: v for k, v in lists.items() if "PGSlot" in json.dumps(v)}
    log("contracts", {"count": len(cons), "byState": states, "types": sorted({c["type"] for c in cons if c["type"]}), "poolTargets": pool,
                      "guards": lists, "hits": hg.get("hits"), "systems": {0: group_system(0), 1: group_system(1)}})
    verdict("contracts.someOffered", len(cons) > 0, "%d contracts %s" % (len(cons), states))
    verdict("contracts.noPool", not pool, pool[:4])
    verdict("contracts.guards", hg.get("enabled") and not leaks, "pool bodies in %s" % leaks if leaks else "hits %s" % hg.get("hits"))
    s2.to_ts(save=True)
    unload(1)
    errs = s2.errors_since(mark)
    verdict("contracts.noExceptions", not s2.exceptions(errs), s2.exceptions(errs)[:3])


CASE_FNS = {"setup": setup, "records": records, "trip": trip, "contracts": contracts}

if __name__ == "__main__":
    s2.SWITCH_SAVE = "--switch-save" in sys.argv
    if not CASES or any(c not in CASE_FNS for c in CASES):
        print(__doc__)
        sys.exit(2)
    st = ksp.state()
    if st.get("save") in s2.FORBIDDEN:
        raise SystemExit("Refusing to run: the loaded save is " + str(st.get("save")) + ".")
    for name in CASES:
        print("=== " + name, flush=True)
        t0 = time.time()
        try:
            CASE_FNS[name]()
        except SystemExit:
            raise
        except Exception as e:
            log(name + ".error", repr(e))
            verdict(name + ".ran", False, repr(e))
        s2.R.setdefault("timings", {})[name] = round(time.time() - t0, 1)
        s2.save_results()
    fails_ = [k for k, v in (s2.R.get("verdicts") or {}).items() if not v["pass"]]
    passes_ = [k for k, v in (s2.R.get("verdicts") or {}).items() if v["pass"]]
    print("DONE; %d PASS, %d FAIL%s" % (len(passes_), len(fails_), (": " + ", ".join(fails_[:20])) if fails_ else ""), flush=True)
