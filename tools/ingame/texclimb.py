"""Texture plan step 5 (docs/texture-plan.md): the climb from the ground to orbit, PQS against scaled space.

For each target (texbaseline's four world types: mesa desert, crater moon, ice, lava; save pgland, nothing saved): load
its system, noon at the spot, land a Bug-E Buggy there and wait for the ground map. Then:
- frame time at the 400 m landed view with the far field on and off (frame cap off, the owner's cap back after);
- the orbit view (vessel 1.1 radii up, camera straight down, the body's close-up map in): with the scaled maps at one
  sample a texel (as before step 5) and 2 x 2, the close-up's worker time and the frame times while it builds;
- the climb: the vessel put every 10 km from 10 to 250 km above the spot (it falls from there, slowly), the camera 400 m
  behind it looking PITCH degrees down; at each height, in the same few seconds:
    view       what the player sees (far field on)
    ground     the ground alone (dither forced to 0), far field on: what PQS draws at this height
    scaled     scaled space alone (the ground dithered away): what takes over
    groundOld  the ground alone with the far field off (the ground as before step 5)
    old        what the player saw before step 5 (far field off)
  plus any extra variant given as name=json (ground material floats on top of the far field, a "view" shot each);
- frame time at 30 and 150 km, far field on and off.
Per shot: mean RGB and luminance (0-255) of the lower 30 % of the frame (ground at every height with PITCH 60), of the band
above it, and of the whole frame; with each height the /tex/far readout (KSP's fade of the ground and of scaled space).

Writes texclimb.json, run.log lines on stdout and shots/ to PG_TEST_OUT (default tools/ingame/out/texclimb/<phase>).
Usage: python3 texclimb.py <phase> [tag ...] [name='{"_PGDitherStart":0.5}' ...]   (tags: mesa crater ice lava)
       python3 texclimb.py report <run dir>   (no game: the numbers below and picture sheets, into <run dir>/report)

The report's numbers, per body, from the lower 30 % of the frame (RGB distance, 0-255 scale):
  gap      |ground - scaled| at each height where both draw (scaled space on, the ground not yet gone): the colour the
           hand-over has to cross there. "new" with the far field, "old" without (groundOld).
  step     |view(h + 10 km) - view(h)|: how much the picture moves between two shots of the climb ("old" from the old shots).
  kink     |view(h + 10) - 2 view(h) + view(h - 10)|: the step less the steady change of the view with height (more of the
           planet in the frame), so a jump in the hand-over shows and a smooth drift does not.
"""
import json, os, subprocess, sys, threading, time

HERE = os.path.dirname(os.path.abspath(__file__))


