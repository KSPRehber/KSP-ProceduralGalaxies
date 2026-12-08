"""A black hole's marker on the galaxy map at every zoom (owner, 2026-12-08: "black holes do not have the ease of view orbs
on them rn, they fade away").

The view is centred on a black hole and narrowed step by step from 20 ly to a few km; at each width the HUD's marker for
that black hole must be on screen near the centre, and the system view (once there) must have it as a dark star.

Install: a copy of Almost-Stock (Looks-Singularity). Save: pgbhorb, a copy of pgtravel. Never pgtest or pgrings.
Writes bhorb.json and shots/ to PG_TEST_OUT (default tools/ingame/out/bhorb).

Usage: python3 bhorb.py <case> [<case> ...]
  setup     load pgbhorb in the Tracking Station, open the galaxy map
  seq       the zoom sequence on PG 0.-25.18-5002 and PG 421.-1.1-378 (from generated data), and on a normal star
  loaded    load PG 0.-25.18-5002 into KSP, then the same sequence on the system drawn from KSP's bodies, then the hand-off
            to KSP's map
  stock     the hand-over to KSP's map on the loaded black hole, then KSP's map marker at several camera distances
  nolens    lensing off (as without Singularity): KSP's map marker stays at every distance
  off / on  the dev switch for the shown system's black-hole marker (off: the behaviour before the fix)
  --tag T   prefix for the result keys and pictures (e.g. "before", "after")
"""
import json, os, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
os.environ.setdefault("PG_TEST_OUT", os.path.join(HERE, "out", "bhorb"))
sys.path.insert(0, HERE)
import p4step2 as s2   # noqa: E402

OUT = os.environ["PG_TEST_OUT"]
os.makedirs(OUT + "/shots", exist_ok=True)
s2.OUT = OUT
s2.JSON = os.path.join(OUT, "bhorb.json")
s2.R = json.load(open(s2.JSON)) if os.path.exists(s2.JSON) else {}
log, verdict, record, call = s2.log, s2.verdict, s2.record, s2.call
ksp = s2.ksp
ARGS = sys.argv[1:]
TAG = ARGS[ARGS.index("--tag") + 1] if "--tag" in ARGS else "run"
CASES = [a for i, a in enumerate(ARGS) if not a.startswith("--") and (i == 0 or ARGS[i - 1] not in ("--tag", "--save"))]

SOURCE = "pgtravel"
SAVE = ARGS[ARGS.index("--save") + 1] if "--save" in ARGS else "pgbhorb"
s2.SAVE = SAVE
BH_CORE = "G92678FBC1719A9CB/S0.-25.18/5002"
BH_NEAR = "G92678FBC1719A9CB/S421.-1.1/378"
NORMAL = s2.G
WIDTHS = (20, 5, 1, 0.2, 0.06, 0.02, 5e-3, 1e-3, 3e-4, 1e-4, 3e-5, 1e-5, 3e-6, 1e-6, 1e-7)


def shot(name, wait=0.8):
    time.sleep(wait)
    path = os.path.join(OUT, "shots", TAG + "-" + name + ".png")
    try:
        ksp.screenshot(path)
    except Exception as e:  # noqa: BLE001
        print("screenshot failed", name, e)
    return path


def gmap():
    return call("/gmap", method="GET")


def settle(seconds=6):
    for _ in range(int(seconds * 2)):
        if not gmap().get("flying"):
            break
        time.sleep(0.5)
    time.sleep(0.8)
    return gmap()


def open_map():
    st = ksp.state()
    if st.get("save") in s2.FORBIDDEN:
        raise SystemExit("Refusing: the loaded save is " + str(st.get("save")) + ".")
    if not gmap().get("open"):
        call("/gmap", {"action": "open"})
    for _ in range(60):
        g = gmap()
        if g.get("open") and (g.get("imageReady") or (g.get("volume") or {}).get("ready")):
            break
        time.sleep(1)
    return gmap()


def setup():
    if not os.path.isdir(os.path.join(ksp.root, "saves", SAVE)):
        raise SystemExit("Make " + SAVE + " (a copy of " + SOURCE + ") first.")
    ksp.load_save(SAVE, scene="TRACKSTATION")
    time.sleep(8)
    ksp.guard_save([SAVE])
    log(TAG + ".setup", {k: open_map().get(k) for k in ("open", "viewWidthLy")})


def marker_of(star, d):
    for m in d.get("blackHoles") or []:
        if m.get("id") == star:
            return m
    return None


