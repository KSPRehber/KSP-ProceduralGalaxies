"""Deep-sky plan step 5 and probe D0.4 in game: the volumetric galaxy map (docs/deep-sky-plan.md), through the map routes
(GET /gmap, POST /gmap, /gmap/view, /gmap/volume) and /p5/frametime.

Install: a copy of Almost-Stock (Map-1) whose GameData/ProceduralGalaxies points at the branch's build. Save: pgvolmap only, a
copy of pgtravel that `setup` makes fresh. The script never loads pgtest or pgrings.

Writes dsstep5.json and shots/ to PG_TEST_OUT (default tools/ingame/out/dsstep5). PASS/FAIL lines are checks; RECORD lines
are for a person (the pictures, the timings).

Usage: python3 dsstep5.py <case> [<case> ...] [--tag d3d11|gl]
  setup     copies pgtravel to pgvolmap, loads it in the Tracking Station, opens the galaxy map; the volume baked, uploaded
            and drawn; the shader supported on this graphics API
  views     face-on, 45 degrees, edge-on, and from inside the disc near home looking toward the centre: each with the volume
            and with the old image (the fallback), pictures named <tag>-<view>-volume / -image
  timing    frame time with the volume off, and on at 32, 64 and 128 steps, face-on and edge-on (vsync off in the install)
  fallback  the volume switched off: drawn false, the image back; on again: drawn true
  looks     the dust options for the owner: lanes only, lanes + half the sky's dust (default), lanes + the sky's dust,
            no dust; edge-on and 45 degrees; and the exposure from inside the disc (0.02, 0.04 default, 0.1, 0.25)
Order: setup views timing fallback looks.
"""
import json, os, shutil, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
os.environ.setdefault("PG_TEST_OUT", os.path.join(HERE, "out", "dsstep5"))
sys.path.insert(0, HERE)
import p4step2 as s2   # noqa: E402

OUT = os.environ["PG_TEST_OUT"]
os.makedirs(OUT + "/shots", exist_ok=True)
s2.OUT = OUT
s2.JSON = os.path.join(OUT, "dsstep5.json")
s2.R = json.load(open(s2.JSON)) if os.path.exists(s2.JSON) else {}
log, verdict, record, call = s2.log, s2.verdict, s2.record, s2.call
ksp = s2.ksp
TAG = sys.argv[sys.argv.index("--tag") + 1] if "--tag" in sys.argv else "d3d11"
CASES = [a for i, a in enumerate(sys.argv[1:], 1) if not a.startswith("--") and sys.argv[i - 1] != "--tag"]

SOURCE, SAVE = "pgtravel", "pgvolmap"
s2.SAVE = SAVE

VIEWS = {
    # name: (body for /gmap/view, settle seconds)
    "faceon": ({"sector": "0,0,0", "width": 130000, "headingDeg": 0, "pitchDeg": 90}, 6),
    "45deg": ({"sector": "0,0,0", "width": 130000, "headingDeg": 0, "pitchDeg": 45}, 6),
    "edgeon": ({"sector": "0,0,0", "width": 130000, "headingDeg": 0, "pitchDeg": 1}, 6),
    # Off-centre and pitched (owner, 2026-12-08: a vertical mirror shows only here): focused on home, 30 degrees.
    "offset": ({"home": "true", "width": 100000, "headingDeg": 0, "pitchDeg": 30}, 6),
    # Inside the disc near home, looking along the plane: the camera sits about a view width from home.
    "inside": ({"home": "true", "width": 1500, "headingDeg": 0, "pitchDeg": 3}, 10),
}


def guard(name=SAVE):
    st = ksp.state()
    if not st.get("save") and os.path.isdir(os.path.join(ksp.root, "saves", name)):
        ksp.load_save(name, scene="TRACKSTATION"); time.sleep(8)
        st = ksp.state()
    if st.get("save") in s2.FORBIDDEN:
        raise SystemExit("Refusing: the loaded save is " + str(st.get("save")) + ".")
    ksp.guard_save([name])


s2.guard = guard


def gmap():
    return call("/gmap", method="GET")


def vol():
    return gmap().get("volume") or {}


def volume(**kw):
    body = {k: ("true" if v else "false") if isinstance(v, bool) else v for k, v in kw.items()}
    return call("/gmap/volume", body)


