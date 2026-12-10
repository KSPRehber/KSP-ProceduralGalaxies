"""Flying plan step 5 in game (docs/flying-plan.md): a mod's warp drive, guarded by the mod.

    fly5.py [--drive=blueshift|kspie|usi] [cases...]        (default: $PG_DRIVE, else blueshift)

Runs on the drive's own install (KAB_KSP_DIR) with a dev build of the flying branch (the /fly5 and /warp routes):
  blueshift  step 5a: Blueshift 1.19.1 (`Root-1`), craft tools/ingame/craft/PG Blueshift Test.craft
  kspie      step 5b: KSP Interstellar Extended 1.29.6 (`Warp-KSPIE`), craft PG KSPIE Test.craft
  usi        step 5c: USI WarpDrive 112.0.1 (`Warp-USI`), craft PG USI Test.craft
Save: pgfly5, a fresh copy of the install's pgfly made by `setup`, with the drive's craft in its Ships/VAB. Never the owner's
saves.

How each drive is flown:
  blueshift  The test craft (a probe core, a battery, Blueshift's S1 warp core and two S1 coils) makes about 1.8 c (R21); the
             test raises Blueshift's interstellar multiplier in memory (POST /fly5/multiplier; Blueshift reads its settings
             file again at each scene load, so each leg sets it again) so it cruises at 30 c in interstellar space, and turns
             on stock's infinite propellant and electricity. Under time warp it locks its course (its speed in the orbit).
  kspie      The Alcubierre Drive (Light) under a probe core. Infinite electricity and the ignore-heat cheat; the drive is
             charged and activated through its own part actions (POST /warp/event), then the test asks for 32 c (its table's
             step nearest 30 c, POST /warp/speed) until KSPIE allows it away from bodies. Its speed is in the orbit at 1x and
             under warp; it stays on at 1x; it is charged again for each start.
  usi        The Alcubierre Drive Z-model 1.25m under a probe core, infinite propellant and electricity, its turbo at 8
             (48 c far from bodies). It moves the ship by position in real time only, so a light-year takes a week: its legs
             start in the gap a little outside the star's approach radius (POST /fly4/place) and fly at physics warp.

Cases, in order (each starts where the one before left the ship):
  setup      copy pgfly to pgfly5 with the craft, load it, find the test stars (about 3.5 ly and 100 ly from home)
  detect     the adapter bound at the main menu; the drive card and the gate row on the launch pad
  orbit      the craft launched and put in a 700 km Kerbin orbit
  near       to the star about 3.5 ly away: "Point at target", the drive on, top warp; the guard loads the star at the
             approach radius, the root moves; the drive again: stopped at the SOI edge with warp at 1x; the drive again: the
             ship flies in at 1x (FlyingIn), arrival
  savereload the drive engaged (under warp for the drives that keep their speed in the orbit): a save, then that save loaded
             straight into flight (POST /fly5/quickload, stock's F9) and into the Tracking Station: what each drive keeps
  starhop    from that star to an unloaded one with the drive engaged
  far        from orbit at home again (the reload of the orbit save) to the star about 100 ly away
  jump       a Jump refused with the drive on ("Warp drive off" row), allowed after "Disengage"
  ownstop    (kspie) KSPIE's own "Deactivate" with an unloaded star targeted (R30): the ship keeps its own velocity
  leave      (usi) from the 700 km orbit out of Kerbol's SOI into the gap on the drive (R31: it kept moving there)
Results in PG_TEST_OUT (fly5.json, shots/).
"""
import json, os, shutil, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out", "fly5"))
os.makedirs(OUT + "/shots", exist_ok=True)
os.environ["PG_TEST_OUT"] = OUT
sys.path.insert(0, HERE)
import p4step2 as s2   # noqa: E402

s2.OUT = OUT
s2.JSON = os.path.join(OUT, "fly5.json")
s2.R = json.load(open(s2.JSON)) if os.path.exists(s2.JSON) else {}
log, verdict, call = s2.log, s2.verdict, s2.call
ksp, pg = s2.ksp, s2.pg
R = s2.R

DRIVE = next((a.split("=", 1)[1] for a in sys.argv[1:] if a.startswith("--drive=")), os.environ.get("PG_DRIVE", "blueshift")).lower()
SAVE, SOURCE = "pgfly5", "pgfly"
s2.SAVE = SAVE
LY = 9.4607304725808e15
C = 299792458.0
SOI = 4e12
APPROACH = 10 * SOI
CASES = [a for a in sys.argv[1:] if not a.startswith("--")]
ORBIT_SAVE = "fly5-orbit"


def guard(name=None):
    st = ksp.state()
    if st.get("save") in s2.FORBIDDEN:
        raise SystemExit("Refusing: the loaded save is " + str(st.get("save")) + ".")
    ksp.guard_save([name or SAVE])


s2.guard = guard


def f5():
    return call("/fly5")


def fw():
    return call("/warp")


def shot(name, wait=1.5):
    time.sleep(wait)
    path = os.path.join(OUT, "shots", name + ".png")
    try:
        ksp.screenshot(path, width=1024)
    except Exception as e:
        print("screenshot", name, "failed:", e, flush=True)
    return path


def mark(tag):
    return ksp.mark("fly5-" + tag)


KNOWN = ("PQ.GetRightmostCornerPQ", "PQS Kerbin: Restarted")


def no_errors(key, m):
    raw = s2.errors_since(m)
    errs = [e for e in raw if ("Exception" in e or e.startswith("[EXC") or e.startswith("[ERR") or "NaN" in e or "Infinity" in e)
            and not any(k in e for k in KNOWN) and not any(k in e for k in D.known_errors)
            and not e.startswith("UnityEngine.") and not e.startswith("ModuleManager.")]
    known = [e for e in raw if any(k in e for k in KNOWN) or any(k in e for k in D.known_errors)]
    if known:
        log(key + ".knownErrors", known[:3])
    verdict(key + ".noExceptions", not errs, errs[:5])
    return errs


