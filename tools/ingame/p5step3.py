"""P5 step 3 in game: the shader bundle loads, every shader is supported, and the far-sky cube is oriented as Core's
FarSkyFaces says (a cubemap whose texels hold their own direction, compared pixel by pixel). KSP at pgtest or the main
menu. Usage: p5step3.py <label>. Writes p5step3-<label>.json and a screenshot to PG_TEST_OUT."""
import json, os, sys, time
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out"))
os.makedirs(OUT + "/shots", exist_ok=True)
sys.path.insert(0, HERE)
from pgtest import ksp, pg
from PIL import Image

label = sys.argv[1] if len(sys.argv) > 1 else "run"
sc = ksp.state().get("scene")
if sc == "MAINMENU": ksp.load_save("pgtest", scene="TRACKSTATION"); time.sleep(4)
elif sc != "TRACKSTATION": ksp.change_scene("TRACKSTATION"); time.sleep(3)
ksp.guard_save(["pgtest"])
R = {"status": pg("/p5/shader-test", {"action": "status"})}
print(json.dumps(R["status"]), flush=True)
R["on"] = pg("/p5/shader-test", {"action": "on"}); print(json.dumps(R["on"])[:300], flush=True)
time.sleep(3)
probe = pg("/p5/sky-pixels", {"points": "0;0"})
W, H = probe["screen"]
pts = [(fx * W, fy * H) for fx in (0.3, 0.55, 0.8, 0.92) for fy in (0.06, 0.3, 0.7, 0.94)]
rows, good, faces = [], 0, set()
for heading in (0, 90, 180, 270):
    for pitch in (-54, 0, 54):
        pg("/p5/planetarium-camera", {"heading": heading, "pitch": pitch}); time.sleep(1.5)
        exp = pg("/p5/sky-pixels", {"points": ";".join(f"{x:.0f},{y:.0f}" for x, y in pts)})
        shot = f"{OUT}/shots/p5step3-{label}-{heading}-{pitch}.png"
        ksp.screenshot(shot, width=W); time.sleep(0.5)
        im = Image.open(shot).convert("RGB")
        for p in exp["points"]:
            x, y = int(p["x"]), int(p["y"])
            got = im.getpixel((min(x, im.width - 1), min(im.height - 1 - y, im.height - 1)))
            err = max(abs(a - b) for a, b in zip(got, p["rgb"]))
            d = [float(c) for c in p["dir"].split(",")]
            axis = max(range(3), key=lambda k: abs(d[k]))
            face = ("+" if d[axis] > 0 else "-") + "XYZ"[axis]
            ok = err <= 16
            good += ok
            if ok: faces.add(face)
            rows.append({"heading": heading, "pitch": pitch, "x": x, "y": y, "face": face, "expected": p["rgb"], "got": list(got), "maxErr": err})
R["pixels"] = rows
R["match"] = f"{good}/{len(rows)}"
R["facesMatched"] = sorted(faces)
bad = [r for r in rows if r["maxErr"] > 16]
for r in bad[:12]: print("MISMATCH", r, flush=True)
print("MATCH", R["match"], "faces matched", sorted(faces), flush=True)
R["off"] = pg("/p5/shader-test", {"action": "off"})
json.dump(R, open(f"{OUT}/p5step3-{label}.json", "w"), indent=1)