def open_map():
    if not gmap().get("open"):
        call("/gmap", {"action": "open"})
    for _ in range(60):
        g = gmap()
        if g.get("open") and (g.get("volume") or {}).get("ready"):
            return g
        time.sleep(1)
    return gmap()


def view(name, heading=None):
    """Sets a view and checks it took (something, such as a mouse over the window, can move the camera): up to 4 tries."""
    body, settle = VIEWS[name]
    body = dict(body)
    if heading is not None:
        body["headingDeg"] = heading
    g = {}
    for attempt in range(4):
        call("/gmap/view", dict(body))
        time.sleep(settle if attempt == 0 else 2)
        g = gmap()
        w_ok = abs(g.get("viewWidthLy", 0) - body["width"]) <= 0.05 * body["width"]
        p_ok = abs(g.get("pitchDeg", 0) - body["pitchDeg"]) <= 1.0
        if w_ok and p_ok:
            return g
        print("view %s not taken (width %s, pitch %s); again" % (name, g.get("viewWidthLy"), g.get("pitchDeg")), flush=True)
    return g


def again(name, heading=None):
    """Re-sends the view just before a picture, without waiting for loads."""
    body = dict(VIEWS[name][0])
    if heading is not None:
        body["headingDeg"] = heading
    call("/gmap/view", body)
    time.sleep(0.5)


def shot(name, wait=1.5):
    time.sleep(wait)
    s2.shot(TAG + "-" + name)


def shoot_view(name, picture, heading=None):
    """Sets the view, takes the picture at once, and checks the camera was still there; up to 5 tries."""
    body = dict(VIEWS[name][0])
    if heading is not None:
        body["headingDeg"] = heading
    for attempt in range(5):
        call("/gmap/view", dict(body))
        time.sleep(0.4)
        s2.shot(TAG + "-" + picture)
        g = gmap()
        if abs(g.get("viewWidthLy", 0) - body["width"]) <= 0.05 * body["width"] and abs(g.get("pitchDeg", 0) - body["pitchDeg"]) <= 1.0:
            return True
        print("picture %s: camera moved (width %s, pitch %s); again" % (picture, g.get("viewWidthLy"), g.get("pitchDeg")), flush=True)
    return False


def frametime(seconds=5):
    time.sleep(seconds)
    return call("/p5/frametime", method="GET")


# ------------------------------------------------------------------ cases

def setup():
    if ksp.state().get("save") == SAVE:
        s2.scene("MAINMENU", save=False); time.sleep(5)
    src, dst = os.path.join(ksp.root, "saves", SOURCE), os.path.join(ksp.root, "saves", SAVE)
    if os.path.isdir(dst):
        shutil.rmtree(dst)
    shutil.copytree(src, dst, ignore=shutil.ignore_patterns("Backup", "*.loadmeta"))
    ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(8)
    guard()
    mark = ksp.mark("ds5-setup")
    g = open_map()
    v = g.get("volume") or {}
    log(TAG + ".setup", {"save": ksp.state().get("save"), "volume": v, "imageReady": g.get("imageReady"), "failure": g.get("workerFailure")})
    verdict(TAG + ".setup.shader", v.get("shader") is True, "MapVolume supported on " + str(v.get("graphics")))
    verdict(TAG + ".setup.ready", v.get("ready") is True, v)
    time.sleep(2)
    v = vol()
    verdict(TAG + ".setup.drawn", v.get("drawn") is True, v)
    errs = s2.errors_since(mark)
    verdict(TAG + ".setup.noExceptions", not s2.exceptions(errs), errs[:5])