def wait(pred, timeout, every=1.0, fn=None, tick=None):
    fn = fn or f5
    t0, last = time.time(), None
    while time.time() - t0 < timeout:
        try:
            last = fn()
            if pred(last):
                return last, round(time.time() - t0, 1)
            if tick:
                tick(last)
        except Exception as e:
            last = {"error": str(e)}
        time.sleep(every)
    return last, None


def in_flight(st):
    return st.get("scene") == "FLIGHT" and (st.get("active") or {}).get("packed") is False


def ui(**body):
    return call("/travel/ui", body or None, method="POST" if body else None)


def drive(st):
    return st.get("drive") or {}


def rec(st):
    return st.get("record") or {}


def gstage(st):
    return (st.get("guard") or {}).get("stage")


def warp(index):
    return call("/fly4/warp", {"index": index, "instant": "true"})


def physics_warp(index):
    """Physics warp (2x, 3x, 4x for index 1..3): KSP's LOW mode; index 0 sets 1x and rails mode back."""
    try:
        return ksp.warp(index=index, mode="physics" if index > 0 else "rails")
    except Exception as e:
        return {"error": str(e)}


def teleport_orbit(mna=None):
    body = {"shape": "circular", "body": "Kerbin", "altitudeM": 700000}
    if mna is not None:
        body["meanAnomalyDeg"] = mna
    tp = call("/travel/probe/teleport", body)
    wait(lambda s: in_flight(s) and (s.get("active") or {}).get("situation") == "ORBITING", 60)
    return tp


# ------------------------------------------------------------------ the drives

class Blueshift:
    """Step 5a: Blueshift's warp engine (throttle; course locked under warp; drops out by itself at 1x, R18)."""
    key = "blueshift"
    name = "Blueshift warp engine"
    type_name = "Blueshift.WBIWarpEngine"
    craft = "PG Blueshift Test"
    speed_c = 30.0
    in_real_time = False          # under time warp the drive keeps its speed (in the orbit)
    keeps_state_on_save = False   # its course lock is not saved; the mod's WARP_CRUISES gives the own velocity back
    known_errors = ()

    def adapter(self, st5, stw):
        return (st5.get("found") or {}).get(self.type_name) == "adapter" and st5.get("adapterWorking") is True

    def prepare(self):
        """Infinite propellant and electricity, Blueshift's interstellar multiplier for speed_c, the engine staged."""
        call("/fly5/cheats", {"propellant": "true", "electricity": "true"})
        ig = call("/fly5/ignite", {})
        # The base speed with the multiplier at 1 (the adapter keeps its top speed for a second), then the multiplier.
        call("/fly5/multiplier", {"value": 1})
        time.sleep(1.3)
        base = drive(f5()).get("topSpeedC")
        if base and base > 0:
            m = call("/fly5/multiplier", {"value": self.speed_c / base})
            time.sleep(1.3)
            log("drive.multiplier", {"base": base, "set": m, "top": drive(f5()).get("topSpeedC")})
        return {"ignite": ig, "baseC": base, "ok": bool(ig.get("ok")) and bool(base and base > 0.5)}

    def start(self, settle):
        call("/fly5/throttle", {"value": 1})
        time.sleep(settle)
        return f5()

    def needs_restart(self, st):
        return drive(st).get("problem") == "Needs higher altitude"

    def again(self):
        """Engaged again where it stopped (the SOI edge): throttle up."""
        self.prepare()
        call("/fly5/throttle", {"value": 1})

    def release(self):
        call("/fly5/throttle", {"value": 0})

    def tick(self, st):
        pass

    def ramp(self):
        """From the gap to top warp."""
        warp(7)
        return {"to": 7}

    def cruising(self, st):
        """The state a save under warp is made in: the course locked."""
        return drive(st).get("locked") is True


