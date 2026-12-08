"""Makes the far-precision experiment's base save `farbase` on the Far-1 install: a copy of Far-1's pgtravel with the rover
P4T-L-rover moved to a flat spot on PGSlot03 (5 N, 40 E; PGSlot01, where pgtravel has it, is a hot steep spot where it slides
with its brakes on, so stock refuses to save). Run once, with Far-1's KSP running (any PG_PROXY_DISTANCE: landed positions are
body-relative)."""
import os, shutil, sys, time

os.environ.setdefault("KAB_KSP_DIR", "/home/ayd/Documents/KSP DEV Instances/Far-1")
os.environ.setdefault("KAB_COMPAT_DATA", "/home/ayd/Documents/KSP DEV Instances/Far-1-prefix")
os.environ.setdefault("KAB_DIR", "/home/ayd/Desktop/Procedural Galaxies/KSP-Agent-Bridge")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import farsweep as fs  # noqa: E402
from pgtest import ksp, pg  # noqa: E402

fs.TAG = "farbase"
saves = os.path.join(ksp.root, "saves")
new = os.path.join(saves, "farbase2")
if os.path.isdir(new):
    shutil.rmtree(new)
if fs.scene_now() == "FLIGHT":
    fs.scene("TRACKSTATION", save=False); time.sleep(4)
shutil.copytree(os.path.join(saves, "pgtravel"), new, ignore=shutil.ignore_patterns("Backup*", "*.kabbackup*", "p4-*", "p4s4-*", "pg-f9*"))
fs.SAVE = "farbase2"
ksp.load_save("farbase2", scene="TRACKSTATION"); time.sleep(8)
ksp.guard_save(["farbase2"])
fs.fly(fs.ROVER, settle=6)
r = pg("/land-on-planet-slot", {"slot": 3, "lat": 5, "lon": 40, "height": 6})
print("land", r.get("ok"), r.get("message") or r.get("reason"))
time.sleep(15)
calm, a = fs.wait_calm(90)
print("calm", calm, {k: a.get(k) for k in ("mainBody", "situation", "srfSpeed", "heightFromTerrain", "parts", "partTempMax")})
if not calm:
    raise SystemExit("the rover did not settle")
fs.scene("TRACKSTATION", save=True); time.sleep(4)
old = os.path.join(saves, "farbase")
if os.path.isdir(old):
    shutil.rmtree(old)
shutil.copytree(new, old)
print("farbase written")