def views():
    guard()
    open_map()
    mark = ksp.mark("ds5-views")
    out = {}
    shots = [(n, None) for n in ("faceon", "45deg", "edgeon", "offset")] + [("inside", h) for h in (0, 90, 180, 270)]
    for name, heading in shots:
        key = name + ("" if heading is None else "-h%d" % heading)
        volume(on=True)
        g = view(name, heading)
        v = g.get("volume") or {}
        okv = shoot_view(name, key + "-volume", heading)
        volume(on=False)
        time.sleep(1)
        oki = shoot_view(name, key + "-image", heading)
        volume(on=True)
        verdict(TAG + ".views." + key + ".pictures", okv and oki, "camera held for both pictures" if okv and oki else "camera moved")
        out[key] = {"viewWidthLy": g.get("viewWidthLy"), "pitchDeg": g.get("pitchDeg"), "headingDeg": g.get("headingDeg"),
                    "holeLy": v.get("holeLy"), "drawn": v.get("drawn")}
        out[key]["fade"] = v.get("fade")
        if name == "inside":
            # Up close the volume fades out with the image's fade (owner, 2026-12-08: too dominant once stars resolve).
            verdict(TAG + ".views." + key + ".fadedOut", v.get("drawn") is False and (v.get("fade") or 0) < 0.01, out[key])
        else:
            verdict(TAG + ".views." + key + ".drawn", v.get("drawn") is True, out[key])
    record(TAG + ".views", json.dumps(out))
    errs = s2.errors_since(mark)
    verdict(TAG + ".views.noExceptions", not s2.exceptions(errs), errs[:5])


def timing():
    guard()
    open_map()
    out = {}
    for name in ("faceon", "edgeon"):
        view(name)
        volume(on=False)
        off = frametime()
        row = {"off": off}
        for steps in (32, 64, 128):
            volume(on=True, steps=steps)
            row[str(steps)] = frametime()
        volume(steps=64)
        out[name] = row
        p50 = {k: round(v.get("p50Ms", 0), 3) for k, v in row.items()}
        record(TAG + ".timing." + name, json.dumps(p50))
    log(TAG + ".timing", out)


def bench():
    """GPU time of the march at the 1080p budget's size (half of 1920 x 1080) and at the window's half size, 32/64/128 steps."""
    guard()
    open_map()
    out = {}
    for name in ("faceon", "edgeon", "inside"):
        view(name, 90 if name == "inside" else None)
        for steps in (32, 64, 128):
            volume(on=True, steps=steps)
            r = call("/gmap/volume-bench", {"width": 960, "height": 540, "repeats": 20})
            out["%s-%d" % (name, steps)] = round(r.get("perMarchMs", -1), 3)
        volume(steps=64)
    log(TAG + ".bench", out)
    record(TAG + ".bench", json.dumps(out))
    worst64 = max(v for k, v in out.items() if k.endswith("-64"))
    verdict(TAG + ".bench.budget", 0 <= worst64 <= 2.0, "march at 960 x 540, 64 steps: worst %.3f ms (budget 2 ms at 1080p)" % worst64)


def fallback():
    guard()
    open_map()
    view("45deg")
    volume(on=False)
    time.sleep(2)
    v = vol()
    verdict(TAG + ".fallback.off", v.get("drawn") is False and gmap().get("imageReady") is True, v)
    shoot_view("45deg", "fallback-image")
    volume(on=True)
    time.sleep(2)
    v = vol()
    verdict(TAG + ".fallback.on", v.get("drawn") is True, v)
    shoot_view("45deg", "fallback-volume")


def looks():
    guard()
    open_map()
    options = {
        "lanes-only": {"lane": 1, "diffuse": 0},
        "default": {"lane": 1, "diffuse": 0.5},
        "full-dust": {"lane": 1, "diffuse": 1},
        "no-dust": {"lane": 0, "diffuse": 0},
    }
    for name in ("edgeon", "45deg"):
        view(name)
        for opt, kw in options.items():
            volume(on=True, **kw)
            time.sleep(1)
            shoot_view(name, "look-" + name + "-" + opt)
    volume(lane=1, diffuse=0.5)
    # From inside the disc near home (toward the centre): exposure options.
    for e in (0.02, 0.04, 0.1, 0.25):
        volume(nearExposure=e)
        time.sleep(1)
        shoot_view("inside", "look-inside-exposure-%g" % e, heading=90)
    volume(nearExposure=0.04)
    record(TAG + ".looks", ", ".join(options) + "; inside exposures 0.02, 0.04, 0.1, 0.25")


FUNCS = {"setup": setup, "views": views, "timing": timing, "bench": bench, "fallback": fallback, "looks": looks}

if __name__ == "__main__":
    for c in CASES:
        print("== " + c, flush=True)
        FUNCS[c]()
        s2.save_results()
    v = s2.R.get("verdicts", {})
    fails = [k for k, x in v.items() if not x.get("pass")]
    print("DONE; %d PASS, %d FAIL%s" % (len(v) - len(fails), len(fails), (": " + ", ".join(fails)) if fails else ""), flush=True)