class Kspie:
    """Step 5b: KSP Interstellar Extended's Alcubierre drive (charged, activated; speed in the orbit at 1x and under warp)."""
    key = "kspie"
    name = "KSPIE Alcubierre drive"
    type_name = "FNPlugin.Propulsion.AlcubierreDrive"
    craft = "PG KSPIE Test"
    speed_c = 32.0                # the speed table's step nearest 30 c
    in_real_time = False
    keeps_state_on_save = True    # IsEnabled, the speed and the warp velocity are saved with the part
    known_errors = ("TweakScaleCompanion", "ModuleManagerWatchDog", "SanityLib", "Module TweakScale threw")

    def adapter(self, st5, stw):
        return (st5.get("found") or {}).get(self.type_name) == "adapter" and (stw.get("kspie") or {}).get("working") is True

    def raw(self, stw=None):
        r = (stw or fw()).get("kspieRaw") or []
        master = [x for x in r if not x.get("slave")]
        return (master or r or [{}])[0]

    def prepare(self):
        c = call("/warp/cheats", {"electricity": "true", "heat": "true", "propellant": "true"})
        return {"cheats": c, "ok": c.get("ok") is True and self.raw().get("part") is not None}

    @staticmethod
    def charged(r):
        """Half the exotic matter KSPIE asks for is there (its own "Ready." test)."""
        need = r.get("exoticNeeded")
        if need is not None:
            return need > 0 and (r.get("exotic") or 0) >= 0.999 * 0.5 * need
        return str(r.get("status") or "").lower().startswith("ready")

    def start(self, settle):
        """Charge, then activate (KSPIE starts at 1 c or what its cap near a body allows), then ask for speed_c."""
        r = self.raw()
        if not r.get("enabled"):
            call("/warp/event", {"event": "StartCharging"})
            # Its exotic matter reading can be stale for a moment after a stop: KSPIE then refuses ("not yet fully
            # charged", once, no retry), so wait a little and press again while it refuses.
            time.sleep(1.0)
            for attempt in range(5):
                wait(lambda s: self.charged(self.raw(s)), 30, every=0.5, fn=fw)
                call("/warp/event", {"event": "ActivateWarpDrive"})
                _, took = wait(lambda s: self.raw(s).get("enabled") is True, 4, every=0.5, fn=fw)
                if took is not None:
                    break
                log("drive.activateRetry", {"attempt": attempt + 1, "raw": self.raw()})
        call("/warp/speed", {"speedC": self.speed_c})
        time.sleep(settle)
        return f5()

    def needs_restart(self, st):
        # Pointed at a body below, KSPIE refuses to start ("too close to Kerbin") and charging stays on.
        return not drive(st).get("engaged")

    def again(self):
        self.prepare()
        self.start(1.0)

    def release(self):
        call("/warp/disengage", {"why": "fly5 arrival"})

    def tick(self, st):
        """KSPIE caps the speed near bodies and, under time warp, near the target (a frame's step at most 2.5 % of the
        distance to it; at 100,000x that is 2 c at 4e13 m) and does not raise it again by itself: the test, like a player,
        asks again. Only at 1x or far from the guard's next stop: a raise under warp near a stop makes one step longer than
        the guard's tenth before it throttles (R32; 0.57 of what was left in run 2)."""
        d = drive(st)
        g = st.get("guard") or {}
        left = (g.get("distanceM") or 0) - (g.get("stopRadiusM") or 0)
        if d.get("engaged") and (d.get("speedC") or 0) < self.speed_c * 0.99 and ((st.get("warp") or {}).get("index") == 0 or left > 2e14):
            call("/warp/speed", {"speedC": self.speed_c})

    def ramp(self):
        """KSPIE drops out by itself under time warp when a frame's step (c x speed x 0.02 s x the warp rate) would pass
        the nearest body (for a ship in the gap: the root, on the star it left): 10,000x until that is 1e14 m behind, then
        100,000x (32 c: 1.9e13 m a frame)."""
        warp(6)
        st, took = wait(lambda s: (s.get("active") or {}).get("altitude", 0) > 1e14 or gstage(s) not in (None, "Idle", "Watching")
                        or not drive(s).get("engaged"), 600, every=1.0, tick=self.tick)
        warp(7)
        return {"to": 7, "at10000S": took, "altitude": (st.get("active") or {}).get("altitude"), "engaged": drive(st).get("engaged")}

    def cruising(self, st):
        d = drive(st)
        return d.get("engaged") is True and abs((d.get("speedC") or 0) - self.speed_c) < 0.01


class Usi:
    """Step 5c: USI's Alcubierre drive (ignite, throttle; moves the ship by position, real time only)."""
    key = "usi"
    name = "USI Alcubierre drive"
    type_name = "WarpEngine.USI_ModuleWarpEngine"
    craft = "PG USI Test"
    turbo = 8                     # TurboFactor: 6 x 8 = 48 c far from bodies
    speed_c = 48.0
    in_real_time = True
    keeps_state_on_save = True    # nothing in the orbit; the engine's ignition is saved
    known_errors = ()

    def adapter(self, st5, stw):
        return (st5.get("found") or {}).get(self.type_name) == "adapter" and (stw.get("usi") or {}).get("working") is True

    def raw(self, stw=None):
        return ((stw or fw()).get("usiRaw") or [{}])[0]

    def prepare(self):
        c = call("/warp/cheats", {"electricity": "true", "propellant": "true"})
        ig = call("/warp/ignite", {})
        t = call("/warp/set", {"field": "TurboFactor", "value": self.turbo})
        return {"cheats": c, "ignite": ig, "turbo": t, "ok": ig.get("ok") is True and t.get("ok") is True}

    def start(self, settle):
        call("/fly5/throttle", {"value": 1})
        time.sleep(settle)
        return f5()

    def needs_restart(self, st):
        return drive(st).get("problem") not in (None, "") and not drive(st).get("engaged")

    def again(self):
        self.prepare()
        call("/fly5/throttle", {"value": 1})

    def release(self):
        call("/fly5/throttle", {"value": 0})

    def tick(self, st):
        pass

    def ramp(self):
        physics_warp(3)
        return {"to": "physics 4x"}

    def cruising(self, st):
        return drive(st).get("engaged") is True


D = {"blueshift": Blueshift, "kspie": Kspie, "usi": Usi}[DRIVE]()
CRAFT = SHIP = D.craft


# ------------------------------------------------------------------ helpers

def fly_ship(name=None):
    name = name or SHIP
    for attempt in range(3):
        try:
            return s2.fly(name)
        except Exception as e:
            print("fly %s failed (%s); retrying" % (name, e), flush=True)
            time.sleep(10)
    return s2.fly(name)


def stars():
    return R.get("setup.stars") or {}


def event_real(e):
    """'UT 8508502478.4, real 317.82: ...' -> 317.82."""
    try:
        return float(e.split("real ", 1)[1].split(":", 1)[0])
    except (IndexError, ValueError):
        return None


def drop_to_load_seconds(events):
    """Real seconds from the guard's last warp drop to 1x to its approach-radius load (R18), or None."""
    load = next((e for e in reversed(events) if ": approach radius:" in e), None)
    if load is None:
        return None
    t_load = event_real(load)
    drops = [event_real(e) for e in events if "× -> 1×" in e and (event_real(e) or 1e99) <= (t_load or -1)]
    if not drops or t_load is None:
        return None
    return round(t_load - drops[-1], 2)


def engage(key, star, out, settle=3.0):
    """The drive on toward `star` (already aimed). From a low Kerbin orbit with the star below the horizon the drive may
    refuse or fail (Blueshift: its first move takes the ship under its warp altitude; KSPIE: "too close to Kerbin"):
    start again from another point of the orbit. Returns the state after the start."""
    st = D.start(settle)
    for mna in (180, 90, 270):
        if drive(st).get("engaged") or not D.needs_restart(st) or (st.get("active") or {}).get("mainBody") != "Kerbin":
            break
        D.release()
        tp = teleport_orbit(mna)
        log(key + ".restartedAt", {"meanAnomalyDeg": mna, "teleport": tp.get("message"), "drive": drive(st)})
        out["restartedAtMeanAnomalyDeg"] = mna
        D.prepare()
        call("/fly5/aim", {"star": star, "snap": "true"})
        st = D.start(settle)
    return st


