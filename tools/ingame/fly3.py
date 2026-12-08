"""Flying plan step 3 in game (docs/flying-plan.md FD10, FD11): one sky frame for every system, and each shown star's sky
point on its body.

Runs on its own install (KAB_KSP_DIR, e.g. Sky-2) with a build of branch flying-sky-frame. Save: pgsky (a copy of a
real-scale test save with G in group 0; `setup` loads L into group 1). Never the owner's saves.

Cases:
  setup            load pgsky in the Tracking Station; L into group 1 if it isn't shown
  measure TAG      for the skies of home, L and G (the map camera focused on Kerbin, L's star, G's star): GET /skyframe (each
                   other shown star: drawn or not, the angle between its sky point and its body); markers on; the camera put
                   behind the view's star looking along the direction to each other star; a picture per view and star
  arrival TAG      a Jump from G's system to L: on arrival, the ship's direction from L's star against the direction to G's
                   star (where the plan aims the arrival from)
TAG names the build ("before": FD10 off, "after": FD10 on). Results in PG_TEST_OUT (fly3.json, shots/).
"""
import json, os, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out", "fly3"))
os.makedirs(OUT + "/shots", exist_ok=True)
os.environ["PG_TEST_OUT"] = OUT
sys.path.insert(0, HERE)
import p4step2 as s2   # noqa: E402

s2.OUT = OUT
s2.JSON = os.path.join(OUT, "fly3.json")
s2.R = json.load(open(s2.JSON)) if os.path.exists(s2.JSON) else {}
log, verdict, record, call = s2.log, s2.verdict, s2.record, s2.call
ksp, pg = s2.ksp, s2.pg

SAVE = "pgsky"
s2.SAVE = SAVE
L, G = s2.L, s2.G
VIEWS = [("home", "Kerbin", "Sun"), ("G", "PGSlot00", "PGSlot00"), ("L", "PGSlot40", "PGSlot40")]   # name, focus body, view star


def guard(name=None):
    st = ksp.state()
    if st.get("save") in s2.FORBIDDEN:
        raise SystemExit("Refusing: the loaded save is " + str(st.get("save")) + ".")
    ksp.guard_save([name or SAVE])


s2.guard = guard


def shot(name, wait=2.0):
    time.sleep(wait)
    path = os.path.join(OUT, "shots", name + ".png")
    ksp.screenshot(path)
    return path


def shown_systems():
    st = call("/origin")
    return {s.get("name"): s.get("system") for s in st.get("stars") or [] if s.get("shown") and s.get("system")}


def setup():
    st = ksp.state()
    if st.get("save") != SAVE:
        ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(10)
    guard()
    s2.to_ts(save=False)
    systems = shown_systems()
    log("setup.shown", systems)
    if L not in systems.values():
        call("/gmap/load-group", {"group": 1})
        try:
            r, took = s2.gmap_load(L)
            log("setup.loadL", {"took": took})
        finally:
            call("/gmap/load-group", {"group": "auto"})
    systems = shown_systems()
    log("setup.shownAfter", systems)
    verdict("setup.LAndG", L in systems.values() and G in systems.values(), str(systems))


def focus(body, wait=8):
    call("/map-camera", {"body": body, "distanceRadii": 40, "headingDeg": 30, "pitchDeg": 20})
    t0 = time.time()
    while time.time() - t0 < 60:
        r = call("/skyframe")
        if r.get("ok"):
            time.sleep(1)
            return call("/skyframe")
        time.sleep(2)
    return call("/skyframe")


def measure(tag):
    s2.to_ts(save=False)
    call("/skyframe/markers", {"on": "true"})
    out = {}
    for name, body, star in VIEWS:
        r = focus(body)
        time.sleep(4)
        r = call("/skyframe")
        out[name] = r
        log(tag + ".sky." + name, r)
        for row in r.get("stars") or []:
            key = tag + "." + name + ".to." + row["star"]
            # Every shown star: where this sky's frame puts it (drawn or too faint to draw) against its body.
            record(key + ".frame", "%.6f deg (%.2f px)" % (row["frameAngleDeg"], row["frameAnglePx"]))
            if tag == "after":
                verdict(key + ".frame", row["frameAnglePx"] < 1.0, "%.6f deg, %.3f px" % (row["frameAngleDeg"], row["frameAnglePx"]))
            if row.get("inSky"):
                record(key, "drawn: angle %.6f deg (%.2f px), magnitude %.2f" % (row["angleDeg"], row["anglePx"], row["magnitude"]))
                if tag == "after":
                    verdict(key + ".drawnOnBody", row["anglePx"] < 1.0, "%.6f deg, %.3f px" % (row["angleDeg"], row["anglePx"]))
            else:
                record(key, "not drawn in this sky (fainter than the sky's limit)")
            call("/skyframe/look", {"star": row["star"], "offsetDeg": 12, "distanceRadii": 30})
            time.sleep(1.5)
            call("/skyframe/look", {"star": row["star"], "offsetDeg": 12, "distanceRadii": 30})
            shot("%s-%s-to-%s" % (tag, name, row["star"]), wait=4)
    call("/skyframe/markers", {"on": "false"})
    return out


def arrival(tag):
    """A Jump into L's system from G's: the arrival is aimed to come from where G's star appears in L's sky."""
    s2.to_ts(save=True)
    s2.fly(s2.TRAVELLER)
    time.sleep(6)
    s2.clear_nodes()
    r = s2.plan(L, how="Jump")
    check = r.get("check") or r
    log(tag + ".arrival.plan", {k: check.get(k) for k in ("kind", "route", "canStart", "reasons")})
    if not check.get("canStart"):
        verdict(tag + ".arrival.started", False, str(check.get("reasons")))
        return
    call("/travel/start", {"star": L, "mode": "jump"})
    t = s2.wait_trip()
    log(tag + ".arrival.trip", (t or {}).get("last"))
    time.sleep(6)
    a = call("/skyframe/arrival", {"from": "PGSlot00"})
    log(tag + ".arrival.angle", a)
    if a.get("ok"):
        record(tag + ".arrival", "ship from L's star %.2f deg from the direction to G's star (%.3g m out)" % (a["angleDeg"], a["shipDistanceM"]))
        if tag == "after":
            verdict(tag + ".arrival.fromOrigin", a["angleDeg"] < 10, "%.2f deg" % a["angleDeg"])


if __name__ == "__main__":
    args = [a for a in sys.argv[1:] if not a.startswith("--")]
    i = 0
    while i < len(args):
        c = args[i]
        if c == "setup":
            setup(); i += 1
        elif c == "measure":
            measure(args[i + 1]); i += 2
        elif c == "arrival":
            arrival(args[i + 1]); i += 2
        else:
            raise SystemExit("unknown case " + c)
    s2.save_results()
