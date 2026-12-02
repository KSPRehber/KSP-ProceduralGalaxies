"""Launch the test KSP through Proton like `kab launch`, with extra game arguments (e.g. -force-glcore).
Usage: python3 launch_args.py -force-glcore. Needs KAB_KSP_DIR and KAB_COMPAT_DATA, like the bridge."""
import os, subprocess, sys
sys.path.insert(0, os.environ.get("KAB_DIR", os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "..", "KSP-Agent-Bridge")))
from kab import Instance
from kab import instances as I

inst = Instance(os.environ["KAB_KSP_DIR"])
cfg = I.LaunchConfig.for_instance(inst)
if I.host_pids(inst, cfg): sys.exit("already running")
I._clear_handshake(inst)
env = dict(os.environ, STEAM_COMPAT_CLIENT_INSTALL_PATH=cfg.steam_root, STEAM_COMPAT_DATA_PATH=cfg.compat_data, SteamAppId=cfg.app_id)
out = open(cfg.launch_log, "ab") if cfg.launch_log else subprocess.DEVNULL
subprocess.Popen([cfg.proton, "run", "./" + cfg.exe] + sys.argv[1:], cwd=cfg.install, env=env,
                 stdin=subprocess.DEVNULL, stdout=out, stderr=subprocess.STDOUT, start_new_session=True)
inst.connect(wait=300)
print("ready" if I.wait_ready(inst, 300) else "not ready")