def card(key, out):
    ui(open="true", mode="Jump"); time.sleep(2.5)
    u = ui()
    dcard = ((u.get("panel") or {}).get("fly") or {}).get("drive") or {}
    log(key + ".cardBefore", dcard)
    out["cardBefore"] = dcard
    shot(key + "-1-card")
    ui(open="false")
    return dcard


# ------------------------------------------------------------------ cases

def setup():
    st = ksp.state()
    if st.get("gameLoaded"):
        if st.get("scene") == "FLIGHT":
            s2.scene("TRACKSTATION", save=False); time.sleep(4)
        s2.scene("MAINMENU", save=False); time.sleep(4)
    saves = os.path.join(ksp.root, "saves")
    a, b = os.path.join(saves, SOURCE), os.path.join(saves, SAVE)
    if os.path.isdir(b):
        shutil.rmtree(b)
    shutil.copytree(a, b, ignore=shutil.ignore_patterns("*.kabbackup-*", "pg-before-trip*", "quicksave*", "Backup*", "p4-*", "p4s4-*", "pg-f9*"))
    os.makedirs(os.path.join(b, "Ships", "VAB"), exist_ok=True)
    shutil.copy(os.path.join(HERE, "craft", CRAFT + ".craft"), os.path.join(b, "Ships", "VAB", CRAFT + ".craft"))
    ksp.load_save(SAVE, scene="SPACECENTER"); time.sleep(8)
    guard()
    st = f5()
    stw = fw()
    log("setup.fly5", st)
    log("setup.warp", stw)
    near = call("/fly5/find", {"minLy": 2.5, "maxLy": 5, "max": 5})
    far = call("/fly5/find", {"minLy": 100, "maxLy": 102, "max": 5})
    log("setup.find", {"near": near, "far": far})
    ns, fs = near.get("stars") or [], far.get("stars") or []
    R["setup.stars"] = {"near": ns[0]["id"] if ns else None, "nearLy": ns[0]["ly"] if ns else None,
                        "far": fs[0]["id"] if fs else None, "farLy": fs[0]["ly"] if fs else None,
                        "hop": ns[1]["id"] if len(ns) > 1 else None}
    R["setup.drive"] = DRIVE
    s2.save_results()
    verdict("setup.ready", bool(ns) and bool(fs) and D.adapter(st, stw), R["setup.stars"])


def detect():
    m = mark("detect")
    st, stw = f5(), fw()
    log("detect.state", {k: st.get(k) for k in ("found", "adapterWorking", "adapterFailure", "drives", "multiplier")})
    log("detect.warp", {k: stw.get(k) for k in ("found", "drives", "kspie", "usi")})
    verdict("detect.adapter", D.adapter(st, stw), {"found": st.get("found"), "warp": {k: stw.get(k) for k in ("kspie", "usi")}})
    if DRIVE == "kspie":
        verdict("detect.stopGuardPatched", (stw.get("kspie") or {}).get("stopGuardPatched") is True, stw.get("kspie"))
    if DRIVE == "usi":
        verdict("detect.brakePatched", (stw.get("usi") or {}).get("brakePatched") is True, stw.get("usi"))
    errs = s2.errors_since(m)
    verdict("detect.noErrors", not [e for e in errs if "drive" in e.lower() or "Warp drives" in e], errs[:3])


def orbit():
    m = mark("orbit")
    r = ksp.launch_craft(CRAFT, facility="VAB")
    log("orbit.launch", r)
    st, took = wait(lambda s: in_flight(s) and (s.get("active") or {}).get("name") == SHIP, 120)
    verdict("orbit.launched", took is not None, (st.get("active") or {}))
    # The drive card on the pad: fitted, off; the gate row present.
    call("/nav", {"destination": stars()["near"]})
    ui(open="true", mode="Jump"); time.sleep(3)
    u = ui()
    panel = u.get("panel") or {}
    rows = {r.get("id"): r for r in panel.get("rows") or []}
    dcard = (panel.get("fly") or {}).get("drive") or {}
    log("orbit.padCard", {"drive": dcard, "rows": list(rows.keys())})
    verdict("orbit.cardOnPad", dcard.get("name") == D.name and dcard.get("engaged") is False, dcard)
    verdict("orbit.gateRowOff", (rows.get("WarpDriveOff") or {}).get("passed") is True, rows.get("WarpDriveOff"))
    shot("orbit-1-pad-card")
    ui(open="false")
    tp = teleport_orbit()
    log("orbit.teleport", tp)
    st = f5()
    a = st.get("active") or {}
    verdict("orbit.inOrbit", in_flight(st) and a.get("mainBody") == "Kerbin" and abs((a.get("altitude") or 0) - 7e5) < 2e4, a)
    p = D.prepare()
    st = f5()
    log("orbit.drive", {"prepare": p, "drive": drive(st), "warp": fw()})
    verdict("orbit.engineReady", p.get("ok") and drive(st).get("name") == D.name and not drive(st).get("engaged"), {"drive": drive(st), "prepare": p})
    ksp.save(ORBIT_SAVE)
    no_errors("orbit", m)


