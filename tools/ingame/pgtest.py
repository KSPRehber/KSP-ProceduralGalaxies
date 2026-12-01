"""Test helpers for KSP-ProceduralGalaxies over the KSP Agent Bridge. Set KAB_KSP_DIR (and KAB_COMPAT_DATA under
Proton) for the bridge, and KAB_DIR if the bridge checkout is not next to this repository."""
import os, sys
sys.path.insert(0, os.environ.get("KAB_DIR", os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "..", "KSP-Agent-Bridge")))
from kab import Instance  # noqa: E402
ksp = Instance()

def pg(path, body=None, method=None):
    return ksp.ext("pg", path, body, method=method)

def status():
    return pg("/status")

def remove_test_vessels(star, prefix="Bug-E Buggy"):
    """Removes earlier test vessels from `star`'s system, so a landing never lands on an old buggy at the same spot.
    Leaves the game at the Space Center with that system shown."""
    import time
    if ksp.state().get("scene") != "TRACKSTATION": ksp.change_scene("TRACKSTATION"); time.sleep(3)
    pg("/materialize", {"star": star}); time.sleep(2)
    ksp.change_scene("SPACECENTER"); time.sleep(3)
    r = pg("/remove-vessels", {"prefix": prefix})
    print("removed", r.get("removed"), "test vessels from", star, flush=True)
    return r
