"""Test helpers for KSP-ProceduralGalaxies over the KSP Agent Bridge. Set KAB_KSP_DIR (and KAB_COMPAT_DATA under
Proton) for the bridge, and KAB_DIR if the bridge checkout is not next to this repository."""
import os, sys
sys.path.insert(0, os.environ.get("KAB_DIR", os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "..", "KSP-Agent-Bridge")))
from kab import Instance  # noqa: E402
ksp = Instance()

# The owner plays in these saves: a test that loads one and then launches, flies or changes the pool writes over their game.
# Tests use their own copies (pgtravel, pgdouble, pgrocks). Set PG_ALLOW_OWNER_SAVES=1 only when the owner asks.
OWNER_SAVES = ("pgtest", "pgrings")
_load_save = ksp.load_save

def _guarded_load_save(name, *args, **kwargs):
    if name in OWNER_SAVES and os.environ.get("PG_ALLOW_OWNER_SAVES") != "1":
        raise SystemExit("refusing to load the owner's save '%s' from a test (use a copy; PG_ALLOW_OWNER_SAVES=1 overrides)" % name)
    return _load_save(name, *args, **kwargs)

ksp.load_save = _guarded_load_save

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