def report(run):
    """Tables and sheets from a finished run (no game needed)."""
    import math
    from PIL import Image, ImageDraw
    R = json.load(open(os.path.join(run, "texclimb.json")))
    out = os.path.join(run, "report")
    os.makedirs(out, exist_ok=True)
    shots, far = R.get("shots", {}), R.get("far", {})
    dist = lambda a, b: math.sqrt(sum((a[i] - b[i]) ** 2 for i in range(3)))
    lines = []
    summary = {}
    for tag in ("mesa", "crater", "ice", "lava"):
        kms = sorted({int(k.split("-")[1][:3]) for k in shots if k.startswith(tag + "-") and k.endswith("km-view")})
        if not kms: continue
        lines.append(f"\n{tag}: km, ground fade, scaled opacity, low-region mean RGB+L of view | old | ground | scaled | groundOld; gap new/old; step new/old")
        gaps_new, gaps_old, steps_new, steps_old = [], [], [], []
        prev = None
        for km in kms:
            g = lambda v: (shots.get(f"{tag}-{km:03d}km-{v}") or {}).get("low")
            fd = far.get(f"{tag}-{km}") or {}
            a = (fd.get("ground") or {}).get("_PlanetOpacity")
            t = (fd.get("scaled") or {}).get("opacityNow") if (fd.get("scaled") or {}).get("rendererEnabled") else 0
            view, old, ground, scaled, gold = g("view"), g("old"), g("ground"), g("scaled"), g("groundOld")
            both = t is not None and t > 0 and a is not None and a < 1 and ground and scaled
            gn = dist(ground, scaled) if both else None
            go = dist(gold, scaled) if both and gold else None
            if gn is not None: gaps_new.append((gn, km))
            if go is not None: gaps_old.append((go, km))
            sn = so = None
            if prev:
                sn = dist(view, prev[0]) if view and prev[0] else None
                so = dist(old, prev[1]) if old and prev[1] else None
                if sn is not None: steps_new.append((sn, km))
                if so is not None: steps_old.append((so, km))
            prev = (view, old)
            f = lambda v: "-" if v is None else "%5.1f/%5.1f/%5.1f %5.1f" % tuple(v)
            lines.append(f"  {km:3d} a={a if a is None else round(a, 3)} t={t if t is None else round(t, 3)}  {f(view)} | {f(old)} | {f(ground)} | {f(scaled)} | {f(gold)}"
                         f"  gap {'-' if gn is None else round(gn, 1)}/{'-' if go is None else round(go, 1)}  step {'-' if sn is None else round(sn, 1)}/{'-' if so is None else round(so, 1)}")
        mx = lambda xs: max(xs) if xs else (None, None)
        kinks = {}
        for series in ("view", "old"):
            vals = [(km, (shots.get(f"{tag}-{km:03d}km-{series}") or {}).get("low")) for km in kms]
            ks = []
            for i in range(1, len(vals) - 1):
                a, b, c = vals[i - 1][1], vals[i][1], vals[i + 1][1]
                if a and b and c: ks.append((math.sqrt(sum((c[j] - 2 * b[j] + a[j]) ** 2 for j in range(3))), vals[i][0]))
            kinks[series] = ks
        summary[tag] = {"maxKinkNew": mx(kinks["view"]), "maxKinkOld": mx(kinks["old"]),
                        "maxGapNew": mx(gaps_new), "maxGapOld": mx(gaps_old), "maxStepNew": mx(steps_new), "maxStepOld": mx(steps_old),
                        "meanGapNew": round(sum(x for x, _ in gaps_new) / len(gaps_new), 1) if gaps_new else None,
                        "meanGapOld": round(sum(x for x, _ in gaps_old) / len(gaps_old), 1) if gaps_old else None}
        lines.append(f"  summary {json.dumps(summary[tag])}")
        # Sheets: rows of heights (every 20 km), columns view, old, ground, scaled, groundOld.
        cols = ("view", "old", "ground", "scaled", "groundOld")
        rows = [km for km in kms if km % 20 == 10 or km == kms[-1]]
        tw, th = 320, 180
        sheet = Image.new("RGB", (len(cols) * (tw + 4), len(rows) * (th + 4) + 16), (255, 255, 255))
        d = ImageDraw.Draw(sheet)
        for c, name in enumerate(cols): d.text((c * (tw + 4) + 4, 2), name, fill=(0, 0, 0))
        for r, km in enumerate(rows):
            for c, name in enumerate(cols):
                p = os.path.join(run, "shots", f"{tag}-{km:03d}km-{name}.png")
                if not os.path.exists(p): continue
                im = Image.open(p).convert("RGB").resize((tw, th))
                sheet.paste(im, (c * (tw + 4), 16 + r * (th + 4)))
                ImageDraw.Draw(sheet).text((c * (tw + 4) + 4, 18 + r * (th + 4)), f"{km} km", fill=(255, 255, 0))
        sheet.save(os.path.join(out, f"{tag}-climb.png"))
    text = "\n".join(lines)
    open(os.path.join(out, "report.txt"), "w").write(text + "\n")
    json.dump(summary, open(os.path.join(out, "summary.json"), "w"), indent=1)
    print(text)


if len(sys.argv) > 2 and sys.argv[1] == "report":
    report(sys.argv[2])
    sys.exit(0)
