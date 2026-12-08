"""R8 (the Space Center crash with the moving root, docs/flying-plan.md step 2): every scene reached STRAIGHT FROM THE
MAIN MENU of a freshly started KSP must start with the body frames set, finite cameras and no native crash.

Each check restarts KSP (a main menu reached from a game is not fresh: that game's updates have filled the frames), so a
full run takes about 45 minutes. Needs a dev build (routes /r8/state, /r8/start, /r8/updates in Dev/R8Probe.cs).

    python3 r8check.py copy                 # saves r8sand (from pgtravel) and r8career (from pgcareer), once
    python3 r8check.py sc                   # Space Center 5 times sandbox, 5 times career
    python3 r8check.py ts vab sph           # Tracking Station, editors
    python3 r8check.py orbit landedfar      # resume a flight: Kerbin orbit; a rover landed in L's system (root at L)
    python3 r8check.py landedhome           # launches a buggy onto the runway first, then resumes it from the main menu
    python3 r8check.py far                  # saves with the root anchored at L, then Space Center and Tracking Station

Environment: KAB_KSP_DIR, KAB_COMPAT_DATA (the bridge's), PG_TEST_OUT (results; r8check.json and r8check.log there),
PG_FLY_SOURCES (where the source saves are; default the Almost-Stock install, read only).
"""
import glob, json, math, os, shutil, sys, time
from pgtest import ksp, pg
from kab import instances

OUT = os.environ.get("PG_TEST_OUT", os.path.join(os.path.dirname(os.path.abspath(__file__)), "out", "r8check"))
SOURCES = os.environ.get("PG_FLY_SOURCES", "/home/ayd/Documents/KSP DEV Instances/Almost-Stock/saves")
SAND, CAREER, FAR = "r8sand", "r8career", "r8far"
COPIES = {SAND: "pgtravel", CAREER: "pgcareer"}
ORBIT_VESSEL, FAR_ROVER, BUGGY = "P4T2-home", "P4T-L-rover", "Bug-E Buggy"
BUGGY_IN_SAVE = "#autoLOC_501180"  # stock saves the craft under its localization key
CASES = [a for a in sys.argv[1:] if not a.startswith("--")]
RESULTS = []
os.makedirs(OUT, exist_ok=True)


def say(*a):
    line = " ".join(str(x) for x in a)
    print(line, flush=True)
    with open(os.path.join(OUT, "r8check.log"), "a") as f:
        f.write(time.strftime("%H:%M:%S ") + line + "\n")


def user_dir():
    return os.path.join(os.environ["KAB_COMPAT_DATA"], "pfx", "drive_c", "users", "steamuser", "AppData")


def player_log():
    return os.path.join(user_dir(), "LocalLow", "Squad", "Kerbal Space Program", "Player.log")


def crash_reports():
    return sorted(glob.glob(os.path.join(user_dir(), "Local", "Temp", "Squad", "Kerbal Space Program", "Crashes", "*")))


def running():
    return bool(instances.host_pids(ksp))


MAX_KSP = int(os.environ.get("PG_MAX_KSP", "2"))


def installs_running():
    """The installs with a running KSP, by each process's working directory (never by name alone)."""
    found = set()
    for d in glob.glob("/proc/[0-9]*"):
        try:
            with open(os.path.join(d, "comm")) as f:
                if not f.read().strip().startswith("KSP_x64"):
                    continue
            found.add(os.readlink(os.path.join(d, "cwd")))
        except OSError:
            pass
    return found


def wait_for_slot():
    """The owner's limit: launch only while fewer than PG_MAX_KSP (2) instances run; otherwise wait, checking each minute."""
    waited = 0
    while True:
        others = installs_running() - {os.path.realpath(ksp.root), ksp.root}
        if len(others) < MAX_KSP:
            if waited: say("  a slot is free after", waited, "s")
            return
        if waited % 600 == 0: say("  waiting for a free slot:", sorted(os.path.basename(o) for o in others))
        time.sleep(60); waited += 60


def fresh():
    """A freshly started KSP at the main menu. PG_R8_REUSE=1 uses a running KSP that is still at its first main menu."""
    if os.environ.get("PG_R8_REUSE") == "1" and running():
        instances.wait_ready(ksp, 420)
        if ksp.state().get("scene") == "MAINMENU" and not ksp.state().get("gameLoaded"):
            os.environ["PG_R8_REUSE"] = "0"
            time.sleep(3)
            return pg("/r8/state")
    if running():
        instances.terminate(ksp, save_first=False, log=lambda m: None)
        time.sleep(3)
    wait_for_slot()
    if not instances.launch(ksp, wait=420):
        raise SystemExit("KSP did not start")
    for _ in range(60):
        st = ksp.state()
        if st.get("scene") == "MAINMENU" and st.get("ready"):
            break
        time.sleep(2)
    time.sleep(3)
    return pg("/r8/state")


