"""Small manual probe for the far-precision experiment on the Far-1 install (exp-far-precision). Sets the bridge environment for
Far-1 itself. Usage: python3 farpoke.py <command> [json-body]
  state            the bridge state (scene, save, warp) and the probe's active vessel row (geeForce, situation, body)
  far              GET /far/state
  get <route>      GET a pg route;  post <route> <json>  POST a pg route
  warp <index>     rails warp index;  stop  stops warp
  log <n>          the last n log lines
"""
import json, os, sys, time

os.environ.setdefault("KAB_KSP_DIR", "/home/ayd/Documents/KSP DEV Instances/Far-1")
os.environ.setdefault("KAB_COMPAT_DATA", "/home/ayd/Documents/KSP DEV Instances/Far-1-prefix")
os.environ.setdefault("KAB_DIR", "/home/ayd/Desktop/Procedural Galaxies/KSP-Agent-Bridge")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from pgtest import ksp, pg  # noqa: E402

cmd = sys.argv[1] if len(sys.argv) > 1 else "state"
if cmd == "state":
    st = ksp.state()
    print(json.dumps({k: st.get(k) for k in ("scene", "save", "warp", "paused")}, default=str)[:600])
    a = (pg("/travel/probe/state") or {}).get("active") or {}
    print(json.dumps({k: a.get(k) for k in ("name", "geeForce", "situation", "packed", "mainBody", "altitude")}, default=str))
elif cmd == "far":
    print(json.dumps(pg("/far/state", method="GET"), indent=1, default=str)[:6000])
elif cmd == "get":
    print(json.dumps(pg(sys.argv[2], method="GET"), indent=1, default=str)[:6000])
elif cmd == "post":
    print(json.dumps(pg(sys.argv[2], json.loads(sys.argv[3]) if len(sys.argv) > 3 else {}), indent=1, default=str)[:6000])
elif cmd == "warp":
    print(ksp.warp(index=int(sys.argv[2])))
    time.sleep(3)
    print(ksp.state().get("warp"))
elif cmd == "stop":
    print(ksp.warp(stop=True))
elif cmd == "log":
    print(ksp.log_tail(int(sys.argv[2]) if len(sys.argv) > 2 else 40))