def fly_to(key, star, ly, *, leg_timeout):
    """From where the ship is to `star`: point, the drive on, top warp; the guard's approach load and root move; then the
    drive to the SOI edge; then in. Returns measurements. Drives in real time (USI) start a little outside the approach
    radius instead (`place_near`)."""
    m = mark(key)
    out = {}
    D.prepare()
    call("/nav", {"destination": star})
    if D.in_real_time:
        place_near(key, star, out)
    a = call("/fly5/aim", {"star": star, "snap": "true"})
    log(key + ".aim", a)
    st = f5()
    verdict(key + ".record", rec(st).get("star") == star, rec(st))
    aim = rec(st).get("aimErrorDeg")
    verdict(key + ".aimed", aim is not None and aim < 1, aim)   # an exact 0 is a pass
    card(key, out)
    call("/fly4/reset", {})   # the guard's worst step and events from this leg only
    st = engage(key, star, out)
    log(key + ".engaged", {"drive": drive(st), "warp": fw(), "guard": st.get("guard")})
    verdict(key + ".engaged", drive(st).get("engaged") is True, drive(st))
    t0 = time.time()
    if not D.in_real_time:
        # Out of Kerbin's SOI and Kerbol's zone at modest warp (the drive is slow there), then top warp.
        warp(4)
        st, took = wait(lambda s: (s.get("active") or {}).get("mainBody") == "PGOrigin" or gstage(s) in ("LoadStar", "Overshoot"), 600,
                        every=1.0, tick=D.tick)
        out["toGapS"] = took
        log(key + ".inGap", {"took": took, "active": st.get("active"), "drive": drive(st), "warp": st.get("warp"), "guard": st.get("guard")})
        D.tick(f5())
        out["ramp"] = D.ramp()
    else:
        physics_warp(3)
    # The approach: the guard throttles, loads the star at the approach radius and moves the root by reload.
    st, took = wait(lambda s: (s.get("scene") == "FLIGHT" and rec(s).get("rootOn") is True) or rec(s).get("inSystem") is True,
                    leg_timeout, every=2.0, tick=D.tick)
    out["legRealS"] = round(time.time() - t0, 1)
    out["worstShareApproach"] = (st.get("guard") or {}).get("worstShare")
    log(key + ".approach", {"took": took, "record": rec(st), "guard": st.get("guard"), "drive": drive(st)})
    verdict(key + ".starLoadedRootMoved", took is not None, {"record": rec(st), "guard": (st.get("guard") or {}).get("events")})
    # The guard's warp drop to 1x and its load follow each other (R18 for drives that drop out by themselves at 1x).
    gap = drop_to_load_seconds((st.get("guard") or {}).get("events") or [])
    out["dropToLoadS"] = gap
    log(key + ".dropToLoad", gap)
    if not D.in_real_time:
        verdict(key + ".loadRightAfterDrop", gap is not None and gap < 10, gap)
    st, _ = wait(in_flight, 90)
    time.sleep(3)
    # The drive was stopped for the load: the ship moves at its own speed.
    st = f5()
    a0 = st.get("active") or {}
    out["afterLoad"] = {"distanceM": rec(st).get("distanceM"), "orbitSpeed": a0.get("orbitSpeed"), "drive": drive(st)}
    verdict(key + ".ownSpeedAfterLoad", (a0.get("orbitSpeed") or 9e99) < 1e6 and not drive(st).get("engaged"), out["afterLoad"])
    # The drive again: to the SOI edge (the guard's measures from here, for this part's worst step).
    call("/fly4/reset", {})
    D.prepare()
    call("/fly5/aim", {"star": star, "snap": "true"})
    D.start(2.0)
    if D.in_real_time:
        physics_warp(3)
    else:
        warp(7)
    st, took = wait(lambda s: gstage(s) == "StopAtSoi" or (gstage(s) == "Idle" and (rec(s).get("distanceM") or 9e99) < 1.2 * SOI), 1200,
                    every=0.5, tick=D.tick)
    time.sleep(1.5)
    st = f5()
    d = rec(st).get("distanceM") or float("nan")
    out["stop"] = {"distanceM": d, "outsideM": d - SOI, "warp": st.get("warp"), "drive": drive(st), "worstShare": (st.get("guard") or {}).get("worstShare"),
                   "events": (st.get("guard") or {}).get("events")}
    log(key + ".stop", out["stop"])
    verdict(key + ".stopAtSoiEdge", took is not None and SOI < d < SOI + 5e10, out["stop"])
    verdict(key + ".warpAt1", (st.get("warp") or {}).get("index") == 0, st.get("warp"))
    verdict(key + ".driveOff", drive(st).get("engaged") is False, drive(st))
    shot(key + "-2-soi-edge")
    # Engaged again: flies in at 1x (FlyingIn), arrives.
    D.again()
    st, took = wait(lambda s: rec(s).get("inSystem") is True or not s.get("record"), 300, every=0.5)
    st2 = f5()
    out["in"] = {"took": took, "active": st2.get("active"), "guard": st2.get("guard"), "record": st2.get("record")}
    log(key + ".in", out["in"])
    verdict(key + ".flewIn", took is not None and (st2.get("active") or {}).get("mainBody") not in (None, "PGOrigin"), out["in"])
    D.release()
    R[key + ".numbers"] = out
    s2.save_results()
    no_errors(key, m)
    return out


def place_near(key, star, out, outside=6e13):
    """Real-time drives: the ship put in the gap `outside` metres from `star` (beyond its approach radius, the star not
    loaded or the root elsewhere), at rest relative to it, before the leg."""
    call("/fly5/throttle", {"value": 0})
    # A little sideways speed: at rest about the root the orbit is degenerate ("sma 0, ecc 1") and the place is refused.
    p = call("/fly4/place", {"star": star, "distanceM": outside, "lateralMps": 1000})
    log(key + ".placed", p)
    out["placed"] = p
    wait(in_flight, 60)
    time.sleep(2)
    D.prepare()


def near():
    st = stars()
    fly_to("near", st["near"], st["nearLy"], leg_timeout=1800)