PHASE = sys.argv[1] if len(sys.argv) > 1 else "climb"
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out", "texclimb", PHASE))
os.makedirs(OUT + "/shots", exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg, status  # noqa: E402

SAVE = "pgland"
S = lambda i: "G92678FBC1719A9CB/S420.0.0/" + str(i)
# As texbaseline.py (tag, star, body, lat, lon, biome to snap to or None).
TARGETS = [
    ("mesa", S(6), "PG 420.0.0-6 b", -24.79, 161.19, "Mesas"),
    ("crater", S(6), "PG 420.0.0-6 d II", 13.86, -10.79, None),
    ("ice", S(8), "Jeivon", -42.45, 9.23, "Vent Fields"),
    ("lava", S(31), "PG 420.0.0-31 b", 51.0, -173.31, None),
]
HEIGHTS = [h * 1000 for h in range(10, 251, 10)]
PITCH = 60
TIMED = (30000, 150000)
args = sys.argv[2:]
WANT = {a for a in args if "=" not in a} or {t[0] for t in TARGETS}
EXTRA = [(a.split("=", 1)[0], json.loads(a.split("=", 1)[1])) for a in args if "=" in a]
_prev = os.path.join(OUT, "texclimb.json")
R = json.load(open(_prev)) if os.path.exists(_prev) else {}
R["phase"] = PHASE
R["extra"] = EXTRA
LOG = None


def log(key, value):
    R[key] = value
    print(key, json.dumps(value, default=str)[:500], flush=True)
    save()


def save():
    json.dump(R, open(os.path.join(OUT, "texclimb.json"), "w"), indent=1, default=str)


def scene(name, save=None):
    for attempt in range(10):
        try:
            return ksp.change_scene(name, save=save) if save is not None else ksp.change_scene(name)
        except Exception as e:
            if "busy" not in str(e) or attempt == 9: raise
            time.sleep(3)


def angle(lat1, lon1, lat2, lon2):
    import math
    a, b = math.radians(lat1), math.radians(lat2)
    c = math.sin(a) * math.sin(b) + math.cos(a) * math.cos(b) * math.cos(math.radians(lon2 - lon1))
    return math.degrees(math.acos(max(-1.0, min(1.0, c))))


def wait_map(timeout):
    t0 = time.time()
    st = {}
    while time.time() - t0 < timeout:
        st = pg("/tex/groundmap")
        if st.get("status") == "ready" or not st.get("enabled", True): break
        time.sleep(1)
    st["waitedS"] = round(time.time() - t0, 1)
    return st


def stats(path):
    """Mean R, G, B and luminance (0-255) of the lower 30 % of the frame, the band above it (45-70 %) and the whole frame."""
    import numpy as np
    from PIL import Image
    a = np.asarray(Image.open(path).convert("RGB"), dtype=np.float64)
    h = a.shape[0]
    out = {}
    for name, (r0, r1) in (("low", (0.70, 1.0)), ("mid", (0.45, 0.70)), ("all", (0.0, 1.0))):
        m = a[int(h * r0):int(h * r1)].reshape(-1, 3).mean(axis=0)
        out[name] = [round(float(x), 2) for x in m] + [round(float(0.2126 * m[0] + 0.7152 * m[1] + 0.0722 * m[2]), 2)]
    return out


def shot(name):
    path = f"{OUT}/shots/{name}.png"
    ksp.screenshot(path, width=1280)
    s = stats(path)
    R.setdefault("shots", {})[name] = s
    return s


def gpu_busy(seconds, out):
    try:
        p = subprocess.run(["nvidia-smi", "--query-gpu=utilization.gpu", "--format=csv,noheader,nounits", "-lms", "100"],
                           capture_output=True, text=True, timeout=seconds)
        text = p.stdout
    except subprocess.TimeoutExpired as e:
        text = e.stdout.decode() if isinstance(e.stdout, bytes) else (e.stdout or "")
    vals = [float(x) for x in text.split() if x.strip().replace(".", "").isdigit()]
    out["gpuBusy"] = round(sum(vals) / len(vals), 1) if vals else None


def timing(label, seconds=5):
    """Frame interval with the cap off, and nvidia-smi's GPU busy share; GPU ms estimate = busy share x mean interval."""
    pg("/frame-cap", {"fps": -1, "vsync": 0}); time.sleep(2)
    pg("/perf/start", {})
    g = {}
    th = threading.Thread(target=gpu_busy, args=(seconds, g)); th.start()
    time.sleep(seconds)
    th.join()
    r = pg("/perf/stop", {})
    pg("/frame-cap", CAP)
    f = r.get("frames") or {}
    mean = f.get("meanMs") or f.get("mean")
    res = {"frameMeanMs": mean, "frameP95Ms": f.get("p95Ms") or f.get("p95"), "gpuBusyPct": g.get("gpuBusy"),
           "gpuMsEstimate": round(mean * g["gpuBusy"] / 100, 2) if mean and g.get("gpuBusy") else None, "frames": f}
    log("timing." + label, res)
    return res


def far(body=None):
    return pg("/tex/far", body) if body is not None else pg("/tex/far")


def player_log_size():
    return os.path.getsize(PLAYER_LOG) if os.path.exists(PLAYER_LOG) else 0


def player_log_since(offset, needle):
    if not os.path.exists(PLAYER_LOG): return []
    with open(PLAYER_LOG, "rb") as f:
        f.seek(offset)
        text = f.read().decode("utf-8", "replace")
    return [l.strip() for l in text.splitlines() if needle in l]


def wait_close_up(old_id, timeout=60):
    """Waits until the scaled body shows a close-up colour map other than old_id; returns the readout."""
    t0 = time.time()
    st = {}
    while time.time() - t0 < timeout:
        st = far()
        tex = ((st.get("scaled") or {}).get("_MainTex") or {})
        if (tex.get("name") or "").endswith("CloseUp") and tex.get("id") != old_id: break
        time.sleep(1)
    st["waitedS"] = round(time.time() - t0, 1)
    return st


PLAYER_LOG = os.path.join(os.environ.get("KAB_COMPAT_DATA", ""), "pfx/drive_c/users/steamuser/AppData/LocalLow/Squad/Kerbal Space Program/Player.log")

# ---------------------------------------------------------------------------------------------------------------- start
if ksp.state().get("save") != SAVE:
    if ksp.state().get("scene") == "FLIGHT": scene("TRACKSTATION", save=False); time.sleep(5)
    ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(8)
ksp.guard_save([SAVE])
gpu = pg("/gpu")
CAP = {"fps": gpu.get("targetFrameRate", 120), "vsync": gpu.get("vSync", 1)}
log("gpu", gpu)
if ksp.state().get("scene") == "FLIGHT": scene("TRACKSTATION", save=False); time.sleep(5)

for tag, star, name, lat, lon, biome in TARGETS:
    if tag not in WANT: continue
    if ksp.state().get("scene") != "TRACKSTATION": scene("TRACKSTATION", save=False); time.sleep(5)
    pg("/materialize", {"star": star}); time.sleep(10)
    rows = [s for s in status().get("slots", []) if not s.get("parked") and (s.get("displayName") or "").replace("^N", "") == name]
    if not rows:
        log(tag + ".error", "body not loaded"); continue
    row = rows[0]
    slot = row["slot"]
    radius = row.get("radius") or 600000
    terrain = ((row.get("pqs") or {}).get("terrain") or {})
    if biome:
        probes = [p for p in terrain.get("featureProbes") or [] if p.get("biome") == biome]
        if probes:
            best = min(probes, key=lambda p: angle(lat, lon, p["lat"], p["lon"]))
            if angle(lat, lon, best["lat"], best["lon"]) < 3.0: lat, lon = best["lat"], best["lon"]
    for _ in range(5):
        r = pg("/tex/noon", {"slot": slot, "lon": lon}); time.sleep(1.5)
        if r.get("lockedToStar"):
            if r.get("offDeg", 0) > 60: lon = r.get("noonLon", lon)
            break
        if r.get("offDeg", 0) < 3: break
    log(tag + ".target", {"body": name, "slot": slot, "lat": lat, "lon": lon, "radius": radius, "noon": r})
    scene("SPACECENTER"); time.sleep(4)
    ksp.launch_craft("Bug-E Buggy", facility="SPH"); time.sleep(6)
    pg("/orbit-planet-slot", {"slot": slot}); time.sleep(6)
    pg("/land-on-planet-slot", {"slot": slot, "lat": lat, "lon": lon, "height": 10})
    ksp.group("brakes", True); time.sleep(25)
    st = wait_map(90)
    log(tag + ".mapCold", {k: st.get(k) for k in ("status", "waitedS", "coldStartS", "neededLevel")})
    log(tag + ".far.landed", far({"on": "true"}))
    log(tag + ".material", pg("/tex/material", {"slot": slot, "set": {"_PGFadeOverride": -1}}).get("floats"))

    # Frame time at the 400 m landed view, far field on and off.
    pg("/flight-camera", {"headingDeg": 40, "pitchDeg": 18, "distance": 400}); time.sleep(4)
    shot(f"{tag}-landed-400m")
    timing(tag + ".landed400.on")
    far({"on": "false"}); time.sleep(1)
    shot(f"{tag}-landed-400m-old")
    timing(tag + ".landed400.off")
    far({"on": "true"})

    # The orbit view with the scaled maps at 2 x 2 (as built), then rebuilt at one sample a texel, then back.
    def orbit_setup():
        pg("/tex/place", {"slot": slot, "lat": lat, "lon": lon, "alt": 1.1 * radius})
        pg("/flight-camera", {"headingDeg": 40, "pitchDeg": 88, "distance": 400})
    orbit_setup(); time.sleep(6)
    st = wait_close_up(None, 60)
    log(tag + ".orbit.ss2", {k: st.get(k) for k in ("subsamples", "closeUpSubsamples", "closeUp", "scaled", "waitedS")})
    orbit_setup(); time.sleep(2)
    shot(f"{tag}-orbit-ss2")
    for ss in (1, 2):
        old_id = (((far().get("scaled") or {}).get("_MainTex")) or {}).get("id")
        mark = player_log_size()
        pg("/perf/start", {})
        far({"subsamples": ss, "closeUpSubsamples": ss, "rebuild": "true"})
        st = wait_close_up(old_id, 90)
        time.sleep(1)
        perf = pg("/perf/stop", {})
        log(f"{tag}.rebuild.ss{ss}", {"waitedS": st.get("waitedS"), "frames": perf.get("frames"), "longest": perf.get("longest"),
                                     "gc": perf.get("gcCollections"), "log": player_log_since(mark, "Looks ")})
        orbit_setup(); time.sleep(3)
        shot(f"{tag}-orbit-ss{ss}-rebuilt")

    # The climb.
    for alt in HEIGHTS:
        km = alt // 1000
        pg("/tex/place", {"slot": slot, "lat": lat, "lon": lon, "alt": alt})
        pg("/flight-camera", {"headingDeg": 40, "pitchDeg": PITCH, "distance": 400}); time.sleep(5)
        rd = far()
        R.setdefault("far", {})[f"{tag}-{km}"] = {"cameraAltitude": rd.get("cameraAltitude"), "vesselAltitude": rd.get("vesselAltitude"),
                                                 "ground": rd.get("ground"), "groundFade": rd.get("groundFade"), "scaled": rd.get("scaled")}
        line = {}
        line["view"] = shot(f"{tag}-{km:03d}km-view")
        pg("/tex/material", {"slot": slot, "set": {"_PGFadeOverride": 0}}); time.sleep(0.5)
        line["ground"] = shot(f"{tag}-{km:03d}km-ground")
        pg("/tex/material", {"slot": slot, "set": {"_PGFadeOverride": 1}}); time.sleep(0.5)
        line["scaled"] = shot(f"{tag}-{km:03d}km-scaled")
        far({"on": "false"})
        pg("/tex/material", {"slot": slot, "set": {"_PGFadeOverride": 0}}); time.sleep(0.5)
        line["groundOld"] = shot(f"{tag}-{km:03d}km-groundOld")
        pg("/tex/material", {"slot": slot, "set": {"_PGFadeOverride": -1}}); time.sleep(0.5)
        line["old"] = shot(f"{tag}-{km:03d}km-old")
        far({"on": "true"})
        if EXTRA:
            base = pg("/tex/material", {"slot": slot, "set": {}}).get("floats") or {}
            for vname, floats in EXTRA:
                pg("/tex/material", {"slot": slot, "set": floats}); time.sleep(0.5)
                line[vname] = shot(f"{tag}-{km:03d}km-{vname}")
                pg("/tex/material", {"slot": slot, "set": {k: base.get(k) for k in floats if k in base}})
        fade = ((rd.get("ground") or {}).get("_PlanetOpacity"), (rd.get("scaled") or {}).get("opacityNow"))
        print(tag, km, "km fade", fade, {k: v["low"] for k, v in line.items()}, flush=True)
        save()
        if alt in TIMED:
            timing(f"{tag}.{km}km.on")
            far({"on": "false"}); time.sleep(1)
            timing(f"{tag}.{km}km.off")
            far({"on": "true"})
    pg("/tex/material", {"slot": slot, "set": {"_PGFadeOverride": -1}})
    scene("TRACKSTATION", save=False); time.sleep(5)

far({"on": "true", "subsamples": 2, "closeUpSubsamples": 2})
if ksp.state().get("scene") != "TRACKSTATION": scene("TRACKSTATION", save=False); time.sleep(5)
log("end", {"system": (status().get("galaxy") or {}).get("currentSystem")})
print("DONE", PHASE, flush=True)
