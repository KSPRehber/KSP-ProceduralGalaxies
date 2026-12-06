"""Texture plan steps 0 and 1 (docs/texture-plan.md §5): fixed shots and frame times on four world types, before and
after a ground shader change, plus the step 0 probes (PQS level of detail per slot, quads per level, TerrainField cost
under Mono, texture arrays with CopyTexture and shared samplers, uv5 on pooled quad meshes, FrameTimingManager).

Save pgland (a copy of pgtravel with terrain version 4 targets; never pgtest or pgrings). For each target: load its
system, set noon at the spot, launch a Bug-E Buggy, land it there and shoot from 6, 40, 400 m and the b6landforms4 20 km
camera; then put the vessel 2, 5, 10 and 20 km above the spot (it falls from there; stock LOD follows the vessel) and
shoot looking 35 deg and 7 deg down from 400 m behind it. Frame times with the frame cap off at the 400 m landed view and
the 10 km flying view, with nvidia-smi's GPU busy share, then the owner's cap back. On the mesa spot also ours against
the stock donor (Terrain Detail 1). Nothing is saved: scene changes discard the flight.

Writes texbaseline.json and shots/ to PG_TEST_OUT (default tools/ingame/out/texbaseline/<phase>).
Usage: python3 texbaseline.py <phase> [tag ...]   (phase: before | after | any name; tags: mesa crater ice lava)
"""
import json, os, subprocess, sys, threading, time