def log_counts():
    try:
        text = open(player_log(), encoding="utf-8", errors="replace").read()
    except OSError:
        return {}
    lines = text.splitlines()
    exc = [l for l in lines if "Exception" in l and "onGameStatePostLoad" not in l]
    return {"nan": sum(1 for l in lines if "NaN" in l), "zeroLook": sum(1 for l in lines if "Look rotation viewing vector is zero" in l),
            "exceptions": len(exc), "firstExceptions": sorted(set(exc))[:4],
            "frustum": sum(1 for l in lines if "out of view frustum" in l),
            "r8": [l.split("OriginRoot: ", 1)[1].strip() for l in lines if "OriginRoot: Space Center:" in l][-3:]}


def wait_scene(scene, timeout=240):
    t0 = time.time()
    while time.time() - t0 < timeout:
        if not running():
            return False
        try:
            st = ksp.state()
            if st.get("scene") == scene and st.get("ready", True):
                return True
        except Exception:
            pass
        time.sleep(2)
    return False


def samples(n=3, gap=5):
    out = []
    for _ in range(n):
        time.sleep(gap)
        if not running():
            break
        try:
            out.append(pg("/r8/state"))
        except Exception as e:
            out.append({"pass": False, "error": str(e)})
    return out


def record(name, scene, start, extra=None):
    """Runs `start` from the fresh main menu, waits for `scene`, samples the state for 15 s, and judges."""
    before = len(crash_reports())
    menu = fresh()
    problems = []
    try:
        start()
    except Exception as e:
        problems.append("start failed: %s" % e)
    reached = wait_scene(scene)
    ss = samples() if reached else []
    alive = running()
    crashed = len(crash_reports()) > before
    if crashed: problems.append("native crash report written")
    if not alive: problems.append("KSP is not running")
    if not reached: problems.append("scene %s not reached" % scene)
    if reached and len(ss) < 3: problems.append("only %d state samples" % len(ss))
    for s in ss:
        if not s.get("pass"):
            problems.append("state: emptyFrames %s camerasNotFinite %s bodiesNotFinite %s %s" % (
                len(s.get("emptyFrames") or []), s.get("camerasNotFinite"), s.get("bodiesNotFinite"), s.get("error") or ""))
            break
    last = ss[-1] if ss else {}
    if last and scene != "EDITOR":
        d = last.get("homeToSunM")
        if not (d and 1.3e10 < d < 1.4e10): problems.append("Kerbin is %s m from Kerbol" % d)
    if scene == "SPACECENTER" and last:
        alt, h = last.get("pivotAlt"), last.get("kscCameraHeight")
        if not last.get("pivotStarted"): problems.append("the KSC camera pivot has not started")
        elif alt is None or not (-200 < alt < 1000): problems.append("KSC camera pivot altitude %s" % alt)
        if h is None or isinstance(h, str) or math.isnan(h): problems.append("KSC camera height %s" % h)
        if last.get("kscWorldM", 1e9) > 1e4: problems.append("the KSC is %s m from the origin" % last.get("kscWorldM"))
    logs = log_counts()
    if logs.get("nan"): problems.append("%d log line(s) with NaN" % logs["nan"])
    if extra and last:
        problems += extra(ss) or []
    shot = os.path.join(OUT, "".join(c if c.isalnum() else "_" for c in name) + ".png")
    if alive:
        try:
            import subprocess
            subprocess.run([sys.executable, os.path.join(os.environ.get("KAB_DIR", ""), "kabrun.py"), "screenshot", shot],
                           capture_output=True, timeout=60)
        except Exception:
            shot = None
    row = {"case": name, "pass": not problems, "problems": problems, "menuEmptyFrames": len(menu.get("emptyFrames") or []), "menuEmpty": (menu.get("emptyFrames") or [])[:8],
           "menuUpdateStart": menu.get("updateStart"), "last": last, "logs": logs, "screenshot": shot}
    RESULTS.append(row)
    say(("PASS " if not problems else "FAIL ") + name, "| menu empty frames", row["menuEmptyFrames"], row["menuEmpty"], "| empty now",
        len(last.get("emptyFrames") or []), "| pivot alt", last.get("pivotAlt"), "| Kerbin-Kerbol", last.get("homeToSunM"),
        "| Kerbol-root", last.get("sunToRootM"), "| reversed", last.get("reversed"), "| log", {k: v for k, v in logs.items() if k != "firstExceptions"},
        "|", "; ".join(problems))
    with open(os.path.join(OUT, "r8check.json"), "w") as f:
        json.dump(RESULTS, f, indent=1, default=str)
    return row