def savereload():
    m = mark("savereload")
    st = f5()
    if not in_flight(st):
        fly_ship(); wait(in_flight, 60)
    # Out of the system a little, then the drive on (under warp for drives that keep their speed in the orbit), saved.
    star = stars()["hop"] or stars()["far"]
    call("/nav", {"destination": star})
    call("/fly5/aim", {"star": star, "snap": "true"})
    D.prepare()
    D.start(2.0)
    if not D.in_real_time:
        warp(5)
    st, took = wait(lambda s: D.cruising(s), 90, every=0.5, tick=D.tick)
    time.sleep(3)
    st, stw = f5(), fw()
    own_before = (stw.get("active") or {}).get("ownMps")
    before = {"drive": drive(st), "active": st.get("active"), "ut": st.get("ut"), "ownMps": own_before, "warp": stw.get("kspieRaw") or stw.get("usiRaw")}
    log("savereload.before", before)
    verdict("savereload.cruising", took is not None and D.cruising(st), drive(st))
    ksp.save("fly5-locked")
    raw = open(os.path.join(ksp.root, "saves", SAVE, "fly5-locked.sfs")).read()
    own = saved_own(raw)
    if DRIVE == "blueshift":
        verdict("savereload.cruiseSaved", "WARP_CRUISES" in raw and own is not None, {"own": own})
        own_mps = own["mps"] if own else float("nan")
    else:
        # KSPIE keeps its own state in the part; USI has none in the orbit: no cruise of the mod's own.
        verdict("savereload.noModCruise", "WARP_CRUISES" not in raw, {"own": own})
        own_mps = own_before if own_before is not None else (st.get("active") or {}).get("orbitSpeed")
    warp(0)
    # 1. Straight back into flight (stock's F9).
    n0 = f5().get("cruisesRestored") or 0
    q = call("/fly5/quickload", {"file": "fly5-locked"})
    log("savereload.quickload", q)
    if DRIVE == "blueshift":
        st, took = wait(lambda s: (s.get("cruisesRestored") or 0) > n0 and in_flight(s), 120, every=0.5)
    else:
        time.sleep(5)
        st, took = wait(in_flight, 120, every=0.5)
    time.sleep(2)
    st, stw = f5(), fw()
    a = st.get("active") or {}
    flight = {"took": took, "drive": drive(st), "active": a, "lastRestore": st.get("lastRestore"), "offMps": st.get("lastRestoreOffMps"),
              "pending": st.get("cruisesPending"), "savedOwnMps": own_mps, "ownMps": (stw.get("active") or {}).get("ownMps"),
              "raw": stw.get("kspieRaw") or stw.get("usiRaw"), "guard": st.get("guard")}
    log("savereload.flight", flight)
    verdict("savereload.flight.shipKept", took is not None and a.get("name") == SHIP, a)
    if DRIVE == "blueshift":
        call("/fly5/throttle", {"value": 0})
        time.sleep(1)
        st = f5()
        a = st.get("active") or {}
        verdict("savereload.flight.ownVelocity", abs((a.get("orbitSpeed") or 9e99) - own_mps) < 1.0 and "own velocity" in str(st.get("lastRestore")),
                {"orbitSpeed": a.get("orbitSpeed"), "savedOwn": own_mps, "lastRestore": st.get("lastRestore")})
        verdict("savereload.flight.unlocked", drive(st).get("locked") is False, drive(st))
    else:
        if DRIVE == "kspie":
            # KSPIE's own state came back: still engaged at its speed, and the guard sees it.
            verdict("savereload.flight.stillEngaged", drive(st).get("engaged") is True and abs((drive(st).get("speedC") or 0) - (before["drive"].get("speedC") or -1)) < 0.05,
                    {"before": before["drive"], "after": drive(st)})
            verdict("savereload.flight.guarded", gstage(st) not in (None, "Idle") or rec(st).get("star") == star, {"guard": st.get("guard"), "record": rec(st)})
        else:
            # USI: the engine's ignition is saved, the throttle as stock keeps it; recorded, not judged.
            log("savereload.flight.usiAfterLoad", {"before": before["drive"], "after": drive(st), "raw": stw.get("usiRaw"), "guard": st.get("guard")})
        # Disengaged now: the ship keeps its own velocity (KSPIE's warp velocity taken off; USI had none in the orbit).
        dis = call("/warp/disengage", {"why": "fly5 savereload"})
        time.sleep(1.5)
        st = f5()
        a = st.get("active") or {}
        flight["afterDisengage"] = {"disengage": dis, "orbitSpeed": a.get("orbitSpeed"), "drive": drive(st)}
        verdict("savereload.flight.ownVelocity", abs((a.get("orbitSpeed") or 9e99) - own_mps) < max(1.0, 1e-4 * own_mps) and not drive(st).get("engaged"),
                {"orbitSpeed": a.get("orbitSpeed"), "savedOwn": own_mps, "disengage": dis})
    shot("savereload-1-flight")
    # 2. Into the Tracking Station: Blueshift's cruise is taken off there (R20); KSPIE's ship keeps warping there (its
    # warp velocity is in the orbit; nothing runs KSPIE for an unloaded ship, R34) and is stopped in flight; USI's has
    # nothing to take off. KSPIE first without the mod's saved frame (R33: recorded, not judged), then with it.
    rounds = [("tsUnfixed", "false"), ("ts", "true")] if DRIVE == "kspie" else [("ts", None)]
    out = {"before": before, "flight": flight}
    for tag, frames in rounds:
        if frames is not None:
            call("/warp/fixes", {"frames": frames})
        out[tag] = ts_round(tag, own_mps, judged=(tag == "ts"))
    R["savereload.numbers"] = out
    s2.save_results()
    no_errors("savereload", m)