def sequence(star, tag, dark=True, pictures=(1, 0.06, 1e-3, 1e-4, 1e-5, 1e-6)):
    open_map()
    rows, missing = [], []
    w_screen, h_screen = 1024, 576
    for w in WIDTHS:
        call("/gmap/view", {"star": star, "width": w, "headingDeg": 0, "pitchDeg": 35})
        d = settle(5 if w >= 0.2 else 3)
        if not d.get("open"):
            # Handed over to KSP's map (the system is loaded in KSP): its marker must be there instead.
            ks = d.get("kspBlackHoleMarkers") or []
            k = min(ks, key=lambda q: abs(q["x"] - w_screen / 2.0) + abs(q["y"] - h_screen / 2.0)) if ks else None
            rows.append({"width": w, "handedOver": True, "kspMarker": None if k is None else [round(k["x"], 1), round(k["y"], 1), k["alpha"]]})
            if dark and (k is None or max(abs(k["x"] - w_screen / 2.0), abs(k["y"] - h_screen / 2.0)) > 40):
                missing.append((w, "KSP map: " + str(k)))
            shot("%s-handed-over" % tag)
            break
        m = marker_of(star, d)
        row = {"width": w, "marker": None if m is None else [round(m["x"], 1), round(m["y"], 1)],
               "systemView": d.get("systemView"), "fromKsp": d.get("systemViewFromKsp"), "dark": d.get("systemDarkStar"),
               "colour": d.get("systemStarColor"), "fade": d.get("systemFade"), "markers": d.get("blackHoleMarkers")}
        rows.append(row)
        if dark and w <= 120:
            off = None if m is None else max(abs(m["x"] - w_screen / 2.0), abs(m["y"] - h_screen / 2.0))
            if m is None or off > 40:
                missing.append((w, None if m is None else round(off, 1)))
        if w in pictures:
            shot("%s-%g" % (tag, w))
    log(TAG + ".seq." + tag, rows)
    if dark:
        verdict(TAG + ".seq." + tag + ".markerEveryWidth", not missing,
                "widths without a centred marker: " + json.dumps(missing) if missing else "marker within 40 px of the centre at all %d widths" % len(WIDTHS))
        sys_rows = [r for r in rows if r.get("systemView") == star]
        verdict(TAG + ".seq." + tag + ".systemDark", bool(sys_rows) and all(r.get("dark") for r in sys_rows),
                "%d widths with its system view; dark %s; colours %s" % (len(sys_rows), sorted({str(r.get("dark")) for r in sys_rows}),
                                                                         sorted({str(r.get("colour")) for r in sys_rows})))
    else:
        verdict(TAG + ".seq." + tag + ".noMarker", all(r.get("marker") is None for r in rows) and
                all(not r.get("dark") for r in rows if r.get("systemView") == star),
                "a normal star: no dark marker, system star colours " + str(sorted({str(r.get("colour")) for r in rows if r.get("systemView") == star})))
    return rows


def seq():
    sequence(BH_CORE, "bhcore")
    sequence(BH_NEAR, "bhnear")
    sequence(NORMAL, "normal", dark=False, pictures=(1e-3,))


def loaded():
    open_map()
    r = call("/gmap/load", {"star": BH_CORE, "group": 0})
    log(TAG + ".loaded.load", {k: r.get(k) for k in ("ok", "reason", "message")} if isinstance(r, dict) else r)
    for _ in range(60):
        d = gmap()
        if d.get("load") in (None, "", "Loaded in KSP") or "Loaded" in str(d.get("load")):
            break
        time.sleep(1)
    time.sleep(4)
    # The load moves the camera: let it arrive before the sequence starts.
    call("/gmap/view", {"star": BH_CORE, "width": 20, "headingDeg": 0, "pitchDeg": 35})
    settle(12)
    time.sleep(3)
    rows = sequence(BH_CORE, "loaded")
    verdict(TAG + ".loaded.fromKsp", any(r.get("fromKsp") and r.get("systemView") == BH_CORE for r in rows),
            "system view from KSP's bodies at some width: " + str([r["width"] for r in rows if r.get("fromKsp")]))
    call("/gmap/view", {"star": BH_CORE, "width": 1e-6, "headingDeg": 0, "pitchDeg": 35})
    settle(3)
    h = call("/gmap/handoff", {"direction": "in"})
    time.sleep(4)
    log(TAG + ".loaded.handoff", {k: h.get(k) for k in ("ok", "reason", "stockTarget", "stockDistance", "mapView", "open")}
        if isinstance(h, dict) else h)
    shot("loaded-stock-map", 1.5)
    call("/gmap/handoff", {"direction": "out"})
    time.sleep(3)