def copy():
    if running():
        raise SystemExit("Close KSP before copying saves.")
    dst_root = os.path.join(ksp.root, "saves")
    for dst, src in COPIES.items():
        a, b = os.path.join(SOURCES, src), os.path.join(dst_root, dst)
        if os.path.isdir(b): shutil.rmtree(b)
        shutil.copytree(a, b, ignore=shutil.ignore_patterns("*.kabbackup-*", "pg-before-trip*", "quicksave*", "Backup"))
        say("copied", a, "->", b)


def sc():
    for i in range(1, 6):
        record("Space Center sandbox %d/5" % i, "SPACECENTER", lambda: ksp.load_save(SAND))
    for i in range(1, 6):
        record("Space Center career %d/5" % i, "SPACECENTER", lambda: ksp.load_save(CAREER))


def ts():
    record("Tracking Station sandbox", "TRACKSTATION", lambda: ksp.load_save(SAND, scene="TRACKSTATION"))


def start_at(save, scene, vessel=None):
    r = pg("/r8/start", {"save": save, "scene": scene, "vessel": vessel or ""})
    if not r.get("ok"):
        raise RuntimeError(r.get("reason"))


def vab():
    record("VAB sandbox", "EDITOR", lambda: start_at(SAND, "VAB"))


def sph():
    record("SPH career", "EDITOR", lambda: start_at(CAREER, "SPH"))


def settle(ss, want_body, want_sit):
    """Waits for the vessel to come off rails, then reads it twice 10 s apart."""
    out = []
    t0 = time.time()
    s = ss[-1]
    while time.time() - t0 < 90 and s.get("packed") is not False:
        time.sleep(3); s = pg("/r8/state")
    a = s
    time.sleep(10)
    b = pg("/r8/state")
    RESULTS_EXTRA.update({"offRails": a, "later": b})
    if a.get("packed") is not False: out.append("the vessel did not come off rails")
    for s in (a, b):
        if s.get("vesselBody") != want_body: out.append("vessel body %s" % s.get("vesselBody"))
        if s.get("situation") not in want_sit: out.append("situation %s" % s.get("situation"))
        if not s.get("pass"): out.append("state not clean after unpack")
    return out, a, b


RESULTS_EXTRA = {}


def orbit():
    def extra(ss):
        out, a, b = settle(ss, "Kerbin", ("ORBITING",))
        for s in (a, b):
            if not (s.get("ecc") is not None and s["ecc"] < 0.01 and 8.9e5 < s.get("sma", 0) < 9.1e5):
                out.append("orbit sma %s ecc %s" % (s.get("sma"), s.get("ecc")))
        say("  orbit: sma", a.get("sma"), "->", b.get("sma"), "ecc", a.get("ecc"), "->", b.get("ecc"), "world", a.get("vesselWorldM"))
        return out
    record("Flight: Kerbin orbit (%s)" % ORBIT_VESSEL, "FLIGHT", lambda: start_at(SAND, "FLIGHT", ORBIT_VESSEL), extra)


def landed_extra(body, max_speed=0.5):
    def extra(ss):
        out, a, b = settle(ss, body, ("LANDED", "PRELAUNCH"))
        for s in (a, b):
            if not (s.get("srfSpeed") is not None and s["srfSpeed"] < max_speed): out.append("surface speed %s" % s.get("srfSpeed"))
            if not (s.get("heightFromTerrain") is not None and -1 < s["heightFromTerrain"] < 10): out.append("height from terrain %s" % s.get("heightFromTerrain"))
        if a.get("altitude") is not None and b.get("altitude") is not None and abs(a["altitude"] - b["altitude"]) > max_speed * 10 + 1:
            out.append("altitude moved %s -> %s" % (a["altitude"], b["altitude"]))
        say("  landed: alt", a.get("altitude"), "->", b.get("altitude"), "terrain", a.get("heightFromTerrain"), "->", b.get("heightFromTerrain"),
            "speed", b.get("srfSpeed"), "anchor", b.get("anchor"), "Kerbol-root", b.get("sunToRootM"), "world", b.get("vesselWorldM"))
        return out
    return extra


def landedfar():
    # The rover stands on a slope with its brakes off: it rolls at about 0.8 m/s however the flight is reached (landedfarref).
    record("Flight: landed in L's system (%s), root moves to L" % FAR_ROVER, "FLIGHT", lambda: start_at(SAND, "FLIGHT", FAR_ROVER), landed_extra("PGSlot01", 1.5))


