"""Black holes on the galaxy map: zooming into a black-hole system (owner, 2026-12-08: "is it normal that I cannot zoom
into blackholes rn?", PG 0.-25.18-5002 near the core, HUD "1 planet", "0 km across").

Install: a copy of Almost-Stock (Looks-Singularity). Save: pgbhzoom, a copy of pgtravel. Never pgtest or pgrings.
Writes bhzoom.json and shots/ to PG_TEST_OUT (default tools/ingame/out/bhzoom).

Usage: python3 bhzoom.py <case> [<case> ...]
  setup    load pgbhzoom in the Tracking Station, open the galaxy map
  repro    the owner's steps on PG 0.-25.18-5002: select its marker, double-click it (fly to it), double-click again
           close up (into its system), then zoom in with the wheel to the camera's limit; record the view, the system
           view and the load at each step, with pictures
  zoom     after the fix: double-click into PG 0.-25.18-5002 and PG 421.-1.1-378 (black holes) and a normal star; the view
           frames the planets, the HUD shows a real width, the system view is the black hole's
  handoff  a black-hole system loaded into KSP: zooming in on it hands off to KSP's map
"""
import json, os, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
os.environ.setdefault("PG_TEST_OUT", os.path.join(HERE, "out", "bhzoom"))
sys.path.insert(0, HERE)
import p4step2 as s2   # noqa: E402

OUT = os.environ["PG_TEST_OUT"]
os.makedirs(OUT + "/shots", exist_ok=True)
s2.OUT = OUT
s2.JSON = os.path.join(OUT, "bhzoom.json")
s2.R = json.load(open(s2.JSON)) if os.path.exists(s2.JSON) else {}
log, verdict, record, call = s2.log, s2.verdict, s2.record, s2.call
ksp = s2.ksp
CASES = [a for a in sys.argv[1:] if not a.startswith("--")]

SOURCE, SAVE = "pgtravel", "pgbhzoom"
s2.SAVE = SAVE
BH_CORE = "G92678FBC1719A9CB/S0.-25.18/5002"   # the owner's black hole, near the core
BH_NEAR = "G92678FBC1719A9CB/S421.-1.1/378"    # PG 421.-1.1-378, 8.2 M_sun, one icy planet (P5 notes)
NORMAL = s2.G                                   # an ordinary star with solid planets


def shot(name, wait=1.0):
    time.sleep(wait)
    path = os.path.join(OUT, "shots", name + ".png")
    try:
        ksp.screenshot(path)
    except Exception as e:  # noqa: BLE001
        print("screenshot failed", name, e)
    return path


def gmap():
    return call("/gmap", method="GET")


KEYS = ("viewWidthLy", "focus", "lock", "systemView", "systemViewFromKsp", "systemBodies", "systemLine", "systemNote", "load",
        "selected", "flying", "closeUp", "workerFailure")


def brief(d=None):
    d = d or gmap()
    return {k: d.get(k) for k in KEYS}


def settle(seconds=8):
    for _ in range(int(seconds * 2)):
        if not gmap().get("flying"):
            break
        time.sleep(0.5)
    time.sleep(1.0)
    return gmap()


def open_map():
    st = ksp.state()
    if st.get("save") in s2.FORBIDDEN:
        raise SystemExit("Refusing: the loaded save is " + str(st.get("save")) + ".")
    if not gmap().get("open"):
        call("/gmap", {"action": "open"})
    for _ in range(60):
        if gmap().get("open") and gmap().get("imageReady"):
            break
        time.sleep(1)
    return gmap()


def setup():
    root = ksp.root
    if not os.path.isdir(os.path.join(root, "saves", SAVE)):
        raise SystemExit("Make " + SAVE + " (a copy of " + SOURCE + ") first.")
    ksp.load_save(SAVE, scene="TRACKSTATION")
    time.sleep(8)
    ksp.guard_save([SAVE])
    log("setup.map", brief(open_map()))


def marker_of(star, d=None):
    for m in (d or gmap()).get("blackHoles") or []:
        if m.get("id") == star:
            return m
    return None


def double_click(x, y):
    call("/gmap/click", {"x": x, "y": y, "double": "false"})
    return call("/gmap/click", {"x": x, "y": y, "double": "true"})