def ts_round(tag, own_mps, judged):
    """The cruise save loaded into the Tracking Station, the ship flown again, the drive stopped: its own velocity."""
    n1 = f5().get("cruisesRestored") or 0
    s2.scene("SPACECENTER", save=False); time.sleep(3)
    ksp.load_save(SAVE, scene="TRACKSTATION", file="fly5-locked"); time.sleep(8)
    guard()
    st = f5()
    rows = [v for v in s2.state().get("vessels", []) if v.get("name") == SHIP]
    ts = {"restored": st.get("cruisesRestored"), "pending": st.get("cruisesPending"), "lastRestore": st.get("lastRestore"), "row": rows[:1]}
    log("savereload.%s.ts" % tag, ts)
    sma = (rows[0].get("sma") if rows else None) or 0
    if judged and DRIVE == "blueshift":
        verdict("savereload.ts.cruiseTakenOff", (st.get("cruisesRestored") or 0) > n1 and st.get("cruisesPending") == 0 and abs(sma) > 1, ts)
    elif judged:
        verdict("savereload.ts.listed", bool(rows), ts)
    fly_ship()
    st, _ = wait(in_flight, 90)
    time.sleep(3)
    stw = fw()
    engaged = {"drive": drive(f5()), "frame": stw.get("frame"), "kspie": stw.get("kspie"), "raw": stw.get("kspieRaw") or stw.get("usiRaw")}
    if DRIVE == "blueshift":
        call("/fly5/throttle", {"value": 0})
    else:
        call("/warp/disengage", {"why": "fly5 savereload after the Tracking Station"})
    time.sleep(2)
    st = f5()
    a = st.get("active") or {}
    after = {"engaged": engaged, "drive": drive(st), "active": a, "restored": st.get("cruisesRestored"), "pending": st.get("cruisesPending"),
             "offMps": (a.get("orbitSpeed") or float("nan")) - own_mps}
    log("savereload.%s.after" % tag, after)
    if judged:
        verdict("savereload.shipKept", a.get("name") == SHIP, a)
        # Not exact for Blueshift (R25): about 2 m/s for this ship in the gap through the Tracking Station.
        verdict("savereload.ownVelocityAfterTs", abs((a.get("orbitSpeed") or 9e99) - own_mps) < max(1.0, 1e-3 * own_mps),
                {"orbitSpeed": a.get("orbitSpeed"), "savedOwn": own_mps, "turn": (engaged.get("kspie") or {}).get("lastTurnDeg")})
    return {"ts": ts, "after": after}


def saved_own(raw):
    """The own velocity saved with the cruise (WARP_CRUISES/CRUISE own = x,y,z; body)."""
    i = raw.find("WARP_CRUISES")
    if i < 0:
        return None
    block = raw[i:i + 2000]
    own = body = None
    for line in block.splitlines():
        t = line.strip()
        if t.startswith("own = "):
            own = [float(x) for x in t[6:].split(",")]
        elif t.startswith("body = "):
            body = t[7:]
    if not own:
        return None
    return {"own": own, "body": body, "mps": sum(x * x for x in own) ** 0.5}


def starhop():
    st = stars()
    if not st.get("hop"):
        verdict("starhop.haveStar", False, st)
        return
    fly_to("starhop", st["hop"], None, leg_timeout=1800)


def back_to_orbit(key):
    """The orbit case's save again (through the Space Center): the craft in a 700 km Kerbin orbit, the root at home."""
    m = mark(key)
    s2.scene("SPACECENTER", save=False); time.sleep(3)
    ksp.load_save(SAVE, scene="SPACECENTER", file=ORBIT_SAVE); time.sleep(6)
    guard()
    fly_ship()
    wait(in_flight, 90)
    no_errors(key, m)


def far():
    back_to_orbit("far-reload")
    st = stars()
    fly_to("far", st["far"], st["farLy"], leg_timeout=2400)


def jump():
    # From the home system: a ship in the gap cannot Jump at all ("The vessel's orbit cannot be read": the trip check
    # needs an orbit about a star), which is step 4's, not the drive's.
    back_to_orbit("jump-reload")
    m = mark("jump")
    dest = stars()["near"]
    call("/nav", {"destination": dest})
    call("/fly5/aim", {"star": dest, "snap": "true"})
    D.prepare()
    st = engage("jump", dest, {}, settle=2.0)
    verdict("jump.engaged", drive(st).get("engaged") is True, drive(st))
    ui(open="true", mode="Jump"); time.sleep(3)
    u = ui()
    panel = u.get("panel") or {}
    rows = {r.get("id"): r for r in panel.get("rows") or []}
    row = rows.get("WarpDriveOff") or {}
    caps = [b.get("caption") for b in u.get("buttons") or []]
    log("jump.refused", {"row": row, "review": panel.get("review"), "reviewEnabled": panel.get("reviewEnabled"), "buttons": caps})
    verdict("jump.rowBlocks", row.get("passed") is False and row.get("fix") == "Disengage", row)
    verdict("jump.refused", panel.get("reviewEnabled") is False, panel.get("review"))
    shot("jump-1-refused")
    ui(click="Disengage")
    time.sleep(2.5)
    u = ui()
    panel = u.get("panel") or {}
    rows = {r.get("id"): r for r in panel.get("rows") or []}
    st = f5()
    log("jump.afterDisengage", {"row": rows.get("WarpDriveOff"), "review": panel.get("review"), "reviewEnabled": panel.get("reviewEnabled"),
                                "drive": drive(st), "reasons": panel.get("reasons")})
    verdict("jump.disengaged", drive(st).get("engaged") is False, drive(st))
    verdict("jump.rowPasses", (rows.get("WarpDriveOff") or {}).get("passed") is True, rows.get("WarpDriveOff"))
    verdict("jump.allowed", panel.get("reviewEnabled") is True, {"review": panel.get("review"), "reasons": panel.get("reasons")})
    shot("jump-2-allowed")
    ui(open="false")
    no_errors("jump", m)