def stock():
    """The hand-over to KSP's map on the loaded black hole: the galaxy map's marker and KSP's map marker at the same place,
    then KSP's map marker at several camera distances (it gives way once the black hole is larger than the marker)."""
    open_map()
    call("/gmap/view", {"star": BH_CORE, "width": 1e-6, "headingDeg": 0, "pitchDeg": 35})
    d = settle(4)
    before = marker_of(BH_CORE, d)
    shot("stock-0-galaxy-map")
    h = call("/gmap/handoff", {"direction": "in"})
    time.sleep(2.5)
    after = gmap()
    ksp_m = after.get("kspBlackHoleMarkers") or []
    log(TAG + ".stock.handoff", {"galaxyMarker": before, "kspMarkers": ksp_m,
                                 "handoff": {k: h.get(k) for k in ("ok", "reason", "stockTarget", "stockDistance")} if isinstance(h, dict) else h})
    shot("stock-1-after-handoff", 0.3)
    near = None
    if before and ksp_m:
        near = min(((m["x"] - before["x"]) ** 2 + (m["y"] - before["y"]) ** 2) ** 0.5 for m in ksp_m)
    verdict(TAG + ".stock.handoffMarker", bool(ksp_m) and not after.get("open"),
            "galaxy-map marker %s, KSP map markers %s, nearest %.1f px apart" % (before, ksp_m, near if near is not None else -1))
    rows = []
    for r in (1e6, 1e5, 1e4, 1e3, 100, 30, 10, 3):
        call("/map-camera", {"body": "PGSlot00", "distanceRadii": r, "headingDeg": 30, "pitchDeg": 25})
        time.sleep(2.0)
        g = gmap()
        ms = [m for m in (g.get("kspBlackHoleMarkers") or []) if m.get("slot") == "PGSlot00"]
        rows.append({"radii": r, "marker": ms[0] if ms else None})
        if r in (1e5, 1e3, 30, 3):
            shot("stock-r%g" % r, 0.3)
    log(TAG + ".stock.distances", rows)
    far_ok = all(row["marker"] and row["marker"]["alpha"] > 0.5 for row in rows if row["radii"] >= 1e3)
    close_gone = any(row["marker"] is None or row["marker"]["alpha"] < 0.1 for row in rows if row["radii"] <= 10)
    verdict(TAG + ".stock.markerFar", far_ok, json.dumps([(row["radii"], row["marker"] and round(row["marker"]["alpha"], 2)) for row in rows]))
    verdict(TAG + ".stock.givesWayClose", close_gone, "alpha at 10 and 3 radii: " +
            json.dumps([(row["radii"], row["marker"] and round(row["marker"]["alpha"], 2)) for row in rows if row["radii"] <= 10]))
    call("/gmap/handoff", {"direction": "out"})
    time.sleep(3)


def nolens():
    """Without Singularity's lensing (switched off, as when Singularity is not installed): KSP's map marker stays at every
    distance, since the black body alone is invisible against space."""
    call("/deepsky/blackholes/settings", {"lensing": "false"})
    time.sleep(3)
    open_map()
    call("/gmap/view", {"star": BH_CORE, "width": 1e-6, "headingDeg": 0, "pitchDeg": 35})
    settle(4)
    call("/gmap/handoff", {"direction": "in"})
    time.sleep(2.5)
    rows = []
    for r in (1e5, 1e3, 100, 10, 3):
        call("/map-camera", {"body": "PGSlot00", "distanceRadii": r, "headingDeg": 30, "pitchDeg": 25})
        time.sleep(2.0)
        ms = [m for m in (gmap().get("kspBlackHoleMarkers") or []) if m.get("slot") == "PGSlot00"]
        rows.append((r, ms[0]["alpha"] if ms else None))
        if r in (10, 3):
            shot("nolens-r%g" % r, 0.3)
    log(TAG + ".nolens", rows)
    verdict(TAG + ".nolens.markerAlways", all(a is not None and a > 0.9 for _, a in rows), json.dumps(rows))
    call("/gmap/handoff", {"direction": "out"})
    time.sleep(2)
    call("/deepsky/blackholes/settings", {"lensing": "true"})
    time.sleep(3)


if __name__ == "__main__":
    funcs = {"setup": setup, "seq": seq, "loaded": loaded, "stock": stock, "nolens": nolens,
             "off": lambda: log(TAG + ".darkMarker", call("/gmap/dark-marker", {"on": "false"})),
             "on": lambda: log(TAG + ".darkMarker", call("/gmap/dark-marker", {"on": "true"}))}
    for c in CASES:
        funcs[c]()
    s2.save_results()