def repro():
    open_map()
    call("/gmap/view", {"star": BH_CORE, "width": 20, "headingDeg": 0, "pitchDeg": 60})
    d = settle(4)
    log("repro.at20ly", brief(d))
    m = marker_of(BH_CORE, d)
    log("repro.marker", m)
    shot("repro-1-at20ly")
    if m is None:
        verdict("repro.markerShown", False, "no marker for " + BH_CORE + " at 20 ly: " + json.dumps(d.get("blackHoles")))
        return
    d = double_click(m["x"], m["y"])
    d = settle(10)
    log("repro.afterDouble1", brief(d))
    shot("repro-2-after-double")
    m = marker_of(BH_CORE, d)
    log("repro.marker2", m)
    if m is not None:
        double_click(m["x"], m["y"])
        d = settle(10)
        log("repro.afterDouble2", brief(d))
        shot("repro-3-after-double2")
    # Zoom in with the wheel equivalent: narrow the view in steps about the focus.
    for w in (1e-2, 1e-4, 1e-6, 1e-8, 1e-10):
        call("/gmap/view", {"width": w})
        d = settle(2)
        log("repro.width." + repr(w), brief(d))
    shot("repro-4-min-width")
    record("repro", "see repro.* entries and shots/repro-*.png")


def zoom_into(star, tag):
    open_map()
    call("/gmap/view", {"star": star, "width": 20, "headingDeg": 0, "pitchDeg": 60})
    d = settle(4)
    m = marker_of(star, d)
    if m is not None:
        x, y = m["x"], m["y"]
    else:
        x, y = None, None
    if x is None:
        # A normal star: click the screen centre (the focus).
        x, y = d.get("screenWidth", 1024) / 2.0, d.get("screenHeight", 576) / 2.0
    double_click(x, y)
    d = settle(10)
    d = gmap()
    m = marker_of(star, d)
    if m is not None:
        double_click(m["x"], m["y"])
    else:
        double_click(x, y)
    d = settle(12)
    log("zoom." + tag, brief(d))
    shot("zoom-" + tag)
    return d


def zoom():
    for star, tag in ((BH_CORE, "bhcore"), (BH_NEAR, "bhnear"), (NORMAL, "normal")):
        d = zoom_into(star, tag)
        w = d.get("viewWidthLy") or 0
        verdict("zoom." + tag + ".width", 1e-8 < w < 0.5, "view %.3g ly (%s)" % (w, d.get("systemLine")))
        verdict("zoom." + tag + ".system", d.get("systemView") == star or d.get("lock") == "Star " + star,
                "systemView " + str(d.get("systemView")) + ", lock " + str(d.get("lock")))


def handoff():
    """The owner's black hole, loaded in KSP by the double-click: its system view comes from KSP's bodies, and zooming in
    on its planet hands over to KSP's map."""
    open_map()
    d = zoom_into(BH_CORE, "handoff-into")
    for _ in range(30):
        d = gmap()
        if d.get("systemView") == BH_CORE and d.get("systemViewFromKsp"):
            break
        time.sleep(1)
    log("handoff.system", brief(d))
    verdict("handoff.systemFromKsp", d.get("systemView") == BH_CORE and bool(d.get("systemViewFromKsp")),
            "systemView " + str(d.get("systemView")) + ", from KSP " + str(d.get("systemViewFromKsp")) + ", group " + str(d.get("systemViewGroup")))
    r = call("/gmap/view", {"bodyIndex": 0})
    log("handoff.bodies", r.get("bodies"))
    settle(6)
    shot("handoff-at-planet")
    h = call("/gmap/handoff", {"direction": "in"})
    time.sleep(3)
    log("handoff.in", {k: h.get(k) for k in ("ok", "reason", "stockTarget", "stockDistance", "mapView", "open")})
    after = gmap()
    verdict("handoff.toStock", (h.get("ok") is not False) and not after.get("open"),
            "reason " + str(h.get("reason")) + ", stock target " + str(h.get("stockTarget")) + ", map open " + str(after.get("open")))
    shot("handoff-stock-map", 2)
    # back out to the galaxy map at the black hole
    call("/gmap/handoff", {"direction": "out"})
    time.sleep(3)
    log("handoff.out", brief())


if __name__ == "__main__":
    funcs = {"setup": setup, "repro": repro, "zoom": zoom, "handoff": handoff}
    for c in CASES:
        funcs[c]()
    s2.save_results()