def ownstop():
    """KSPIE only (R30): its own "Deactivate" (the controlled stop) with an unloaded star targeted, in the gap. Without the
    mod's guard the stop zeroed the ship's velocity and threw; with it the ship keeps its own velocity."""
    if DRIVE != "kspie":
        return
    back_to_orbit("ownstop-reload")
    m = mark("ownstop")
    out = {}
    for fixed in (False, True):
        tag = "fixed" if fixed else "unfixed"
        m_half = mark("ownstop-" + tag + "-half")
        call("/warp/fixes", {"stopGuard": "true" if fixed else "false"})
        # Out to the gap toward the near star (pointing at it loads it), then pointed at the far star with the drive on: the
        # far star is not loaded while a drive is engaged, so the target is the empty point of an unloaded star.
        near_star, star = stars()["near"], stars()["far"]
        call("/nav", {"destination": near_star})
        call("/fly5/aim", {"star": near_star, "snap": "true"})
        D.prepare()
        engage("ownstop", near_star, out)
        warp(4)
        st, took = wait(lambda s: (s.get("active") or {}).get("mainBody") == "PGOrigin", 600, every=1.0, tick=D.tick)
        warp(0)
        wait(in_flight, 30)
        call("/nav", {"destination": star})
        call("/fly5/aim", {"star": star, "snap": "true"})
        time.sleep(4)   # KSPIE turns its warp velocity with the ship after its own timeout (50 physics steps)
        stw, st = fw(), f5()
        own = (stw.get("active") or {}).get("ownMps")
        before = {"target": (st.get("active") or {}).get("target"), "drive": drive(st), "ownMps": own, "orbitSpeed": (st.get("active") or {}).get("orbitSpeed")}
        mk = mark("ownstop-" + tag)
        ev = call("/warp/event", {"event": "DeactivateWarpDrive"})
        time.sleep(3)
        stw, st = fw(), f5()
        a = st.get("active") or {}
        errs = s2.errors_since(mk)
        res = {"before": before, "event": ev, "after": {"drive": drive(st), "orbitSpeed": a.get("orbitSpeed"), "mainBody": a.get("mainBody"),
               "name": a.get("name")}, "stopsGuarded": (stw.get("kspie") or {}).get("stopsGuarded"), "errors": errs[:4]}
        log("ownstop." + tag, res)
        out[tag] = res
        if fixed:
            verdict("ownstop.fixed.keepsOwnVelocity", a.get("name") == SHIP and not drive(st).get("engaged") and own is not None
                    and abs((a.get("orbitSpeed") or 9e99) - own) < max(1.0, 1e-4 * own), res)
            verdict("ownstop.fixed.noException", not [e for e in errs if "Exception" in e], errs[:3])
        else:
            # Recorded, not judged: what KSPIE's own stop does with a target that has no orbit.
            log("ownstop.unfixed.summary", {"orbitSpeedAfter": a.get("orbitSpeed"), "own": own, "exceptions": [e for e in errs if "Exception" in e][:2]})
            back_to_orbit("ownstop-reload2")
    call("/warp/fixes", {"stopGuard": "true"})
    R["ownstop.numbers"] = out
    s2.save_results()
    no_errors("ownstop", m_half)   # the fixed half only: the unfixed one throws by design (R30)


def leave():
    """USI only (R31): from the 700 km orbit out of Kerbol's SOI on the drive, and on into the gap at full speed."""
    if DRIVE != "usi":
        return
    back_to_orbit("leave-reload")
    m = mark("leave")
    star = stars()["near"]
    call("/nav", {"destination": star})
    call("/fly5/aim", {"star": star, "snap": "true"})
    D.prepare()
    out = {}
    st = engage("leave", star, out)
    verdict("leave.engaged", drive(st).get("engaged") is True, drive(st))
    physics_warp(3)
    t0 = time.time()
    st, took = wait(lambda s: (s.get("active") or {}).get("mainBody") == "PGOrigin", 900, every=1.0)
    out["toGapS"] = took
    time.sleep(5)
    st1, w1 = f5(), fw()
    d1 = rec(st1).get("distanceM")
    time.sleep(10)
    st2, w2 = f5(), fw()
    d2 = rec(st2).get("distanceM")
    rate = (w2.get("active") or {}).get("warpRate") or 1
    moved = (d1 - d2) if d1 and d2 else None
    out.update({"inGap": {"drive": drive(st2), "raw": w2.get("usiRaw"), "rootBrakes": (w2.get("usi") or {}).get("rootBrakes")},
                "movedIn10sM": moved, "warpRate": rate, "realS": round(time.time() - t0, 1)})
    # R31 shown: the fix off for 10 s (USI's own walk throws every step), recorded, not judged; then on again.
    call("/warp/fixes", {"brake": "false"})
    time.sleep(2)
    d3 = rec(f5()).get("distanceM")
    time.sleep(10)
    w4 = fw()
    d4 = rec(f5()).get("distanceM")
    call("/warp/fixes", {"brake": "true"})
    out["unfixed"] = {"movedIn10sM": (d3 - d4) if d3 and d4 else None, "raw": w4.get("usiRaw")}
    physics_warp(0)
    log("leave.gap", out)
    verdict("leave.inGap", took is not None, {"took": took, "active": st.get("active")})
    verdict("leave.movesInGap", moved is not None and moved > 1e10 and drive(st2).get("speedC", 0) > 10, out)
    verdict("leave.brakeFixUsed", ((w2.get("usi") or {}).get("rootBrakes") or 0) > 0, w2.get("usi"))
    D.release()
    R["leave.numbers"] = out
    s2.save_results()
    no_errors("leave", m)


ALL = ["setup", "detect", "orbit", "near", "savereload", "starhop", "far", "jump"] + \
      (["ownstop"] if DRIVE == "kspie" else []) + (["leave"] if DRIVE == "usi" else [])
FUNCS = {n: globals()[n] for n in ["setup", "detect", "orbit", "near", "savereload", "starhop", "far", "jump", "ownstop", "leave"]}

if __name__ == "__main__":
    print("drive:", DRIVE, flush=True)
    for c in CASES or ALL:
        print("=== case", c, flush=True)
        try:
            FUNCS[c]()
        except Exception as e:
            import traceback
            traceback.print_exc()
            verdict(c + ".ran", False, "%s: %s" % (type(e).__name__, e))
        s2.save_results()
    v = R.get("verdicts", {})
    p = sum(1 for x in v.values() if x.get("pass"))
    print("DONE; %d PASS, %d FAIL: %s" % (p, len(v) - p, [k for k, x in v.items() if not x.get("pass")]), flush=True)
