"""Texture plan, owner's look check (2026-12-07: "is the current texture darkness change too much?", against Parallax's
Duna): which change makes the ground darker and blotchier. On the desert mesa world (PG 420.0.0-6 b, save pgland),
four views like the owner's comparison shots (a parachute view 400 m up, the 400 m landed view, 10 km, low orbit
looking at the horizon), each with the texture-plan changes stacked one at a time in the same second:
  before  map off, materials and strata off, step 1 switches off (the shader as before the texture plan)
  step1   + large-scale layers kept far away and the far layers
  step3   + the ground map
  step4   + materials and strata (today)
  calm    today with the large-scale and far layers at zero contrast (how much of the mottle is theirs)
plus any extra variant given as name=json on the command line (material floats to set on top of today's).
Per shot: mean luminance and mottle (std of luminance blurred over 1 % and 4 % of the width, over the mean) of the
ground (the lower part of the frame). Writes texlook.json and shots/ to PG_TEST_OUT (default tools/ingame/out/texlook).
Usage: python3 texlook.py [name='{"_MacroContrast":0.2}' ...]
"""
import json, os, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out", "texlook"))
os.makedirs(OUT + "/shots", exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg, status  # noqa: E402

SAVE = "pgland"
STAR = "G92678FBC1719A9CB/S420.0.0/6"
BODY, LAT, LON = "PG 420.0.0-6 b", -24.79, 161.19
OLD = {"_MacroFade": 1, "_FarContrast": 0, "_LayerFadeStartPx": 0, "_LayerFadeEndPx": 0.001, "_MacroContrast": 0.45}
NEW = {"_MacroFade": 0, "_FarContrast": 0.15, "_LayerFadeStartPx": 48, "_LayerFadeEndPx": 192, "_MacroContrast": 0.25}
MAT_OFF = {"_MaterialStrength": 0, "_StrataStrength": 0}
MAT_ON = {"_MaterialStrength": 1, "_StrataStrength": 0.85}
VARIANTS = [
    ("before", False, {**OLD, **MAT_OFF}),
    ("step1", False, {**NEW, **MAT_OFF}),
    ("step3", True, {**NEW, **MAT_OFF}),
    ("step4", True, {**NEW, **MAT_ON}),
    ("calm", True, {**NEW, **MAT_ON, "_MacroContrast": 0, "_FarContrast": 0}),
]
for arg in sys.argv[1:]:
    name, js = arg.split("=", 1)
    VARIANTS.append((name, True, {**NEW, **MAT_ON, **json.loads(js)}))
# (view, vessel height above ground or None for landed, camera)
VIEWS = [
    ("chute", 400, {"headingDeg": 40, "pitchDeg": 30, "distance": 120}),
    ("landed", None, {"headingDeg": 40, "pitchDeg": 18, "distance": 400}),
    ("fly10km", 10000, {"headingDeg": 40, "pitchDeg": 35, "distance": 400}),
    ("orbit", 70000, {"headingDeg": 40, "pitchDeg": 12, "distance": 400}),
]
R = {"variants": [[n, m, s] for n, m, s in VARIANTS], "shots": {}}


def log(key, value):
    R[key] = value
    print(key, json.dumps(value, default=str)[:400], flush=True)
    save()


def save():
    json.dump(R, open(os.path.join(OUT, "texlook.json"), "w"), indent=1, default=str)


def scene(name, save=None):
    for attempt in range(10):
        try:
            return ksp.change_scene(name, save=save) if save is not None else ksp.change_scene(name)
        except Exception as e:
            if "busy" not in str(e) or attempt == 9: raise
            time.sleep(3)


def wait_map(timeout):
    t0 = time.time()
    st = {}
    while time.time() - t0 < timeout:
        st = pg("/tex/groundmap")
        if st.get("status") == "ready" or not st.get("enabled", True): break
        time.sleep(1)
    return st


def stats(path):
    """Mean luminance (0-255) and mottle of the lower 45 % of the frame (ground in every view)."""
    import numpy as np
    from PIL import Image, ImageFilter
    im = Image.open(path).convert("L")
    w, h = im.size
    out = {}
    g = np.asarray(im, dtype=np.float64)[int(h * 0.55):, :]
    out["mean"] = round(float(g.mean()), 1)
    for label, frac in (("mottle1", 0.01), ("mottle4", 0.04)):
        b = np.asarray(im.filter(ImageFilter.GaussianBlur(w * frac)), dtype=np.float64)[int(h * 0.55):, :]
        out[label] = round(float(b.std() / max(b.mean(), 1)), 3)
    return out


if ksp.state().get("save") != SAVE:
    if ksp.state().get("scene") == "FLIGHT": scene("TRACKSTATION", save=False); time.sleep(5)
    ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(8)
ksp.guard_save([SAVE])
if ksp.state().get("scene") != "TRACKSTATION": scene("TRACKSTATION", save=False); time.sleep(5)
pg("/materialize", {"star": STAR}); time.sleep(10)
row = [s for s in status().get("slots", []) if not s.get("parked") and (s.get("displayName") or "").replace("^N", "") == BODY][0]
slot = row["slot"]
for _ in range(5):
    r = pg("/tex/noon", {"slot": slot, "lon": LON}); time.sleep(1.5)
    if r.get("lockedToStar") or r.get("offDeg", 0) < 3: break
log("noon", r)
scene("SPACECENTER"); time.sleep(4)
ksp.launch_craft("Bug-E Buggy", facility="SPH"); time.sleep(6)
pg("/orbit-planet-slot", {"slot": slot}); time.sleep(6)
pg("/land-on-planet-slot", {"slot": slot, "lat": LAT, "lon": LON, "height": 10})
ksp.group("brakes", True); time.sleep(25)
log("mapCold", {k: v for k, v in wait_map(90).items() if k in ("status", "coldStartS", "neededLevel")})
log("material", pg("/tex/material", {"slot": slot, "set": {}}).get("floats"))

for view, alt, cam in VIEWS:
    for name, mapOn, floats in VARIANTS:
        pg("/tex/groundmap", {"on": "true" if mapOn else "false"})
        pg("/tex/material", {"slot": slot, "set": floats})
        if mapOn: wait_map(30)
        if alt is not None: pg("/tex/place", {"slot": slot, "lat": LAT, "lon": LON, "alt": alt})
        pg("/flight-camera", cam); time.sleep(4 if alt is None or alt < 5000 else 6)
        path = f"{OUT}/shots/{view}-{name}.png"
        ksp.screenshot(path, width=1280)
        R["shots"][f"{view}-{name}"] = stats(path)
        print(view, name, R["shots"][f"{view}-{name}"], flush=True)
        save()
    if alt is None: continue
    pg("/land-on-planet-slot", {"slot": slot, "lat": LAT, "lon": LON, "height": 10}); time.sleep(8)

pg("/tex/groundmap", {"on": "true"})
pg("/tex/material", {"slot": slot, "set": {**NEW, **MAT_ON}})
scene("TRACKSTATION", save=False); time.sleep(5)
print("DONE", flush=True)