HERE = os.path.dirname(os.path.abspath(__file__))
PHASE = sys.argv[1] if len(sys.argv) > 1 else "before"
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out", "texbaseline", PHASE))
os.makedirs(OUT + "/shots", exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg, status  # noqa: E402

SAVE = "pgland"
S = lambda i: "G92678FBC1719A9CB/S420.0.0/" + str(i)
# (tag, star, body, lat, lon, biome to snap to (the landform's own probe within 3 deg) or None, what)
TARGETS = [
    ("mesa", S(6), "PG 420.0.0-6 b", -24.79, 161.19, "Mesas", "desert, mesa field 336 m tall, 3 terraces (b6landforms4 probe)"),
    ("crater", S(6), "PG 420.0.0-6 d II", 13.86, -10.79, None, "airless cratered moon, on the rim of a rayed crater r 6.4 km"),
    ("ice", S(8), "Jeivon", -42.45, 9.23, "Vent Fields", "ice world, vent fracture (b6landforms4 probe)"),
    ("lava", S(31), "PG 420.0.0-31 b", 51.0, -173.31, None, "airless lava world, 5 km from a caldera lava lake"),
]
LANDED = ((6, 20), (40, 15), (400, 18), (20000, 35))
FLYING = (2000, 5000, 10000, 20000)
WANT = set(sys.argv[2:]) or {t[0] for t in TARGETS}
# A run of some tags adds to the phase's earlier results.
_prev = os.path.join(OUT, "texbaseline.json")
R = json.load(open(_prev)) if os.path.exists(_prev) else {}
R["phase"] = PHASE


def log(key, value):
    R[key] = value
    print(key, json.dumps(value, default=str)[:600], flush=True)
    json.dump(R, open(os.path.join(OUT, "texbaseline.json"), "w"), indent=1, default=str)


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


def shot(name):
    ksp.screenshot(f"{OUT}/shots/{name}.png", width=1280)


# Step 1's switches on the live ground material: the shader as before step 1 (large-scale layers fade, no far layers)
# and as now. Phases other than "before" also take each far shot the old way in the same second, light and LOD alike.
OLD = {"_MacroFade": 1, "_FarContrast": 0, "_LayerFadeStartPx": 0, "_LayerFadeEndPx": 0.001}
NEW = {"_MacroFade": 0, "_FarContrast": 0.3, "_LayerFadeStartPx": 48, "_LayerFadeEndPx": 192}


# Phases from step 3 on compare the ground map on and off in the same second instead ("-old": map off); step 4's
# phases compare the materials and strata on and off (the map on in both).
MAP_PHASE = PHASE.startswith("step")
STEP4 = PHASE.startswith("step4")
MAT_OFF = {"_MaterialStrength": 0, "_StrataStrength": 0}
MAT_ON = {"_MaterialStrength": 1, "_StrataStrength": 0.85}


def ab_shot(slot, name, setup):
    """The shot, and in phases after "before" the same shot with the old switches (step 1's, or the ground map off from
    step 3 on); setup() puts the vessel and the camera back before each, so a falling vessel is at the same height in both."""
    if MAP_PHASE: wait_map(20)
    setup()
    shot(name)
    if PHASE == "before": return
    if STEP4: pg("/tex/material", {"slot": slot, "set": MAT_OFF})
    elif MAP_PHASE: pg("/tex/groundmap", {"on": "false"})
    else: pg("/tex/material", {"slot": slot, "set": OLD})
    setup()
    shot(name + "-old")
    if STEP4: pg("/tex/material", {"slot": slot, "set": MAT_ON})
    elif MAP_PHASE: pg("/tex/groundmap", {"on": "true"})
    else: pg("/tex/material", {"slot": slot, "set": NEW})


def wait_map(timeout):
    """Waits until the ground map has nothing queued or running (or the timeout); returns its state."""
    t0 = time.time()
    st = {}
    while time.time() - t0 < timeout:
        st = pg("/tex/groundmap")
        if st.get("status") == "ready" or not st.get("enabled", True): break
        time.sleep(1)
    st["waitedS"] = round(time.time() - t0, 1)
    return st


def gpu_busy(seconds, out):
    """nvidia-smi's GPU busy share, sampled every 100 ms (the desktop's share included)."""
    try:
        p = subprocess.run(["nvidia-smi", "--query-gpu=utilization.gpu", "--format=csv,noheader,nounits", "-lms", "100"],
                           capture_output=True, text=True, timeout=seconds)
        text = p.stdout
    except subprocess.TimeoutExpired as e:
        text = e.stdout.decode() if isinstance(e.stdout, bytes) else (e.stdout or "")
    vals = [float(x) for x in text.split() if x.strip().replace(".", "").isdigit()]
    out["gpuBusy"] = round(sum(vals) / len(vals), 1) if vals else None
    out["gpuSamples"] = len(vals)


def timing(label, seconds=5):
    """Frame interval and script time with the cap off, and the GPU busy share; GPU ms is busy share x mean interval."""
    pg("/frame-cap", {"fps": -1, "vsync": 0}); time.sleep(2)
    pg("/perf/start", {})
    g = {}
    th = threading.Thread(target=gpu_busy, args=(seconds, g)); th.start()
    time.sleep(seconds)
    th.join()
    r = pg("/perf/stop", {})
    pg("/frame-cap", CAP)
    f, u = r.get("frames") or {}, r.get("update") or {}
    mean = f.get("meanMs") or f.get("mean")
    res = {"frameMeanMs": mean, "frameP95Ms": f.get("p95Ms") or f.get("p95"), "updateMeanMs": u.get("meanMs") or u.get("mean"),
           "gpuBusyPct": g.get("gpuBusy"), "gpuMsEstimate": round(mean * g["gpuBusy"] / 100, 2) if mean and g.get("gpuBusy") else None,
           "frames": f, "update": u}
    log("timing." + label, res)
    return res


# ---------------------------------------------------------------------------------------------------------------- start
if ksp.state().get("save") != SAVE:
    if ksp.state().get("scene") == "FLIGHT": scene("TRACKSTATION", save=False); time.sleep(5)
    ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(8)
ksp.guard_save([SAVE])
gpu = pg("/gpu")
CAP = {"fps": gpu.get("targetFrameRate", 120), "vsync": gpu.get("vSync", 1)}
log("gpu", gpu)
log("frametiming", pg("/tex/frametiming"))
if ksp.state().get("scene") == "FLIGHT": scene("TRACKSTATION", save=False); time.sleep(5)

for tag, star, name, lat, lon, biome, what in TARGETS:
    if tag not in WANT: continue
    if ksp.state().get("scene") != "TRACKSTATION": scene("TRACKSTATION", save=False); time.sleep(5)
    pg("/materialize", {"star": star}); time.sleep(10)
    rows = [s for s in status().get("slots", []) if not s.get("parked") and (s.get("displayName") or "").replace("^N", "") == name]
    if not rows:
        log(tag + ".error", "body not loaded"); continue
    row = rows[0]
    slot = row["slot"]
    terrain = ((row.get("pqs") or {}).get("terrain") or {})
    if biome:
        probes = [p for p in terrain.get("featureProbes") or [] if p.get("biome") == biome]
        if probes:
            best = min(probes, key=lambda p: angle(lat, lon, p["lat"], p["lon"]))
            if angle(lat, lon, best["lat"], best["lon"]) < 3.0: lat, lon = best["lat"], best["lon"]
    # Noon at the spot; a body locked to its star has none to move to, so a spot far from noon moves to its longitude.
    for _ in range(5):
        r = pg("/tex/noon", {"slot": slot, "lon": lon}); time.sleep(1.5)
        if r.get("lockedToStar"):
            # Keep the spot (and its landform) while the sun stands high enough; only a spot past 60 deg moves to noon.
            if r.get("offDeg", 0) > 60: lon = r.get("noonLon", lon)
            break
        if r.get("offDeg", 0) < 3: break
    log(tag + ".noon", r)
    log(tag + ".target", {"body": name, "slot": slot, "lat": lat, "lon": lon, "what": what, "version": terrain.get("version"),
                          "landforms": terrain.get("landforms")})
    scene("SPACECENTER"); time.sleep(4)
    ksp.launch_craft("Bug-E Buggy", facility="SPH"); time.sleep(6)
    pg("/orbit-planet-slot", {"slot": slot}); time.sleep(6)
    pg("/land-on-planet-slot", {"slot": slot, "lat": lat, "lon": lon, "height": 10})
    ksp.group("brakes", True); time.sleep(25)
    log(tag + ".landed", pg("/ground-check"))
    pg("/tex/uv5", {"slot": slot, "op": "mark"})
    log(tag + ".pqsLanded", pg("/tex/pqs", {"slot": slot, "reset": "true"}))
    if MAP_PHASE:
        st = wait_map(90)
        log(tag + ".mapCold", {k: st.get(k) for k in ("status", "waitedS", "coldStartS", "stripsUploaded", "bakeMsMean", "uploadMsMean",
                                                      "uploadMsMax", "samplesTotal", "neededLevel", "vramMB", "body", "face")})
    if PHASE != "before": log(tag + ".material", pg("/tex/material", {"slot": slot, "set": NEW}).get("floats"))
    for d, p in LANDED:
        cam = {"headingDeg": 40, "pitchDeg": p, "distance": d}
        if d >= 400: ab_shot(slot, f"{tag}-landed-{d}m", lambda: (pg("/flight-camera", cam), time.sleep(5)))
        else:
            pg("/flight-camera", cam); time.sleep(5)
            shot(f"{tag}-landed-{d}m")
        if d == 400:
            timing(tag + ".landed400")
            if MAP_PHASE:
                pg("/tex/groundmap", {"on": "false"}); time.sleep(2)
                timing(tag + ".landed400mapOff")
                pg("/tex/groundmap", {"on": "true"}); wait_map(30)
    if tag == "mesa":
        # Ours (Terrain Detail 3) against the stock donor (1) at the 400 m view, then back.
        pg("/flight-camera", {"headingDeg": 40, "pitchDeg": 18, "distance": 400}); time.sleep(3)
        quality = pg("/terrain-probe").get("quality", 3)
        pg("/terrain-quality", {"level": 1}); time.sleep(6)
        shot(f"{tag}-landed-400m-donor")
        timing(tag + ".landed400donor")
        pg("/terrain-quality", {"level": quality}); time.sleep(6)
        if PHASE != "before": pg("/tex/material", {"slot": slot, "set": NEW})  # the re-apply made a fresh material
        log("field." + tag, pg("/tex/field", {"slot": slot, "n": 20000, "lat": lat, "lon": lon, "spanDeg": 0.3}))
        log("arrays", pg("/tex/arrays", {}))
    else:
        log("field." + tag, pg("/tex/field", {"slot": slot, "n": 20000, "lat": lat, "lon": lon, "spanDeg": 0.3}))
    log(tag + ".quadTimeLanded", {k: v for k, v in pg("/tex/pqs", {"slot": slot, "reset": "true"}).items() if k in ("quadsBuilt", "quadMeanUs")})
    for alt in FLYING:
        for pitch in (35, 7):
            def setup(alt=alt, pitch=pitch):
                pg("/tex/place", {"slot": slot, "lat": lat, "lon": lon, "alt": alt})
                pg("/flight-camera", {"headingDeg": 40, "pitchDeg": pitch, "distance": 400}); time.sleep(5)
            ab_shot(slot, f"{tag}-fly-{alt // 1000}km-{pitch}deg", setup)
        if alt == 10000:
            pg("/tex/place", {"slot": slot, "lat": lat, "lon": lon, "alt": alt})
            pg("/flight-camera", {"headingDeg": 40, "pitchDeg": 35, "distance": 400}); time.sleep(3)
            timing(tag + ".fly10km")
            log(tag + ".pqsFly10km", pg("/tex/pqs", {"slot": slot}))
    log(tag + ".uv5", pg("/tex/uv5", {"slot": slot, "op": "check"}))
    if MAP_PHASE and tag == "mesa":
        # A fast low pass: the vessel put 2 km up every 0.25 s along a line, 1 km/s for 20 s (strip updates under way),
        # first with the ground map off (what the teleports cost alone), then on, on the same line.
        import math
        for mode in ("off", "on"):
            pg("/tex/groundmap", {"on": "true" if mode == "on" else "false", "reset": "true"}); time.sleep(2)
            pg("/perf/start", {})
            for step in range(80):
                pg("/tex/place", {"slot": slot, "lat": lat + step * 0.25 * 1000 / (row.get("radius") or 660000) * 180 / math.pi, "lon": lon, "alt": 2000})
                if step == 0: pg("/flight-camera", {"headingDeg": 40, "pitchDeg": 20, "distance": 400})
                time.sleep(0.25)
            perf = pg("/perf/stop", {})
            st = pg("/tex/groundmap")
            log(tag + ".mapPass." + mode, {"frames": perf.get("frames"), "longest": perf.get("longest"), "gc": perf.get("gcCollections"),
                                           "map": {k: st.get(k) for k in ("status", "queued", "stripsUploaded", "bakeMsMean", "uploadMsMean",
                                                                           "uploadMsMax", "levels")}})
            shot(f"{tag}-pass-end-{mode}")
            pg("/land-on-planet-slot", {"slot": slot, "lat": lat, "lon": lon, "height": 10}); time.sleep(10)
        pg("/tex/groundmap", {"on": "true"})
    # Quad build time over a full rebuild of the sphere (same Terrain Detail, so the same material), vessel back on the spot.
    pg("/land-on-planet-slot", {"slot": slot, "lat": lat, "lon": lon, "height": 10}); time.sleep(15)
    pg("/tex/pqs", {"slot": slot, "reset": "true"})
    pg("/terrain-quality", {"level": pg("/terrain-probe").get("quality", 3)}); time.sleep(8)
    log(tag + ".quadTimeRebuild", {k: v for k, v in pg("/tex/pqs", {"slot": slot}).items() if k in ("quadsBuilt", "quadMeanUs", "visibleLeaves")})
    scene("TRACKSTATION", save=False); time.sleep(5)

if ksp.state().get("scene") != "TRACKSTATION": scene("TRACKSTATION", save=False); time.sleep(5)
log("end", {"system": (status().get("galaxy") or {}).get("currentSystem")})
print("DONE", PHASE, flush=True)