def landedfarref():
    """The reference for landedfar: the same rover resumed the usual way, through the Space Center."""
    def start():
        ksp.load_save(SAND); time.sleep(8)
        pid = [v for v in ksp.vessels() if v.get("name") == FAR_ROVER][0]["pid"]
        ksp.fly_vessel(pid)
    record("Reference: %s resumed through the Space Center" % FAR_ROVER, "FLIGHT", start, landed_extra("PGSlot01", 1.5))


def landedhome():
    # Preparation (not a check): a buggy on the runway, saved, in its own copy of the sandbox save (kept between runs).
    dst = os.path.join(ksp.root, "saves", "r8land")
    if not os.path.isdir(dst):
        if running():
            instances.terminate(ksp, save_first=False, log=lambda m: None); time.sleep(3)
        shutil.copytree(os.path.join(ksp.root, "saves", SAND), dst)
        fresh()
        ksp.load_save("r8land"); time.sleep(8)
        ksp.launch_craft(BUGGY, facility="SPH"); time.sleep(10)
        try:
            ksp.group("brakes", True)
        except Exception as e:
            say("  brakes:", e)
        time.sleep(15)
        ksp.change_scene("SPACECENTER", save=True); time.sleep(6)
        say("  prepared r8land with", BUGGY, "on the runway")
    record("Flight: on Kerbin's runway (%s)" % BUGGY, "FLIGHT", lambda: start_at("r8land", "FLIGHT", BUGGY_IN_SAVE), landed_extra("Kerbin"))


def scshort():
    for i in range(1, 3):
        record("Space Center sandbox %d of 2" % i, "SPACECENTER", lambda: ksp.load_save(SAND))
    record("Space Center career 1 of 1", "SPACECENTER", lambda: ksp.load_save(CAREER))


def far():
    # Preparation: the sandbox save with the root anchored at group 0's star (L), saved from the Tracking Station.
    if running():
        instances.terminate(ksp, save_first=False, log=lambda m: None); time.sleep(3)
    src, dst = os.path.join(ksp.root, "saves", SAND), os.path.join(ksp.root, "saves", FAR)
    if os.path.isdir(dst): shutil.rmtree(dst)
    shutil.copytree(src, dst)
    fresh()
    ksp.load_save(FAR, scene="TRACKSTATION"); time.sleep(8)
    m = pg("/origin/move", {"anchor": "0"})
    time.sleep(3)
    ksp.save("persistent"); time.sleep(2)
    o = pg("/origin")
    say("  prepared", FAR, ": move", m.get("ok"), m.get("reason") or "", "anchor", o.get("anchor"))
    keep = os.path.join(ksp.root, "saves", FAR, "persistent.sfs")
    shutil.copyfile(keep, keep + ".far")
    instances.terminate(ksp, save_first=False, log=lambda m: None); time.sleep(3)
    shutil.copyfile(keep + ".far", keep)

    def far_sun(ss):
        d = ss[-1].get("sunToRootM")
        return [] if d and abs(d - 1e13) < 1e9 else ["the Space Center did not bring the root home: Kerbol %s m from the root" % d]

    def stays_far(ss):
        d = ss[-1].get("sunToRootM")
        say("  far Tracking Station: anchor", ss[-1].get("anchor"), "Kerbol-root", d)
        return []
    record("Space Center, save anchored at L", "SPACECENTER", lambda: ksp.load_save(FAR), far_sun)
    instances.terminate(ksp, save_first=False, log=lambda m: None); time.sleep(3)
    shutil.copyfile(keep + ".far", keep)
    record("Tracking Station, save anchored at L", "TRACKSTATION", lambda: ksp.load_save(FAR, scene="TRACKSTATION"), stays_far)


ALL = {"copy": copy, "sc": sc, "ts": ts, "vab": vab, "sph": sph, "orbit": orbit, "landedfar": landedfar, "landedhome": landedhome, "far": far,
       "landedfarref": landedfarref, "scshort": scshort}

if __name__ == "__main__":
    if not CASES or any(c not in ALL for c in CASES):
        raise SystemExit("cases: " + " ".join(ALL))
    for c in CASES:
        say("== " + c)
        ALL[c]()
    if "--keep" not in sys.argv and running():
        instances.terminate(ksp, save_first=False, log=lambda m: None)
    bad = [r for r in RESULTS if not r["pass"]]
    say("%d/%d passed" % (len(RESULTS) - len(bad), len(RESULTS)))
    sys.exit(1 if bad else 0)
